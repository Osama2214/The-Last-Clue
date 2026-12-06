using System.Text.Json;
using LastClue.Application.Domain;
using LastClue.Application.GameState;
using LastClue.Application.Interfaces;

namespace LastClue.Application.Tests;

public sealed class GameStateDtoTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly DateTime Now = new(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Public_view_never_carries_private_fields()
    {
        var json = Serialize(new StateViewBuilder().BuildPublic(Data(), Now));

        Assert.Contains("\"publicPlayers\":", json);
        Assert.Contains("\"isDetective\":true", json);
        Assert.DoesNotContain("\"isCriminal\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"criminalKey\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"script\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Detective_view_has_only_detective_clues()
    {
        var data = Data();
        var json = Serialize(new StateViewBuilder().BuildDetective(data, data.Game.Players.First(p => p.Role == GameRole.Detective), Now));

        Assert.Contains("\"role\":\"Detective\"", json);
        Assert.Contains("\"key\":\"detective-clue\"", json);
        Assert.DoesNotContain("\"key\":\"curator-clue\"", json);
        Assert.DoesNotContain("\"key\":\"criminal-clue\"", json);
        Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"script\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Suspect_view_has_own_script_and_own_clues_only()
    {
        var data = Data();
        var viewer = data.Game.Players.First(p => p.CharacterKey == "curator");
        var json = Serialize(new StateViewBuilder().BuildSuspect(data, viewer, Now));

        Assert.Contains("\"script\":\"innocent script\"", json);
        Assert.Contains("\"key\":\"curator-clue\"", json);
        Assert.Contains("\"key\":\"public-clue\"", json);
        Assert.DoesNotContain("\"key\":\"detective-clue\"", json);
        Assert.DoesNotContain("\"key\":\"criminal-clue\"", json);
        Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"criminalKey\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"isCriminal\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Criminal_view_may_include_its_own_truth()
    {
        var data = Data();
        var viewer = data.Game.Players.First(p => p.Role == GameRole.Criminal);
        var json = Serialize(new StateViewBuilder().BuildCriminal(data, viewer, Now));

        Assert.Contains("\"script\":\"criminal script\"", json);
        // Character names in the solution are swapped for player names, so match the rest of it.
        Assert.Matches("\"solution\":\"[^\"]* used the loose hinge pin to open the case.\"", json);
        Assert.Contains("\"key\":\"criminal-clue\"", json);
        Assert.DoesNotContain("\"key\":\"curator-clue\"", json);
        Assert.DoesNotContain("\"criminalKey\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"isCriminal\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Spectator_view_has_public_board_and_no_solution()
    {
        var data = Data();
        var viewer = data.Game.Players.First(p => p.IsArrested);
        var json = Serialize(new StateViewBuilder().BuildSpectator(data, viewer, Now));

        Assert.Contains("\"isRevealedInnocent\":true", json);
        Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"criminalKey\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"isCriminal\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Admin_view_has_no_scripts_or_solution()
    {
        var json = Serialize(new StateViewBuilder().BuildAdmin(Data(), Now));

        Assert.Contains("\"playerCount\":4", json);
        Assert.Contains("\"caseSource\":\"Fallback\"", json);
        Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"script\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"criminalKey\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"isCriminal\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Arrested_player_keeps_only_their_own_script_and_clues()
    {
        var data = Data();
        var viewer = data.Game.Players.First(p => p.IsArrested);
        var ownClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = data.Game.Id, ClueKey = "technician-clue", Round = 1,
            Audience = ClueAudience.Character, CharacterKey = "technician", Body = "technician body", ReleasedAt = Now
        };
        data.Game.Clues.Add(ownClue);
        data = data with
        {
            Recipients = data.Recipients
                .Append(new ClueRecipient { GameId = data.Game.Id, ClueId = ownClue.Id, UserId = viewer.UserId, AvailableAt = Now })
                .ToArray()
        };

        var json = Serialize(new StateViewBuilder().BuildSpectator(data, viewer, Now));

        Assert.Contains("\"script\":\"tech script\"", json);
        Assert.Contains("\"key\":\"technician-clue\"", json);
        Assert.Contains("\"key\":\"public-clue\"", json);
        Assert.DoesNotContain("\"key\":\"detective-clue\"", json);
        Assert.DoesNotContain("\"key\":\"curator-clue\"", json);
        Assert.DoesNotContain("\"key\":\"criminal-clue\"", json);
        Assert.DoesNotContain("innocent script", json);
        Assert.DoesNotContain("criminal script", json);
        Assert.DoesNotContain("\"solution\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inactive_spectator_has_no_private_view()
    {
        var data = Data();
        var viewer = data.Game.Players.First(p => p.UserId == "user-3");
        viewer.IsActive = false;

        var json = Serialize(new StateViewBuilder().BuildSpectator(data, viewer, Now));

        Assert.Contains("\"myPrivateView\":null", json);
        Assert.DoesNotContain("\"key\":\"curator-clue\"", json);
        Assert.DoesNotContain("innocent script", json);
    }

    [Fact]
    public void A_released_private_clue_without_a_recipient_row_is_hidden()
    {
        var data = Data();
        var withoutRecipients = data with { Recipients = Array.Empty<ClueRecipient>() };
        var viewer = data.Game.Players.First(p => p.CharacterKey == "curator");
        var json = Serialize(new StateViewBuilder().BuildSuspect(withoutRecipients, viewer, Now));

        Assert.DoesNotContain("\"key\":\"curator-clue\"", json);
        Assert.Contains("\"key\":\"public-clue\"", json);
    }

    [Fact]
    public void A_question_is_marked_unanswered_after_its_questioning_phase_ends()
    {
        var data = Data();
        data.Game.Round = 2;
        data.Game.Phase = Phase.ClueRelease;
        data.Game.Questions.Add(new Question
        {
            Id = Guid.NewGuid(),
            GameId = data.Game.Id,
            Round = 2,
            DetectiveId = "user-1",
            TargetId = "user-3",
            Slot = 1,
            Text = "Where were you?",
            AnswerText = null,
            AskedAt = Now
        });

        var json = Serialize(new StateViewBuilder().BuildPublic(data, Now));

        Assert.Contains("\"isUnanswered\":true", json);
    }

    private static GameStateData Data()
    {
        var game = new Game
        {
            Id = Guid.NewGuid(),
            RoomId = Guid.NewGuid(),
            Number = 1,
            Round = 2,
            Phase = Phase.Questioning,
            PhaseEndsAt = Now.AddMinutes(2),
            SettingsVersionId = Guid.NewGuid(),
            SettingsJson = "{}",
            StateVersion = 7,
            CreatedAt = Now.AddMinutes(-5),
            Status = GameStatus.Active
        };

        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "user-1", Role = GameRole.Detective,
            CharacterKey = null, PrivateScript = string.Empty, IsActive = true
        });
        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "user-2", Role = GameRole.Criminal,
            CharacterKey = "archivist", PrivateScript = "criminal script", IsActive = true
        });
        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "user-3", Role = GameRole.Innocent,
            CharacterKey = "curator", PrivateScript = "innocent script", IsActive = true
        });
        game.Players.Add(new GamePlayer
        {
            GameId = game.Id, UserId = "user-4", Role = GameRole.Innocent,
            CharacterKey = "technician", PrivateScript = "tech script", IsActive = true, IsArrested = true
        });

        game.Arrests.Add(new Arrest
        {
            GameId = game.Id, Round = 1, TargetId = "user-4", IsCriminal = false, ArrestedAt = Now
        });

        var publicClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.Id, ClueKey = "public-clue", Round = 1,
            Audience = ClueAudience.Public, CharacterKey = null, Body = "public body", ReleasedAt = Now
        };
        var detectiveClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.Id, ClueKey = "detective-clue", Round = 2,
            Audience = ClueAudience.Detectives, CharacterKey = null, Body = "detective body", ReleasedAt = Now
        };
        var curatorClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.Id, ClueKey = "curator-clue", Round = 2,
            Audience = ClueAudience.Character, CharacterKey = "curator", Body = "curator body", ReleasedAt = Now
        };
        var criminalClue = new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.Id, ClueKey = "criminal-clue", Round = 1,
            Audience = ClueAudience.Character, CharacterKey = "archivist", Body = "criminal body", ReleasedAt = Now
        };
        game.Clues.Add(publicClue);
        game.Clues.Add(detectiveClue);
        game.Clues.Add(curatorClue);
        game.Clues.Add(criminalClue);
        game.Clues.Add(new GameClue
        {
            Id = Guid.NewGuid(), GameId = game.Id, ClueKey = "future-clue", Round = 3,
            Audience = ClueAudience.Public, CharacterKey = null, Body = "future body", ReleasedAt = null
        });

        var gameCase = new GameCase
        {
            GameId = game.Id,
            CaseVariantId = Guid.NewGuid(),
            Source = CaseSource.Fallback,
            PayloadJson = SampleCase(),
            SnapshotHash = new string('a', 64)
        };

        var users = new[]
        {
            new UserSummary("user-1", "Detective One", "seed-1", false),
            new UserSummary("user-2", "Criminal Two", "seed-2", false),
            new UserSummary("user-3", "Curator Three", "seed-3", false),
            new UserSummary("user-4", "Technician Four", "seed-4", false)
        };

        var recipients = new[]
        {
            new ClueRecipient { GameId = game.Id, ClueId = detectiveClue.Id, UserId = "user-1", AvailableAt = Now },
            new ClueRecipient { GameId = game.Id, ClueId = curatorClue.Id, UserId = "user-3", AvailableAt = Now },
            new ClueRecipient { GameId = game.Id, ClueId = criminalClue.Id, UserId = "user-2", AvailableAt = Now }
        };

        return new GameStateData(game, gameCase, "en", users, recipients);
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    private static string SampleCase() => """
        {
          "language": "en",
          "playerCount": 4,
          "briefing": "Briefing",
          "characters": [
            { "key": "curator", "name": "Nadia", "roleDescription": "Curator" },
            { "key": "technician", "name": "Karim", "roleDescription": "Technician" },
            { "key": "archivist", "name": "Lina", "roleDescription": "Archivist" }
          ],
          "criminalKey": "archivist",
          "scripts": {
            "curator": "Curator script",
            "technician": "Technician script",
            "archivist": "Criminal script"
          },
          "timeline": [{ "time": "08:35", "event": "Event" }],
          "solution": "Lina used the loose hinge pin to open the case.",
          "clues": [
            { "key": "sealed-key", "round": 1, "audience": "Public", "body": "Clue" }
          ]
        }
        """;
}