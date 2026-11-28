using System.Threading.Channels;
using LastClue.Application.Rooms;
using LastClue.Web.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LastClue.Web.Realtime;

/// <summary>
/// Bridges the in-memory presence tracker to the outbox: every presence flip raises
/// PresenceChanged, is queued on an unbounded channel and is published serially (one at
/// a time, matching the single-instance serial-write design) by
/// <see cref="ILobbyEventPublisher"/>. Actual delivery to clients is the outbox
/// dispatcher's job (P1-T4-06).
///
/// A failed publish is a lost cosmetic update, not a lost game event: the member's
/// next flip or any lobby mutation publishes a fresh full snapshot. The watcher is
/// intentionally dumb - all decisions (lobby status, membership, version bump) live in
/// the publisher, which is independently testable.
/// </summary>
public sealed class LobbyPresenceWatcher(
    IServiceScopeFactory scopeFactory,
    LobbyPresence presence,
    ILogger<LobbyPresenceWatcher> logger,
    IOptions<LobbyPresenceWatcherOptions> options) : BackgroundService
{
    private readonly Channel<(Guid RoomId, string UserId)> _pending =
        Channel.CreateUnbounded<(Guid RoomId, string UserId)>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    private bool _subscribed;

    // Subscribe before the base class starts ExecuteAsync: since .NET 10 ExecuteAsync runs
    // entirely on a background task, so flips raised right after start would otherwise be lost.
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.Enabled && !_subscribed)
        {
            presence.PresenceChanged += OnPresenceChanged;
            _subscribed = true;
        }
        return base.StartAsync(cancellationToken);
    }

    private void OnPresenceChanged(Guid roomId, string userId)
    {
        // Unbounded channels never reject a write before completion; if this one is
        // completed the host is shutting down and the flip needs no event.
        if (!_pending.Writer.TryWrite((roomId, userId)))
            logger.LogDebug("The lobby presence queue is closed; room {RoomId} flip dropped.", roomId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
            return;

        try
        {
            await foreach (var (roomId, userId) in _pending.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<ILobbyEventPublisher>()
                        .PublishPresenceChangedAsync(roomId, userId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception,
                        "Publishing the lobby presence event for room {RoomId} failed; " +
                        "the next lobby change will refresh clients.", roomId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            presence.PresenceChanged -= OnPresenceChanged;
            _subscribed = false;
        }
    }
}
