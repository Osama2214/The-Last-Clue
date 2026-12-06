namespace LastClue.Application.Settings;

public static class SettingsDefaults
{
    public const string Json = """
        {
          "phaseSeconds": {
            "briefing": 30,
            "statements": 90,
            "questioning": 120,
            "clueRelease": 30,
            "accusation": 45
          },
          "textLimits": {
            "statement": 1000,
            "question": 300,
            "answer": 1000
          },
          "scoring": {
            "detectiveCatch": 10,
            "detectiveEarlyCatchBonus": 5,
            "criminalCaught": -5,
            "activeInnocentOnCatch": 3,
            "detectiveWrongArrest": -8,
            "criminalWrongArrest": 10,
            "arrestedInnocent": -5,
            "detectiveCriminalEscapes": -5,
            "criminalEscapes": 15
          },
          "ranks": [
            {
              "code": "trainee",
              "name": "Trainee",
              "minPoints": 0
            },
            {
              "code": "investigator",
              "name": "Investigator",
              "minPoints": 50
            },
            {
              "code": "senior-investigator",
              "name": "Senior Investigator",
              "minPoints": 150
            },
            {
              "code": "expert",
              "name": "Expert",
              "minPoints": 300
            }
          ],
          "achievements": [
            {
              "code": "first-case",
              "name": "First Case",
              "criteria": {
                "metric": "completedGames",
                "minimum": 1
              }
            },
            {
              "code": "first-detective-win",
              "name": "First Detective Win",
              "criteria": {
                "metric": "detectiveWins",
                "minimum": 1
              }
            },
            {
              "code": "first-criminal-win",
              "name": "First Criminal Win",
              "criteria": {
                "metric": "criminalWins",
                "minimum": 1
              }
            },
            {
              "code": "seasoned-detective",
              "name": "Seasoned Detective",
              "criteria": {
                "metric": "completedGames",
                "minimum": 10
              }
            },
            {
              "code": "veteran",
              "name": "Veteran",
              "criteria": {
                "metric": "completedGames",
                "minimum": 50
              }
            },
            {
              "code": "hawk-eye",
              "name": "Hawk Eye",
              "criteria": {
                "metric": "detectiveWins",
                "minimum": 5
              }
            },
            {
              "code": "chief-detective",
              "name": "Chief Detective",
              "criteria": {
                "metric": "detectiveWins",
                "minimum": 20
              }
            },
            {
              "code": "the-fox",
              "name": "The Fox",
              "criteria": {
                "metric": "criminalWins",
                "minimum": 3
              }
            },
            {
              "code": "mastermind",
              "name": "Mastermind",
              "criteria": {
                "metric": "criminalWins",
                "minimum": 10
              }
            },
            {
              "code": "steadfast-innocent",
              "name": "Steadfast Innocent",
              "criteria": {
                "metric": "innocentWins",
                "minimum": 1
              }
            },
            {
              "code": "first-strike",
              "name": "First Strike",
              "criteria": {
                "metric": "quickCatches",
                "minimum": 1
              }
            },
            {
              "code": "the-escapee",
              "name": "The Escapee",
              "criteria": {
                "metric": "narrowEscapes",
                "minimum": 1
              }
            },
            {
              "code": "point-collector",
              "name": "Point Collector",
              "criteria": {
                "metric": "totalPoints",
                "minimum": 500
              }
            },
            {
              "code": "point-hoarder",
              "name": "Point Hoarder",
              "criteria": {
                "metric": "totalPoints",
                "minimum": 1000
              }
            },
            {
              "code": "hot-streak",
              "name": "Hot Streak",
              "criteria": {
                "metric": "winStreak",
                "minimum": 3
              }
            },
            {
              "code": "all-rounder",
              "name": "All-Rounder",
              "criteria": {
                "metric": "rolesWon",
                "minimum": 3
              }
            },
            {
              "code": "in-the-dark",
              "name": "In the Dark",
              "criteria": {
                "metric": "blackoutWins",
                "minimum": 1
              }
            },
            {
              "code": "whisper-campaign",
              "name": "Whisper Campaign",
              "criteria": {
                "metric": "tipWins",
                "minimum": 1
              }
            },
            {
              "code": "lie-detector",
              "name": "Lie Detector",
              "criteria": {
                "metric": "contradictionsFound",
                "minimum": 3
              }
            },
            {
              "code": "hidden-talent",
              "name": "Hidden Talent",
              "criteria": {
                "metric": "abilityWins",
                "minimum": 1
              }
            }
          ]
        }
        """;
}
