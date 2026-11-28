namespace LastClue.Web.Models;

/// <summary>
/// Game screen shell model. The page carries no game data; the role-scoped state is fetched
/// from GET /api/v1/games/{gameId}/state and updated through SignalR.
/// </summary>
public sealed record GamePageViewModel(Guid GameId, string CurrentUserId);
