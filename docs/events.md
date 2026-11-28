# Event catalog and delivery guarantees

P1-T4-06 (outbox & dispatcher) + P1-T4-07 (lobby live events).

## Envelope

Every realtime event is sent as a single argument to a hub method whose name is the event type:

```json
{
  "eventId": "0f8ad4c9-…",
  "roomId": "… (or null)",
  "gameId": "… (or null)",
  "stateVersion": 4,
  "type": "LobbyUpdated",
  "serverUtc": "2026-11-16T12:00:00.500Z",
  "payload": { }
}
```

- Exactly one of `roomId` / `gameId` is present (enforced by the table's CHECK constraint).
- `stateVersion` mirrors `Rooms.StateVersion` for room events and `Games.StateVersion` for game events.
- `serverUtc` is the dispatch time, not the write time.
- `payload` is the JSON stored in `OutboxMessages.PayloadJson`.

## Delivery guarantees

| Guarantee | Mechanism |
| --- | --- |
| Atomic with the state change | The event row is written through the same `AppDbContext` and transaction as the state change (`IOutboxWriter` / RoomService). |
| Nothing before commit | The dispatcher always reads through its own connection; uncommitted rows are invisible to it. |
| At-least-once | The event is sent first, then `DispatchedAt` is saved. A crash between the two replays the event. |
| Duplicate-safe | Every envelope carries a stable `eventId`; clients MUST ignore ids they have already applied. |
| Ordered per target | Batches are read ordered by `(StateVersion, CreatedAt, Id)`. Lobby events additionally have a strictly increasing version: **every** `LobbyUpdated` corresponds to exactly one `Rooms.StateVersion` increment. |

## Audiences

| Audience | Group | Send-time re-check |
| --- | --- | --- |
| Public room event | `room:{roomId}` | None — group membership was validated by `GameHub.JoinRoom` (members only). |
| Public game event | `game:{gameId}` | None — group membership was validated by `GameHub.JoinGame`. |
| Private game event | `user:{gameId}:{userId}` | `IGameAuthorization.RequireMember` plus departed / deactivated / arrested checks. Skipped rows are marked, never retried. |

Room events are Public-only: the hub has no per-user room groups. A member who leaves via
HTTP stays in the SignalR group until their connection drops — the lobby page should
ignore `LobbyUpdated` (or stop the hub connection) once its own leave call succeeds.

## Catalog

### LobbyUpdated — room, Public, full snapshot (P1-T4-07)

Sent on room creation, join, leave, ready toggles, host changes and presence flips.
Payload (`LobbyUpdatedDto`):

```json
{
  "roomId": "b0f6…",
  "hostUserId": "as-string-user-id",
  "members": [
    { "userId": "…", "name": "Host Investigator", "avatarSeed": "…", "isReady": true, "isConnected": true }
  ],
  "version": 3
}
```

- `members` are active memberships (`LeftAt IS NULL`) in join order (`JoinedAt`, then `userId`).
- `isConnected` comes from the in-memory lobby presence tracker (true while the member has at least one open hub connection); a second or closing tab that does not change the connected status produces no event.
- `hostUserId` is `null` when the room has no host (everyone disconnected, or the room closed).
- `version` equals the envelope's `stateVersion`; one event per version, versions never repeat per room.
- Presence-flip events are written by `LobbyEventPublisher` only while the room is in the `Lobby` status and only for current members; flips for departed members or non-lobby rooms produce no event.
- A reconnect that also restores the host may legitimately produce two events (the connection flip and the host change); both are full snapshots, so applying them in version order converges.

### StateChanged — game, Public (reload contract)

Payload `{}` — clients reload the game state. Written by game command handlers through
`GameCommandRunner`'s apply callback.

### Reserved (defined with the phase-timer / clue tasks)

| Type | Target | Audience | Payload |
| --- | --- | --- | --- |
| `ClueReleased` | game | Private | clue body, per recipient |
| `GameStarted` / `PhaseChanged` / `ArrestMade` / `GameEnded` | game | Public | to be defined |

## Client recipes

```js
const seen = new Set();
let lastLobbyVersion = 0;

hub.on("LobbyUpdated", envelope => {
    if (seen.has(envelope.eventId)) return;            // at-least-once dedup
    seen.add(envelope.eventId);
    const lobby = envelope.payload;
    if (lobby.version <= lastLobbyVersion) return;     // strictly increasing per room
    lastLobbyVersion = lobby.version;
    renderLobby(lobby);                                // full snapshot: host, members, readiness, presence
});

hub.on("StateChanged", envelope => {
    if (seen.has(envelope.eventId)) return;
    seen.add(envelope.eventId);
    reloadGameState(envelope.gameId);                  // reload contract
});
```

A client joining late fetches the lobby view over HTTP first, seeds
`lastLobbyVersion` from its `stateVersion`, and then applies events with a version
greater than that.

## Operations

`Outbox:Dispatcher` (P1-T4-06, all optional; defaults shown):

```json
{ "Outbox": { "Dispatcher": { "Enabled": true, "PollIntervalMilliseconds": 250, "BatchSize": 50 } } }
```

`Lobby:PresenceWatcher` (P1-T4-07):

```json
{ "Lobby": { "PresenceWatcher": { "Enabled": true } } }
```

- The dispatcher stays idle when the core configuration is invalid; the readiness probe reports the same problems.
- A failed dispatch cycle backs off exponentially up to 30 s.
- A failed presence publish (for example a momentary database outage) is a lost cosmetic update, not a lost game event: the next flip or lobby mutation publishes a fresh full snapshot. Room mutations (join/leave/ready/host) remain fully transactional.
- Single-instance assumption: the design already serializes all writes behind row locks, so one dispatcher and one watcher are enough. Duplicate events from parallel instances remain safe thanks to the `eventId` dedup.

## Game startup events (P1-T5)

| Type | Target | Audience | Payload |
| --- | --- | --- | --- |
| `RoomStarting` | room | Public | `roomId`, `gameId`, `jobId`, `stateVersion` |
| `GameStarted` | room | Public | `roomId`, `gameId`, `stateVersion` |
| `GameStarted` | game | Public | `gameId`, `round`, `phase`, `deadline`, `stateVersion` |
| `PrivateViewChanged` | game | Private | `gameId`, `stateVersion`, `reason` |
| `StartupFailed` | room | Public | `roomId`, `gameId`, `reason`, `stateVersion` |
| `GameCancelled` | game | Public | `gameId`, `reason`, `stateVersion` |

`RoomStarting` is written in the same transaction that accepts the start, so every lobby member
learns that the room is preparing a case. The room-scoped `GameStarted` is written at
activation so lobby clients can navigate to the game screen; the game-scoped copy is for
clients that already joined the game group. `PrivateViewChanged` is sent only to the intended
player and carries no script or solution: the client reloads its authorized state.
`StartupFailed` returns the room to the lobby and clears readiness; `GameCancelled` is the
game-scoped counterpart. No startup event carries provider names, error traces or hidden case
content.
