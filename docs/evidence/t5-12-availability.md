# T5-12 Availability probe (K5)

Date: 2026-12-02, 22:30–23:30 UTC. Site: https://lastclue-whv1f.azurewebsites.net.

## Method

- A Node.js script signed in 4 test accounts and started one 4-player English game, then left it to run and end on its own.
- For 60 minutes, every 10 s (360 cycles), it called:
  - `GET /health`
  - `GET /api/v1/games/{id}/state` as the host (signed in).
- Each call had a 9 s timeout. A cycle passes only if both return 200.
- No deploy or restart happened during the hour.
- Full log: [t5-12-probe-log.csv](t5-12-probe-log.csv) (one row per cycle).

## Results

| | Value |
|---|---|
| Cycles | 360 |
| Passed | **360 (100%)** ✅ |
| Failed or timed out | 0 |

| Response time | Median | P95 | Max |
|---|---|---|---|
| `/health` | 307 ms | 518 ms | 1481 ms |
| Game state | 515 ms | 760 ms | 5909 ms |

- The game was `Active` for the first 96 cycles and `Completed` after that. State reads worked in both.
- Times include the network from the client in Egypt to Italy North.

## Findings

1. **One slow state read.** Cycle 277 (23:16:46 UTC) took 5.9 s, and `/health` took 1.5 s in the same cycle. Both still returned 200 inside the timeout. Three other state reads took 1.5 to 2 s. These look like short pauses on the B1 plan, or between the app (Italy North) and the database (France Central).
