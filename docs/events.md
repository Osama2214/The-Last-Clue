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

### PhaseChanged — game, Public (P2-T1-02)

Sent when the phase timer advances a game. Payload:

```json
{
  "gameId": "…",
  "round": 2,
  "phase": "Questioning",
  "deadline": "2026-11-29T12:04:00.000Z",
  "isPaused": false,
  "stateVersion": 19
}
```

Clients reload the state on this event. The event carries no scripts, private clues or solution.

### PhaseChanged — game, Public (P2-T3-02, pause and resume)

A shared pause writes the same payload with `isPaused: true` and the unchanged deadline. A
resume writes `isPaused: false` and the deadline moved by the actual pause interval. Only the
transition writes an event: an overlapping grace does not write a second pause, and a reconnect
that leaves another grace outstanding writes no resume.

### ConnectionStatusChanged — game, Public (P2-T3-01)

Sent when a game member's presence changes. The payload is uniform for every role and never
contains a role, script, character or solution.

```json
{
  "gameId": "…",
  "userId": "as-string-user-id",
  "state": "Reconnecting",
  "reason": "last-connection-lost",
  "graceUntil": "2026-11-30T12:01:00.000Z",
  "isPaused": true,
  "pauseStartedAt": "2026-11-30T12:00:00.000Z",
  "phaseEndsAt": "2026-11-30T12:04:00.000Z",
  "stateVersion": 12
}
```

- `state` is `Connected`, `Reconnecting` or `Inactive`.
- `reason` is `connected`, `reconnected`, `last-connection-lost`, `repeat-loss`,
  `deliberate-leave`, `grace-expired` or `recovery`.
- Opening an extra tab writes no event. Closing one of several tabs writes no event. Only the
  last live connection starts the single 60-second grace and the shared pause.
- `Connected` with reason `reconnected` is written when a player returns inside the window; the
  same transaction clears the grace and, when no other grace remains, resumes the shared clock.
- `Inactive` is written when a player departs: deliberate leave, grace expiry or a repeat loss.
  A criminal or detective departure also writes `GameCancelled`; an innocent departure keeps the
  game `Active`.
- The event is Public and goes to `game:{gameId}`. Private clue events remain separate and are
  re-checked at dispatch time.

### PublicActionAdded — game, Public (P2-T1-04/05/06)

Sent for an accepted statement, question or answer. The `action` field selects the shape:

```json
{
  "action": "question",
  "questionId": "…",
  "round": 2,
  "detectiveUserId": "…",
  "targetUserId": "…",
  "text": "Where were you at 08:30?",
  "slot": 1,
  "askedAt": "2026-11-29T12:03:00.000Z",
  "stateVersion": 18
}
```

Statement payloads use `statementId`, `authorUserId`, `text`, `createdAt`. Answer payloads use
`questionId`, `targetUserId`, `answerText`, `answeredAt`. No payload carries a private script or
solution.

### ClueReleased — game, Public or Private (P2-T1-07)

A public clue is sent to the game group. A private clue is sent once per eligible recipient.

```json
{
  "gameId": "…",
  "clueKey": "curator-ledger",
  "round": 1,
  "audience": "Character",
  "body": "The ledger page was torn out.",
  "releasedAt": "2026-11-29T12:04:30.000Z",
  "stateVersion": 20
}
```

Private `ClueReleased` rows target `user:{gameId}:{userId}` and are re-checked at dispatch. A
spectator never receives a newly released private clue.

### Reserved (defined with the Phase 2 outcome task)

| Type | Target | Audience | Payload |
| --- | --- | --- | --- |
| `GameEnded` / `GameCompleted` | game | Public | terminal outcome and finalization signal |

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

for (const name of ["PhaseChanged", "PublicActionAdded", "ClueReleased", "PrivateViewChanged", "ConnectionStatusChanged"]) {
    hub.on(name, envelope => {
        if (seen.has(envelope.eventId)) return;        // at-least-once dedup
        seen.add(envelope.eventId);
        if (envelope.gameId !== currentGameId) return;
        if (envelope.stateVersion > lastVersion + 1) reloadGameState(envelope.gameId); // gap
        else reloadGameState(envelope.gameId);         // summary payload: reload
    });
}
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
