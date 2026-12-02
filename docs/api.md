# API implementation status

The application exposes its home page and the operational probes `/health` and `/health/ready`. The account endpoints below use Identity cookies.

The API foundation provides `ApiControllerBase` at `/api/v1/[controller]`, domain error mapping, safe JSON errors, automatic input-validation responses, correlation IDs and the application-cookie challenge/forbid configuration. New business controllers use this foundation. Identity will register the actual cookie handler and account endpoints when the accounts task is implemented.

See the [error contract and code catalog](api-errors.md) and [request logging policy](logging.md). Health probes keep their status-only JSON bodies. Diagnostic and sign-in routes used by the tests are registered in the test host only and are not published.

The intended SignalR path is `/hubs/game`. The [API contracts and testing plan](analysis-and-design/06_API_Contracts_and_Testing_Plan.docx) defines the planned business requests, responses, audiences and acceptance cases. Add working examples as those endpoints are implemented.

## Accounts

Browser writes send the token from the `csrf-token` meta tag in the `X-CSRF-TOKEN` header, using the same-origin antiforgery cookie. After login or logout, load a fresh page before sending another write.

| Method and path | Request | Success |
| --- | --- | --- |
| POST /api/v1/auth/register | email, displayName, password | 201 |
| POST /api/v1/auth/login | email, password | 200 and the application cookie |
| POST /api/v1/auth/logout | Authenticated request | 204 and the cookie is cleared |
| GET /api/v1/profiles/me | Authenticated request | 200 with the caller's user ID and email |

Registration may return field errors and returns 409 for a duplicate email. Failed login returns the same 401 code and message for a missing account, blocked account or incorrect password. Signing out invalidates existing cookies for the account.

## Rooms

| Method and path | Request | Success |
| --- | --- | --- |
| POST /api/v1/rooms | language (en or ar) | 201 with a lobby view |
| POST /api/v1/rooms/join | code | 200 with a lobby view |
| GET /api/v1/rooms/{roomId} | Member of the room | 200 with a lobby view |
| PUT /api/v1/rooms/{roomId}/ready | isReady | 200 with the lobby view |
| POST /api/v1/rooms/{roomId}/leave | Member of a lobby | 204 |

Room codes default to six characters from A–Z and 2–9, with I and O excluded. Set `RoomCodeLength` to change the length, up to 12. Join codes are trimmed and case-insensitive. Join and readiness changes require an open lobby, and a room holds up to eight current members. Joining or leaving clears readiness. When a host leaves, the earliest joined connected member becomes host. If no member is connected, the room has no host until an eligible member reconnects. An empty room closes.

Room entry uses `RateLimits:RoomEntry:Permits` and `RateLimits:RoomEntry:WindowSeconds`, defaulting to 10 requests per 60 seconds per account. The separate case-start policy defaults to 3 per 60 seconds and will be attached to the case-start endpoint when that endpoint is added. A rejected rate-limited request returns 429 and `Retry-After`.

## Real-time connection

Players connect to `/hubs/game` with their application cookie. Call `JoinRoom(roomId)` or `JoinGame(gameId)` after connection. Membership is checked before joining `room:{id}` or `game:{id}`. The server assigns `user:{gameId}:{userId}` to eligible players based on the caller's own identity. The client does not provide a user ID or group name. Lobby members count as connected until their last room subscription disconnects. Game subscriptions record individual connections in PlayerConnections and close each record when its connection ends.

Load `lib/signalr/signalr.min.js` before `js/game-connection.js`. The client restores successful subscriptions on reconnect. Lobby mutations save their outbox entries in the same transaction. The dispatcher will deliver those entries in a later task.

## Game startup

| Method and path | Request | Success |
| --- | --- | --- |
| POST /api/v1/rooms/{roomId}/start | Host; Idempotency-Key UUID; no body | 202 with gameId, jobId and status `Starting` |
| GET /api/v1/games/{gameId}/state | Signed-in member or admin | 200 with the caller's role-scoped state, server time and stateVersion |
| POST /api/v1/admin/cases/bootstrap | Admin; five families with ten variants each | 201 with the number of families and variants created |

`start` requires the caller to be the host of a `Lobby` room with 4-8 active members who are
all ready and connected. It freezes the current settings into the game and creates one durable
`GenerationJob` whose `DeadlineAt` is the accepted server time plus 30 seconds. A repeated
start with the same key replays the saved 202 response; a second key while the room is already
starting returns the same game and job instead of creating a second job. The case library must
hold five complete reviewed families; otherwise the endpoint returns 503 `SERVICE_UNAVAILABLE`
and no game is created. Non-hosts receive 403; a not-ready or under-filled room receives 409
`ROOM_NOT_OPEN`. The case-start rate limit is 3 requests per 60 seconds per account.

The accepted start publishes a room-scoped `RoomStarting` event so every lobby member sees the
loading state. Activation publishes `GameStarted` to the room and game groups and one
`PrivateViewChanged` event per player. A failed startup publishes `StartupFailed` and returns
the room to the lobby with readiness cleared and no points.

