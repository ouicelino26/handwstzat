using HandWStat.Components.Shared;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for the chip catalogue of the Scouting scope editor.
//
// What each test is built to catch — the mutation it must not survive:
//  - CascadesDaysAndMonthsOntoTheSelection: the cascade dropped, which on
//    production data means a month group 109 entries wide — measured — and a day
//    group mixing every season's numbering.
//  - KeepsASelectedValueTheCascadeWouldDrop: the "keep selected" rule dropped. A
//    chip that vanishes while still filtering the cohort is the invisible-active-
//    criterion defect this module has already paid for once: the coach sees a
//    reduced cohort and no reason for it.
//  - CompetitionsIgnoreTheSelection: competitions narrowed by the current
//    selection, which would leave a coach unable to widen it again.
//  - EmptyCatalogueIsEmpty: an empty match list answered with invented options.
//  - NamesACompetitionWithoutAName: a nameless competition rendering as a blank
//    chip rather than as its id.
// ──────────────────────────────────────────────────────────────────────────────

public class RecruitmentScopeViewTests
{
    [Fact]
    public void Build_CascadesDaysAndMonthsOntoTheSelection()
    {
        IReadOnlyList<MatchListItemDto> matches = Catalogue();

        // No selection: every season's days and months are on offer.
        RecruitmentScopeCatalog all = RecruitmentScopeView.Build(matches, [], []);
        // Most recent first, which is the order MatchFilterCatalog gives and the order a
        // coach wants: the current season should not be at the bottom of 20 chips.
        Assert.Equal(["2024-2025", "2023-2024"], all.Seasons.Select(c => c.Value));
        Assert.Equal(["J1", "J2", "J3"], all.Days.Select(c => c.Value).OrderBy(v => v));
        Assert.Equal(3, all.Months.Count);

        // One season: only its own days and months.
        RecruitmentScopeCatalog narrowed =
            RecruitmentScopeView.Build(matches, [], ["2024-2025"]);
        Assert.Equal(["J1", "J3"], narrowed.Days.Select(c => c.Value).OrderBy(v => v));
        Assert.Equal(["2024-10"], narrowed.Months.Select(c => c.Value));
    }

    [Fact]
    public void Build_KeepsASelectedValueTheCascadeWouldDrop()
    {
        IReadOnlyList<MatchListItemDto> matches = Catalogue();

        // J2 belongs to 2023-2024 only, so selecting 2024-2025 cascades it away. It has
        // to stay on offer anyway: it is still in the scope, still reducing the cohort,
        // and a chip that disappears while filtering is a reduction with no visible cause.
        RecruitmentScopeCatalog catalog =
            RecruitmentScopeView.Build(matches, [], ["2024-2025"], selectedDays: ["J2"]);

        Assert.Contains("J2", catalog.Days.Select(c => c.Value));

        // Same for a month the cascade drops.
        RecruitmentScopeCatalog withMonth = RecruitmentScopeView.Build(
            matches, [], ["2024-2025"], selectedMonths: ["2023-09"]);
        Assert.Contains("2023-09", withMonth.Months.Select(c => c.Value));

        // And for a season outside the selected competition.
        RecruitmentScopeCatalog withSeason = RecruitmentScopeView.Build(
            matches, [9], ["2023-2024"]);
        Assert.Contains("2023-2024", withSeason.Seasons.Select(c => c.Value));
    }

    [Fact]
    public void Build_CompetitionsIgnoreTheSelection()
    {
        IReadOnlyList<MatchListItemDto> matches = Catalogue();

        // Narrowing competitions by the current pick would strand a coach on it.
        RecruitmentScopeCatalog catalog = RecruitmentScopeView.Build(matches, [4], []);

        Assert.Equal([4, 9], catalog.Competitions.Select(c => c.Value).OrderBy(v => v));
    }

    [Fact]
    public void Build_EmptyCatalogueIsEmpty()
    {
        Assert.True(RecruitmentScopeView.Build([], [], []).IsEmpty);
        Assert.True(RecruitmentScopeView.Build(null, [], []).IsEmpty);

        // And an empty catalogue is not the same reading as a loaded one with no options:
        // the editor says "could not load" for the first and renders groups for the
        // second, so IsEmpty has to be true here and nowhere else.
        Assert.False(RecruitmentScopeView.Build(Catalogue(), [], []).IsEmpty);
    }

    [Fact]
    public void Build_NamesACompetitionWithoutAName()
    {
        var matches = new List<MatchListItemDto>
        {
            new() { MatchId = 1, CompetitionId = 77, CompetitionName = null,
                    Season = "2024-2025", Day = "J1", Date = new DateTime(2024, 10, 5) }
        };

        RecruitmentScopeCatalog catalog = RecruitmentScopeView.Build(matches, [], []);

        // By id, visibly: a blank chip would read as a rendering fault rather than as the
        // missing name it is.
        ChipOption<int> chip = Assert.Single(catalog.Competitions);
        Assert.Equal(77, chip.Value);
        Assert.Equal("Competition 77", chip.Label);
    }

    /// <summary>
    /// Two competitions over two seasons, with J2 belonging to one season only so the
    /// cascade has something to drop.
    /// </summary>
    private static IReadOnlyList<MatchListItemDto> Catalogue() =>
    [
        new() { MatchId = 1, CompetitionId = 4, CompetitionName = "Championnat",
                Season = "2024-2025", Day = "J1", Date = new DateTime(2024, 10, 5) },
        new() { MatchId = 2, CompetitionId = 4, CompetitionName = "Championnat",
                Season = "2024-2025", Day = "J3", Date = new DateTime(2024, 10, 19) },
        new() { MatchId = 3, CompetitionId = 9, CompetitionName = "Play Off",
                Season = "2023-2024", Day = "J1", Date = new DateTime(2023, 9, 9) },
        new() { MatchId = 4, CompetitionId = 9, CompetitionName = "Play Off",
                Season = "2023-2024", Day = "J2", Date = new DateTime(2023, 11, 11) }
    ];
}
