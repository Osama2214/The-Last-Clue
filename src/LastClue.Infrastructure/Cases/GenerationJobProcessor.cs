using System.Diagnostics;
using LastClue.Application.Cases;
using LastClue.Application.Domain;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;
using LastClue.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LastClue.Infrastructure.Cases;

/// <summary>
/// Claims due generation jobs under a short lease, runs the provider outside any database
/// transaction, validates the output and hands either the AI snapshot or a reviewed fallback
/// snapshot to the activation transaction.
/// </summary>
internal sealed class GenerationJobProcessor(
    AppDbContext database,
    IUnitOfWork unitOfWork,
    ICaseProvider provider,
    CaseValidator validator,
    CaseConsistencyChecker consistency,
    IFallbackCaseSelector fallback,
    IActivationService activation,
    TimeProvider clock,
    ILogger<GenerationJobProcessor> logger) : IGenerationJobProcessor
{
    public async Task<int> ProcessDueJobsAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var dueIds = await database.GenerationJobs.AsNoTracking()
            .Where(job => job.Status == JobStatus.Pending
                || (job.Status == JobStatus.Running && job.LeaseUntil != null && job.LeaseUntil < now))
            .OrderBy(job => job.DeadlineAt)
            .ThenBy(job => job.Id)
            .Take(GenerationBudget.BatchSize)
            .Select(job => job.Id)
            .ToListAsync(cancellationToken);

        foreach (var jobId in dueIds)
        {
            try
            {
                await ProcessOneAsync(jobId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Generation job {JobId} failed unexpectedly.", jobId);
            }
        }

        return dueIds.Count;
    }

    private async Task ProcessOneAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var workerId = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
        var claimed = await TryClaimAsync(jobId, workerId, cancellationToken);
        if (!claimed)
            return;

        var context = await LoadGameContextAsync(jobId, cancellationToken);
        if (context is null || context.GameStatus != GameStatus.Starting)
        {
            await FailJobAsync(jobId, workerId, "game-not-starting", cancellationToken);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var remaining = context.DeadlineAt - now;
        var aiWait = TimeSpan.Zero;
        var localLoad = TimeSpan.Zero;
        CaseSnapshot? snapshot = null;

        if (remaining > TimeSpan.Zero)
        {
            using var deadline = new CancellationTokenSource(remaining);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            var stopwatch = Stopwatch.StartNew();
            var attempts = 0;
            // The last rejected case and why, sent back so the next attempt repairs it.
            string? previousJson = null;
            IReadOnlyList<string>? problems = null;

            while (snapshot is null && attempts < GenerationBudget.MaximumAttempts && !linked.IsCancellationRequested)
            {
                attempts++;
                ProviderResult result;
                try
                {
                    result = await provider.GenerateAsync(
                        new CaseRequest(context.Language, context.PlayerCount, previousJson, problems), linked.Token);
                }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested)
                {
                    break;
                }

                if (result.Success && result.Json is not null)
                {
                    var report = validator.Validate(result.Json, context.Language, context.PlayerCount);
                    var codes = report.Issues.Select(issue => issue.Code).ToList();
                    problems = report.Issues.Select(issue => $"{issue.Path}: {issue.Message}").ToList();
                    if (report.IsValid)
                    {
                        var payload = CasePayloadParser.Parse(result.Json);
                        if (payload is not null)
                        {
                            // Structure is fine; now the story logic. A generated case must also
                            // carry the investigation content (strict).
                            var story = consistency.Check(payload, strict: true);
                            if (story.IsPlayable)
                            {
                                if (story.Warnings.Any())
                                    logger.LogInformation("AI case for job {JobId} accepted with warnings: {Warnings}.",
                                        jobId, string.Join(", ", story.Warnings.Select(issue => issue.Code).Distinct()));
                                snapshot = new CaseSnapshot(result.Json, payload, CaseSource.AI, null);
                                break;
                            }

                            codes = story.Errors.Select(issue => issue.Code).ToList();
                            problems = story.Errors.Select(issue => $"{issue.Path}: {issue.Message}").ToList();
                        }
                    }

                    previousJson = result.Json;
                    logger.LogWarning(
                        "AI case output was rejected for job {JobId} on attempt {Attempt}. Issues: {Issues}.",
                        jobId, attempts, string.Join(", ", codes.Distinct()));
                }
                else
                {
                    logger.LogWarning(
                        "AI provider attempt {Attempt} for job {JobId} failed with {Failure}.",
                        attempts, jobId, result.Failure);

                    if (result.Failure is ProviderFailureKind.Outage or ProviderFailureKind.Quota
                        or ProviderFailureKind.Timeout)
                    {
                        break;
                    }
                }

                try
                {
                    await Task.Delay(GenerationBudget.RetryDelay, linked.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            aiWait = stopwatch.Elapsed;
        }

        if (snapshot is null)
        {
            var stopwatch = Stopwatch.StartNew();
            var selection = await fallback.SelectAsync(
                context.RoomId, context.Language, context.PlayerCount, cancellationToken);
            localLoad = stopwatch.Elapsed;

            if (!selection.Found || selection.Variant is null)
            {
                await RecordTimingsAsync(jobId, workerId, aiWait, localLoad, cancellationToken);
                var cancelled = await activation.CancelAsync(
                    jobId, workerId, "No valid fallback case.", cancellationToken);
                LogOutcome(jobId, "no-case", aiWait, localLoad, cancelled.Status);
                return;
            }

            var payload = CasePayloadParser.Parse(selection.Variant.PayloadJson);
            var report = validator.Validate(
                selection.Variant.PayloadJson, context.Language, context.PlayerCount);
            if (payload is null || !report.IsValid)
            {
                await RecordTimingsAsync(jobId, workerId, aiWait, localLoad, cancellationToken);
                var cancelled = await activation.CancelAsync(
                    jobId, workerId, "Fallback case is invalid.", cancellationToken);
                LogOutcome(jobId, "invalid-fallback", aiWait, localLoad, cancelled.Status);
                return;
            }

            snapshot = new CaseSnapshot(
                selection.Variant.PayloadJson, payload, CaseSource.Fallback, selection.Variant.Id);
        }

        await RecordTimingsAsync(jobId, workerId, aiWait, localLoad, cancellationToken);
        var activationResult = await activation.ActivateAsync(jobId, workerId, snapshot, cancellationToken);
        LogOutcome(jobId, snapshot.Source.ToString(), aiWait, localLoad, activationResult.Status);
    }

    private async Task<bool> TryClaimAsync(Guid jobId, string workerId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var job = await database.GenerationJobs
                .FromSql($"SELECT * FROM [GenerationJobs] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {jobId}")
                .SingleOrDefaultAsync(cancellationToken);

            var claimable = job is not null
                && (job.Status == JobStatus.Pending
                    || (job.Status == JobStatus.Running && job.LeaseUntil is { } lease && lease <= now));
            if (!claimable)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return false;
            }

            job!.Status = JobStatus.Running;
            job.LeaseOwner = workerId;
            job.LeaseUntil = now.Add(GenerationBudget.LeaseDuration);
            job.Attempts++;
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
            return true;
        }
        catch
        {
            if (database.Database.CurrentTransaction is not null)
                await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<GameContext?> LoadGameContextAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var row = await (
            from job in database.GenerationJobs.AsNoTracking()
            join game in database.Games.AsNoTracking() on job.GameId equals game.Id
            join room in database.Rooms.AsNoTracking() on game.RoomId equals room.Id
            where job.Id == jobId
            select new
            {
                GameId = game.Id,
                GameStatus = game.Status,
                RoomId = room.Id,
                Language = room.Language,
                job.DeadlineAt
            }).SingleOrDefaultAsync(cancellationToken);

        if (row is null)
            return null;

        var playerCount = await database.RoomMembers
            .CountAsync(member => member.RoomId == row.RoomId && member.LeftAt == null, cancellationToken);

        return new GameContext(
            row.GameId, row.GameStatus, row.RoomId, row.Language, row.DeadlineAt, playerCount);
    }

    private async Task RecordTimingsAsync(
        Guid jobId, string workerId, TimeSpan aiWait, TimeSpan localLoad, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var job = await database.GenerationJobs
                .FromSql($"SELECT * FROM [GenerationJobs] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {jobId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (job is not null && job.LeaseOwner == workerId && job.Status == JobStatus.Running)
            {
                job.AiWaitMs = Milliseconds(aiWait);
                job.LocalLoadMs = Milliseconds(localLoad);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
        }
        catch
        {
            if (database.Database.CurrentTransaction is not null)
                await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task FailJobAsync(Guid jobId, string workerId, string code, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var job = await database.GenerationJobs
                .FromSql($"SELECT * FROM [GenerationJobs] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {jobId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (job is not null && job.LeaseOwner == workerId)
            {
                job.Status = JobStatus.Failed;
                job.LastErrorCode = code.Length <= 40 ? code : code[..40];
                job.LeaseUntil = null;
                job.LeaseOwner = null;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            database.ChangeTracker.Clear();
        }
        catch
        {
            if (database.Database.CurrentTransaction is not null)
                await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private void LogOutcome(
        Guid jobId, string source, TimeSpan aiWait, TimeSpan localLoad, ActivationStatus status)
    {
        logger.LogInformation(
            "Generation job {JobId} finished with {Status}. Source: {Source}; AiWaitMs: {AiWaitMs}; LocalLoadMs: {LocalLoadMs}.",
            jobId, status, source, Milliseconds(aiWait), Milliseconds(localLoad));
    }

    private static int Milliseconds(TimeSpan value) =>
        (int)Math.Min(Math.Max(0, value.TotalMilliseconds), int.MaxValue);

    private sealed record GameContext(
        Guid GameId,
        GameStatus GameStatus,
        Guid RoomId,
        string Language,
        DateTime DeadlineAt,
        int PlayerCount);
}
