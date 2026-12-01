# Round engine and investigation

Phase 2 Task 1 implements the round state machine, the phase timer, the action guard,
statements, questions, answers, clue release and the role-scoped board data. The server owns
every transition; browser clocks and SignalR delivery never decide which action is valid.

## Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Starting
    Starting --> Active: valid case
    Starting --> Lobby: startup failure
    Active --> Paused: last connection lost
    Paused --> Active: no outstanding grace
    Active --> Cancelled: essential departure / unsafe recovery
    Paused --> Cancelled: essential departure / unsafe recovery
    Active --> Completed: catch / two wrong arrests / end of round 3
    state Active {
        [*] --> Briefing
        Briefing --> Statements
        Statements --> Questioning
        Questioning --> ClueRelease
        ClueRelease --> Accusation
        Accusation --> Briefing: next round
        Accusation --> [*]: round 3
    }
```

`Paused` is a logical `Active` substate, not a separate database status. It is represented by
`Games.PauseStartedAt` and the outstanding reconnect grace. A paused game keeps its phase and
remaining time and never advances.

## Phase durations

Durations are read from the settings snapshot frozen into `Games.SettingsJson` when the game
starts. Later admin changes never affect an active game.

| Phase | Default seconds | What happens |
| --- | ---: | --- |
| Briefing | 30 | Players read the case and their private panel. |
| Statements | 90 | Each active suspect may submit one statement. |
| Questioning | 120 | Detectives ask up to two questions; named targets answer. |
| Clue release | 30 | Current-round clues are released to their audience. |
| Accusation | 45 | Detectives vote; Task 2 resolves the arrest and outcome. |

## State machine

`GameStateMachine` is pure Application logic. `GameStateMachine.For(game)` deserializes the
frozen settings once; `Next(game, now)` reads the game and the server time and returns a
`GameTransition` without mutating the game.

| `GameTransitionKind` | Meaning |
| --- | --- |
| `Unchanged` | The game is not due, is paused, is `Starting`, or has no deadline. |
| `Advanced` | The game moved to the next phase or the next round's Briefing. `PhaseEndsAt` is the new deadline. |
| `RoundsExhausted` | Round 3 Accusation expired without a catch. Task 2 finalizes the criminal win. |
| `Terminal` | The game is already `Completed` or `Cancelled`; no transition is legal. |

The transition order is Briefing → Statements → Questioning → ClueRelease → Accusation. After
Accusation in rounds 1 and 2 the next state is the next round's Briefing. After round 3
Accusation the result is `RoundsExhausted`. A phase that has not reached `PhaseEndsAt` returns
`Unchanged`.

`GameTransition` also exposes `FromPhase`, `EnteredClueRelease` and `LeftAccusation` so the
timer can run clue release and the outcome hook without re-deriving the previous phase.

## Pause and resume

`GameStateMachine.ApplyPause(game, now)` records `PauseStartedAt`. It requires an `Active`
game with a deadline and is idempotent while the game is already paused.

`GameStateMachine.Resume(game, now)` adds the actual wall-clock pause interval to
`PhaseEndsAt` (`now - PauseStartedAt`) and clears `PauseStartedAt`. Calling it on a game that
is not paused is a no-op. `Next` returns `Unchanged` while `PauseStartedAt` is set, and the
action guard rejects gameplay submissions during the pause.

The full shared-pause grace rules (one 60-second grace per player, only the last live
connection starts grace) belong to the reconnection task. Task 1 supplies the pause
substate and the deadline arithmetic those rules need.

## Reconnect grace and departure

`GamePresenceService` records one `PlayerConnections` row per live game connection. The member
loses presence only when the last open row closes. Opening an extra tab writes no event; closing
one of several tabs writes no event.

| Event | Rule |
| --- | --- |
| Last connection lost, grace unused | `GraceUsed = true`, `GraceUntil = now + 60 s`; if the game is not paused set `PauseStartedAt = now`; publish `ConnectionStatusChanged` with `Reconnecting` and `last-connection-lost`, plus `PhaseChanged` with `isPaused: true`. |
| Last connection lost, grace already used | Departure with `repeat-loss`; the game resumes when no other grace remains. |
| Reconnect inside the window | Clear `GraceUntil`; if no other grace remains, `PhaseEndsAt += now - PauseStartedAt`, clear `PauseStartedAt`; publish `ConnectionStatusChanged` with `Connected` and `reconnected`, plus `PhaseChanged` with `isPaused: false`. |
| Grace deadline passes | The phase timer departs the player once with `grace-expired`, under the state-version guard. |
| Deliberate leave | `POST /api/v1/games/{id}/leave` departs with `deliberate-leave`. |

`ReconnectGrace.TryBegin` and `ReconnectGrace.End` are the pure rules shared by the hub, the
grace-expiry timer and startup recovery. They never inspect a role, so every role sees the same
pause. Overlapping windows keep the first `PauseStartedAt`; the resume adds the actual pause
interval once.

### Departure by role

| Role | Effect |
| --- | --- |
| Innocent suspect | `DepartedAt` set, `IsActive = false`; the same case continues with the remaining actors. No actions and no new private clues. |
| Criminal or detective | Game cancelled without points, achievements or a solution reveal. |
| Spectator (arrested or already departed) | No effect. |
| Host after startup | Follows the host's game role; there is no separate host rule. |

A departure is idempotent: a second leave for the same player returns 204 and writes nothing.

## Restart recovery

`RecoveryService` runs once at host start, before the outbox dispatcher and the generation or
phase workers poll.

1. Requeue `Running` generation jobs whose lease is missing or expired; leave valid leases alone.
2. Load every `Starting` and `Active` game. A `Starting` game without a live job is cancelled.
3. For an `Active` game, verify the role assignment, private scripts, case snapshot, clue rows,
   settings and pause/grace consistency. Unsafe state is cancelled without points.
4. Close stale `PlayerConnections`, start grace for disconnected players who still have it, and
   depart players who already used it. Existing grace deadlines are preserved, not extended.
5. Run the phase timer once. Expired phases advance at most once under the state-version guard;
   a crash during finalization leaves one result and one set of score entries.
6. The outbox dispatcher replays every unsent message. Recovery never reassigns roles, repeats a
   clue release or awards scores twice.

Configuration:

```json
{ "Recovery": { "Enabled": true } }
```

`Enabled: false` is used only by hosts without a database. Database-less hosts are detected by
the same core-configuration check as the dispatcher and stay idle.

## Phase timer worker

`PhaseTimerWorker` is a `BackgroundService` with a one-second `PeriodicTimer`. It creates a
scope per tick and calls `IPhaseTimerProcessor.ProcessDueAsync`.

`PhaseTimerProcessor`:

1. Expires reconnect graces whose `GraceUntil <= now`, one player at a time under the state
   version the scan observed. A cleared, extended or already-departed player is skipped.
2. Reads `Active` games with `PauseStartedAt IS NULL` and `PhaseEndsAt <= now`, ordered by
   deadline, in batches of 100. The query uses the `Games(Status, PhaseEndsAt)` index.
3. Calls `GameCommandRunner.ExecuteSystemAsync` with the `StateVersion` it observed.
4. Inside the game lock, re-checks the version. A newer version, a pause, a missing game or a
   deadline that is no longer due skips the transition.
5. Applies `GameStateMachine.Next`, writes a public `PhaseChanged` event, and calls
   `IClueReleaseService` when the new phase is ClueRelease.
6. Calls every registered `IAccusationOutcomeService` when leaving Accusation. Task 2
   implements vote and arrest resolution; Task 1 supplies the hook.

A stale timer therefore cannot advance a newer phase. Two timers firing together advance at
most once because the second one observes the incremented version. A paused game is excluded
by the query and re-checked under the lock.

Round 3 Accusation is a terminal signal, not a timer transition. The processor excludes it
from the scan and Task 2's finalization owns the Completed state and scores.

Configuration:

```json
{ "Gameplay": { "PhaseTimer": { "Enabled": true, "PollIntervalMilliseconds": 1000 } } }
```

`Enabled: false` is used by dedicated test hosts. The interval must be between 100 and 60000
milliseconds.

## Action guard

`GameActionGuard` runs inside the SQL-serialized game transaction, after the replay check and
before the action's quota checks. It rechecks, in order:

| Check | Failure |
| --- | --- |
| Account is not blocked | 403 `FORBIDDEN` |
| Caller is a game member | 404 `NOT_FOUND` |
| Caller has the required role | 403 `FORBIDDEN` |
| Game is `Active` and the player is active, not arrested and not departed | 403 or 409 `PHASE_CHANGED` |
| Game is not paused | 409 `PHASE_CHANGED` |
| Requested round and phase match the current round and phase | 409 `PHASE_CHANGED` |
| Server time is before `PhaseEndsAt` | 409 `PHASE_CHANGED` |
| `expectedStateVersion` is not greater than the current version | 409 `PHASE_CHANGED` |

A stale client version is accepted only because the round and phase still match and every
current check passed. A future version or a different round or phase returns 409. Timers do
not use this guard: `ExecuteSystemAsync` requires the exact version the timer observed.

`GameCommandRunner.ExecuteGameActionAsync` runs the guard and does not apply the strict
version check. `ExecuteGameAsync` keeps the strict check for system commands. A replayed
idempotency key returns the saved authorized response and never applies the action again.

### Applying the guard to a new action

```csharp
return await runner.ExecuteGameActionAsync(
    request,
    (game, _) => AuthorizeAsync(game, userId),
    (game, now, token) => guard.RequireSuspectAsync(
        game, userId, input.Round, phase, input.ExpectedStateVersion, now, token),
    async (game, now, nextVersion, token) =>
    {
        // action-specific quota checks and writes
        return new GameCommandChange(response, events);
    },
    cancellationToken);
