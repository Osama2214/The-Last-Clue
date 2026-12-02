using LastClue.Application.Admin;
using LastClue.Application.Exceptions;
using LastClue.Application.Progress;
using LastClue.Application.Settings;

namespace LastClue.Application.Tests;

/// <summary>P2-T4 — the week definition, paging bounds and the audit detail whitelist.</summary>
public sealed class ProgressRulesTests
{
    [Fact]
    public void Sunday_last_second_belongs_to_the_week_that_started_the_monday_before()
    {
        var (start, end) = LeaderboardWeek.For(new DateTime(2026, 12, 6, 23, 59, 59, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
    }

    [Fact]
    public void Monday_midnight_starts_a_new_week()
    {
        var (start, end) = LeaderboardWeek.For(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc), end);
    }

    [Theory]
    [InlineData(null, null, 1, Paging.DefaultPageSize)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 500, 1, Paging.MaxPageSize)]
    [InlineData(4, 10, 4, 10)]
    public void Paging_is_clamped(int? page, int? size, int expectedPage, int expectedSize)
    {
        Assert.Equal((expectedPage, expectedSize), Paging.Normalize(page, size));
    }

    [Fact]
    public void Audit_details_accept_ids_numbers_and_flags()
    {
        var id = Guid.NewGuid();
        var json = AuditDetails.Empty.With("versionNo", 3).With("blocked", true).With("templateId", id)
            .With("caseKey", "harbor-log").ToJson();

        Assert.Contains("\"versionNo\":3", json);
        Assert.Contains("\"blocked\":true", json);
        Assert.Contains(id.ToString(), json);
        Assert.Contains("\"caseKey\":\"harbor-log\"", json);
    }

    [Theory]
    [InlineData("payload")]
    [InlineData("script")]
    [InlineData("solution")]
    [InlineData("password")]
    public void Audit_details_reject_keys_outside_the_whitelist(string key)
    {
        Assert.Throws<ArgumentException>(() => AuditDetails.Empty.With(key, "x"));
    }

    [Theory]
    [InlineData("Lina used the hinge pin")]
    [InlineData("{\"solution\":\"x\"}")]
    public void Audit_details_reject_free_text_values(string value)
    {
        Assert.Throws<ArgumentException>(() => AuditDetails.Empty.With("caseKey", value));
    }

    [Theory]
    [InlineData("Nadia Karim", "NK")]
    [InlineData("  lina  ", "L")]
    [InlineData("", "")]
    public void Initials_match_the_avatar_partial(string name, string expected)
    {
        Assert.Equal(expected, Initials.From(name));
    }

    [Fact]
    public void Settings_errors_name_every_field_that_broke_a_rule()
    {
        var json = SettingsDefaults.Json
            .Replace("\"briefing\": 30", "\"briefing\": 0", StringComparison.Ordinal)
            .Replace("\"question\": 300", "\"question\": 301", StringComparison.Ordinal)
            .Replace("\"minPoints\": 150", "\"minPoints\": 40", StringComparison.Ordinal)
            .Replace("\"code\": \"first-detective-win\"", "\"code\": \"first-case\"", StringComparison.Ordinal);

        var error = Assert.Throws<ValidationException>(() => SettingsValidator.Parse(json));

        Assert.NotNull(error.Fields);
        Assert.Equal("Phase durations must be positive.", error.Fields["phaseSeconds.briefing"]);
        Assert.Equal("Must be between 1 and 300.", error.Fields["textLimits.question"]);
        Assert.Equal("Rank thresholds must be strictly ascending.", error.Fields["ranks[2].minPoints"]);
        Assert.Equal("Codes must be unique.", error.Fields["achievements[1].code"]);
        Assert.Equal(4, error.Fields.Count);
    }

    [Fact]
    public void A_wrong_type_is_reported_at_its_json_path()
    {
        var json = SettingsDefaults.Json.Replace("\"accusation\": 45", "\"accusation\": \"soon\"", StringComparison.Ordinal);

        var error = Assert.Throws<ValidationException>(() => SettingsValidator.Parse(json));

        Assert.NotNull(error.Fields);
        Assert.True(error.Fields.ContainsKey("phaseSeconds.accusation"));
    }

    [Fact]
    public void The_default_settings_are_valid()
    {
        Assert.Empty(SettingsValidator.Validate(SettingsValidator.Parse(SettingsDefaults.Json)));
    }
}
