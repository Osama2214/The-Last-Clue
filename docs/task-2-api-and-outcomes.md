# Task 2 API and outcome reference

This page records the Phase 2 Task 2 contracts and the end-condition tables the implementation
follows. The REST base path is `/api/v1`.

## POST /games/{gameId}/votes

Records one immutable detective vote. The server derives the detective from the authenticated
account; the browser never sends a voter, a role, a criminal flag or a score.

| Field | Type | Rule |
| --- | --- | --- |
| `targetUserId` | string | An active suspect in the same game. Detectives, arrested and departed players are rejected. |
| `round` | byte | Must equal the current round. |
| `phase` | string | Must be `Accusation`. |
| `expectedStateVersion` | long | Must not be in the future; an older version is accepted while the round and phase still match. |

Request:

```json
{
  "targetUserId": "as-string-user-id",
  "round": 2,
  "phase": "Accusation",
  "expectedStateVersion": 18
}
```

Success is `200` with the recorded vote, the arrest it produced (or `null`) and the terminal
outcome when the arrest ended the game:

```json
{
  "vote": {
    "round": 2,
    "detectiveUserId": "as-string-user-id",
    "targetUserId": "as-string-user-id",
    "submittedAt": "2026-11-30T12:04:03.000Z"
  },
  "arrest": {
    "round": 2,
    "targetUserId": "as-string-user-id",
    "isInnocentRevealed": true,
    "arrestedAt": "2026-11-30T12:04:03.000Z"
  },
  "outcome": null,
  "stateVersion": 19
}
```

| Failure | Status | Code |
| --- | --- | --- |
| Caller is not a member | 404 | `NOT_FOUND` |
| Caller is not a detective, or is a spectator | 403 | `FORBIDDEN` |
| Target is a detective, arrested or departed | 403 | `FORBIDDEN` |
| Target is missing | 400 | `INVALID_INPUT` |
| A vote already exists for this detective and round | 409 | `DUPLICATE` |
| An arrest already exists for this round | 409 | `DUPLICATE` |
| The game has already used two accusations | 409 | `DUPLICATE` |
| Wrong phase, paused game, expired deadline or future version | 409 | `PHASE_CHANGED` |
| Reused idempotency key with a different payload | 409 | `REPLAY_MISMATCH` |

A replayed idempotency key returns the saved authorized response and never records a second vote.

## GET /games/{gameId}/result

Members only. The response shape depends on the terminal status.

| Status | Response |
| --- | --- |
| `Active` or `Starting` | 409 `NOT_AVAILABLE` |
| `Completed` | `200` with the outcome, the solution and every player's score breakdown |
| `Cancelled` | `200` with the safe reason and a zero score effect; no solution |
| Non-member | 404 `NOT_FOUND` |

Completed response:

```json
{
  "gameId": "…",
  "roomId": "…",
  "status": "Completed",
  "outcome": "DetectivesWin",
  "solution": "The hidden solution of the case.",
  "completedAt": "2026-11-30T12:05:00.000Z",
  "round": 2,
  "myUserId": "as-string-user-id",
  "myTotal": 7,
  "players": [
    {
      "userId": "as-string-user-id",
      "name": "Detective",
      "avatarSeed": "seed",
      "role": "Detective",
      "characterKey": null,
      "total": 7,
      "entries": [
        { "eventKey": "arrest-r1-innocent", "delta": -8 },
        { "eventKey": "arrest-r2-criminal", "delta": 15 }
      ]
    }
  ]
}
```

Cancelled response:

```json
{
  "gameId": "…",
  "roomId": "…",
  "status": "Cancelled",
  "cancellationReason": "An essential player left the game.",
  "completedAt": "2026-11-30T12:05:00.000Z",
  "scoreEffect": 0,
  "players": [ { "userId": "…", "name": "…", "avatarSeed": "…", "role": "Detective", "characterKey": null, "total": 0, "entries": [] } ]
}
```

The solution never appears for an active or cancelled game, and a non-member never receives it.

## Events

| Type | Audience | Payload |
| --- | --- | --- |
| `PublicActionAdded` with `action: "arrest"` | Public game group | `round`, `targetUserId`, `isInnocentRevealed`, `arrestedAt`, `stateVersion` |
| `GameCompleted` | Public game group | `gameId`, `outcome`, `completedAt`, `stateVersion` |
| `GameCancelled` | Public game group | `gameId`, `reason`, `stateVersion` |

`GameCompleted` and `GameCancelled` are signals to request the authorized result; neither carries
the solution. The room also receives one `LobbyUpdated` snapshot when it returns to the lobby.

## Scoring table

Every number is read from the game's frozen settings snapshot. Pending events are cumulative and
stay hidden until finalization.

| Event | Detectives | Criminal | Innocent suspects |
| --- | --- | --- | --- |
| Criminal arrested | +10 each; an extra +5 each in round 1 or 2 | -5 | +3 for each innocent still active |
| Innocent arrested | -8 each | +10 | -5 for the arrested innocent; 0 for others |
| Criminal wins uncaught | -5 each | +15 | 0 |
| Game cancelled | 0 | 0 | 0 |

A spectator (arrested or departed) never receives the active-innocent reward. Scores may be
negative. Cancellation writes no `ScoreEntries` and no achievements.

Worked examples from the design document:

- A round-two catch after one wrong arrest gives each detective `-8 + 10 + 5 = 7`.
- Two wrong arrests followed by a criminal victory give each detective `-8 - 8 - 5 = -21` and the
  criminal `10 + 10 + 15 = 35`.

## Achievement and rank definitions

The initial settings version freezes these definitions into every game. `AchievementDefinitions`
uses the `{ metric, minimum }` shape; `RankDefinitions` uses ascending thresholds. The lowest rank
covers negative totals, and the stable achievement code is the duplicate guard across versions.

| Achievement code | Name | Metric | Minimum |
| --- | --- | --- | --- |
| `first-case` | First Case | `completedGames` | 1 |
| `first-detective-win` | First Detective Win | `detectiveWins` | 1 |
| `first-criminal-win` | First Criminal Win | `criminalWins` | 1 |

| Rank code | Name | Minimum points |
| --- | --- | --- |
| `trainee` | Trainee | 0 |
| `investigator` | Investigator | 50 |
| `senior-investigator` | Senior Investigator | 150 |
| `expert` | Expert | 300 |

## End-condition table

| Condition | Result | Score event |
| --- | --- | --- |
| Criminal arrested | `DetectivesWin`, finalize at once | `arrest-r{round}-criminal` |
| First innocent arrested | Reveal innocence, spectator, continue to the next round | `arrest-r{round}-innocent` |
| Second innocent arrested | `CriminalWin`, finalize at once | `arrest-r{round}-innocent` and `criminal-win` |
| Round 3 Accusation expires without a catch | `CriminalWin`, finalize | `criminal-win` |
| Essential departure or unsafe recovery | `Cancelled`, no points, no solution | none |

## Finalization steps

One transaction, under the game lock:

1. Set `Outcome`, `Status = Completed`, `CompletedAt`, `IsRunning = false`; clear the deadline.
2. Copy `PendingScoreEvents` to `ScoreEntries` with `CompletedAt = game completion time`, skipping
   an event key that is already present.
3. Award achievements from the game's frozen definitions; the stable code prevents duplicates.
4. Save the triggering command's `ActionReceipt` (the vote path) and write `GameCompleted`.
5. Return the room to the lobby with readiness cleared and one `LobbyUpdated` snapshot.

A repeated or concurrent finalization with the same outcome returns the stored result and writes no
second set of score entries. A different outcome is a `ConcurrencyConflict`.
