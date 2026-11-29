# Phase 2 Task 2 - Accusations, Results & Scoring

Complete implementation of P2-T2-01 through P2-T2-10 for **The Last Clue**. The tree below mirrors
the repository root: copy each file over the same path (or copy the whole tree into the repository
root) and build.

```
dotnet restore LastClue.sln --locked-mode
dotnet build LastClue.sln --configuration Release --no-restore
dotnet test LastClue.sln --configuration Release --no-build
```

## What was implemented

| Task | Implementation |
| --- | --- |
| P2-T2-01 Vote endpoint | `VoteService` + `POST /api/v1/games/{gameId}/votes`. Detective-only, Accusation phase, active-suspect target, one immutable vote per detective/round, two accusations per game, one per round. |
| P2-T2-02 Agreement & arrest | `AccusationAgreement` (pure) + `AccusationResolutionService`. One detective accepts at once; two must match. Different or missing votes create no arrest and consume no budget. |
| P2-T2-03 Score engine | `ScoreEngine.Calculate` turns an arrest or terminal event into `PendingScoreEvent` rows using the frozen settings. |
| P2-T2-04 Achievement & rank | `AchievementService` evaluates completed games from the frozen definitions; `AchievementCriteriaParser` reads `{ metric, minimum }`; `RankService` picks the highest reached threshold and covers negatives. |
| P2-T2-05 Winner & progression | `AccusationResolutionService` applies the arrest outcome; `FinalizationService` ends the game; `PhaseTimerProcessor` resolves the round on leaving Accusation and finalizes the round-3 criminal win. |
| P2-T2-06 Cancellation | `GameCancellationService.CancelAsync` writes Cancelled, reason, CompletedAt, discards pending events, writes no score or achievement, emits `GameCancelled` and returns the room to Lobby. Idempotent. |
| P2-T2-07 Finalization | One transaction: outcome, Completed, ledger copy, achievements, `GameCompleted`, room to Lobby. Repeated or concurrent calls return the stored result with one set of `ScoreEntries`. |
| P2-T2-08 Result endpoint | `ResultService` + `GET /api/v1/games/{gameId}/result`. Members only; completed shows the solution and every breakdown; cancelled shows the reason and zero effect; active returns 409 `NOT_AVAILABLE`; non-members get 404. |
| P2-T2-09 UI | Vote form, locked-vote panel, waiting-for-partner state, arrest banner, spectator badge, `GameCompleted`/`GameCancelled` navigation, result page with solution and per-player breakdown, cancelled page, Lobby/Home links. |
| P2-T2-10 Tests | `ScoreEngineTests`, `RankServiceTests`, `AccusationAgreementTests`, `AchievementCriteriaParserTests`, `AccusationSqlTests` (17 SQL-gated flows) and `ResultBrowserTests` (Playwright, 7 points per detective). |

## Files

### Application (domain rules, contracts, DTOs)

- `src/LastClue.Application/Exceptions/DomainException.cs` - adds `NotAvailable` to the approved conflict codes.
- `src/LastClue.Application/Game/GameStateDtos.cs` - adds `PublicVoteDto` and `myVote` to the detective view.
- `src/LastClue.Application/Game/StateViewBuilder.cs` - exposes only the caller's own current-round vote.
- `src/LastClue.Application/Game/ResultDtos.cs` - completed and cancelled result DTOs.
- `src/LastClue.Application/Gameplay/GameplayContracts.cs` - `VoteInput`, `IVoteService`, `AccusationResolution`, `GameCompleted`/`GameCancelled` event names, vote response DTOs.
- `src/LastClue.Application/Gameplay/ScoreEngine.cs` - pure scoring table and stable event keys.
- `src/LastClue.Application/Gameplay/AccusationAgreement.cs` - pure one/two-detective agreement rule.
- `src/LastClue.Application/Gameplay/RankService.cs` - pure rank lookup.
- `src/LastClue.Application/Gameplay/AchievementCriteriaParser.cs` - strict `{ metric, minimum }` parser.
- `src/LastClue.Application/Gameplay/IAchievementService.cs` - award contract.
- `src/LastClue.Application/Gameplay/FinalizationContracts.cs` - finalization contract and result DTO.
- `src/LastClue.Application/Gameplay/CancellationContracts.cs` - cancellation contract, result and safe reasons.
- `src/LastClue.Application/Interfaces/IScoreRepository.cs` - pending/finalized ledger reads and writes.
- `src/LastClue.Application/Interfaces/IAchievementRepository.cs` - definitions, history and awards.

### Infrastructure (EF Core services and registration)

