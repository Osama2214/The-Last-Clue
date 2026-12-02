# T5-10 API and live-update timing (K1, K4)

Date: 2026-12-02. Site: https://lastclue-whv1f.azurewebsites.net (App Service B1, Italy North; Azure SQL Basic, France Central).
Client: one Windows PC on a home connection running a Node.js script with 8 signed-in test accounts, one 8-player English room, all 8 on the SignalR hub (`JoinRoom`, then `JoinGame`).

## Method

- **K1:** authenticated GETs with the players' cookies, spread over the 8 accounts. Room and profile were measured in the lobby (100 ms apart). State was measured during the game, about 2 requests per second. Each endpoint's first call is reported apart as a possible cold path.
- **K4a, action to event:** a player sends an action (ready toggles in the lobby, then statements, questions, answers and votes in the game). The time runs until that player's socket receives the next hub event. Both ends use the local clock, so no offset is needed.
- **K4b, server to client:** every event carries `serverUtc`. The local receive time is corrected by the PC's offset from `time.windows.com` (`w32tm`, +316 ms), and Azure hosts are NTP-synced. The smallest corrected delay was +22 ms, so no event arrived "before" it was sent.
  - The HTTP `Date` header is not used, because Kestrel refreshes it only once per second.

## Results (final run, after PR #33)

| Metric | Samples | Median | P95 | Max | Target |
|---|---|---|---|---|---|
| GET `/api/v1/rooms/{id}` | 119 | 178 ms | 284 ms | 502 ms | P95 < 500 ms ✅ |
| GET `/api/v1/profiles/me` | 119 | 271 ms | 526 ms | 1,024 ms | P95 < 500 ms ❌ (see findings) |
| GET `/api/v1/games/{id}/state` | 302 | 360 ms | 460 ms | 659 ms | P95 < 500 ms ✅ |
| Action to event (K4a) | 132 | 168 ms | 600 ms | 2,287 ms | P95 < 1 s ✅ |
| `serverUtc` to client (K4b) | 1,192 events | 66 ms | 111 ms | 814 ms | P95 < 1 s ✅ |

- **Game:** Active 9.1 s after start, then Completed in round 1.
- **Errors:** no errors and no dropped sockets.
- **Event types seen:** LobbyUpdated, RoomStarting, GameStarted, ConnectionStatusChanged, PhaseChanged, PublicActionAdded, ClueReleased, GameCompleted.

## Exclusions, reported apart

- **First calls:** room 442 ms, profile 575 ms. These are not in the table.
- **Cold start:** none was measured. The site was already warm after the deploy health check, so every sample is a warm request.
- **AI call:** the AI was on and the game was Active 9.1 s after the start. A saved case takes about 2 s (T5-09), so this was most likely an AI case. It is not in the table. AI timing is measured in T5-11.

## Findings

1. **State reads slowed down each round (fixed).**
   - The first full run had state P95 at 1,096 ms (530 samples), and the action-to-event P95 at 1,041 ms.
   - The server's average response time rose from 0.24 s to 0.68 s per minute as the game went on, while the database stayed at or below 46% DTU.
   - Cause: the state read loaded six collections in one joined query, so its rows multiplied (players × clues × statements × questions × votes).
   - [PR #33](https://github.com/Osama2214/The-Last-Clue/pull/33) switched it to split queries. In the final run, state P95 was 460 ms.
   - The final game ended in round 1, so it had less data than the two-round game before the fix.
2. **Profile P95 is on the line.** The profile P95 was 303 ms, 588 ms and 526 ms in three runs. The room P95 was 247 ms, 609 ms and 284 ms.
   - The profile read runs several queries in sequence.
   - The app (Italy North) and the database (France Central) are in different regions, because the student subscription allows App Service B1 only in some regions and Azure SQL only in others. So every query crosses regions.
   - Moving both into one region, or combining the profile queries, would lower this.
3. **Earlier run cancelled (test issue).** The first attempt did not call `JoinGame` after the start, so no player had game presence and the game was cancelled. The script was fixed; this is not an app bug.
