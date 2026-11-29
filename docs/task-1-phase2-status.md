# Phase 2 Task 1 - Round Engine & Investigation

Implementation status for P2-T1-01 through P2-T1-10. The code, tests and documentation in this
change cover the round state machine, phase timer, action guard, statements, questions,
answers, clue release, board data and the game board UI.

| Task | Deliverable | Status | Evidence |
| --- | --- | --- | --- |
| P2-T1-01 | Game state machine | Done | `src/LastClue.Application/Gameplay/GameStateMachine.cs`; `GameStateMachineTests` covers every phase transition, round 3 exhaustion, pause/resume, terminal states and frozen durations. |
| P2-T1-02 | Phase timer worker | Done | `src/LastClue.Workers/Gameplay/PhaseTimerWorker.cs`, `src/LastClue.Infrastructure/Gameplay/PhaseTimerProcessor.cs`; `GameplaySqlTests` covers stale version, double firing and paused games. |
| P2-T1-03 | Action guard (phase, pause, version) | Done | `src/LastClue.Application/Gameplay/GameActionGuard.cs`, `GameCommandRunner.ExecuteGameActionAsync`; `GameActionGuardTests` covers role, membership, pause, round, phase, deadline, future and stale versions; `GameplaySqlTests` covers two players acting in the same phase with one stale version. |
| P2-T1-04 | Statements | Done | `src/LastClue.Infrastructure/Gameplay/StatementService.cs`, `POST /api/v1/games/{id}/statements`; SQL tests cover replay, duplicate, late and wrong-role submissions. |
| P2-T1-05 | Questions | Done | `src/LastClue.Infrastructure/Gameplay/QuestionService.cs`, `POST /api/v1/games/{id}/questions`; SQL tests cover two slots, the third question and target validation. |
| P2-T1-06 | Answers | Done | `src/LastClue.Infrastructure/Gameplay/AnswerService.cs`, `POST /api/v1/games/{id}/questions/{id}/answer`; SQL tests cover wrong user, second answer and late answer. |
| P2-T1-07 | Clue release | Done | `src/LastClue.Infrastructure/Gameplay/ClueReleaseService.cs`; SQL tests cover public, detective and character audiences, no spectator recipient, future clues and repeat release. |
| P2-T1-08 | Extend state with board data | Done | `GameStateDtos.cs`, `StateViewBuilder.cs`, `GameStateService.cs`; `GameStateDtoTests` covers per-audience fields, recipient-gated private clues, spectator private view and `isUnanswered`. |
| P2-T1-09 | Game board UI | Done | `Views/Game/Index.cshtml`, `wwwroot/js/game.js`, `wwwroot/css/game.css`; `GameBoardBrowserTests` covers role forms, submission, a full round through Accusation and server-phase control after a browser clock shift; board component notes are in `docs/gameplay.md`. |
| P2-T1-10 | Round and investigation tests | Done | `GameStateMachineTests`, `GameActionGuardTests`, `GameActionRulesTests`, `GameStateDtoTests`, `GameplaySqlTests`, `GameBoardBrowserTests`. |

## Task 2 handoff

The timer exposes `IAccusationOutcomeService` and calls it when it leaves Accusation. Task 2
implements vote and arrest resolution, winner logic, the finalization transaction, scores,
achievements and the result endpoint. Round 3 Accusation returns `RoundsExhausted` and is
excluded from the timer scan until that finalization exists; this keeps Task 1 from marking a
game Completed without its score events.

## Test commands

```bash
dotnet test tests/LastClue.Application.Tests
dotnet test tests/LastClue.Infrastructure.Tests
dotnet test tests/LastClue.Web.IntegrationTests
dotnet test tests/LastClue.UI.Tests
```

`GameplaySqlTests` and `GameBoardBrowserTests` skip unless `LAST_CLUE_TEST_SQLSERVER` is set.
The browser suite also requires the Playwright Chromium binary.
