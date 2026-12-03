# Evidence index

Release evidence for The Last Clue. Site: https://lastclue-whv1f.azurewebsites.net.

## Build, tests and coverage

From the main build after the last merge (`8b14b83`), [Actions run 47172579386](https://github.com/Osama2214/The-Last-Clue/actions/runs/47172579386): build, tests and deploy all green.

| Test project | Passed | Failed |
|---|---|---|
| Application (unit) | 205 | 0 |
| Infrastructure | 119 | 0 |
| Web integration (SQL Server) | 183 | 0 |
| UI (Playwright) | 18 | 0 |
| **Total** | **525** | **0** |

- **Coverage:** `LastClue.Application` line coverage 94.2% (1838 of 1951), branch 81.1%. The CI gate is 70%.
- **Logs and reports:** the run keeps the build log, the `test-results` (TRX) and `application-coverage` (HTML) artifacts until 2027-03-03.

## Measurements

| Task | What | Result | File |
|---|---|---|---|
| T5-08 | Deploy and smoke games | Deploy green, smoke games finished | [t5-08-deploy-smoke.md](t5-08-deploy-smoke.md) |
| T5-09 | AI off: fallback cases | 119 starts from saved cases; median 1.65 s, P95 2.05 s | [t5-09-ai-disabled.md](t5-09-ai-disabled.md) |
| T5-10 | Live API and event timing (K1, K4) | Action→event P95 600 ms; state P95 460 ms | [t5-10-api-live-timing.md](t5-10-api-live-timing.md) |
| T5-11 | AI startup (K2, K3) | 49 of 50 AI cases (98%); median 6.5 s, P95 15.4 s | [t5-11-ai-startup.md](t5-11-ai-startup.md) |
| T5-12 | 60-minute availability (K5) | 360 of 360 checks passed (100%) | [t5-12-availability.md](t5-12-availability.md) |
| T5-14 | Demo rehearsal and setup check | Every demo step passed live; setup guide works on a fresh clone | [t5-14-demo-rehearsal.md](t5-14-demo-rehearsal.md) |

## User validation (T5-13)

The team played full games on the live site and found no blocking issues. The planned 20-tester study was not run, so there is no feedback survey.

## Demo

The demo steps are in [demo-script.md](../demo-script.md).
