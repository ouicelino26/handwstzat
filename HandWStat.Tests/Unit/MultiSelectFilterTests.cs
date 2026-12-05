using HandWStat.Models.Contracts;
using HandWStat.Services.Api;

namespace HandWStat.Tests.Unit;

public class MultiSelectFilterTests
{
    // ── FromStatsOptions: plural parameters ──────────────────────────────────

    [Fact]
    public void FromStatsOptions_EmitsPluralCsvParameters()
    {
        var options = new StatsQueryOptionsDto
        {
            TeamIds    = [5, 7],
            Seasons    = ["2024-2025", "2025-2026"],
        };

        var url = ApiQueryBuilder.FromStatsOptions(options).BuildRelativePath("/stats");

        Assert.Contains("teamIds=5%2C7",                    url);
        Assert.Contains("seasons=2024-2025%2C2025-2026",    url);
    }

    [Fact]
    public void FromStatsOptions_OmitsEmptyPluralParameters()
    {
        var options = new StatsQueryOptionsDto(); // all six lists default to []

        var url = ApiQueryBuilder.FromStatsOptions(options).BuildRelativePath("/stats");

        Assert.DoesNotContain("competitionIds", url);
        Assert.DoesNotContain("teamIds",        url);
        Assert.DoesNotContain("positionIds",    url);
        Assert.DoesNotContain("seasons",        url);
        Assert.DoesNotContain("days",           url);
        Assert.DoesNotContain("months",         url);
    }

    [Fact]
    public void FromStatsOptions_StillEmitsScalarsForBackwardCompatibility()
    {
        var options = new StatsQueryOptionsDto
        {
            TeamId = 5,
        };

        var url = ApiQueryBuilder.FromStatsOptions(options).BuildRelativePath("/stats");

        Assert.Contains("teamId=5", url);
    }

    // ── AddCsv(string) overload ───────────────────────────────────────────────

    [Fact]
    public void AddCsv_String_IgnoresBlankAndDeduplicates()
    {
        // " A " trims to "A"; "" is blank; "a" dedupes against "A" (case-insensitive);
        // null is treated as blank — the surviving distinct value is "A".
        var builder = new ApiQueryBuilder();
        builder.AddCsv("x", new List<string?> { " A ", "", "a", null });
        var url = builder.BuildRelativePath("/p");

        Assert.Contains("x=A", url);
        // Verify only one occurrence of the value
        var count = url.Split('A').Length - 1;
        Assert.True(count == 1, $"Expected exactly one 'A' in '{url}'");
    }

    [Fact]
    public void AddCsv_String_OmitsParameterWhenNothingSurvives()
    {
        var builder = new ApiQueryBuilder();
        builder.AddCsv("seasons", new List<string?> { "", null, "   " });
        var url = builder.BuildRelativePath("/p");

        Assert.Equal("/p", url);
    }
}