- `src/LastClue.Infrastructure/Gameplay/VoteService.cs`
- `src/LastClue.Infrastructure/Gameplay/AccusationResolutionService.cs`
- `src/LastClue.Infrastructure/Gameplay/FinalizationService.cs`
- `src/LastClue.Infrastructure/Gameplay/GameCancellationService.cs`
- `src/LastClue.Infrastructure/Gameplay/GameRoomCompletion.cs`
- `src/LastClue.Infrastructure/Gameplay/AchievementService.cs`
- `src/LastClue.Infrastructure/Gameplay/ResultService.cs`
- `src/LastClue.Infrastructure/Gameplay/PhaseTimerProcessor.cs` - resolves the outcome hook and finalizes round 3.
- `src/LastClue.Infrastructure/Repositories/ScoreRepository.cs`
- `src/LastClue.Infrastructure/Repositories/AchievementRepository.cs`
- `src/LastClue.Infrastructure/Repositories/GameRepository.cs` - loads votes and arrests with the locked game.
- `src/LastClue.Infrastructure/InfrastructureRegistration.cs`

### Web (API and UI)

- `src/LastClue.Web/Controllers/GamesController.cs` - `POST {gameId}/votes`, `GET {gameId}/result`.
- `src/LastClue.Web/Controllers/ResultController.cs` - server-rendered result screen.
- `src/LastClue.Web/Models/ResultPageViewModel.cs`
- `src/LastClue.Web/Views/Game/Result.cshtml`
- `src/LastClue.Web/Views/Game/Index.cshtml` - arrest banner and spectator badge hooks.
- `src/LastClue.Web/wwwroot/js/game.js` - vote UI, locked panel, arrest banner, spectator state, result navigation.
- `src/LastClue.Web/wwwroot/css/game.css` - vote, arrest, spectator and result styles.
- `src/LastClue.Web/Api/ApiErrors.cs` - `NOT_AVAILABLE` mapping.

### Tests

- `tests/LastClue.Application.Tests/ScoreEngineTests.cs`
- `tests/LastClue.Application.Tests/RankServiceTests.cs`
- `tests/LastClue.Application.Tests/AccusationAgreementTests.cs`
- `tests/LastClue.Application.Tests/AchievementCriteriaParserTests.cs`
- `tests/LastClue.Infrastructure.Tests/AccusationSqlTests.cs`
- `tests/LastClue.UI.Tests/ResultBrowserTests.cs`

### Documentation

- `docs/task-2-phase2-status.md` - task status, evidence and Task 3 handoff.
- `docs/task-2-api-and-outcomes.md` - vote/result contracts, events, scoring table, worked examples, definitions and end conditions.

## Design notes

- **No schema change.** Every table and column already exists in the initial migration
  (`AccusationVotes`, `Arrests`, `PendingScoreEvents`, `ScoreEntries`, `PlayerAchievements`,
  `RankDefinitions`, `AchievementDefinitions`). The implementation only uses them.
- **One transaction.** A vote inserts the vote and resolves the arrest in the same game command; a
  terminal arrest runs finalization in that transaction. The timer resolves the round under the same
  game lock and finalizes instead of advancing when the game ends.
- **Score events stay hidden.** Arrests write `PendingScoreEvents` during play. Only finalization
  copies them to `ScoreEntries`; cancellation deletes them and writes nothing.
- **Idempotency.** `FinalizeAsync` is safe to call repeatedly: a completed game returns the stored
  result, a different outcome is a conflict, and the ledger copy skips an already-present
  `(UserId, EventKey)`.
- **Result secrecy.** The solution is read only for a completed game and only for a member. Active
  and starting games return `409 NOT_AVAILABLE`; cancelled games return the safe reason and zero
  effect; non-members return 404.
- **New error code.** `NOT_AVAILABLE` is added to `DomainErrorCode` and `ApiErrors` for the result
  endpoint, matching the task's API reference.
- **Detective `myVote`.** The state DTO now exposes only the caller's own current-round vote so the
  UI can show "your vote is locked" and "waiting for your partner" without exposing anyone else's
  vote.

## Verification

- `dotnet build LastClue.sln --configuration Release` succeeds with **0 warnings and 0 errors**
  (`TreatWarningsAsErrors` is enabled).
- `dotnet test tests/LastClue.Application.Tests`: **172 passed**, 0 failed.
- `dotnet test tests/LastClue.Infrastructure.Tests`: **39 passed**, 49 skipped (SQL-gated),
  0 failed.
- `dotnet test tests/LastClue.Web.IntegrationTests`: 65 passed, 46 skipped, 2 failed. The two
  failures are the pre-existing `ApiContractTests.Known_and_unknown_failures_have_safe_json_in_each_environment`
  cases that expect `CONFLICT` where the current `ApiErrors` already returns `DUPLICATE`; they fail
  identically before this change.
- `dotnet test tests/LastClue.UI.Tests`: 7 skipped (SQL + Playwright gated), 0 failed.

The SQL and browser suites skip unless `LAST_CLUE_TEST_SQLSERVER` points to a disposable SQL Server
(and the browser suite also needs Playwright Chromium). They are compiled and ready to run in the
project's CI environment.

## Task 3 handoff

The profile/history/leaderboard endpoints can consume the `ScoreEntries` and
`PlayerAchievements` written here. Remember to exclude cancelled games and use the stable user ID as
the final tie-breaker. The reconnection/departure task calls
`IGameCancellationService.CancelAsync` for an essential departure or an unsafe recovery.