```

The `authorize` callback must only check current visibility (membership, active status). It
also runs on replay. Phase, deadline and version checks belong in the guard, which is skipped
on replay.

## Statements

`POST /api/v1/games/{gameId}/statements`

- Active suspect only: `Innocent` or `Criminal`. Detectives and spectators receive 403.
- `Statements` phase only; a wrong phase returns 409 `PHASE_CHANGED`.
- Text is trimmed, must not be empty and must fit the frozen statement limit (at most 1000).
- One statement per game, round and author. A second statement returns 409 `DUPLICATE`.
- The row is immutable; there is no edit or delete endpoint.
- Success is 201 with the saved statement. `PublicActionAdded` is written to the outbox.

## Questions

`POST /api/v1/games/{gameId}/questions`

- Detective only, in the `Questioning` phase.
- `targetUserId` must identify an active suspect who is not arrested or departed.
- Text is trimmed, non-empty and at most 300 characters.
- The server assigns slot 1 or 2 from the detective's existing questions in the round. A
  client-sent slot is ignored. A third question returns 409 `DUPLICATE`.
- Success is 201 with the saved question and slot. `PublicActionAdded` is written.

## Answers

`POST /api/v1/games/{gameId}/questions/{questionId}/answer`

- The caller must be the question's named target, active and in the `Questioning` phase.
- Text is trimmed, non-empty and at most 1000 characters.
- A question accepts one answer. A second answer returns 409 `DUPLICATE`.
- Success is 200 with the saved answer. `PublicActionAdded` is written.
- `PublicQuestionDto.isUnanswered` is true when the question has no answer and its round's
  Questioning phase has ended. The question stays visible and is final.

## Clue release

`ClueReleaseService` selects current-round `GameClues` with `ReleasedAt IS NULL` and releases
each one once.

| Audience | Recipient rule | Event |
| --- | --- | --- |
| `Public` | Every current game member, including arrested innocent spectators, through the public board. | Public `ClueReleased` |
| `Detectives` | One `ClueRecipients` row per active, non-arrested, non-departed detective. | Private `ClueReleased` per recipient |
| `Character` | One `ClueRecipients` row for the named active, non-arrested, non-departed character. | Private `ClueReleased` per recipient |

A spectator is never a recipient of a newly released private clue. A released clue keeps its
`ReleasedAt` and recipients, so a repeat release finds no pending clue and creates no duplicate
events. Reconnect reloads the released clues through the state endpoint and does not repeat
the release side effects.

State builders enforce the audience again:

- Public clues appear for every authorized member when `ReleasedAt` is set.
- Detective and character clues require a matching `ClueRecipients` row for the caller.
- The spectator DTO has no private view; it keeps the public board and released public clues.

## State DTO fields

Every game-board DTO (public, detective, suspect, criminal and spectator) carries `gameId`,
`status`, `round`, `phase`, `stateVersion`, `serverUtc`, `phaseEndsAt`, `isPaused`,
`accusationsRemaining`, `language`, `briefing`, `publicPlayers`, `publicClues`, `statements`,
`questions` and `arrests`. The admin DTO carries the monitoring summary only.

| Field | Public | Detective | Suspect | Criminal | Spectator | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| `myPrivateView` | absent | role and detective clues | own script and clues | own script, truth and clues | `null` | absent |
| `statements` | all rounds | all rounds | all rounds | all rounds | all rounds | absent |
| `questions` | all rounds | all rounds | all rounds | all rounds | all rounds | absent |
| `publicClues` | released public | released public | released public | released public | released public | absent |
| `isUnanswered` | after phase end | after phase end | after phase end | after phase end | after phase end | absent |
| `accusationsRemaining` | `2 - AccusationsUsed` | same | same | same | same | absent |

`publicPlayers` never carries `isCriminal`. No public, detective, innocent, spectator or admin
view contains the solution or another player's script. The criminal view contains only the
truth the criminal is allowed to know.

## Events

| Type | Audience | Payload |
| --- | --- | --- |
| `PhaseChanged` | Public game group | `gameId`, `round`, `phase`, `deadline`, `isPaused`, `stateVersion` |
| `PublicActionAdded` | Public game group | `action` (`statement`, `question`, `answer`), the saved fields and `stateVersion` |
| `ClueReleased` | Public game group or one private user | `gameId`, `clueKey`, `round`, `audience`, `body`, `releasedAt`, `stateVersion` |
| `GameEnded` | Reserved for Task 2 | Terminal outcome and finalization signal |

Every envelope also carries `eventId`, `gameId`, `stateVersion` and `serverUtc`. Clients
deduplicate by `eventId` and reload on a version gap.

## Game board UI

`Views/Game/Index.cshtml` is a shell; `wwwroot/js/game.js` loads
`GET /api/v1/games/{gameId}/state` and renders the role-scoped board.

- The countdown anchors `phaseEndsAt` to `serverUtc` at load time and uses
  `performance.now()` for elapsed time. Shifting the browser clock does not move the phase
  controls; the phase label and forms come from the server state.
- Suspects see the statement form in Statements. Detectives see the question form in
  Questioning with an active-suspect target picker and the remaining quota. A question
  addressed to the caller shows an answer form in Questioning.
- Every submit disables its button until the response arrives, sends a fresh
  `Idempotency-Key` and `round`, `phase` and `expectedStateVersion`, then shows the outcome.
  A 409 reloads the state and explains that the phase changed or the action was already
  submitted.
- Events are deduplicated by `eventId`; a version gap triggers a state reload. The board
  also polls every five seconds and reloads on `PhaseChanged`, `PublicActionAdded`,
  `ClueReleased`, `PrivateViewChanged`, `ConnectionStatusChanged` and `StateChanged`.
- Unanswered questions show an `Unanswered` badge after their Questioning phase ends.
  Spectators keep the public board and see no action form or private clues.
- A reconnect banner is driven by `ConnectionStatusChanged`, `isPaused` and the hub's own
  reconnecting state. While the game is paused every gameplay control is disabled and the
  timer shows `Paused`; the leave control stays available because leaving is allowed in pause.
- The leave button opens a Bootstrap confirmation that explains the effect without naming any
  role. Confirming posts `POST /api/v1/games/{id}/leave`; the caller then sees the inactive
  badge and the public board.
- On automatic reconnect the client re-invokes `JoinGame` and reloads the authorized state, so
  the same account regains the same role and already-released clues.

## Tests

| Suite | Coverage |
| --- | --- |
| `GameStateMachineTests` | Every phase transition, round 3 exhaustion, pause/resume, terminal states, frozen durations. |
| `GameActionGuardTests` | Role, membership, active status, pause, round, phase, deadline, future and stale versions. |
| `GameActionRulesTests` | Trimming, empty and over-limit text, phase parsing. |
| `GameStateDtoTests` | Per-audience leak checks, recipient-gated private clues, spectator private view, unanswered flag. |
| `GameplaySqlTests` | Statement replay and duplicate, two question slots, one answer, late action, wrong role, clue recipients, timer stale/double/paused behavior. SQL-gated. |
| `ReconnectGraceTests` | One grace per player, overlapping pause once, resume interval once, every role identical. |
| `ReconnectDepartureSqlTests` | Two tabs, reconnect/resume, overlapping graces, repeat loss, every departure role, grace expiry, recovery, requeued leases and finalization recovery. SQL-gated. |
| `ReconnectTests` | Hub two-tab presence, reconnect, non-member rejection, leave endpoint role rule and idempotency. SQL-gated. |
| `GameBoardBrowserTests` | Role forms, statement submission, a full round through Accusation, and server-phase control after a browser clock shift. Playwright and SQL-gated. |
| `ReconnectBrowserTests` | Reconnect banner, disabled actions, restored play, and the leave confirmation modal. Playwright and SQL-gated. |

Run the unit suites with:

```bash
dotnet test tests/LastClue.Application.Tests
dotnet test tests/LastClue.Infrastructure.Tests
```

The SQL suites and the browser suite skip unless `LAST_CLUE_TEST_SQLSERVER` is set. The
browser suite also requires the Playwright Chromium binary.

## Task 2 handoff

Task 1 stops at the round-engine boundary. `IAccusationOutcomeService` is the hook the timer
calls when it leaves Accusation; Task 2 registers the vote/arrest resolution, winner logic,
finalization transaction, scores, achievements and the result endpoint. Round 3 Accusation
returns `RoundsExhausted` and is excluded from the timer scan until that finalization exists.
