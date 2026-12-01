# Phase 2 Task 2 - Accusations, Results & Scoring

Implementation status for P2-T2-01 through P2-T2-10. The code, tests and documentation in this
change cover the vote endpoint, detective agreement, arrest resolution, the score engine,
achievement and rank evaluation, winner resolution, cancellation, the finalization transaction,
the result endpoint, the accusation/result UI and the acceptance tests.

| Task | Deliverable | Status | Evidence |
| --- | --- | --- | --- |
| P2-T2-01 | Vote endpoint | Done | `src/LastClue.Infrastructure/Gameplay/VoteService.cs`, `POST /api/v1/games/{id}/votes`; `AccusationSqlTests` covers immutability, a detective target, an arrested target and a third accusation. |
| P2-T2-02 | Agreement & arrest resolution | Done | `src/LastClue.Application/Gameplay/AccusationAgreement.cs`, `src/LastClue.Infrastructure/Gameplay/AccusationResolutionService.cs`; `AccusationAgreementTests` and the SQL matching/different/concurrent vote tests. |
| P2-T2-03 | Score engine | Done | `src/LastClue.Application/Gameplay/ScoreEngine.cs`; `ScoreEngineTests` covers every table row, the active-innocent rule and both document examples (7; -21 and 35). |
| P2-T2-04 | Achievement & rank evaluation | Done | `src/LastClue.Infrastructure/Gameplay/AchievementService.cs`, `src/LastClue.Application/Gameplay/AchievementCriteriaParser.cs`, `src/LastClue.Application/Gameplay/RankService.cs`; `RankServiceTests`, `AchievementCriteriaParserTests` and the SQL award-once test. |
| P2-T2-05 | Winner resolution & round progression | Done | `AccusationResolutionService`, `FinalizationService`, `PhaseTimerProcessor`; the SQL tests cover the catch, two wrong arrests, round three and the spectator state. |
| P2-T2-06 | Cancellation path | Done | `src/LastClue.Infrastructure/Gameplay/GameCancellationService.cs`, `GameRoomCompletion`; the SQL cancellation test asserts no pending events, scores, achievements or solution. |
| P2-T2-07 | Finalization transaction | Done | `src/LastClue.Infrastructure/Gameplay/FinalizationService.cs`; the SQL race test finalizes twice concurrently and asserts one set of score entries. |
| P2-T2-08 | Result endpoint | Done | `src/LastClue.Infrastructure/Gameplay/ResultService.cs`, `GET /api/v1/games/{id}/result`; the SQL test asserts 404 for a non-member, 409 `NOT_AVAILABLE` for an active game, and no solution for a cancelled game. |
| P2-T2-09 | Accusation, spectator & result UI | Done | `Views/Game/Result.cshtml`, `Controllers/ResultController.cs`, `wwwroot/js/game.js`, `wwwroot/css/game.css`; `ResultBrowserTests` asserts the outcome, the solution and 7 points per detective. |
| P2-T2-10 | Accusation & result tests | Done | `ScoreEngineTests`, `RankServiceTests`, `AccusationAgreementTests`, `AchievementCriteriaParserTests`, `AccusationSqlTests`, `ResultBrowserTests`. |

## Task 3 handoff

Task 2 stops at the terminal result. The following remain for the later tasks:

- `GET /profiles/me`, history and leaderboards consume the `ScoreEntries` and
  `PlayerAchievements` written here; they must exclude cancelled games and use the stable user ID
  as the final tie-breaker.
- The reconnection/departure task calls `IGameCancellationService.CancelAsync` for an essential
  departure or an unsafe recovery.
- The administration task can read the frozen `Games.SettingsJson` and the stored
  `ScoreEntries`; no new table is required.

## Test commands

```bash
dotnet test tests/LastClue.Application.Tests
dotnet test tests/LastClue.Infrastructure.Tests
dotnet test tests/LastClue.Web.IntegrationTests
dotnet test tests/LastClue.UI.Tests
```

`AccusationSqlTests` and `ResultBrowserTests` skip unless `LAST_CLUE_TEST_SQLSERVER` is set. The
browser suite also requires the Playwright Chromium binary.
