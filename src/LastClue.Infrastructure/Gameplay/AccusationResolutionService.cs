using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;

namespace LastClue.Infrastructure.Gameplay;

/// <summary>
/// Resolves the current Accusation round. One detective's vote is accepted at once; two detectives
/// must name the same target. Different or missing votes create no arrest and consume no budget.
/// An accepted arrest is written once per round, produces its pending score rows, and either ends
/// the game or leaves the round to advance at its deadline.
/// </summary>
internal sealed class AccusationResolutionService(
    AppDbContext database,
    IFinalizationService finalization) : IAccusationResolutionService, IAccusationOutcomeService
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
