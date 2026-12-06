using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Resolves the current Accusation round. When the detectives agree (one detective's vote, or two
/// detectives naming the same target) a trial opens instead of an immediate arrest: a short
/// discussion, then the table votes. The majority decides; a tie keeps the detectives' call. A
/// guilty verdict writes the arrest once per round, produces its pending score rows and either
/// ends the game or leaves the round to advance after the verdict. A rejected accusation creates
/// no arrest and consumes no accusation.
/// </summary>
internal sealed class AccusationResolutionService(
    AppDbContext database,
    IFinalizationService finalization) : IAccusationResolutionService, IAccusationOutcomeService, ITrialStepper
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AccusationResolution> ResolveAsync(
        Game game,
        DateTime now,
        long nextVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Status != GameStatus.Active || game.Phase != Phase.Accusation)
            return AccusationResolution.None;

        var existing = game.Arrests.FirstOrDefault(arrest => arrest.Round == game.Round);
        if (existing is not null)
        {
            return new AccusationResolution(
                existing,
                game.Outcome,
                game.Status == GameStatus.Completed,
                null,
                []);
        }

        // A trial already filed this round decides the round; nothing more to resolve here.
        if (game.Trials.Any(trial => trial.Round == game.Round))
            return AccusationResolution.None;

        var detectiveCount = game.Players.Count(player => player.Role == GameRole.Detective);
        var votes = game.Votes
            .Where(vote => vote.Round == game.Round)
            .ToArray();
        var accepted = AccusationAgreement.Accept(detectiveCount, votes);
        if (accepted is null)
            return AccusationResolution.None;

        var target = game.Players.SingleOrDefault(player => string.Equals(player.UserId, accepted.TargetId, StringComparison.Ordinal))
            ?? throw new ConflictException(DomainErrorCode.Duplicate);
        if (target.Role == GameRole.Detective || !target.IsActive || target.IsArrested || target.DepartedAt is not null)
            throw new ConflictException(DomainErrorCode.Duplicate);
        if (game.AccusationsUsed >= GameRules.MaximumAccusations)
            throw new ConflictException(DomainErrorCode.Duplicate);

        var trial = new AccusationTrial
        {
            GameId = game.Id,
            Round = game.Round,
            TargetId = target.UserId,
            EvidenceJson = TrialRules.Write(votes
                .SelectMany(vote => TrialRules.Read<string>(vote.EvidenceJson))
                .Distinct(StringComparer.Ordinal)
                .Take(TrialRules.MaximumEvidence * 2)),
            Reason = string.Join("\n", votes
                .Select(vote => vote.Reason)
                .Where(reason => !string.IsNullOrWhiteSpace(reason))) is { Length: > 0 } reasons ? reasons : null,
            Stage = TrialStage.Discussion,
            FiledAt = now
        };
        database.AccusationTrials.Add(trial);
        if (!game.Trials.Contains(trial))
            game.Trials.Add(trial);
        game.PhaseEndsAt = now.AddSeconds(TrialRules.DiscussionSeconds);

        return new AccusationResolution(null, null, false, null,
        [
            TrialEvent(game, trial, "trial", nextVersion),
            PhaseChanged(game, nextVersion)
        ]);
    }

    /// <summary>The phase timer reached an open trial's stage deadline.</summary>
    public async Task<AccusationResolution?> StepAsync(
        Game game, DateTime now, long nextVersion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Status != GameStatus.Active || game.Phase != Phase.Accusation)
            return null;
        var trial = game.Trials.FirstOrDefault(candidate => candidate.Round == game.Round);
        if (trial is null || trial.Stage == TrialStage.Closed)
            return null;

        if (trial.Stage == TrialStage.Discussion)
        {
            trial.Stage = TrialStage.Voting;
            game.PhaseEndsAt = now.AddSeconds(TrialRules.VotingSeconds);
            // Nobody can vote (everyone else is out): the verdict comes at once.
            if (TrialRules.Voters(game, trial).Count == 0)
                return await CloseAsync(game, trial, now, nextVersion, cancellationToken);
            return new AccusationResolution(null, null, false, null,
            [
                TrialEvent(game, trial, "trial-vote", nextVersion),
                PhaseChanged(game, nextVersion)
            ]);
        }

        return await CloseAsync(game, trial, now, nextVersion, cancellationToken);
    }

    /// <summary>Counts the votes and applies the verdict. Runs once per trial.</summary>
    public async Task<AccusationResolution> CloseAsync(
        Game game, AccusationTrial trial, DateTime now, long nextVersion, CancellationToken cancellationToken = default)
    {
        if (trial.Stage == TrialStage.Closed)
            return AccusationResolution.None;

        var (guilty, guiltyVotes, innocentVotes) = TrialRules.Tally(game, trial);
        var target = game.Players.SingleOrDefault(player => string.Equals(player.UserId, trial.TargetId, StringComparison.Ordinal));
        // An accused who left during the trial cannot be arrested: the accusation falls.
        if (target is null || !target.IsActive || target.IsArrested || target.DepartedAt is not null)
            guilty = false;

        trial.Stage = TrialStage.Closed;
        trial.Guilty = guilty;
        trial.GuiltyVotes = (byte)Math.Min(guiltyVotes, byte.MaxValue);
        trial.InnocentVotes = (byte)Math.Min(innocentVotes, byte.MaxValue);
        trial.ResolvedAt = now;

        var events = new List<OutboxMessage> { TrialEvent(game, trial, "verdict", nextVersion) };
        if (!guilty)
        {
            game.PhaseEndsAt = now.AddSeconds(TrialRules.VerdictSeconds);
            events.Add(PhaseChanged(game, nextVersion));
            return new AccusationResolution(null, null, false, null, events);
        }

        var resolution = await ArrestAsync(game, target!, now, nextVersion, cancellationToken);
        events.AddRange(resolution.Events);
        if (!resolution.IsTerminal)
        {
            game.PhaseEndsAt = now.AddSeconds(TrialRules.VerdictSeconds);
            events.Add(PhaseChanged(game, nextVersion));
        }
        return resolution with { Events = events };
    }

    private async Task<AccusationResolution> ArrestAsync(
        Game game, GamePlayer target, DateTime now, long nextVersion, CancellationToken cancellationToken)
    {
        if (game.AccusationsUsed >= GameRules.MaximumAccusations)
            throw new ConflictException(DomainErrorCode.Duplicate);

        var arrest = new Arrest
        {
            GameId = game.Id,
            Round = game.Round,
            TargetId = target.UserId,
            IsCriminal = target.Role == GameRole.Criminal,
            ArrestedAt = now
        };
        database.Arrests.Add(arrest);
        if (!game.Arrests.Contains(arrest))
            game.Arrests.Add(arrest);
        game.AccusationsUsed++;

        var events = new List<OutboxMessage>
        {
            new()
            {
                Audience = OutboxAudience.Public,
                EventType = GameEvents.PublicActionAdded,
                PayloadJson = ArrestPayload(arrest, nextVersion)
            }
        };

        target.IsArrested = true;
        var settings = SettingsValidator.Parse(game.SettingsJson);

        if (arrest.IsCriminal)
        {
            database.PendingScoreEvents.AddRange(ScoreEngine.Calculate(
                game.Id,
                game.Players.ToArray(),
                new ScoreEvent(ScoreEventKind.CriminalArrested, game.Round),
                settings));

            var outcome = Outcome.DetectivesWin;
            game.Outcome = outcome;
            var change = await finalization.ApplyAsync(game, outcome, now, nextVersion, cancellationToken);
            events.AddRange(change.Events);
            return new AccusationResolution(arrest, outcome, true, change.Response, events);
        }

        database.PendingScoreEvents.AddRange(ScoreEngine.Calculate(
            game.Id,
            game.Players.ToArray(),
            new ScoreEvent(ScoreEventKind.InnocentArrested, game.Round, arrest.TargetId),
            settings));

        if (game.AccusationsUsed >= GameRules.MaximumAccusations)
        {
            var outcome = Outcome.CriminalWin;
            game.Outcome = outcome;
            var change = await finalization.ApplyAsync(game, outcome, now, nextVersion, cancellationToken);
            events.AddRange(change.Events);
            return new AccusationResolution(arrest, outcome, true, change.Response, events);
        }

        return new AccusationResolution(arrest, null, false, null, events);
    }

    private static OutboxMessage TrialEvent(Game game, AccusationTrial trial, string action, long stateVersion) => new()
    {
        Audience = OutboxAudience.Public,
        EventType = GameEvents.PublicActionAdded,
        PayloadJson = JsonSerializer.Serialize(new
        {
            action,
            gameId = game.Id,
            round = trial.Round,
            targetUserId = trial.TargetId,
            stage = trial.Stage.ToString(),
            stateVersion
        }, JsonOptions)
    };

    private static OutboxMessage PhaseChanged(Game game, long stateVersion) => new()
    {
        Audience = OutboxAudience.Public,
        EventType = GameEvents.PhaseChanged,
        PayloadJson = JsonSerializer.Serialize(new
        {
            gameId = game.Id,
            round = game.Round,
            phase = game.Phase.ToString(),
            deadline = game.PhaseEndsAt,
            isPaused = game.PauseStartedAt is not null,
            stateVersion
        }, JsonOptions)
    };

    private static string ArrestPayload(Arrest arrest, long stateVersion) =>
        JsonSerializer.Serialize(new
        {
            action = "arrest",
            round = arrest.Round,
            targetUserId = arrest.TargetId,
            isInnocentRevealed = !arrest.IsCriminal,
            arrestedAt = arrest.ArrestedAt,
            stateVersion
        }, JsonOptions);
}
