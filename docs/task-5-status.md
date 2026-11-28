# Task 5 - Case Library & Game Startup

Implementation status for P1-T5-01 through P1-T5-18. The code, data and tests are in this
change; the only outstanding item is the human review/sign-off of the five case families.

| Task | Deliverable | Status | Evidence |
| --- | --- | --- | --- |
| P1-T5-01 | Case schema, authoring guide, sample, review checklist | Done | `docs/case-schema.md`, `docs/cases/case.schema.json`, `docs/cases/sample-harbor-log.json`; all 51 files validate against draft-07 |
| P1-T5-02 | Case validator | Done | `src/LastClue.Application/Cases/CaseValidator.cs`; 76 Application tests including one failing sample per rule |
| P1-T5-03 | ICaseProvider and Gemini adapter | Done | `src/LastClue.Application/Cases/ICaseProvider.cs`, `src/LastClue.Infrastructure/Cases/SemanticKernelGeminiProvider.cs`; privacy and failure-mapping tests |
| P1-T5-04 | Fallback selector | Done | `src/LastClue.Infrastructure/Cases/FallbackCaseSelector.cs`; fake-random branch tests |
| P1-T5-05 | Family 1: The Vanished Harbor Log | Content done | `data/cases/harbor-log/` (10 variants) |
| P1-T5-06 | Family 2: The Silent Observatory | Content done | `data/cases/silent-observatory/` (10 variants) |
| P1-T5-07 | Family 3: The Last Ferry | Content done | `data/cases/last-ferry/` (10 variants) |
| P1-T5-08 | Family 4: The Gallery Mask | Content done | `data/cases/gallery-mask/` (10 variants) |
| P1-T5-09 | Family 5: The Midnight Train | Content done | `data/cases/midnight-train/` (10 variants) |
| P1-T5-10 | Review and validate all 50 variants | Automated checks done; human sign-off pending | `tests/LastClue.Application.Tests/FallbackCaseLibraryTests.cs`; `docs/cases/clue-map.md`; sign-off table in `docs/case-schema.md` |
| P1-T5-11 | Bootstrap the first five families | Done | `src/LastClue.Infrastructure/Cases/CaseLibraryService.cs`, `AdminController`, `tools/build-bootstrap-request.py`; SQL tests |
| P1-T5-12 | Start endpoint and startup job | Done | `StartService`, `RoomsController.Start`; SQL tests for non-host, not-ready, duplicate and concurrent starts |
| P1-T5-13 | Generation worker and 20-second budget | Done | `GenerationJobProcessor`, `src/LastClue.Workers/Generation/GenerationWorker.cs`; fake-provider tests and SQL startup tests |
| P1-T5-14 | Activation transaction | Done | `ActivationService`, `RoleAssigner`; role-count tests for 4-8 and SQL departure/cancellation tests |
| P1-T5-15 | Role-scoped state endpoint | Done | `GameStateService`, `StateViewBuilder`, six DTOs; serialization tests and SQL state tests |
| P1-T5-16 | Startup UI and game screen shell | Done | `Views/Game/Index.cshtml`, `wwwroot/js/game.js`, `wwwroot/css/game.css`, `lobby.js` startup handling |
| P1-T5-17 | Readiness includes case coverage | Done | `CaseLibraryHealthCheck`, `Program.cs`, `docs/ops.md`; SQL readiness test |
| P1-T5-18 | Startup integration tests | Done (SQL-gated) | `tests/LastClue.Web.IntegrationTests/StartupTests.cs`, including the 50-variant theory |

## Outstanding human step

The five families were authored by Mennatullah Mahmoud Fathy Abdullah. A different reviewer
must walk the solution and clue map for each family, compare English and Arabic for equal
meaning, and record the reviewer, date and result in the sign-off table of
`docs/case-schema.md`. The bootstrap endpoint must not be used in production until that
sign-off is recorded.
