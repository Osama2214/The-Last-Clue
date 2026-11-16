using LastClue.Application.Domain;
using LastClue.Application.Exceptions;
using LastClue.Application.Security;
using LastClue.Infrastructure.Persistence;
using LastClue.Web.Configuration;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LastClue.Web.Realtime;

/// <summary>
/// Dispatches one batch of committed outbox messages through SignalR.
///
/// Delivery is at-least-once: the message is sent first and DispatchedAt is saved
/// immediately afterwards, so a crash between the two replays the event. That is safe
/// because every envelope carries a stable eventId that clients use to deduplicate.
///
/// The audience is rebuilt at send time with the same rules the hub applies when a
/// player joins a game: private events whose target has left the game, was deactivated
/// or was arrested are skipped and marked, and never retried.
/// </summary>
public sealed class OutboxBatchProcessor(
    AppDbContext database,
    IGameAuthorization gameAuthorization,
    IHubContext<GameHub> hub,
    OutboxEventFactory events,
    TimeProvider clock,
    ILogger<OutboxBatchProcessor> logger,
    IOptions<OutboxDispatcherOptions> options)
{
    /// <summary>Dispatches at most BatchSize pending messages. Returns the number processed.</summary>
    public async Task<int> DispatchPendingBatchAsync(CancellationToken cancellationToken = default)
    {
        // Deterministic order per the task brief: version, then creation time, then the
        // stable message id. Within one room or game this is the causal write order.
        var batch = await database.OutboxMessages
            .Where(message => message.DispatchedAt == null)
            .OrderBy(message => message.StateVersion)
            .ThenBy(message => message.CreatedAt)
            .ThenBy(message => message.Id)
            .Take(options.Value.BatchSize)
            .ToListAsync(cancellationToken);

        var processed = 0;
        foreach (var message in batch)
        {
            var sent = await TrySendAsync(message, cancellationToken);

            // Save the mark right after the send so the crash window (send done, mark
            // lost) - and therefore the duplicate window - is a single message wide.
            message.DispatchedAt = clock.GetUtcNow().UtcDateTime;
            await database.SaveChangesAsync(cancellationToken);
            processed++;

            if (!sent)
                logger.LogDebug(
                    "Outbox event {EventId} was not delivered and will not be retried.", message.Id);
        }

        return processed;
    }

    private async Task<bool> TrySendAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        if (message.RoomId is { } roomId)
            return await SendRoomMessageAsync(message, roomId, cancellationToken);

        if (message.GameId is not { } gameId)
            throw new InvalidOperationException(
                $"Outbox message {message.Id} has neither a RoomId nor a GameId.");

        if (message.Audience == OutboxAudience.Private)
            return await SendPrivateMessageAsync(message, gameId, cancellationToken);

        return await SendToGroupAsync(message, GameHub.GameGroup(gameId), cancellationToken);
    }

    private async Task<bool> SendRoomMessageAsync(
        OutboxMessage message, Guid roomId, CancellationToken cancellationToken)
    {
        if (message.Audience != OutboxAudience.Public)
        {
            // The hub has no per-user room groups, so a private room event has no
            // destination. Never fall back to the public group: mark it and move on.
            logger.LogWarning(
                "Outbox event {EventId} targets room {RoomId} with the {Audience} audience, " +
                "which has no delivery group; it will not be delivered.",
                message.Id, roomId, message.Audience);
            return false;
        }

        return await SendToGroupAsync(message, GameHub.RoomGroup(roomId), cancellationToken);
    }

    private async Task<bool> SendPrivateMessageAsync(
        OutboxMessage message, Guid gameId, CancellationToken cancellationToken)
    {
        if (message.UserId is not string userId || userId.Length == 0)
            throw new InvalidOperationException(
                $"Private outbox message {message.Id} has no target user.");

        // Same load pattern as GameHub.JoinGame: the target's player row only.
        var game = await database.Games.AsNoTracking()
            .Include(candidate => candidate.Players.Where(player => player.UserId == userId))
            .SingleOrDefaultAsync(candidate => candidate.Id == gameId, cancellationToken);

        GamePlayer member;
        try
        {
            member = gameAuthorization.RequireMember(game, userId);
        }
        catch (NotFoundException)
        {
            return Skipped(message, "the target is no longer a member of the game");
        }
        catch (ForbiddenException)
        {
            // Spectators and members whose role does not qualify never receive private events.
            return Skipped(message, "the target is not eligible for private events");
        }

        // Mirror the hub rules from GameHub.JoinGame: departed, deactivated or arrested
        // players are no longer part of the private audience.
        if (member.DepartedAt is not null || !member.IsActive || member.IsArrested)
            return Skipped(message, "the target left the game or can no longer receive private events");

        return await SendToGroupAsync(message, GameHub.PrivateGroup(gameId, userId), cancellationToken);
    }

    private async Task<bool> SendToGroupAsync(
        OutboxMessage message, string groupName, CancellationToken cancellationToken)
    {
        await hub.Clients.Group(groupName)
            .SendAsync(message.EventType, events.Create(message), cancellationToken);
        return true;
    }

    private bool Skipped(OutboxMessage message, string reason)
    {
        logger.LogDebug("Skipped private outbox event {EventId}: {Reason}.", message.Id, reason);
        return false;
    }
}
