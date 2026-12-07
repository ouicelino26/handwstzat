using Bunit;
using HandWStat.Components.Shared;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Services;
using HandWStat.Services.Api;
using Microsoft.AspNetCore.Components;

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

    // ── Task 13a: the filter state narrows nothing on its way to the API ─────

    [Fact]
    public void FilterState_ToStatsQueryOptions_CarriesEveryValueOfEveryDimension()
    {
        // Replaces the Task 10 single-select adapter guard: those adapters are gone, so
        // the invariant that matters now is that nothing is dropped between the chips and
        // the query. A state that kept only the first value — or only a lone value — would
        // send one season where two were checked and quietly halve the reported totals.
        var state = new DashboardFilterState
        {
            CompetitionIds = [1, 2],
            TeamIds        = [5, 6, 7],
            PositionIds    = [3, 4],
            Seasons        = ["2024-2025", "2025-2026"],
            Days           = ["J1", "J2"],
            Months         = ["2026-01", "2026-02"],
        };

        var options = state.ToStatsQueryOptions();

        Assert.Equal([1, 2], options.CompetitionIds);
        Assert.Equal([5, 6, 7], options.TeamIds);
        Assert.Equal([3, 4], options.PositionIds);
        Assert.Equal(["2024-2025", "2025-2026"], options.Seasons);
        Assert.Equal(["J1", "J2"], options.Days);
        Assert.Equal(["2026-01", "2026-02"], options.Months);

        // A multi-value dimension has no scalar form, so the scalar shorthand leaves it
        // unset rather than picking one of the values.
        Assert.Null(options.CompetitionId);
        Assert.Null(options.TeamId);
        Assert.Null(options.PositionId);
        Assert.Null(options.Season);
        Assert.Null(options.Day);
        Assert.Null(options.From);
        Assert.Null(options.To);
    }

    [Fact]
    public void FilterState_ToStatsQueryOptions_SingleValuesAlsoTravelInScalarForm()
    {
        // The scalar form is a safety net for any surface still reached by an older path,
        // and for api/Players/{id}/matches and api/Matches, which carry no month dimension
        // at all and tell callers to use from/to instead. Without the shorthand a
        // one-month dashboard would send months=X and the player match list would answer
        // over every month, next to counters that answered over one.
        var state = new DashboardFilterState
        {
            CompetitionIds = [1],
            TeamIds        = [5],
            Seasons        = ["2025-2026"],
            Days           = ["J3"],
            Months         = ["2026-01"],
        };

        var options = state.ToStatsQueryOptions();

        Assert.Equal(1, options.CompetitionId);
        Assert.Equal(5, options.TeamId);
        Assert.Equal("2025-2026", options.Season);
        Assert.Equal("J3", options.Day);

        // The month window closes on the first of the next month, not the last instant of
        // this one, and it is deliberate: the server truncates the bound to its date and
        // compares match.Date <= to.Date, so closing on 31 January 23:59:59.9999999 would
        // truncate to the 31st at 00:00 and drop every real kickoff that day. The cost is
        // that a match timed at exactly 00:00 on 1 February is also included — wrong for
        // one instant rather than wrong for one evening a month. Do not "tighten" this
        // without removing the truncation server-side first.
        Assert.Equal(new DateTime(2026, 1, 1), options.From);
        Assert.Equal(new DateTime(2026, 2, 1), options.To);

        // The plural fields are untouched, so the 25 endpoints that read them still see
        // the selection as a list.
        Assert.Equal([1], options.CompetitionIds);
        Assert.Equal(["2025-2026"], options.Seasons);
        Assert.Equal(["2026-01"], options.Months);
    }

    [Fact]
    public void WithScalarShorthand_LeavesAnExplicitScalarAloneAndIgnoresMalformedMonths()
    {
        // An explicitly set scalar wins: the shorthand only fills what is missing.
        var explicitScalar = new StatsQueryOptionsDto { Season = "2024-2025", Seasons = ["2025-2026"] }
            .WithScalarShorthand();
        Assert.Equal("2024-2025", explicitScalar.Season);

        // A month key that cannot be read yields no window rather than a wrong one.
        var malformed = new StatsQueryOptionsDto { Months = ["2026-13"] }.WithScalarShorthand();
        Assert.Null(malformed.From);
        Assert.Null(malformed.To);

        var notAMonth = new StatsQueryOptionsDto { Months = ["janvier"] }.WithScalarShorthand();
        Assert.Null(notAMonth.From);
        Assert.Null(notAMonth.To);
    }

    [Fact]
    public void WithScalarShorthand_CarriesTheCompareRequestScopeToTheScalarEndpoint()
    {
        // api/Stats/compare rebuilds its options from the request's scalar fields and
        // ignores the plural ones, so a plural-only request would compare over everything.
        var request = new ComparePlayersRequestDto
        {
            PlayerIds      = [1, 2],
            CompetitionIds = [4],
            TeamIds        = [9],
            PositionIds    = [3],
            Seasons        = ["2025-2026"],
            Days           = ["J7"],
        }.WithScalarShorthand();

        Assert.Equal(4, request.CompetitionId);
        Assert.Equal(9, request.TeamId);
        Assert.Equal(3, request.PositionId);
        Assert.Equal("2025-2026", request.Season);
        Assert.Equal("J7", request.Day);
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
        Assert.Equal(0, result.ImplausibleDateCount);
    }

    [Fact]
    public void ApplyScope_Months_FiltersAndCountsImplausible()
    {
        // Match 1: Jan 2026, season 2025-2026 → kept and plausible (year 2026 ∈ {2025, 2026})
        // Match 2: Feb 2026 → absent (not in "2026-01")
        // Match 3: no date → absent from month-filtered results (null date matches no month);
        //          not counted as implausible (null date is treated as plausible)
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Day = "J1", Date = new DateTime(2026, 1, 15) },
            new() { MatchId = 2, Season = "2025-2026", Day = "J2", Date = new DateTime(2026, 2, 10) },
            new() { MatchId = 3, Season = "2025-2026", Day = "J3", Date = null },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, ["2025-2026"], [], ["2026-01"]);

        var kept = Assert.Single(result.Matches);
        Assert.Equal(1, kept.MatchId);
        Assert.Equal(0, result.ImplausibleDateCount); // plausible date, no implausible match in results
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
        Assert.Equal(0, result.ImplausibleDateCount);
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

    // ── Task 13a: client-side narrowing and the undated indicator ────────────

    [Fact]
    public void FilterByTeams_KeepsMatchesOnEitherSideAndNothingElse()
    {
        // The pages fetch the whole match set to feed their filter cascades and narrow it
        // here; api/Matches does accept teamIds, so this is a choice, not a limitation.
        // A team can be home or away, and both must count.
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Team1Id = 5, Team2Id = 9 },  // 5 at home
            new() { MatchId = 2, Team1Id = 9, Team2Id = 7 },  // 7 away
            new() { MatchId = 3, Team1Id = 9, Team2Id = 8 },  // neither
            new() { MatchId = 4, Team1Id = null, Team2Id = null },
        };

        var result = MatchFilterCatalog.FilterByTeams(matches, [5, 7]);

        Assert.Equal([1, 2], result.Select(m => m.MatchId));
    }

    [Fact]
    public void FilterByTeams_EmptySelectionMeansNoConstraint()
    {
        var matches = new List<MatchListItemDto> { new() { MatchId = 1, Team1Id = 5 } };

        Assert.Single(MatchFilterCatalog.FilterByTeams(matches, []));
    }

    [Fact]
    public void FilterByCompetitions_KeepsSelectedAndDropsUnknownCompetition()
    {
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, CompetitionId = 2 },
            new() { MatchId = 2, CompetitionId = 3 },
            new() { MatchId = 3, CompetitionId = null },
        };

        var result = MatchFilterCatalog.FilterByCompetitions(matches, [2, 3]);

        Assert.Equal([1, 2], result.Select(m => m.MatchId));
        Assert.Equal(3, MatchFilterCatalog.FilterByCompetitions(matches, []).Count);
    }

    [Fact]
    public void DescribeImplausibleDates_SpeaksOnlyWhenAMonthIsSelectedAndImplausibleMatchesExist()
    {
        // The indicator exists so a reader meeting a month total larger than expected
        // can learn why. It must stay silent when there is nothing to explain.
        Assert.Null(MatchFilterCatalog.DescribeImplausibleDates(3, []));
        Assert.Null(MatchFilterCatalog.DescribeImplausibleDates(0, ["2026-01"]));

        // Singular agreement: "a" and "sa", not the plural "ont" / "leur".
        Assert.Equal("1 match a une date incohérente avec sa saison",
            MatchFilterCatalog.DescribeImplausibleDates(1, ["2026-01"]));
        Assert.Equal("3 matchs ont une date incohérente avec leur saison",
            MatchFilterCatalog.DescribeImplausibleDates(3, ["2026-01"]));
    }

    // ── Task 13a: the shared scope survives a page that lacks the dimension ──

    private static AnalysisScopeSnapshot FullScope() => new(
        [1], ["LBE"], [5], ["ALBI"], [3], ["2025-2026"], ["J4"], ["2026-01", "2026-02"]);

    [Fact]
    public void PublishOwned_PageWithoutMonths_PassesAnExistingMonthSelectionThrough()
    {
        // Players, Teams and PositionProfiles own the month dimension; Matches, Compare
        // and the dashboard have no month group. A page publishes the whole snapshot on
        // every scope change, so for a dimension it does not own it must forward what is
        // already there — otherwise a month selection is wiped the moment the reader
        // touches any filter on another page, with nothing on screen to explain it.
        //
        // The forwarding is PublishOwned's: the caller names only what it owns, so this
        // asserts the helper's behaviour rather than re-implementing it here.
        var service = new AnalysisScopeService();
        service.Update(FullScope());

        // A page without a month or position group changes the season.
        service.PublishOwned(
            competitions: ([1], ["LBE"]),
            teams:        ([5], ["ALBI"]),
            seasons:      ["2024-2025"],
            days:         []);

        Assert.Equal(["2026-01", "2026-02"], service.Current.Months);
        Assert.Equal([3], service.Current.PositionIds);
        Assert.Equal(["2024-2025"], service.Current.Seasons);
        Assert.Empty(service.Current.Days);
    }

    [Fact]
    public void WithOwned_OmittingEveryDimension_ChangesNothing()
    {
        var before = FullScope();

        var after = before.WithOwned();

        Assert.Equal(before.CompetitionIds, after.CompetitionIds);
        Assert.Equal(before.CompetitionNames, after.CompetitionNames);
        Assert.Equal(before.TeamIds, after.TeamIds);
        Assert.Equal(before.TeamNames, after.TeamNames);
        Assert.Equal(before.PositionIds, after.PositionIds);
        Assert.Equal(before.Seasons, after.Seasons);
        Assert.Equal(before.Days, after.Days);
        Assert.Equal(before.Months, after.Months);
    }

    [Fact]
    public void WithOwned_OwnedAndEmpty_ClearsThatDimensionOnly()
    {
        // Empty is not the same as omitted: an owning page with no chip selected means
        // "no constraint on this dimension", and that has to reach the shared scope.
        var after = FullScope().WithOwned(months: [], positionIds: []);

        Assert.Empty(after.Months);
        Assert.Empty(after.PositionIds);
        Assert.Equal(["2025-2026"], after.Seasons);
        Assert.Equal(["J4"], after.Days);
        Assert.Equal([1], after.CompetitionIds);
        Assert.Equal([5], after.TeamIds);
    }

    [Fact]
    public void WithOwned_IdsAndNamesTravelTogether()
    {
        var after = FullScope().WithOwned(
            competitions: ([7, 9], ["N1F", "Coupe"]),
            teams:        ([], []));

        Assert.Equal([7, 9], after.CompetitionIds);
        Assert.Equal(["N1F", "Coupe"], after.CompetitionNames);
        Assert.Empty(after.TeamIds);
        Assert.Empty(after.TeamNames);
    }

    [Fact]
    public void WithOwned_CopiesTheListsItIsGiven()
    {
        // The pages hold mutable lists and rebind them on every chip change; a snapshot
        // that aliased them would not be a snapshot.
        var seasons = new List<string> { "2024-2025" };

        var after = FullScope().WithOwned(seasons: seasons);
        seasons.Add("2023-2024");

        Assert.Equal(["2024-2025"], after.Seasons);
    }

    [Fact]
    public void PublishOwned_SubjectTeamPageChangingAnotherDimension_KeepsEveryTeam()
    {
        // Teams reports on one team, so its subject select can only hold one value. It
        // must not publish that value as the team dimension on every chip change, or
        // changing the season there would cut Metz + Brest down to Metz — the Teams half
        // of this is PublishGlobalScope leaving `teams` null.
        var service = new AnalysisScopeService();
        service.Update(new AnalysisScopeSnapshot(
            [], [], [5, 9], ["METZ", "BREST"], [], ["2025-2026"], [], []));

        service.PublishOwned(
            competitions: ([], []),
            positionIds:  [],
            seasons:      ["2024-2025"],
            days:         [],
            months:       []);

        Assert.Equal([5, 9], service.Current.TeamIds);
        Assert.Equal(["METZ", "BREST"], service.Current.TeamNames);
        Assert.Equal(["2024-2025"], service.Current.Seasons);
    }

    [Fact]
    public void PublishOwned_SubjectTeamPickedByTheReader_NarrowsToThatTeam()
    {
        // The other half: picking a team in the subject select is an act on the team
        // dimension, so it is published and the scope narrows — that one is intended.
        var service = new AnalysisScopeService();
        service.Update(new AnalysisScopeSnapshot(
            [], [], [5, 9], ["METZ", "BREST"], [], ["2025-2026"], [], []));

        service.PublishOwned(teams: ([9], ["BREST"]));

        Assert.Equal([9], service.Current.TeamIds);
        Assert.Equal(["BREST"], service.Current.TeamNames);
        Assert.Equal(["2025-2026"], service.Current.Seasons);
    }

    [Fact]
    public void PublishOwned_NotifiesSubscribers()
    {
        var service = new AnalysisScopeService();
        var notifications = 0;
        service.Changed += () => notifications++;

        service.PublishOwned(seasons: ["2025-2026"]);

        Assert.Equal(1, notifications);
        Assert.Equal(["2025-2026"], service.Current.Seasons);
    }

    [Fact]
    public void GlobalScope_PublishingEmptyForAnUnownedDimensionErasesIt()
    {
        // The failure PublishOwned prevents, pinned so the shape cannot come back: the
        // raw constructor forces a value for every dimension, and [] for one the page
        // does not own silently drops a selection made elsewhere.
        var service = new AnalysisScopeService();
        service.Update(FullScope());

        service.Update(new AnalysisScopeSnapshot(
            [1], ["LBE"], [5], ["ALBI"], [], ["2024-2025"], [], []));

        Assert.Empty(service.Current.Months);
        Assert.Empty(service.Current.PositionIds);
    }

    // ── ScopeChipOptions.NamesOf ─────────────────────────────────────────────

    [Fact]
    public void NamesOf_ResolvesLabelsInSelectionOrder()
    {
        IReadOnlyList<ChipOption<int>> options =
            [new(1, "LBE"), new(2, "N1F"), new(3, "Coupe")];

        // Selection order, not option order: the ribbon reads back what the user clicked.
        Assert.Equal(["Coupe", "LBE"], ScopeChipOptions.NamesOf([3, 1], options));
    }

    [Fact]
    public void NamesOf_UnknownId_FallsBackToHashId()
    {
        // A pruned option must not turn into a blank chip in the scope ribbon.
        IReadOnlyList<ChipOption<int>> options = [new(1, "LBE")];

        Assert.Equal(["LBE", "#42"], ScopeChipOptions.NamesOf([1, 42], options));
    }

    [Fact]
    public void NamesOf_EmptySelection_IsEmpty()
    {
        IReadOnlyList<ChipOption<int>> options = [new(1, "LBE")];

        Assert.Empty(ScopeChipOptions.NamesOf([], options));
    }

    [Fact]
    public void NamesOf_NoOptionsLoadedYet_StillNamesEverySelectedId()
    {
        // Reference data can arrive after the first publication; the ids must survive it.
        Assert.Equal(["#4", "#8"], ScopeChipOptions.NamesOf([4, 8], []));
    }

    // ── Task 12: ChipFilterModel pure logic ──────────────────────────────────

    [Fact]
    public void Toggle_AddsThenRemoves()
    {
        // Add "A" to empty list
        var after = ChipFilterModel.Toggle<string>([], "A");
        Assert.Equal(["A"], after);

        // Remove "A" from ["A"]
        var removed = ChipFilterModel.Toggle<string>(after, "A");
        Assert.Empty(removed);
    }

    [Fact]
    public void Order_PutsSelectedFirstPreservingOriginalOrder()
    {
        // Options in original order: A, B, C, D
        // Selected: C, A — but original order is preserved within each group
        // Selected group (original order): A (index 0), C (index 2)
        // Unselected group (original order): B (index 1), D (index 3)
        var options = new List<ChipOption<string>>
        {
            new("A", "Alpha"),
            new("B", "Beta"),
            new("C", "Gamma"),
            new("D", "Delta"),
        };

        var ordered = ChipFilterModel.Order(options, ["C", "A"]);

        Assert.Equal(["A", "C", "B", "D"], ordered.Select(o => o.Value).ToList());
    }

    [Fact]
    public void VisibleCount_CollapsedShowsTwoRows_ExpandedShowsAll()
    {
        // 14 options, 2 rows × 5 per row = 10 when collapsed, all 14 when expanded
        Assert.Equal(10, ChipFilterModel.VisibleCount(total: 14, collapsedRows: 2, perRow: 5, expanded: false));
        Assert.Equal(14, ChipFilterModel.VisibleCount(total: 14, collapsedRows: 2, perRow: 5, expanded: true));

        // When total fits in 2 rows, collapsed and expanded return the same count
        Assert.Equal(5, ChipFilterModel.VisibleCount(total: 5, collapsedRows: 2, perRow: 5, expanded: false));
    }

    // ── Task 12 / Task 15c: null-dated matches are absent from month-filtered results but
    //    are NOT implausible — a null date cannot be "outside" any season's years. ──────

    [Fact]
    public void ApplyScope_NullDatedMatches_AbsentFromResultsAndNotCountedAsImplausible()
    {
        // A null date cannot be compared to season years, so it is never implausible.
        // The month filter excludes null-dated matches from the results (they match no month),
        // but they must not inflate ImplausibleDateCount.
        var matches = new List<MatchListItemDto>
        {
            // A dated match inside the selected season and selected month: included, plausible
            new() { MatchId = 1, Season = "2025-2026", Date = new DateTime(2026, 1, 15) },
            // A null-dated match INSIDE the selected season: absent from results (no date),
            // must NOT appear in ImplausibleDateCount
            new() { MatchId = 2, Season = "2025-2026", Date = null },
            // A null-dated match OUTSIDE the selected season: dropped by season filter,
            // must NOT appear in ImplausibleDateCount
            new() { MatchId = 3, Season = "2024-2025", Date = null },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, ["2025-2026"], [], ["2026-01"]);

        // Only match 1 passes all filters
        var kept = Assert.Single(result.Matches);
        Assert.Equal(1, kept.MatchId);

        // Neither null-dated match is implausible
        Assert.Equal(0, result.ImplausibleDateCount);
    }

    // ── Task 15c: implausible-date indicator (replaces undated concept) ───────

    [Fact]
    public void ApplyScope_ImplausibleDateMatch_IsCountedWhenMonthSelected()
    {
        // A match in season "2025-2026" but dated 2024-11-15 is implausible:
        // year 2024 is outside the season's years {2025, 2026}.
        // When a month filter is active and the match falls in the selected month,
        // it is IN the results but flagged in ImplausibleDateCount.
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Date = new DateTime(2024, 11, 15) }, // implausible
            new() { MatchId = 2, Season = "2025-2026", Date = new DateTime(2026, 1, 10) }, // plausible
        };

        var result = MatchFilterCatalog.ApplyScope(matches, [], [], ["2024-11"]);

        var kept = Assert.Single(result.Matches);
        Assert.Equal(1, kept.MatchId);
        Assert.Equal(1, result.ImplausibleDateCount);
    }

    [Fact]
    public void ApplyScope_PlausibleDateMatchInSeason_IsNotCounted()
    {
        // A match in season "2025-2026" dated in 2026 is plausible.
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Date = new DateTime(2026, 3, 5) },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, [], [], ["2026-03"]);

        Assert.Single(result.Matches);
        Assert.Equal(0, result.ImplausibleDateCount);
    }

    [Fact]
    public void ApplyScope_UnparsableSeasonLabel_IsNotCountedAsImplausible()
    {
        // A match whose season label cannot be parsed as "YYYY-YYYY" is treated as
        // plausible — we must never flag a match merely because we cannot read its season.
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "inconnu", Date = new DateTime(2024, 11, 5) },
            new() { MatchId = 2, Season = null, Date = new DateTime(2024, 11, 10) },
            new() { MatchId = 3, Season = "", Date = new DateTime(2024, 11, 20) },
        };

        var result = MatchFilterCatalog.ApplyScope(matches, [], [], ["2024-11"]);

        Assert.Equal(3, result.Matches.Count); // all three in results
        Assert.Equal(0, result.ImplausibleDateCount);
    }

    [Fact]
    public void ApplyScope_ImplausibleCountZeroWhenNoMonthSelected()
    {
        // Even when implausible-dated matches are present, the count is 0 when
        // no month filter is active — the indicator is only meaningful with a month filter.
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Date = new DateTime(2019, 1, 1) }, // implausible
            new() { MatchId = 2, Season = "2025-2026", Date = new DateTime(2026, 2, 1) }, // plausible
        };

        var result = MatchFilterCatalog.ApplyScope(matches, [], [], []);

        Assert.Equal(2, result.Matches.Count);
        Assert.Equal(0, result.ImplausibleDateCount);
    }

    [Fact]
    public void ApplyScope_RealisticImplausibleDateScenario_MirrorsRealWorldData()
    {
        // Mirrors the 697-vs-6 shape found in production:
        // season "2025-2026", one match dated 2026-01 (plausible) and one dated
        // 2024-11 with year outside the season (implausible but still in scope).
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, Season = "2025-2026", Date = new DateTime(2026, 1, 10) }, // plausible, in "2026-01"
            new() { MatchId = 2, Season = "2025-2026", Date = new DateTime(2024, 1, 10) }, // implausible, in "2024-01"
        };

        // Filtering on "2026-01": only match 1 is included; no implausible match in results.
        var result2601 = MatchFilterCatalog.ApplyScope(matches, [], [], ["2026-01"]);
        var kept2601 = Assert.Single(result2601.Matches);
        Assert.Equal(1, kept2601.MatchId);
        Assert.Equal(0, result2601.ImplausibleDateCount);

        // Filtering on "2024-01": only match 2 is included; it is implausible → count = 1.
        var result2401 = MatchFilterCatalog.ApplyScope(matches, [], [], ["2024-01"]);
        var kept2401 = Assert.Single(result2401.Matches);
        Assert.Equal(2, kept2401.MatchId);
        Assert.Equal(1, result2401.ImplausibleDateCount);
    }

    [Fact]
    public void DescribeImplausibleDates_SilentWithNoMonthOrNoImplausible()
    {
        // The indicator must stay silent when no month filter is active,
        // and when there are no implausible matches in the scope.
        Assert.Null(MatchFilterCatalog.DescribeImplausibleDates(3, []));
        Assert.Null(MatchFilterCatalog.DescribeImplausibleDates(0, ["2026-01"]));
    }

    [Fact]
    public void DescribeImplausibleDates_FormatsCorrectlyInFrench()
    {
        // The description must not say "écartés" (nothing is excluded) and must
        // tell the reader that dates are inconsistent with the season.
        var singular = MatchFilterCatalog.DescribeImplausibleDates(1, ["2026-01"]);
        var plural   = MatchFilterCatalog.DescribeImplausibleDates(3, ["2026-01"]);

        Assert.NotNull(singular);
        Assert.NotNull(plural);
        // Must mention count, must not say "écarté"
        Assert.Contains("1", singular);
        Assert.DoesNotContain("écarté", singular);
        Assert.Contains("3", plural);
        Assert.DoesNotContain("écarté", plural);
    }
}

