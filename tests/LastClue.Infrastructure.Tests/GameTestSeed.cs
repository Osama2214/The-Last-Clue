using LastClue.Application.Domain;
using LastClue.Application.Settings;
using LastClue.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Infrastructure.Tests;

/// <summary>A deterministic Active game used by the reconnect, departure and recovery suites.</summary>
internal sealed record SeededGame(
    Guid GameId,
    Guid RoomId,
    Guid SettingsVersionId,
    string Detective1Id,
    string? Detective2Id,
    string CriminalId,
    string Innocent1Id,
    string Innocent2Id,
    string Innocent3Id);

internal static class GameTestSeed
{
    private static int _settingsVersion;

    public const string CaseJson = """
        {
          "language": "en",
          "playerCount": 4,
          "briefing": "The harbor log disappeared from a locked case.",
          "characters": [
            { "key": "curator", "name": "Nadia", "roleDescription": "Curator" },
            { "key": "technician", "name": "Karim", "roleDescription": "Technician" },
            { "key": "archivist", "name": "Lina", "roleDescription": "Archivist" }
          ],
          "criminalKey": "archivist",
          "scripts": {
            "curator": "You locked the case.",
            "technician": "You repaired the west entrance.",
            "archivist": "You removed the hinge pin."
          },
          "timeline": [
            { "time": "08:35", "event": "The curator locks the case." },
            { "time": "08:42", "event": "The archivist lifts the lid." }
          ],
          "solution": "Lina used the loose hinge pin to open the case without breaking the lock.",
          "clues": [
            { "key": "sealed-key", "round": 1, "audience": "Public", "body": "The key seal is intact." }
          ]
        }
        """;

    public static async Task<SeededGame> CreateAsync(
        SqlServerRepositoryFixture fixture,
        Phase phase = Phase.Questioning,
        DateTime? deadline = null,
        int detectiveCount = 2,
        GameStatus status = GameStatus.Active)
    {
        await using var scope = fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = fixture.Clock.UtcNow;

        var detective1 = NewUser("detective1", now);
        var detective2 = NewUser("detective2", now);
        var innocent1 = NewUser("innocent1", now);
        var innocent2 = NewUser("innocent2", now);
        var innocent3 = NewUser("innocent3", now);
        var criminal = NewUser("criminal", now);

        var settings = new SettingsVersion
        {
            Id = Guid.NewGuid(),
            VersionNo = Interlocked.Increment(ref _settingsVersion),
            ValuesJson = SettingsDefaults.Json,
            ChangedBy = detective1.Id,
            PublishedAt = now
        };
        var room = new Room
        {
            Id = Guid.NewGuid(),
            Code = "a-" + Guid.NewGuid().ToString("N")[..10],
            Language = "en",
            Status = RoomStatus.Active,
            CreatedAt = now,
            StateVersion = 1
        };
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = room.Id,
            Number = 1,
            Status = status,
            Round = 1,
            Phase = phase,
            PhaseEndsAt = deadline ?? now.AddMinutes(5),
            SettingsVersionId = settings.Id,
            SettingsJson = settings.ValuesJson,
            StateVersion = 1,
            CreatedAt = now
        };

        db.Users.AddRange(detective1, detective2, innocent1, innocent2, innocent3, criminal);
        db.Rooms.Add(room);
        db.SettingsVersions.Add(settings);
        db.Games.Add(game);
        db.GamePlayers.Add(Player(game.Id, detective1.Id, GameRole.Detective, null));
        if (detectiveCount > 1)
            db.GamePlayers.Add(Player(game.Id, detective2.Id, GameRole.Detective, null));
        db.GamePlayers.Add(Player(game.Id, innocent1.Id, GameRole.Innocent, "curator"));
        db.GamePlayers.Add(Player(game.Id, innocent2.Id, GameRole.Innocent, "technician"));
        db.GamePlayers.Add(Player(game.Id, innocent3.Id, GameRole.Innocent, "guide"));
        db.GamePlayers.Add(Player(game.Id, criminal.Id, GameRole.Criminal, "archivist"));

        db.GameCases.Add(new GameCase
        {
            GameId = game.Id,
            CaseVariantId = null,
            Source = CaseSource.AI,
            PayloadJson = CaseJson,
            SnapshotHash = new string('a', 64)
        });
        db.GameClues.Add(new GameClue
        {
            Id = Guid.NewGuid(),
            GameId = game.Id,
            ClueKey = "sealed-key",
            Round = 1,
            Audience = ClueAudience.Public,
            CharacterKey = null,
            Body = "The key seal is intact.",
            ReleasedAt = null
        });

        await db.SaveChangesAsync();

        return new SeededGame(
            game.Id,
            room.Id,
            settings.Id,
            detective1.Id,
            detectiveCount > 1 ? detective2.Id : null,
            criminal.Id,
            innocent1.Id,
            innocent2.Id,
            innocent3.Id);
    }

    public static GamePlayer Player(Guid gameId, string userId, GameRole role, string? characterKey) => new()
    {
        GameId = gameId,
        UserId = userId,
        Role = role,
        CharacterKey = characterKey,
        PrivateScript = role == GameRole.Detective ? string.Empty : "script",
        IsActive = true
    };

    public static AppUser NewUser(string name, DateTime now) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserName = name + "-" + Guid.NewGuid().ToString("N"),
        Email = name + "-" + Guid.NewGuid().ToString("N") + "@example.test",
        DisplayName = name,
        AvatarSeed = name,
        CreatedAt = now
    };
}
