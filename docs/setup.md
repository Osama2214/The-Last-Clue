# Local setup

## Requirements

- Git.
- .NET SDK 10.0.401, pinned in `global.json`; later patches in that feature band are permitted.
- SQL Server 2022: Docker Desktop with the official image (below), or a local SQL Server or LocalDB instance.
- Python 3, for the case-library tools.
- Any editor with C# support.

The application needs SQL Server, the Identity roles and an administrator, the default settings and the five-family case library before a game can start. AI generation is optional and disabled by default. For a container-based web host, use the [Docker setup](docker.md).

## First-time setup

Run every command from the repository root. The commands are PowerShell; in a POSIX shell use `export NAME=value` instead of `$env:NAME = "value"`.

1. Clone, restore, build and run the unit tests. SQL and browser tests are skipped at this point.

   ```powershell
   git clone https://github.com/Osama2214/The-Last-Clue.git
   cd The-Last-Clue
   dotnet restore LastClue.sln --locked-mode
   dotnet build LastClue.sln --configuration Release --no-restore
   dotnet test LastClue.sln --configuration Release --no-build
   ```

2. Start SQL Server. With Docker, choose your own strong password (at least 8 characters with upper case, lower case, a digit and a symbol):

   ```powershell
   docker run -d --name lastclue-sql -p 127.0.0.1:1433:1433 -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e "MSSQL_SA_PASSWORD=<your password>" mcr.microsoft.com/mssql/server:2022-latest
   ```

   If a local SQL Server already uses port 1433, publish another port, such as `-p 127.0.0.1:14333:1433`, and use `127.0.0.1,14333` in the connection string. Start the container again later with `docker start lastclue-sql`.

3. Store the connection string and the first administrator in User Secrets. They never go into tracked files.

   ```powershell
   dotnet user-secrets set "ConnectionStrings:Default" "Server=127.0.0.1,1433;Database=LastClue;User ID=sa;Password=<your password>;Encrypt=True;TrustServerCertificate=True" --project src/LastClue.Web
   dotnet user-secrets set "Admin:Email" "<admin email>" --project src/LastClue.Web
   dotnet user-secrets set "Admin:Password" "<admin password>" --project src/LastClue.Web
   ```

4. Create the database and apply the migrations. Locally, the EF tool does this in one step; hosted environments use the reviewed scripts in [ops.md](ops.md).

   ```powershell
   dotnet tool restore
   dotnet ef database update --project src/LastClue.Infrastructure --startup-project src/LastClue.Web
   ```

5. Seed the Identity roles, the administrator and the default settings. User Secrets load only in the Development environment, so set it first in the same shell. `--seed-settings` needs the administrator's user ID.

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = "Development"
   dotnet run --project src/LastClue.Web --no-launch-profile -- --seed-identity
   sqlcmd -S 127.0.0.1,1433 -U sa -P "<your password>" -C -d LastClue -h -1 -W -Q "SET NOCOUNT ON; SELECT Id FROM AspNetUsers WHERE Email = '<admin email>'"
   dotnet run --project src/LastClue.Web --no-launch-profile -- --seed-settings "<admin user id>"
   ```

   Without `sqlcmd`, run the same `SELECT` in any SQL client, such as SQL Server Management Studio or the VS Code SQL extension.

6. Start the application, then bootstrap the case library from a second terminal. The script signs in as the administrator, reads the password from `LAST_CLUE_ADMIN_PASSWORD` or prompts for it, and never prints it.

   ```powershell
   dotnet run --project src/LastClue.Web --launch-profile http
   ```

   ```powershell
   python tools/build-bootstrap-request.py
   python tools/bootstrap-library.py --email "<admin email>"
   ```

7. Open `http://localhost:5102`. `/health` returns 200, and `/health/ready` returns 200 once the library is bootstrapped. Register two or more player accounts in separate browser profiles to try a lobby.

For the HTTPS profile, trust a local development certificate with `dotnet dev-certs https --trust`, then select the `https` launch profile. Production traffic uses HTTPS.

## Run the SQL and browser tests

SQL and browser tests run only when `LAST_CLUE_TEST_SQLSERVER` points to a disposable SQL Server; each test class creates and drops its own database. Browser tests also need Playwright's Chromium.

```powershell
$env:LAST_CLUE_TEST_SQLSERVER = "Server=127.0.0.1,1433;Database=master;User ID=sa;Password=<your password>;Encrypt=True;TrustServerCertificate=True"
& ./tests/LastClue.UI.Tests/bin/Release/net10.0/playwright.ps1 install chromium --only-shell
dotnet test LastClue.sln --configuration Release --no-build -m:1
```

`-m:1` runs the test projects one at a time, as CI does, so they do not compete for the same server.

## Package versions

| Package | Version |
| --- | --- |
| Microsoft.NET.Test.Sdk | 17.14.1 |
| xunit | 2.9.3 |
| xunit.runner.visualstudio | 3.1.4 |
| coverlet.collector | 6.0.4 |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.12 |
| Microsoft.Playwright | 1.64.1 |

