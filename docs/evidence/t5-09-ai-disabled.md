# P2-T5-09 Release check: AI disabled

Run on 2026-12-02 against https://lastclue-whv1f.azurewebsites.net (main `72af4ee`) with `AiProvider__KnownOutage=true`, which makes the provider return before any network call. The setting was removed afterwards.

## Deployed app

Players cannot choose the case, so the check started games with eight `@example.test` accounts until every family, player count and language had been drawn at least once. Each start used a new room; the players then left the game and the room.

- Starts: 119, all `Active` from a saved case; none failed or was cancelled.
- Combinations covered: 50/50.
- Start to `Active`: median 1.65 s, P95 2.05 s, max 2.45 s.
- Every game had the expected number of suspect characters (players minus 1 detective for 4-5 players, minus 2 for 6-8).
- The family was identified by matching the briefing to `data/cases/<family>/<players>-<language>.json`.

Seconds from start to `Active` for the first start of each combination:

| Family | 4-en | 5-en | 6-en | 7-en | 8-en | 4-ar | 5-ar | 6-ar | 7-ar | 8-ar |
|---|---|---|---|---|---|---|---|---|---|---|
| gallery-mask | 1.1 | 1.6 | 1.8 | 1.0 | 2.0 | 1.9 | 1.2 | 1.7 | 1.9 | 1.7 |
| harbor-log | 1.1 | 1.3 | 2.4 | 1.7 | 1.7 | 1.3 | 1.2 | 2.1 | 1.2 | 1.6 |
| last-ferry | 1.6 | 1.6 | 1.9 | 2.4 | 2.5 | 1.7 | 1.7 | 1.2 | 1.7 | 1.6 |
| midnight-train | 2.0 | 1.1 | 1.1 | 1.7 | 1.6 | 1.0 | 1.7 | 1.1 | 1.7 | 1.8 |
| silent-observatory | 1.6 | 2.1 | 1.7 | 1.8 | 1.4 | 1.9 | 1.9 | 1.6 | 1.7 | 1.7 |

## Deterministic fixture

`StartupTests.Forced_outage_starts_every_family_size_and_language` selects each family with a fixed random index and a failing provider: 50/50 passed on SQL Server (local, 28 s). It also checks that the case source is `Fallback`, the role counts and the family key.

## Rate limit

The first run stopped after three starts with 429 `RATE_LIMITED`: one host may start three games per minute (`RateLimits:CaseStart`). The rerun rotated the host between the eight accounts.
