# Phase 2 Task 1 change list

This change adds the round engine and investigation slice. It does not add a database
migration: the existing `Games`, `GameClues`, `ClueRecipients`, `Statements` and `Questions`
tables already hold the required columns and indexes.

## New Application files

| File | Purpose |
| --- | --- |
| `src/LastClue.Application/Gameplay/IClock.cs` | `IClock` and `SystemClock`; tests use a fake clock. |
| `src/LastClue.Application/Gameplay/GameStateMachine.cs` | Pure rounds 1-3 state machine, phase order, frozen durations, pause/resume, terminal and `RoundsExhausted` results. |
| `src/LastClue.Application/Gameplay/GameActionRules.cs` | Text trimming and limits, phase parsing. |
| `src/LastClue.Application/Gameplay/GameActionGuard.cs` | Account, membership, role, active, pause, round, phase, deadline and version checks. |
| `src/LastClue.Application/Gameplay/GameplayContracts.cs` | Statement, question and answer inputs; action, clue, timer and outcome contracts; event names. |

## Modified Application files

| File | Change |
| --- | --- |
| `src/LastClue.Application/Commands/GameCommandRunner.cs` | `IClock`, `ExecuteGameActionAsync` (guard, stale-version policy) and `ExecuteSystemAsync` (timer, exact version). |
| `src/LastClue.Application/Game/GameStateDtos.cs` | `isUnanswered`, `ClueRecipient` list in `GameStateData`, spectator private view stays nullable. |
| `src/LastClue.Application/Game/StateViewBuilder.cs` | Recipient-gated private clues, spectator private view `null`, unanswered flag. |

## New Infrastructure files

| File | Purpose |
| --- | --- |
| `src/LastClue.Infrastructure/Gameplay/StatementService.cs` | One statement per game/round/author, 201, `PublicActionAdded`. |
| `src/LastClue.Infrastructure/Gameplay/QuestionService.cs` | Detective questions, server slot 1/2, 201, `PublicActionAdded`. |
| `src/LastClue.Infrastructure/Gameplay/AnswerService.cs` | One target-owned answer, 200, `PublicActionAdded`. |
| `src/LastClue.Infrastructure/Gameplay/ClueReleaseService.cs` | Public and per-recipient private clue release, `ClueRecipients`, `ClueReleased`. |
| `src/LastClue.Infrastructure/Gameplay/PhaseTimerProcessor.cs` | Scans due games, exact version, `PhaseChanged`, clue release, outcome hook. |

## Modified Infrastructure files

| File | Change |
| --- | --- |
| `src/LastClue.Infrastructure/InfrastructureRegistration.cs` | Registers `IClock`, `GameActionGuard`, the three action services, clue release and the timer processor. |
| `src/LastClue.Infrastructure/Cases/GameStateService.cs` | Loads `ClueRecipients` for the role-scoped state. |

## New Workers files

| File | Purpose |
| --- | --- |
| `src/LastClue.Workers/Gameplay/PhaseTimerWorker.cs` | One-second `PeriodicTimer` loop. |
| `src/LastClue.Workers/Gameplay/PhaseTimerWorkerOptions.cs` | Enabled and poll interval. |
| `src/LastClue.Workers/Gameplay/PhaseTimerWorkerRegistration.cs` | `Gameplay:PhaseTimer` configuration and hosted service. |

## Modified Web files

| File | Change |
| --- | --- |
| `src/LastClue.Web/Program.cs` | Registers the phase timer worker. |
| `src/LastClue.Web/Controllers/GamesController.cs` | Adds statement, question and answer endpoints. |
| `src/LastClue.Web/Views/Game/Index.cshtml` | Accusations counter and actions host. |
| `src/LastClue.Web/wwwroot/js/game.js` | Role forms, server-anchored countdown, idempotent submits, event dedupe and reload. |
| `src/LastClue.Web/wwwroot/css/game.css` | Form and badge styles. |

## Tests

| File | Coverage |
| --- | --- |
| `tests/LastClue.Application.Tests/GameStateMachineTests.cs` | Every phase transition, round 3, pause/resume, terminal states, frozen durations. |
| `tests/LastClue.Application.Tests/GameActionGuardTests.cs` | Role, membership, active, pause, round, phase, deadline, future and stale versions. |
| `tests/LastClue.Application.Tests/GameActionRulesTests.cs` | Text and phase input rules. |
| `tests/LastClue.Application.Tests/GameStateDtoTests.cs` | Per-audience leaks, recipient-gated clues, spectator view, unanswered flag. |
| `tests/LastClue.Infrastructure.Tests/FakeClock.cs` | Deterministic clock. |
| `tests/LastClue.Infrastructure.Tests/GameplaySqlTests.cs` | Statement, question, answer, clue release and timer behavior against SQL Server. |
| `tests/LastClue.Infrastructure.Tests/SqlServerRepositoryFixture.cs` | Registers the fake clock. |
| `tests/LastClue.UI.Tests/GameBoardBrowserTests.cs` | Full round board, role forms, idempotent submit and clock-shift behavior. |

## Documentation

| File | Change |
| --- | --- |
| `docs/gameplay.md` | Lifecycle, state machine, timer, guard, actions, clue audience, DTO fields, events, tests and Task 2 handoff. |
| `docs/api.md` | Round-action endpoints, request/response examples and stale-version policy. |
| `docs/api-errors.md` | `DUPLICATE` conflict code. |
| `docs/events.md` | `PhaseChanged`, `PublicActionAdded` and `ClueReleased` payloads. |
| `docs/architecture.md` | Round engine and investigation layer. |
| `docs/ops.md` | Phase timer worker configuration. |
| `docs/how-to-write-a-game-action.md` | Guard-first action pattern. |
| `docs/entity-glossary.md` | `ClueRecipient` visibility rule. |
| `docs/task-1-phase2-status.md` | Deliverable status and Task 2 handoff. |
| `docs/README.md` | Links to the gameplay guide and status. |
| `README.md` | Current progress. |
