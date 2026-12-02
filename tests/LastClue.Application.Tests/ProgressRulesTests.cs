using LastClue.Application.Admin;
using LastClue.Application.Progress;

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
}