// ── Task 12: MultiChipFilter bUnit rendering and interaction tests ────────────

public sealed class MultiChipFilterRenderTests : BunitContext
{
    private static readonly IReadOnlyList<ChipOption<string>> ThreeOptions =
    [
        new("A", "Alpha"),
        new("B", "Beta"),
        new("C", "Gamma"),
    ];

    [Fact]
    public void MultiChipFilter_NoSelection_MarksAllChipActive()
    {
        var cut = Render<MultiChipFilter<string>>(p => p
            .Add(c => c.Label, "Dimension")
            .Add(c => c.Options, ThreeOptions)
            .Add(c => c.Selected, (IReadOnlyList<string>)[]));

        // All chip is first (index 0); with nothing selected, it carries is-active and aria-checked=true
        var allChip = cut.FindAll("[role=checkbox]")[0];
        Assert.Equal("true", allChip.GetAttribute("aria-checked"));
        Assert.Contains("is-active", allChip.GetAttribute("class") ?? string.Empty);
    }

    [Fact]
    public void MultiChipFilter_EachChipIsAnAriaCheckbox()
    {
        // "A" is selected → it comes first after Order; All chip is inactive; A is checked.
        var cut = Render<MultiChipFilter<string>>(p => p
            .Add(c => c.Label, "Dimension")
            .Add(c => c.Options, ThreeOptions)
            .Add(c => c.Selected, (IReadOnlyList<string>)["A"]));

        var checkboxes = cut.FindAll("[role=checkbox]");
        // All chip + 3 options = 4 role=checkbox elements
        Assert.Equal(4, checkboxes.Count);

        // All chip (index 0): inactive because A is selected
        Assert.Equal("false", checkboxes[0].GetAttribute("aria-checked"));
        // Alpha / A (index 1, selected first by Order): checked
        Assert.Equal("true", checkboxes[1].GetAttribute("aria-checked"));
        // Beta and Gamma: unchecked
        Assert.Equal("false", checkboxes[2].GetAttribute("aria-checked"));
        Assert.Equal("false", checkboxes[3].GetAttribute("aria-checked"));
    }

