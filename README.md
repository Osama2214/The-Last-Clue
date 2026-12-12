# The Last Clue

A real-time multiplayer mystery game for 4–8 players. One player is secretly the criminal, the detectives question the suspects, and clues arrive over three rounds until the detectives make an arrest or the criminal gets away.

Built with ASP.NET Core MVC, REST APIs, SignalR and SQL Server on .NET 10, and hosted on Azure App Service with Azure SQL.

**Live site:** https://lastclue-whv1f.azurewebsites.net

![Project infographic](docs/infographic/The_Last_Clue_Infographic.png)

## Features

- **Accounts:** register, sign in, profile with avatar, game history, points and achievements.
- **Rooms:** create a room, join with a code, ready up, and leave a waiting room from the lobby or the home page.
- **Gameplay:** hidden roles, statements, detective questions, private and public clues, accusations, a timed phase engine and a final result screen with the solution.
- **Cases:** five reviewed case families with ten variants each (4–8 players, Arabic and English). Optional AI generation falls back to the reviewed library when it is off or fails.
- **Real time:** SignalR pushes every change to the right audience, with reconnect and a shared pause when a player drops.
- **Admin:** users, cases, games, settings and an audit log.
- **Languages:** English and Egyptian Arabic, with right-to-left layout.

## Team

Cohort **GIZ5_SWD5_S4** · Digital Egypt Pioneers Initiative · Full Stack .NET Web Developer

| Member | GitHub |
| --- | --- |
| Mennatullah Mahmoud Fathy Abdullah | [mennatullahmahmoud06-del](https://github.com/mennatullahmahmoud06-del) |
| Osama Ahmed Abdelaziz | [Osama2214](https://github.com/Osama2214) |
| Adham Mohamed Ahmed Sayed | [2dhamm](https://github.com/2dhamm) |

## Game rules

- 4–5 players have one detective; 6–8 players have two. Exactly one suspect is the criminal.
- Each of the three rounds runs Briefing, Statements, Questioning, Clue Release and Accusation.
- A game allows at most two accepted accusations, one per round. Two detectives must vote for the same suspect.
- Arresting the criminal ends the game with a detective win. Two wrong arrests, or round three ending without a catch, give the criminal the win.
- The first connection loss gets a 60-second grace period with a shared pause. If an essential player leaves, the game is cancelled without points or the solution.

The full rules are in [gameplay](docs/gameplay.md).

## Run locally

Install the .NET SDK from `global.json` (10.0.401) and SQL Server (LocalDB works), then:

```sh
git clone https://github.com/Osama2214/The-Last-Clue.git
cd The-Last-Clue
dotnet restore LastClue.sln --locked-mode
dotnet build LastClue.sln --configuration Release --no-restore
dotnet run --project src/LastClue.Web --launch-profile http
```

The first run needs the database, an administrator, the settings seed and the case library: follow the [first-time setup](docs/setup.md#first-time-setup). `/health` returns 200 while the app runs, and `/health/ready` returns 200 once SQL, the settings and the five case families are in place.

### Docker

```sh
docker compose up --build --detach --wait
```

Then open `http://localhost:8080`. See [Docker setup](docs/docker.md).

## Tests

```sh
dotnet test LastClue.sln --configuration Release --no-build
```

The suite has about 520 tests across four projects: application rules, infrastructure, web integration and Playwright browser tests. The SQL and browser tests run only when `LAST_CLUE_TEST_SQLSERVER` points to a disposable SQL Server, for example:

```sh
LAST_CLUE_TEST_SQLSERVER="Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;TrustServerCertificate=true"
```

## Solution

```text
src/
  LastClue.Web/             MVC pages, REST API, SignalR hub and composition
  LastClue.Application/     Domain rules, services, DTOs and interfaces
  LastClue.Infrastructure/  EF Core persistence, repositories and the AI adapter
  LastClue.Workers/         Case generation and phase timers
tests/                      Application, Infrastructure, Web integration and UI tests
data/cases/                 Five reviewed case families, 10 variants each
db/                         Release SQL scripts
docs/                       Project documents and technical guides
tools/                      Case library bootstrap and authoring helpers
```

Application has no reference to Web or Infrastructure. Infrastructure and Workers reference Application, and Web composes them. See [architecture](docs/architecture.md).

## CI and deployment

Every pull request runs **Build and test**: locked restore, a warnings-as-errors build, all tests, and a 70% line-coverage gate on the Application project. Merging to `main` needs that check and one approval from another member. Each merge to `main` deploys to Azure App Service. See [deployment](docs/deployment.md) and [operations](docs/ops.md).

## Documentation

Start with the [documentation index](docs/README.md). It links the planning, requirements and design documents, the technical guides and the testing evidence. Contributors should read [CONTRIBUTING.md](CONTRIBUTING.md).
