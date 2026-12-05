using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Services;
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
        // " A " trims to "A"; "" is blank; "a" dedupes against "A" (case-insensitive).
        // The surviving distinct value is "A", so the whole URL is exactly "/p?x=A".
        var builder = new ApiQueryBuilder();
        builder.AddCsv("x", new List<string> { " A ", "", "a" });
        var url = builder.BuildRelativePath("/p");

        Assert.Equal("/p?x=A", url);
    }

    // ── Task 10: shared scope snapshot and filter-state carry lists ─────────────

    [Fact]
    public void Snapshot_HasValue_TrueWhenAnyDimensionHasOneValue()
    {
        var snap = new AnalysisScopeSnapshot([], [], [], [], [], ["2025-2026"], [], []);
        Assert.True(snap.HasValue);
    }

    [Fact]
    public void Snapshot_Empty_HasNoValue()
    {
        Assert.False(AnalysisScopeSnapshot.Empty.HasValue);
    }

    [Fact]
    public void FilterState_ToStatsQueryOptions_CarriesEveryPluralDimension()
    {
        var state = new DashboardFilterState
        {
            CompetitionIds = [1],
            TeamIds       = [5, 7],
            PositionIds   = [3],
            Seasons       = ["2024-2025", "2025-2026"],
            Days          = ["J18"],
            Months        = ["01", "02"],
        };
        var options = state.ToStatsQueryOptions();
        Assert.Equal(new List<int> { 1 },            options.CompetitionIds);
        Assert.Equal(new List<int> { 5, 7 },         options.TeamIds);
        Assert.Equal(new List<int> { 3 },            options.PositionIds);
        Assert.Equal(new List<string> { "2024-2025", "2025-2026" }, options.Seasons);
        Assert.Equal(new List<string> { "J18" },     options.Days);
        Assert.Equal(new List<string> { "01", "02" }, options.Months);
    }

    [Fact]
    public void ExportScope_ToDisplayLine_JoinsUpToThreeThenAbbreviates()
    {
        // 2 teams → joined by ", "
        var two = ExportScopeState.FromSnapshot(new AnalysisScopeSnapshot(
            [], [], [1, 2], ["ALBI", "METZ"], [], [], [], []));
        Assert.Contains("ALBI, METZ", two.ToDisplayLine());

        // 4 teams → abbreviated
        var four = ExportScopeState.FromSnapshot(new AnalysisScopeSnapshot(
            [], [], [1, 2, 3, 4], ["A", "B", "C", "D"], [], [], [], []));
        Assert.Contains("4 équipes", four.ToDisplayLine());
    }

    [Fact]
    public void AddCsv_String_OmitsParameterWhenNothingSurvives()
    {
        var builder = new ApiQueryBuilder();
        builder.AddCsv("seasons", new List<string> { "", "   " });
        var url = builder.BuildRelativePath("/p");

        Assert.Equal("/p", url);
    }
}