    [Fact]
    public void MultiChipFilter_GroupIsLabelledByDimensionName()
    {
        var cut = Render<MultiChipFilter<string>>(p => p
            .Add(c => c.Label, "Mes filtres")
            .Add(c => c.Options, ThreeOptions)
            .Add(c => c.Selected, (IReadOnlyList<string>)[]));

        var group = cut.Find("[role=group]");
        var labelledBy = group.GetAttribute("aria-labelledby");
        Assert.NotNull(labelledBy);

        // The element with that id contains the label text
        var label = cut.Find($"#{labelledBy}");
        Assert.Contains("Mes filtres", label.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void MultiChipFilter_ClickingAnUnselectedChip_RaisesSelectedChangedWithItAdded()
    {
        IReadOnlyList<string>? captured = null;

        var cut = Render<MultiChipFilter<string>>(p => p
            .Add(c => c.Label, "Dimension")
            .Add(c => c.Options, ThreeOptions)
            .Add(c => c.Selected, (IReadOnlyList<string>)[])
            .Add(c => c.SelectedChanged, EventCallback.Factory.Create<IReadOnlyList<string>>(
                this, v => captured = v)));

        // No selection → options in original order: All(0), Alpha(1), Beta(2), Gamma(3)
        // Click Beta (index 2)
        cut.FindAll("[role=checkbox]")[2].Click();

        Assert.NotNull(captured);
        Assert.Contains("B", captured);
        Assert.DoesNotContain("A", captured);
    }

    [Fact]
    public void MultiChipFilter_ClickingASelectedChip_RaisesSelectedChangedWithItRemoved()
    {
        IReadOnlyList<string>? captured = null;

        // A and B are both selected → Order puts A first (original options order), then B, then C
        var cut = Render<MultiChipFilter<string>>(p => p
            .Add(c => c.Label, "Dimension")
            .Add(c => c.Options, ThreeOptions)
            .Add(c => c.Selected, (IReadOnlyList<string>)["A", "B"])
            .Add(c => c.SelectedChanged, EventCallback.Factory.Create<IReadOnlyList<string>>(
                this, v => captured = v)));

        // Chip order: All(0), A/Alpha(1 selected), B/Beta(2 selected), C/Gamma(3 unselected)
        // Click A (index 1) — it is selected, so clicking removes it
        cut.FindAll("[role=checkbox]")[1].Click();

        Assert.NotNull(captured);
        Assert.DoesNotContain("A", captured);
        Assert.Contains("B", captured);
    }

    [Fact]
    public void MultiChipFilter_ClickingAll_RaisesSelectedChangedWithEmptyList()
    {
        IReadOnlyList<string>? captured = null;

        var cut = Render<MultiChipFilter<string>>(p => p
            .Add(c => c.Label, "Dimension")
            .Add(c => c.Options, ThreeOptions)
            .Add(c => c.Selected, (IReadOnlyList<string>)["A"])
            .Add(c => c.SelectedChanged, EventCallback.Factory.Create<IReadOnlyList<string>>(
                this, v => captured = v)));

        // All chip is at index 0
        cut.FindAll("[role=checkbox]")[0].Click();

        Assert.NotNull(captured);
        Assert.Empty(captured);
    }

    [Fact]
    public void MultiChipFilter_CollapsedLongDimension_HidesOverflowAndShowsExpandButton()
    {
        // 14 options, Collapsible=true → 2 rows × 5 per row = 10 visible, 4 hidden
        var manyOptions = Enumerable.Range(1, 14)
            .Select(i => new ChipOption<int>(i, $"Option {i}"))
            .ToList();

        var cut = Render<MultiChipFilter<int>>(p => p
            .Add(c => c.Label, "Long dimension")
            .Add(c => c.Options, manyOptions)
            .Add(c => c.Selected, (IReadOnlyList<int>)[])
            .Add(c => c.Collapsible, true));

        // All chip (1) + 10 visible option chips = 11 total [role=checkbox]
        var checkboxes = cut.FindAll("[role=checkbox]");
        Assert.Equal(11, checkboxes.Count);

        // Expand button is present
        var expandBtn = cut.FindAll(".chip-filter__toggle");
        Assert.NotEmpty(expandBtn);
    }

    [Fact]
    public void MultiChipFilter_NonCollapsibleLongDimension_ShowsEveryChipAndNoToggle()
    {
        // Season and position pass Collapsible="false". On the real pages those dimensions
        // hold fewer than the 10 chips the collapse threshold needs, so a page fetch cannot
        // tell "Collapsible=false was honoured" apart from "there was nothing to collapse".
        // Only a group that is over the threshold AND not collapsible settles it, which is
        // why the option count here is deliberately 14 — the same count the collapsible
        // test above uses, so the two differ in the parameter alone.
        var manyOptions = Enumerable.Range(1, 14)
            .Select(i => new ChipOption<int>(i, $"Option {i}"))
            .ToList();

        var cut = Render<MultiChipFilter<int>>(p => p
            .Add(c => c.Label, "Long but never collapsed")
            .Add(c => c.Options, manyOptions)
            .Add(c => c.Selected, (IReadOnlyList<int>)[])
            .Add(c => c.Collapsible, false));

        // All chip (1) + all 14 option chips = 15, versus 11 when collapsible.
        Assert.Equal(15, cut.FindAll("[role=checkbox]").Count);
        Assert.Empty(cut.FindAll(".chip-filter__toggle"));
    }
}
