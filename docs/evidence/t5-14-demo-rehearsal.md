# T5-14 Demo rehearsal and setup check

Date: 2026-12-03, 19:05–19:33 UTC. Live site: https://lastclue-whv1f.azurewebsites.net (main `7605605`).

The demo steps were run against the live site by scripts with throwaway `@example.test` accounts connected to the hub. The team had already played full games on the site (T5-13).

## Demo steps

| Step | Result |
|---|---|
| Public pages | Home, sign-in and register load. Arabic switches the page to right-to-left, and the 375 px mobile width has no sideways scroll. `/admin` redirects to sign-in, and the admin API returns 401 without a session. |
| Full game, live (4 players, English) | AI case, Active in about 12 s. Statements, questions, answers, clue release and votes all accepted. Completed in round 2 with DetectivesWin after 10.1 min; the result returned 200. |
| Reconnect | One player dropped the connection. The game paused within 6 s and resumed as soon as the player rejoined. |
| Restart recovery | The App Service was restarted during an active game. Azure started the new instance first; the switch came after 3.5 min (19:23:18 new instance up, 19:23:40 old one stopped). The players reconnected within 28 s, and the game stayed Active and went on through its phases. |
| AI outage | With `AiProvider__KnownOutage=true`, 2 of 2 starts loaded saved cases (6.0 s and 2.3 s), with the right number of suspects. After the setting was removed, the next start was an AI case again (10.3 s). |
| Admin pages | Checked on the local setup below (same code): users, game monitor, case library, settings and audit log all render with data. The production admin account was not used. |

## Setup guide check

[setup.md](../setup.md) was followed on a fresh clone of `main`:

1. Restore, build (0 warnings, 0 errors) and the tests without SQL: 330 passed, 0 failed.
2. The database was LocalDB (allowed by the guide), with the settings passed as environment variables instead of User Secrets.
3. `dotnet ef database update` applied every migration.
4. `--seed-identity` and `--seed-settings` succeeded.
5. The bootstrap tools loaded 5 families and 50 variants. `/health` returned 200, and `/health/ready` changed from 503 to 200 after the bootstrap.
6. A full 5-player Arabic game on that setup used a saved case, because AI is off by default, and Completed in 9.9 min.

## Findings

1. **The restart switch is slow.** The new instance's warm-up took 81 to 151 s, so a restart or a settings change takes 3 to 4 minutes to take effect. The demo script now says so.
2. **Readiness after a switch.** `/health/ready` returned 503 for about 20 s after one switch, then 200, while `/health` stayed 200.
