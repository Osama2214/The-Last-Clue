# P2-T5-08 Deploy and smoke checks

Run on 2026-12-02 against https://lastclue-whv1f.azurewebsites.net.

## Release

| Step | Result |
| --- | --- |
| Window | 17:30–17:56 UTC. The site had been down until 17:30 (the SQL free-offer allowance ran out and the database stayed paused), so no player games were running; only these smoke games. |
| Database | Moved from the serverless free offer to Basic (5 DTU, 2 GB) so it no longer pauses. |
| Backup | Copy `lastclue-backup-20261202` (Basic) created 17:34 UTC on server `lastclue-db-whv1f`. Point-in-time restore also available from 2026-11-28. |
| Migrations | `db/release-001..003.sql` applied once; `release-003` (`20261202001941_AddQuickReconnect`) is the latest migration in the repo. |
| Artifact | `app-aaecbab…` from [Actions run 46885108735](https://github.com/Osama2214/The-Last-Clue/actions/runs/46885108735) (build, tests and deploy green). |
| Health | `/health` and `/health/ready` return 200. |

## Smoke games

Throwaway `@example.test` accounts, each player connected to the SignalR hub.

| Game | Startup | Path | Result | Hub events per player |
| --- | --- | --- | --- | --- |
| English, 4 players, AI on | Active in 5.7 s, AI case | Register, login, room, join, ready, start, statements, question, answer, clue release, vote | Completed, DetectivesWin in round 1 (4.7 min) | 25–31 |
| Arabic, 5 players, `AiProvider__KnownOutage=true` | Active in 4.0 s, saved case `midnight-train/5-ar` | Same, two rounds | Completed, DetectivesWin in round 2 (10.4 min) | 47–55 |

An earlier outage run started while the app was still restarting for the new setting; the
restart dropped the hub connections, the 60-second grace expired and the game was cancelled
without points ("An essential player did not reconnect in time"). This is the designed
behaviour; the rerun above started after the restart finished. The outage switch was removed
afterwards.

## Rollback

Previous artifact: `app-d3b4230…` in [Actions run 46881559409](https://github.com/Osama2214/The-Last-Clue/actions/runs/46881559409).
Re-run that run's deploy job, or download the artifact and run:

```
az webapp deploy -g rg-lastclue -n lastclue-whv1f --src-path app.zip --type zip
```

The release scripts only add columns and tables, so the previous build runs on the current
schema. Restore the backup copy only if data is damaged.
