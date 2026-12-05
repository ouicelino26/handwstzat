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

    // ── Task 10 fix: adapter Count == 1 invariant ────────────────────────────

    [Fact]
    public void FilterState_Season_AdapterReturnsNullWhenMultipleSeasons()
    {
        // Regression guard for the Count > 0 → Count == 1 fix.
        // If Count > 0 were used, state.Season would silently return "2024-2025"
        // the moment a second season entered the list, breaking Task 13 multi-select.
        var state = new DashboardFilterState { Seasons = ["2024-2025", "2025-2026"] };
        Assert.Null(state.Season);

        // Symmetric: Day adapter must behave identically.
        state.Days = ["J1", "J2"];
        Assert.Null(state.Day);
    }

    [Fact]
    public void Snapshot_CompetitionNamesCountMatchesIdsCount_TwoElements()
    {
        // Guard for the PublishGlobalScope Select-over-all-ids fix.
        // A publisher that narrows to ids[0] only would produce Count(ids)=2, Count(names)=1.
        // This test verifies the round-trip through ExportScopeState preserves the invariant.
        var snapshot = new AnalysisScopeSnapshot(
            [1, 2], ["LBE", "D2F"],
            [5, 6], ["ALBI", "METZ"],
            [], [], [], []);
        var export = ExportScopeState.FromSnapshot(snapshot);

        Assert.Equal(export.CompetitionIds.Count, export.CompetitionNames.Count);
        Assert.Equal(export.TeamIds.Count,        export.TeamNames.Count);
        Assert.Equal(2, export.CompetitionIds.Count);
        Assert.Equal(2, export.TeamIds.Count);
    }

    // ── Task 11: MatchFilterCatalog multi-select overloads ───────────────────

    [Fact]
    public void ApplyScope_TwoSeasons_ReturnsUnion()
    {
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2024-2025", Day = "J1", Date = new DateTime(2025, 1, 10) },
            new() { MatchId = 2, Season = "2024-2025", Day = "J2", Date = new DateTime(2025, 2, 10) },
            new() { MatchId = 3, Season = "2025-2026", Day = "J1", Date = new DateTime(2026, 1, 15) },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, ["2024-2025", "2025-2026"], [], []);

        Assert.Equal(3, result.Matches.Count);
        Assert.Equal(0, result.ExcludedUndatedCount);
    }

    [Fact]
    public void ApplyScope_Months_FiltersAndCountsUndated()
    {
        // Match 1: Jan 2026 → kept when "2026-01" selected
        // Match 2: Feb 2026 → excluded by month filter
        // Match 3: no date → excluded when any month selected, counted in ExcludedUndatedCount
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Day = "J1", Date = new DateTime(2026, 1, 15) },
            new() { MatchId = 2, Season = "2025-2026", Day = "J2", Date = new DateTime(2026, 2, 10) },
            new() { MatchId = 3, Season = "2025-2026", Day = "J3", Date = null },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, ["2025-2026"], [], ["2026-01"]);

        var kept = Assert.Single(result.Matches);
        Assert.Equal(1, kept.MatchId);
        Assert.Equal(1, result.ExcludedUndatedCount);
    }

    [Fact]
    public void ApplyScope_NoSelection_ReturnsEverythingAndCountsNothing()
    {
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Date = new DateTime(2026, 1, 15) },
            new() { MatchId = 2, Season = "2025-2026", Date = null },
            new() { MatchId = 3, Season = "2024-2025", Date = new DateTime(2025, 3, 20) },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, [], [], []);

        Assert.Equal(3, result.Matches.Count);
        Assert.Equal(0, result.ExcludedUndatedCount);
    }

    [Fact]
    public void GetMonths_ConstrainedByMultipleSeasons()
    {
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2024-2025", Date = new DateTime(2025, 1, 10) },
            new() { MatchId = 2, Season = "2025-2026", Date = new DateTime(2026, 1, 15) },
            // This match belongs to a third season and must NOT appear
            new() { MatchId = 3, Season = "2023-2024", Date = new DateTime(2024, 5, 10) },
        };

        var months = MatchFilterCatalog.GetMonths(matches, (IReadOnlyList<string>)["2024-2025", "2025-2026"]);

        var keys = months.Select(m => m.Key).ToList();
        Assert.Contains("2025-01", keys);
        Assert.Contains("2026-01", keys);
        Assert.DoesNotContain("2024-05", keys);
    }

    [Fact]
    public void PruneToAvailable_DropsSelectionsOutsideScope()
    {
        // "2026-05" is not in the available set, so it must be dropped
        var result = MatchFilterCatalog.PruneToAvailable(["2026-01", "2026-05"], ["2026-01"]);

        Assert.Equal(["2026-01"], result);
    }

    [Fact]
    public void PruneToAvailable_EmptyResultMeansNoConstraint()
    {
        // Nothing selected survives → empty list (empty = unconstrained, not empty screen)
        var result = MatchFilterCatalog.PruneToAvailable(["2026-05"], ["2026-01"]);

        Assert.Empty(result);
    }
}
