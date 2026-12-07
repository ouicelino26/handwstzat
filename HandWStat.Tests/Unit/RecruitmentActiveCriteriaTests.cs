using HandWStat.Components.Shared;
using HandWStat.Models.Analytics;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;
using Xunit;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// The chip row that pays for hiding the search criteria in a drawer.
//
// NN/g's hamburger study put a number on what hiding costs: hidden navigation is
// used 27 % of the time against 48-50 % when visible, and users are at least 39 %
// slower. Carbon requires a count indicator on the closed state; Baymard found an
// applied-filter overview must carry filter NAMES rather than a bare count, and
// that 28 % of sites show no overview at all. So the row is not decoration — it is
// the mitigation, and it has to be right.
//
// Tested on the pure functions rather than through the rendered panel: the row and
// its removals are decisions about criteria, and asserting them on a DOM would make
// the test about markup instead.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentActiveCriteriaTests
{
    private const int FollowedTeamId = 14;
    private const int OtherTeamId = 21;

    [Fact]
    public void ActiveCriteria_NoCriterion_IsEmpty()
    {
        Assert.Empty(RecruitmentSearch.ActiveCriteria(Panel(RecruitmentSearchCriteria.None)));
    }

    [Fact]
    public void ActiveCriteria_NamesEachCriterionRatherThanCountingThem()
    {
        // Baymard's finding is specifically about names: a bare count tells a coach that
        // something is filtering without telling them what, which is the state this row
        // exists to prevent.
        var criteria = RecruitmentSearchCriteria.None with
        {
            PositionCode = "ARG",
            MaxAge = 24,
            ClusterId = 1,
            TeamIds = [OtherTeamId, FollowedTeamId],
        };

        string[] labels = [.. RecruitmentSearch.ActiveCriteria(Panel(criteria)).Select(c => c.Label)];

        Assert.Contains("Poste : Arriere gauche", labels);
        Assert.Contains("Age maximum : 24 ans", labels);
        Assert.Contains("Profil : Finisseuses", labels);
        Assert.Contains("Club : Villeurbanne", labels);
        Assert.Contains("Club : Merignac", labels);
    }

    [Fact]
    public void ActiveCriteria_UsesTheCodeWhenTheCohortNamesNoLabelForIt()
    {
        // A club the API did not name is labelled by id elsewhere in this view, so the
        // chip must still be readable rather than blank.
        var criteria = RecruitmentSearchCriteria.None with { PositionCode = "XYZ" };

        RecruitmentSearch.ActiveCriterion chip =
            Assert.Single(RecruitmentSearch.ActiveCriteria(Panel(criteria)));

        Assert.Equal("Poste : XYZ", chip.Label);
    }

    [Fact]
    public void ActiveCriteria_ClubsFollowChoiceOrderNotSelectionOrder()
    {
        // Otherwise the row reshuffles when a coach happens to pick the same clubs in a
        // different order, and two renders of one state disagree.
        var reversed = RecruitmentSearchCriteria.None with { TeamIds = [OtherTeamId, FollowedTeamId] };
        var forward = RecruitmentSearchCriteria.None with { TeamIds = [FollowedTeamId, OtherTeamId] };

        Assert.Equal(
            RecruitmentSearch.ActiveCriteria(Panel(forward)).Select(c => c.Label),
            RecruitmentSearch.ActiveCriteria(Panel(reversed)).Select(c => c.Label));
    }

    [Fact]
    public void ActiveCriteria_Threshold_CarriesTheUnitSoTheNumberMeansSomething()
    {
        // The same number is a percentage on a rate and a count per 60 minutes or per
        // match everywhere else, which is why the editor labels carry the unit too.
        var criteria = RecruitmentSearchCriteria.None with
        {
            MinThresholds = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["TOTAL_GOALS"] = 4.5,
                ["SHOT_RATE"] = 55,
            },
        };

        string[] labels = [.. RecruitmentSearch.ActiveCriteria(Panel(criteria)).Select(c => c.Label)];

        Assert.Contains("Buts totaux >= 4.5 /60", labels);
        Assert.Contains("% tirs global >= 55 %", labels);
    }

    [Theory]
    [InlineData(RecruitmentSearch.SearchCriterionKind.Position)]
    [InlineData(RecruitmentSearch.SearchCriterionKind.MaxAge)]
    [InlineData(RecruitmentSearch.SearchCriterionKind.Cluster)]
    public void Remove_SingleValuedKind_ClearsOnlyItsOwnCriterion(
        RecruitmentSearch.SearchCriterionKind kind)
    {
        var criteria = RecruitmentSearchCriteria.None with
        {
            PositionCode = "ARG",
            MaxAge = 24,
            ClusterId = 1,
            TeamIds = [FollowedTeamId],
        };

        RecruitmentSearch.ActiveCriterion chip = Assert.Single(
            RecruitmentSearch.ActiveCriteria(Panel(criteria)), c => c.Kind == kind);

        RecruitmentSearchCriteria after = RecruitmentSearch.Remove(criteria, chip);

        // The removed one is gone and the other three are untouched: a chip whose cross
        // also drops a neighbouring criterion is worse than no chip at all.
        Assert.DoesNotContain(kind, RecruitmentSearch.ActiveCriteria(Panel(after)).Select(c => c.Kind));
        Assert.Equal(3, RecruitmentSearch.ActiveCriteria(Panel(after)).Count);
    }

    [Fact]
    public void Remove_OneClub_KeepsTheOthers()
    {
        var criteria = RecruitmentSearchCriteria.None with
        {
            TeamIds = [FollowedTeamId, OtherTeamId],
        };

        RecruitmentSearch.ActiveCriterion chip = Assert.Single(
            RecruitmentSearch.ActiveCriteria(Panel(criteria)),
            c => c.TeamId == FollowedTeamId);

        RecruitmentSearchCriteria after = RecruitmentSearch.Remove(criteria, chip);

        Assert.Equal(new[] { OtherTeamId }, after.TeamIds);
    }

    [Fact]
    public void Remove_OneThreshold_KeepsTheOthers()
    {
        var criteria = RecruitmentSearchCriteria.None with
        {
            MinThresholds = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["TOTAL_GOALS"] = 4.5,
                ["SHOT_RATE"] = 55,
            },
        };

        RecruitmentSearch.ActiveCriterion chip = Assert.Single(
            RecruitmentSearch.ActiveCriteria(Panel(criteria)),
            c => c.FeatureCode == "TOTAL_GOALS");

        RecruitmentSearchCriteria after = RecruitmentSearch.Remove(criteria, chip);

        Assert.Equal(new[] { "SHOT_RATE" }, after.MinThresholds!.Keys);
    }

    [Fact]
    public void Remove_ACriterionAlreadyOff_ReturnsTheSameInstance()
    {
        // Returning a new equal instance would break a caller's memoisation on the
        // criteria and make every render look like a change.
        var criteria = RecruitmentSearchCriteria.None with { MaxAge = 24 };
        var stale = new RecruitmentSearch.ActiveCriterion(
            RecruitmentSearch.SearchCriterionKind.Position, "Poste : ARG");

        Assert.Same(criteria, RecruitmentSearch.Remove(criteria, stale));
    }

    [Fact]
    public void ClearCriteria_DropsEveryCriterionAndKeepsNothingBehind()
    {
        var criteria = RecruitmentSearchCriteria.None with
        {
            PositionCode = "ARG",
            MaxAge = 24,
            ClusterId = 1,
            TeamIds = [FollowedTeamId, OtherTeamId],
            MinThresholds = new Dictionary<string, double>(StringComparer.Ordinal) { ["TOTAL_GOALS"] = 4.5 },
        };

        RecruitmentSearchCriteria cleared = RecruitmentSearch.ClearCriteria(criteria);

        Assert.Empty(RecruitmentSearch.ActiveCriteria(Panel(cleared)));
        Assert.Null(cleared.PositionCode);
        Assert.Null(cleared.MaxAge);
        Assert.Null(cleared.ClusterId);
        Assert.Null(cleared.TeamIds);
        Assert.Null(cleared.MinThresholds);
    }

    // ── Fixture ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A panel model carrying only what the chip row reads: the criteria and the three
    /// choice lists it resolves labels from. Every other member is irrelevant here, so it
    /// is left empty rather than filled with values a reader might think matter.
    /// </summary>
    private static SearchPanelModel Panel(RecruitmentSearchCriteria criteria) =>
        new(
            SearchPanelState.Ready,
            RecruitmentPopulation.Field,
            NormalizationMode.Per60,
            EligibleCount: 127,
            MatchCount: 12,
            IsClusterFilterAvailable: true,
            EffectiveCriteria: criteria,
            Candidates: [],
            PositionChoices:
            [
                new ChipOption<string>("ARG", "Arriere gauche"),
                new ChipOption<string>("ARD", "Arriere droite"),
            ],
            TeamChoices:
            [
                new ChipOption<int>(FollowedTeamId, "Villeurbanne"),
                new ChipOption<int>(OtherTeamId, "Merignac"),
            ],
            ClusterChoices: [new ChipOption<int>(1, "Finisseuses")],
            WeightedFeatures: [],
            ThresholdFeatures: RecruitmentFeatureSet.All(RecruitmentPopulation.Field)
                .Where(f => f.Code is "TOTAL_GOALS" or "SHOT_RATE")
                .ToList(),
            TimeCoverage: 0.953,
            FeatureCount: 17);
}
