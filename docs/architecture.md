# Architecture

## Layers

Application owns domain rules, service contracts and DTOs. It does not depend on Web, Infrastructure or Workers. Infrastructure implements persistence and external adapters. Workers contains hosted generation, timer and outbox services. Web is the composition root and owns transport and views. Both HTTP requests and workers will call the same application rules.

The current implementation includes the web shell, health probes, API foundation, domain entities and EF Core mappings for the SQL Server schema. The initial migration creates the schema. Scoped repositories share AppDbContext and the unit of work. Account flows, SignalR and background workers are tracked as separate tasks.

## Consistency and visibility

SQL will own room and game state. Serialize mutations with database transactions and game/room write locks, increment the appropriate state version and persist outbox rows in the same transaction. An in-process semaphore may reduce contention but cannot replace the database lock.

Room events exist before a game exists. OutboxMessages therefore supports nullable RoomId and GameId, with exactly one target populated. Room events use Rooms.StateVersion; game events use Games.StateVersion. The [entity glossary](entity-glossary.md#event-delivery-fields) records these fields and their constraints.

Build public, private, spectator and administrator views separately. A spectator retains the public board and receives new public clues; newly released private clues require an active eligible recipient. No client receives a full hidden case and hides it with CSS.

## Startup and providers

AI generation shares one 20-second deadline from accepted server time across queue delay and retries. Known outages and missing provider credentials select reviewed fallback cases. No AI call is required during rounds. Five reviewed families each require ten count/language variants, yielding fifty coverage checks before release.

The implementation splits startup into five application services. `IStartService` locks the room, rechecks readiness and creates the game plus a `GenerationJob` whose `DeadlineAt` is the accepted time plus 20 seconds. `IGenerationJobProcessor` claims due jobs under a 30-second lease, calls `ICaseProvider` outside any database transaction, validates the output with the shared `CaseValidator`, and hands either the AI snapshot or a reviewed fallback to `IActivationService`. `IActivationService` rechecks the locked roster and lease, assigns roles with `RoleAssigner`, stores the immutable `GameCases` snapshot, `GamePlayers` and `GameClues`, and sets the game Active in one transaction. `IGameStateService` builds a separate DTO for public, detective, suspect, criminal, spectator and admin audiences.

`ICaseProvider` receives only the language and player count; account data, player messages and credentials never enter the prompt. `SemanticKernelGeminiProvider` maps timeout, 429, 5xx, invalid output and configuration outages to typed failures. `IFallbackCaseSelector` picks randomly among published validated variants, avoids the room's most recently completed family when alternatives exist, and allows a repeat only when every candidate repeats. The bootstrap endpoint validates all fifty variants before one transaction creates five published families; an empty library is required.

## Round engine and investigation

`GameStateMachine` is pure Application logic: it reads the frozen settings snapshot and the server time and returns the next round, phase and deadline or a `RoundsExhausted` signal. `PhaseTimerProcessor` scans `Active`, unpaused games whose deadline has passed, calls `GameCommandRunner.ExecuteSystemAsync` with the observed `StateVersion`, and applies the transition under the game lock. `PhaseTimerWorker` only supplies the one-second loop and the scope.

Player actions use `GameCommandRunner.ExecuteGameActionAsync`. The `GameActionGuard` runs inside the serialized transaction and checks account, membership, role, active status, pause, round, phase, deadline and expected version. `StatementService`, `QuestionService` and `AnswerService` add their quota checks and write `PublicActionAdded`. `ClueReleaseService` creates `ClueRecipients` only for active eligible players and writes public or per-user `ClueReleased` events. The state builders require a recipient row for every released private clue. The timer calls `IAccusationOutcomeService` when it leaves Accusation; Task 2 supplies the vote, arrest and finalization logic.

## Existing design assets

The complete architecture, ERD, class, DFD, sequence, activity, state and deployment views are in [analysis and design](analysis-and-design/00_Complete_System_Analysis_and_Design.docx).

## Repository methods

Add the use-case method to the corresponding Application interface and implement it in Infrastructure. Return the smallest projection that serves the caller. Keep game rules and authorization in Application. Use one service scope per command. Start a transaction before locking a game, save tracked changes once the command is ready, then commit. On failure, roll back and discard the command scope before retrying.