## Role-scoped game state

`GET /api/v1/games/{gameId}/state` returns a different DTO for each audience. The caller never
selects a view; the server derives it from membership, role and status.

| Audience | Returned view | Private content |
| --- | --- | --- |
| Starting game or public caller | `PublicStateDto` | None |
| Detective | `DetectiveViewDto` | Detective and public clues only; no suspect script |
| Innocent suspect | `SuspectViewDto` | Own script and own released clues |
| Criminal | `CriminalViewDto` | Own script, own truth and own released clues |
| Arrested or departed member | `SpectatorStateDto` | Public board only; no private clues |
| Admin who is not a member | `AdminGameStatusDto` | Public monitoring only; no scripts, criminal identity or solution |

A non-member who is not an admin receives 404. Every response carries `serverUtc` and
`stateVersion`. `publicPlayers` contains `isDetective` and arrest/reveal status but never
`isCriminal`. No public, detective, innocent, spectator or admin view contains the solution or
another player's script.

Every game-board DTO (public, detective, suspect, criminal and spectator) also carries `round`,
`phase`, `phaseEndsAt`, `isPaused`, `accusationsRemaining`, `statements`, `questions` and
`publicClues`. The admin DTO carries the monitoring summary only. `questions[].isUnanswered`
is true when a question has no answer and its round's Questioning phase has ended. A released
private clue is visible only through a matching `ClueRecipients` row; a spectator receives no
private clues.

## Round actions

All three writes require an authenticated member, an `Idempotency-Key` UUID and a JSON body
with `round`, `phase` and `expectedStateVersion`. The server derives the actor from the cookie
and never accepts a role, criminal flag or score from the browser.

| Method and path | Actor | Request | Success |
| --- | --- | --- | --- |
| POST /api/v1/games/{gameId}/statements | Active suspect, Statements phase | `text`, `round`, `phase`, `expectedStateVersion` | 201 saved statement |
| POST /api/v1/games/{gameId}/questions | Detective, Questioning phase | `targetUserId`, `text`, `round`, `phase`, `expectedStateVersion` | 201 saved question with server-assigned `slot` |
| POST /api/v1/games/{gameId}/questions/{questionId}/answer | Named active target, Questioning phase | `text`, `round`, `phase`, `expectedStateVersion` | 200 saved answer |

Statement text is trimmed, non-empty and at most 1000 characters; one statement is allowed per
game, round and author. Question text is at most 300 characters, the target must be an active
suspect, and a detective may ask two questions per round. Answer text is at most 1000
characters and one answer is allowed per question.

The action guard runs inside the serialized game transaction. A future `expectedStateVersion`,
a different round or phase, a paused game or an expired deadline returns 409 `PHASE_CHANGED`
with `currentStateVersion`. An older version is accepted only when the requested round and
phase still match and every current check passes, so two eligible players can act in the same
phase. A replayed idempotency key returns the saved authorized response and does not apply the
action again; a reused key with a different payload returns 409 `REPLAY_MISMATCH`.

Example statement request:

```json
{
  "text": "I saw the curator near the case.",
  "round": 1,
  "phase": "Statements",
  "expectedStateVersion": 7
}
```

Example response:

```json
{
  "id": "8f1c3f0a-4f5e-4c3b-9a2d-6f0e1d2c3b4a",
  "round": 1,
  "authorUserId": "as-string-user-id",
  "text": "I saw the curator near the case.",
  "createdAt": "2026-11-29T12:00:03.000Z",
  "stateVersion": 8
}
```

The question response adds `detectiveUserId`, `targetUserId`, `slot` and `askedAt`. The answer
response adds `targetUserId` and `answeredAt`.

## Reconnect and departure

Game presence is tracked per SignalR connection in `PlayerConnections`. Opening a second tab
adds a connection; closing one of several tabs changes nothing. Losing the last live connection
starts that player's single 60-second reconnect window and pauses the shared phase clock for
every role. A reconnect with the same account clears the window and resumes the clock when no
other window remains. The server publishes `ConnectionStatusChanged` and `PhaseChanged` through
the outbox, and clients reload `GET /api/v1/games/{gameId}/state` on reconnect.

| Method and path | Actor | Request | Success |
| --- | --- | --- | --- |
| POST /api/v1/games/{gameId}/leave | Member of a non-terminal game | No body | 204 |

`leave` is allowed in any non-terminal phase, including a shared pause. The server applies the
caller's game role: an innocent becomes inactive and the same case continues; a criminal or
detective cancels the game without points or a solution. A spectator departure has no effect.
A host has no separate rule after startup. A repeated leave for the same player returns 204 and
changes nothing; a non-member receives 404 and a completed or cancelled game receives 409
`PHASE_CHANGED`.

Deliberate leave, grace expiry and a repeat connection loss are recorded as separate public
presence reasons in the `ConnectionStatusChanged` event. A departed player cannot submit actions
or receive new private clues, but may keep watching the public board.
