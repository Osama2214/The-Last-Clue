using Microsoft.Extensions.Logging;
using LastClue.Application.Exceptions;
using LastClue.Application.Gameplay;
using LastClue.Application.Rooms;
using LastClue.Application.Security;
using LastClue.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace LastClue.Web.Realtime;

/// <summary>
/// The single SignalR hub for rooms and games. Every subscription re-checks membership on the
/// server; the client never chooses a group or a user. Game subscriptions are tracked per
/// connection in PlayerConnections, so closing one of several tabs does not change presence.
/// </summary>
[Authorize(Policy = "PlayerOnly")]
public sealed class GameHub(
    IRoomService rooms, LobbyPresence presence, AppDbContext database,
    IGameAuthorization gameAuthorization, IGamePresenceService gamePresence,
    SignInManager<AppUser> signIn, ILogger<GameHub> logger) : Hub
{
    private static readonly object SubscribedRoom = new();
    private static readonly object SubscribedGame = new();

    public async Task JoinRoom(Guid roomId)
    {
        var userId = await GetUserIdAsync();
        try
        {
            await rooms.GetAsync(roomId, userId, Context.ConnectionAborted);
            if (Context.Items.TryGetValue(SubscribedRoom, out var current) && !Equals(current, roomId))
                throw new HubException("This connection is already subscribed to another room.");

            presence.Connect(roomId, userId, Context.ConnectionId);
            await rooms.RestoreHostAsync(roomId, userId, Context.ConnectionAborted);
            await Groups.AddToGroupAsync(Context.ConnectionId, RoomGroup(roomId), Context.ConnectionAborted);
            Context.Items[SubscribedRoom] = roomId;
        }
        catch (NotFoundException)
        {
            presence.Disconnect(roomId, userId, Context.ConnectionId);
            throw new HubException("Room not found.");
        }
        catch
        {
            presence.Disconnect(roomId, userId, Context.ConnectionId);
            throw;
        }
    }

    public async Task JoinGame(Guid gameId)
    {
        var userId = await GetUserIdAsync();
        var game = await database.Games.AsNoTracking()
            .Include(candidate => candidate.Players.Where(player => player.UserId == userId))
            .SingleOrDefaultAsync(candidate => candidate.Id == gameId, Context.ConnectionAborted);

        LastClue.Application.Domain.GamePlayer player;
        try
        {
            player = gameAuthorization.RequireMember(game, userId);
        }
        catch (NotFoundException)
        {
            throw new HubException("Game not found.");
        }

        if (player.DepartedAt is not null)
            throw new HubException("Game not found.");

        if (Context.Items.TryGetValue(SubscribedGame, out var current))
        {
            if (current is Guid currentId && currentId == gameId)
                return;
            throw new HubException("This connection is already subscribed to another game.");
        }

        try
        {
            await gamePresence.RegisterAsync(gameId, userId, Context.ConnectionId, Context.ConnectionAborted);
        }
        catch (NotFoundException)
        {
            throw new HubException("Game not found.");
        }
        catch (ForbiddenException)
        {
            throw new HubException("Game not found.");
        }

        Context.Items[SubscribedGame] = gameId;
        await Groups.AddToGroupAsync(Context.ConnectionId, GameGroup(gameId), Context.ConnectionAborted);
        if (player.IsActive && !player.IsArrested)
            await Groups.AddToGroupAsync(Context.ConnectionId, PrivateGroup(gameId, userId), Context.ConnectionAborted);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.UserIdentifier;

        if (userId is not null &&
            Context.Items.TryGetValue(SubscribedRoom, out var currentRoom) && currentRoom is Guid roomId)
            presence.Disconnect(roomId, userId, Context.ConnectionId);

        try
        {
            if (userId is not null
                && Context.Items.TryGetValue(SubscribedGame, out var currentGame)
                && currentGame is Guid gameId)
            {
                await gamePresence.CloseAsync(gameId, userId, Context.ConnectionId, CancellationToken.None);
            }
            else
            {
                // A connection can be torn down before its hub method completed, and a host restart
                // clears Context.Items. The stored row is the authoritative fallback.
                var connection = await database.PlayerConnections.AsNoTracking()
                    .SingleOrDefaultAsync(candidate =>
                        candidate.ConnectionId == Context.ConnectionId && candidate.ClosedAt == null,
                        CancellationToken.None);
                if (connection is not null)
                    await gamePresence.CloseAsync(
                        connection.GameId, connection.UserId, connection.ConnectionId, CancellationToken.None);
            }
        }
        catch (Exception closeError)
        {
            // Never let a presence failure skip the base cleanup; log it so it is visible.
            logger.LogError(closeError,
                "Closing game connection {ConnectionId} failed.", Context.ConnectionId);
        }
        finally
        {
            await base.OnDisconnectedAsync(exception);
        }
    }

    private async Task<string> GetUserIdAsync()
    {
        var user = await signIn.ValidateSecurityStampAsync(Context.User);
        if (user is { IsBlocked: false })
            return user.Id;

        Context.Abort();
        throw new HubException("Sign in to continue.");
    }

    public static string RoomGroup(Guid roomId) => $"room:{roomId:D}";
    public static string GameGroup(Guid gameId) => $"game:{gameId:D}";
    public static string PrivateGroup(Guid gameId, string userId) => $"user:{gameId:D}:{userId}";
}
