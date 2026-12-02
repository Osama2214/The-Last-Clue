# T5-11 AI and startup measurement (K2, K3)

Date: 2026-12-02/03. Site: https://lastclue-whv1f.azurewebsites.net, with the AI on (OpenRouter, `google/gemini-3.1-flash-lite`).

## Method

- 50 startup jobs: each of the 10 combinations (4 to 8 players × English and Arabic) was run 5 times. A Node.js script used 8 signed-in test accounts, and the host role rotated between them to stay within the start rate limit.
- **Per job:**
  1. Create a room, have all players join, connect to the hub and mark ready.
  2. Start the game and poll the state every 250 ms until it is no longer `Starting`.
  3. Leave.
- **Time:** from the start request to the first state that is `Active`, as the client sees it.
- **Source:** if the game's briefing matches one of the saved cases, the job counts as **Fallback**. Otherwise it is an **AI** case. An AI case only becomes `Active` after the server's case checks pass (character count, keys, scripts, timeline); the retries happen on the server inside the 30 s AI budget.

## Results

| | Jobs | Share | Median | P95 | Max |
|---|---|---|---|---|---|
| AI case | 49 | **98%** | 6.5 s | 15.4 s | 16.1 s |
| Fallback after the AI failed | 1 | 2% | 18.0 s | | |
| Start rejected / not Active | 0 | 0% | | | |

- **K2:** 49 of 50 jobs (98%) ended with a valid AI case after retries. The target is at least 95% ✅. The fallback job is not counted as an AI success.
- **Characters:** the number of characters was right in every game: 4→3, 5→4, 6→4, 7→5 and 8→6 suspects.
- **By language:** English median 6.2 s, P95 15.4 s. Arabic median 6.6 s, P95 15.8 s.

Seconds per job (F = fallback):

| Players | Language | Jobs (s) |
|---|---|---|
| 4 | en | 10.0, 5.3, 10.1, 5.0, 4.4 |
| 5 | en | 5.3, 9.9, 10.2, 9.6, **18.0 (F)** |
| 6 | en | 5.9, 5.4, 6.2, 13.7, 6.1 |
| 7 | en | 6.2, 9.8, 9.6, 5.6, 5.9 |
| 8 | en | 5.9, 6.2, 6.9, 6.7, 15.4 |
| 4 | ar | 6.0, 5.4, 6.2, 5.9, 6.6 |
| 5 | ar | 6.8, 6.6, 5.6, 5.7, 6.4 |
| 6 | ar | 6.5, 7.0, 5.8, 6.0, 6.6 |
| 7 | ar | 15.8, 12.3, 16.1, 6.5, 7.8 |
| 8 | ar | 6.7, 6.8, 5.9, 6.8, 7.5 |

## AI wait and fallback load, recorded apart

- **AI wait:** the AI rows above. The jobs around 10 s and 15 s are most likely ones where the server retried the AI, because the first answer failed the case checks.
- **Fallback load (K3):**
  - This is measured with the AI switched off, in [T5-09](t5-09-ai-disabled.md): 119 starts from saved cases.
  - From the start request to Active, the median was 1.65 s and the P95 2.05 s, with the client's 300 ms polling included. The server-side load is shorter than that.
  - The one fallback here took 18.0 s in total, because it waited for the AI retries first.
- **Server-side timings:** the server stores `AiWaitMs` and `LocalLoadMs` for every job in `GenerationJobs`, but only an admin or the database can read them. This report uses the client-side times.

## Findings

1. **Misleading start error (test run).** One earlier attempt, right after a deploy, got `409 ROOM_NOT_OPEN` ("This room is no longer accepting players") on the second start.
   - The same code is also returned when a member is not ready or not connected to the hub, so the message is misleading in that case.
   - A clearer message for "not everyone is connected and ready" would help players.
   - The 50-job run had no rejected starts.
2. **Slower 7-player Arabic starts.** 7-player Arabic took 12 to 16 s in three of five jobs, consistent with AI retries. That is still well within the 30 s budget.