`Directory.Packages.props` owns the versions. Lock files are committed. The tests cover game rules, configuration, API errors, authentication, rooms and lobby events, the outbox, the case library and game startup, with SQL Server integration tests and Playwright browser tests.

## Configuration

The web host binds `DatabaseOptions`, `AiProviderOptions`, `AppOptions` and logging options. Checked-in defaults contain no connection string or provider key.

| Setting | Purpose and default | Storage |
| --- | --- | --- |
| ConnectionStrings:Default | SQL Server connection string; absent by default | User Secrets locally, deployment configuration when hosted |
| AiProvider:Provider | `Gemini` (default, Google AI key) or `OpenRouter` (OpenRouter key, model such as `google/gemini-2.5-flash`) | Non-secret configuration |
| AiProvider:Enabled | Allow a generation attempt when configuration permits it; false by default | Non-secret configuration |
| AiProvider:KnownOutage | Select fallback without trying an unavailable provider; false by default | Non-secret configuration |
| AiProvider:ApiKey | Server-side provider authentication | User Secrets or deployment configuration |
| AiProvider:Model | Provider model to request; no model is selected by default | Non-secret configuration |
| AppOptions:AllowedOrigin | Browser application origin; http://localhost:5102 locally | Non-secret configuration |
| Logging:LogLevel | Named logging levels such as Information and Warning | Non-secret configuration |
| Generation:Worker:Enabled | Lease-based case-generation worker; true by default | Non-secret configuration |
| Generation:Worker:PollIntervalMilliseconds | Idle poll interval; 500 ms by default, 50-60000 accepted | Non-secret configuration |
| Outbox:Dispatcher:Enabled | Realtime outbox dispatcher; true by default | Non-secret configuration |
| Outbox:Dispatcher:PollIntervalMilliseconds | Idle poll interval; 250 ms by default | Non-secret configuration |
| Outbox:Dispatcher:BatchSize | Maximum messages per cycle; 50 by default | Non-secret configuration |
| Lobby:PresenceWatcher:Enabled | Publishes lobby presence flips; true by default | Non-secret configuration |

`AllowedOrigin` must be an HTTP or HTTPS origin, with an optional port, but no credentials, application path, query or fragment. An invalid origin or unsupported logging level prevents startup. This setting does not enable cross-origin requests; the application still uses its same-origin design.

A missing or malformed database connection string keeps the host alive but fails the configuration readiness check. That check verifies connection-string syntax and the presence of a server and database name. It does not connect to SQL Server or validate SQL credentials. The readiness probe also checks SQL connectivity and requires five complete reviewed case families, so aggregate readiness returns 503 until the library is bootstrapped.

AI is eligible for an attempt only when it is enabled, no known outage is declared, and both a key and model are present. Otherwise `AiProviderOptions.CanAttemptGeneration` is false and `FallbackReason` identifies disabled generation, a known outage, missing credentials or a missing model. AI configuration alone does not make core readiness fail. Provider authentication failures and the actual fallback loading path will be tested with the case-generation implementation.

## Local secret storage

The web project already defines its User Secrets ID. Set secret values through the .NET User Secrets tool or the editor's secret manager. The secret keys are `ConnectionStrings:Default` and `AiProvider:ApiKey`; keep their values out of tracked configuration, Compose files, commits and logs.

To explicitly select fallback-only configuration:

```sh
dotnet user-secrets set "AiProvider:Enabled" "false" --project src/LastClue.Web
```

Restart the host after changing configuration. In Docker, Compose supplies `AppOptions__AllowedOrigin` using its selected host port. Host User Secrets are not copied into the container; future database and provider integration must supply container secrets at runtime.

Startup diagnostics and the internal configuration check identify required key names only. They never include connection-string values, provider keys or parser exception details. The public probe response remains a minimal status object. Integration tests capture logs and responses to check this behavior.

## Reference documentation

The web integration tests use [WebApplicationFactory](https://learn.microsoft.com/aspnet/core/test/integration-tests?view=aspnetcore-10.0). CI reads the SDK from [global.json through setup-dotnet](https://github.com/actions/setup-dotnet).

Options binding and startup validation follow the [ASP.NET Core options guidance](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-10.0).

## API diagnostics

Use the [API error catalog](api-errors.md) and [logging policy](logging.md) when implementing request handlers. Application logs use structured JSON with safe correlation metadata; framework request logging is suppressed to prevent raw request and exception details from appearing.

## Bootstrap the fallback case library

Step 6 of the first-time setup does this. The request is the reviewed content of
`data/cases/<family>/<players>-<lang>.json`; `tools/bootstrap-library.py` signs in and posts it to
`/api/v1/admin/cases/bootstrap` with the antiforgery token. A second run reports that the library
is already bootstrapped and changes nothing.

Startup is rejected with 503 `SERVICE_UNAVAILABLE` until five complete families are present.
`GET /health/ready` reports 200 only after the bootstrap succeeds.
