# Operational checks

| Probe | Behavior |
| --- | --- |
| GET /health | Returns 200 while the web process is serving requests |
| GET /health/ready | Returns 200 when core configuration is valid, SQL Server is reachable and at least five complete reviewed case families exist, or 503 otherwise |

Both probes return only the status and disable caching. Configure `ConnectionStrings:Default` for the target SQL Server. Missing AI credentials, a disabled provider or a known outage still permit database readiness. The `case-library` check counts active families whose published version has ten validated variants; it is healthy only at five or more.

The first deployment will use one Azure App Service instance and Azure SQL. No hosting resources or provider credentials are created by the repository foundation. CI publishes a downloadable artifact; application deployment and post-release smoke checks are separate backlog tasks.

## Database release

The first release script is [db/release-001.sql](../db/release-001.sql). It creates the Identity and game tables, foreign keys, indexes and constraints. EF records the migration in the target database history so a second run skips it.

The startup task adds [db/release-002.sql](../db/release-002.sql), which adds `GenerationJobs.LeaseOwner`, `AiWaitMs` and `LocalLoadMs`. Apply it after release-001 on the same target database. It is idempotent and records its own migration ID.

1. Confirm the target server and database with the release owner. Create the empty database for the first release. For an existing database, take a backup or confirm a usable restore point before applying the script.
2. Run the reviewed script as a release step using a SQL client that supports GO batches and stops on errors. With sqlcmd, add the environment's authentication options to this command and keep credentials outside the script.

   ```powershell
   sqlcmd -S "<server>" -d "<database>" -b -i db/release-001.sql
   ```
3. Verify that dbo.__EFMigrationsHistory contains InitialCreate, then deploy the application. The web application does not apply migrations at startup.

To regenerate the first release script from the repository root, save its opening SET statements and GO batch first. Restore that batch at the top of the generated file so filtered indexes can be created with any supported client:

```powershell
dotnet tool restore
dotnet build src/LastClue.Web --configuration Release
dotnet ef migrations script 0 InitialCreate --idempotent --project src/LastClue.Infrastructure --startup-project src/LastClue.Web --configuration Release --no-build --output db/release-001.sql
```

## Bootstrap the administrator

Apply the database migration before running the bootstrap command. Configure `Admin:Email` and `Admin:Password` using local user secrets or the hosting environment. Use `Admin__Email` and `Admin__Password` as environment variable names. Run the command once against the target database.

```powershell
dotnet run --project src/LastClue.Web --no-launch-profile -- --seed-identity
```

The command creates the Player and Admin roles and the first administrator account. Repeating it for the same administrator leaves the account in place. Remove the bootstrap secrets afterward. Application cookies use an eight-hour sliding window. The Compose deployment persists data-protection keys in a named volume. Configure a persistent, restricted key store when deploying to Azure.

## Bootstrap the fallback case library

Game startup stays disabled until the library holds five complete reviewed families with ten
validated variants each. Build the bootstrap request from the reviewed files, then post it as an
administrator.

```sh
python3 tools/build-bootstrap-request.py
# Writes data/bootstrap-request.json with 5 families and 50 variants.
```

Sign in as the seeded administrator and send the file:

```sh
curl --fail-with-body \
  --cookie cookies.txt \
  --header "X-CSRF-TOKEN: <token from the csrf-token meta tag>" \
  --header "Content-Type: application/json" \
  --data-binary @data/bootstrap-request.json \
  --request POST http://localhost:5102/api/v1/admin/cases/bootstrap
```

The endpoint is `AdminOnly`, requires the antiforgery token used by every browser write, and
creates the five families in one transaction. Any invalid variant returns 400 and creates
nothing. A second call on a non-empty library returns 409. After success, `/health/ready`
returns 200.

The first database release script is `db/release-001.sql`. The startup worker adds
`GenerationJobs.LeaseOwner`, `AiWaitMs` and `LocalLoadMs`; apply `db/release-002.sql` before
deploying this task. Both scripts are idempotent and record their migration IDs.

## Generation worker

The worker polls pending jobs and leases each one for 30 seconds. It runs the provider call
outside any database transaction and uses the durable `DeadlineAt` value, so queue delay does
not extend the 30-second budget. On timeout, quota, invalid output, known outage or budget
exhaustion it loads a reviewed fallback variant. With no candidate it cancels startup and
returns the room to the lobby without points. Two timings are stored per job: `AiWaitMs` and
`LocalLoadMs`. The worker is disabled with `Generation:Worker:Enabled=false` in dedicated test
hosts.

## Phase timer worker

The phase timer is a hosted `BackgroundService` with a one-second `PeriodicTimer`. It scans
`Active`, unpaused games whose `PhaseEndsAt` has passed and advances each one under the game
lock with the `StateVersion` it observed. A stale timer, a pause or a newer version skips the
transition; two timers firing together advance at most once. The worker writes a public
`PhaseChanged` event and calls the clue-release service when the new phase is ClueRelease.

```json
{ "Gameplay": { "PhaseTimer": { "Enabled": true, "PollIntervalMilliseconds": 1000 } } }
```

`Enabled=false` is used by dedicated test hosts. The interval must be between 100 and 60000
milliseconds. No database migration is required for the round engine; it uses the existing
`Games(Status, PhaseEndsAt)` index and the `PauseStartedAt` column.

## Startup recovery

`RecoveryService` runs once before the outbox dispatcher and the generation or phase workers
start. It requeues only expired job leases, reloads `Starting` and `Active` games, closes stale
`PlayerConnections`, applies the reconnect grace rules, and runs the phase timer once. An
`Active` game with missing roles, a missing case snapshot, invalid settings or inconsistent
pause state is cancelled without points or a solution. Existing grace deadlines are preserved.

Unsent outbox messages are replayed by the dispatcher after recovery; recovery does not delete
or rewrite them. A stale worker is rejected by the game state version. A restart during
finalization leaves one result and one set of score entries because finalization is one
transaction and idempotent.

```json
{ "Recovery": { "Enabled": true } }
```

`Enabled: false` is only for hosts without a database. A database-less host is detected by the
same core-configuration check as the dispatcher and logs one warning instead of failing.
