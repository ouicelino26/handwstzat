using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for RecruitmentSimilarity (Task 12) — the engine and the view model of
// the Similarite sub-tab.
//
// The fixture is a cohort of twelve players whose standardised vectors all lie in
// the plane of the first two features, so every pairwise cosine — and therefore
// the whole ranking — is known in advance and written out in the tests rather
// than recomputed by them.  Teams and position codes are spread so that the two
// identity filters each remove a DIFFERENT set of players than the other.
//
// Broken-impl column (what a wrong implementation produces instead):
//   Search_ExcludesReferencePlayer                            → 101 first, at 100 %
//   Search_SameProfileFilter_KeepsOnlySameCluster              → cluster 1 kept
//   Search_WithoutValidClustering_IgnoresSameProfileFilter     → empty, or rows dropped
//   Search_WithoutValidClustering_StillReturnsNeighbors        → empty, or mis-ordered
//   Search_ReferenceOutsideEveryProfile_...                    → only the other unassigned rows
//   Search_SamePositionFilter_...                              → every position kept
//   Search_ExcludeSameTeam_RemovesTeammates                    → 103 and 105 kept
//   Search_NeverCrossesFieldAndGoalkeeperPopulations           → the directory ranked, not the cohort
//   Search_CohortBelow10_ReturnsEmpty                          → nine players ranked, or ten refused
//   Search_UnknownReferencePlayer_ReturnsEmpty                 → throws, or ranks against row 0
//   Search_TopN_TruncatesToTheNearest                          → the whole cohort returned
//   Differences_RanksByAbsoluteZGap                            → signed sort, or no tie-break
//   Differences_UnknownPlayer_ReturnsEmpty                     → throws, or all-zero gaps
//   BuildPanel_*                                               → see each test
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentSimilarityViewTests
{
    private const int ReferenceId = 101;
    private const int ReferenceTeamId = 77;
    private const int OtherTeamId = 12;
    private const int ThirdTeamId = 31;

    /// <summary>
    /// The whole ranking of <see cref="Cohort"/> seen from player 101, best first.  Every
    /// vector is (x, y) in the plane of the first two features, so the index is a function
    /// of the angle to (1, 0) alone: 102 at 0.9/0.1 is nearest and 107 at -1/0 is opposite.
    /// </summary>
    private static readonly int[] RankedFromReference =
        [102, 103, 104, 105, 106, 112, 111, 110, 109, 108, 107];

    // ── Search: the reference player herself ─────────────────────────────────

    [Fact]
    public void Search_ExcludesReferencePlayer()
    {
        var (model, players) = Cohort();

        IReadOnlyList<Neighbor> result =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, false, 20);

        // She is her own perfect match, so an exclusion that is lost puts her at the top
        // of her own list with an index of 100.
        Assert.DoesNotContain(ReferenceId, result.Select(neighbor => neighbor.PlayerId));

        // And nobody else went missing with her.
        Assert.Equal(model.Cohort.Eligible.Count - 1, result.Count);
        Assert.Equal(102, result[0].PlayerId);
    }

    // ── Search: the profile filter ───────────────────────────────────────────

    [Fact]
    public void Search_SameProfileFilter_KeepsOnlySameCluster()
    {
        var (model, players) = Cohort();

        IReadOnlyList<Neighbor> filtered =
            RecruitmentSimilarity.Search(model, players, ReferenceId, true, false, false, 20);

        Assert.Equal(
            new[] { 102, 103, 104, 105, 106 },
            filtered.Select(neighbor => neighbor.PlayerId));

        // The five players of the other cluster are reachable on the same cohort, so it is
        // this filter that removed them and not the cohort that lacks them.
        IReadOnlyList<Neighbor> unfiltered =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, false, 20);
        Assert.Contains(107, unfiltered.Select(neighbor => neighbor.PlayerId));
    }

    [Fact]
    public void Search_WithoutValidClustering_IgnoresSameProfileFilter()
    {
        var (model, players) = CohortWithoutClustering();
        Assert.Null(model.KSelection.K);

        IReadOnlyList<Neighbor> withFilter =
            RecruitmentSimilarity.Search(model, players, ReferenceId, true, false, false, 20);
        IReadOnlyList<Neighbor> withoutFilter =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, false, 20);

        // Asking for "same profile" on a cohort that has none must neither empty the
        // result nor drop the rows that belong to no cluster — which, with no clustering
        // at all, is every one of them.
        Assert.Equal(
            withoutFilter.Select(neighbor => neighbor.PlayerId),
            withFilter.Select(neighbor => neighbor.PlayerId));
        Assert.Equal(model.Cohort.Eligible.Count - 1, withFilter.Count);
    }

    [Fact]
    public void Search_WithoutValidClustering_StillReturnsNeighbors()
    {
        var (model, players) = CohortWithoutClustering();

        IReadOnlyList<Neighbor> result =
            RecruitmentSimilarity.Search(model, players, ReferenceId, true, false, false, 20);

        // The full ranking, in the order the reference's own vector dictates: a search that
        // scored the wrong row would still return eleven players, in another order.
        Assert.Equal(RankedFromReference, result.Select(neighbor => neighbor.PlayerId));
        Assert.Equal(
            result.Select(neighbor => neighbor.Similarity).OrderByDescending(index => index),
            result.Select(neighbor => neighbor.Similarity));
        Assert.All(result, neighbor => Assert.InRange(neighbor.Similarity, 0.0, 100.0));
    }

    [Fact]
    public void Search_ReferenceOutsideEveryProfile_IgnoresSameProfileFilter()
    {
        // A trained model with real profiles, in which the reference's own row is attached
        // to no cluster.  "Same profile" then names no group, so it cannot be applied —
        // and must not be read as "the other players attached to no cluster either".
        var (nominal, players) = Cohort();
        int[] clusters = nominal.ClusterOfRow.ToArray();
        clusters[0] = RecruitmentModelService.NoCluster;
        clusters[1] = RecruitmentModelService.NoCluster;
        RecruitmentModel model = nominal with { ClusterOfRow = clusters };

        IReadOnlyList<Neighbor> result =
            RecruitmentSimilarity.Search(model, players, ReferenceId, true, false, false, 20);

        Assert.Equal(RankedFromReference, result.Select(neighbor => neighbor.PlayerId));
    }

    // ── Search: the two identity filters ─────────────────────────────────────

    [Fact]
    public void Search_SamePositionFilter_KeepsOnlyTheReferencePosition()
    {
        var (model, players) = Cohort();
        Assert.Equal("ARG", players[ReferenceId].PositionCode);

        IReadOnlyList<Neighbor> filtered =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, true, false, 20);

        Assert.Equal(
            new[] { 102, 105, 106, 112, 111, 109, 107 },
            filtered.Select(neighbor => neighbor.PlayerId));
        Assert.All(
            filtered,
            neighbor => Assert.Equal("ARG", players[neighbor.PlayerId].PositionCode));
    }

    [Fact]
    public void Search_ExcludeSameTeam_RemovesTeammates()
    {
        var (model, players) = Cohort();
        int[] teammates = players.Values
            .Where(player => player.TeamId == ReferenceTeamId && player.PlayerId != ReferenceId)
            .Select(player => player.PlayerId)
            .OrderBy(id => id)
            .ToArray();
        Assert.Equal(new[] { 103, 105 }, teammates);

        IReadOnlyList<Neighbor> filtered =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, true, 20);

        Assert.Equal(
            new[] { 102, 104, 106, 112, 111, 110, 109, 108, 107 },
            filtered.Select(neighbor => neighbor.PlayerId));

        // The same two are present without the filter, so it is the filter that drops them.
        IReadOnlyList<Neighbor> unfiltered =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, false, 20);
        Assert.All(teammates, id => Assert.Contains(id, unfiltered.Select(neighbor => neighbor.PlayerId)));
    }

    // ── Search: the two populations never meet ───────────────────────────────

    [Fact]
    public void Search_NeverCrossesFieldAndGoalkeeperPopulations()
    {
        // One directory holding both populations, as the page's PlayerDirectory does: it
        // indexes every row the scope returned, while each model's cohort holds one
        // population.  A search that ranked the directory instead of the cohort would mix
        // them, which is what this pins — in both directions.
        var (fieldModel, fieldPlayers) = Cohort();
        var (keeperModel, keeperPlayers) = GoalkeeperCohort();

        var directory = new Dictionary<int, PlayerGlobalStatsDto>(fieldPlayers);
        foreach (KeyValuePair<int, PlayerGlobalStatsDto> entry in keeperPlayers)
        {
            directory[entry.Key] = entry.Value;
        }

        IReadOnlyList<Neighbor> fromField =
            RecruitmentSimilarity.Search(fieldModel, directory, ReferenceId, false, false, false, 50);
        Assert.Equal(fieldModel.Cohort.Eligible.Count - 1, fromField.Count);
        Assert.All(fromField, neighbor => Assert.False(directory[neighbor.PlayerId].IsGoalkeeper));

        IReadOnlyList<Neighbor> fromKeeper =
            RecruitmentSimilarity.Search(keeperModel, directory, 901, false, false, false, 50);
        Assert.Equal(keeperModel.Cohort.Eligible.Count - 1, fromKeeper.Count);
        Assert.All(fromKeeper, neighbor => Assert.True(directory[neighbor.PlayerId].IsGoalkeeper));
    }

    // ── Search: the two refusals ─────────────────────────────────────────────

    [Fact]
    public void Search_CohortBelow10_ReturnsEmpty()
    {
        var (tooSmall, smallPlayers) = Cohort(size: RecruitmentSimilarity.MinCohortForSimilarity - 1);
        var (justEnough, enoughPlayers) = Cohort(size: RecruitmentSimilarity.MinCohortForSimilarity);

        Assert.Empty(
            RecruitmentSimilarity.Search(tooSmall, smallPlayers, ReferenceId, false, false, false, 20));

        // One player more and the same search works, so the floor is exactly where it is
        // meant to be and the refusal is not unconditional.
        Assert.Equal(
            justEnough.Cohort.Eligible.Count - 1,
            RecruitmentSimilarity.Search(justEnough, enoughPlayers, ReferenceId, false, false, false, 20).Count);
    }

    [Fact]
    public void Search_UnknownReferencePlayer_ReturnsEmpty()
    {
        var (model, players) = Cohort();
        Assert.DoesNotContain(9_999, model.Cohort.Eligible.Select(vector => vector.PlayerId));

        Assert.Empty(RecruitmentSimilarity.Search(model, players, 9_999, false, false, false, 20));

        // A player who IS in the cohort gets a result on the same model, so the empty list
        // above is the unknown reference and not a broken fixture.
        Assert.NotEmpty(RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, false, 20));
    }

    [Fact]
    public void Search_TopN_TruncatesToTheNearest()
    {
        var (model, players) = Cohort();

        IReadOnlyList<Neighbor> result =
            RecruitmentSimilarity.Search(model, players, ReferenceId, false, false, false, 3);

        Assert.Equal(RankedFromReference.Take(3), result.Select(neighbor => neighbor.PlayerId));
    }

    // ── Differences ──────────────────────────────────────────────────────────

    [Fact]
    public void Differences_RanksByAbsoluteZGap()
    {
        var (model, _) = GapCohort();

        IReadOnlyList<(string FeatureCode, double Delta)> gaps =
            RecruitmentSimilarity.Differences(model, 201, 202, 4);

        // Biggest absolute gap first, sign kept — so a sort on the signed delta would put
        // GOALS_7M last instead of first.  GOALS_IN_PLAY and INTERCEPTIONS are tied at
        // 0.5 and are separated by the feature code, ordinally: no tie-break would leave
        // their order up to the sort.
        Assert.Equal(
            new[]
            {
                ("GOALS_7M", -2.0),
                ("ASSISTS", 1.25),
                ("GOALS_IN_PLAY", 0.5),
                ("INTERCEPTIONS", -0.5)
            },
            gaps);

        // topN cuts the tail, it does not re-rank the head.
        Assert.Equal(
            new[] { ("GOALS_7M", -2.0), ("ASSISTS", 1.25) },
            RecruitmentSimilarity.Differences(model, 201, 202, 2));
    }

    [Fact]
    public void Differences_UnknownPlayer_ReturnsEmpty()
    {
        var (model, _) = GapCohort();

        Assert.Empty(RecruitmentSimilarity.Differences(model, 201, 9_999, 4));
        Assert.Empty(RecruitmentSimilarity.Differences(model, 9_999, 202, 4));

        // Both known, and the gaps are there — so the two empties above are the unknown
        // player and not an always-empty function.
        Assert.NotEmpty(RecruitmentSimilarity.Differences(model, 201, 202, 4));
    }

    // ── BuildPanel ───────────────────────────────────────────────────────────

    [Fact]
    public void BuildPanel_CohortBelow10_ReportsCohortTooSmallAndOffersNothingToPick()
    {
        var (model, players) = Cohort(size: RecruitmentSimilarity.MinCohortForSimilarity - 1);

        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model, players, ReferenceId, SimilarityFilters.None, null, RecruitmentSimilarity.DefaultTopN);

        Assert.Equal(SimilarityPanelState.CohortTooSmall, panel.State);
        Assert.Equal(RecruitmentSimilarity.MinCohortForSimilarity - 1, panel.EligibleCount);

        // A picker over a cohort the search refuses would offer a choice that leads nowhere.
        Assert.Empty(panel.Selectable);
        Assert.Null(panel.Reference);
        Assert.Empty(panel.Highlighted);
        Assert.Empty(panel.Others);
    }

    [Fact]
    public void BuildPanel_ReferenceOutsideTheCohort_ReportsNoReferenceAndStillOffersThePicker()
    {
        var (model, players) = Cohort();

        // The reading a population or preset switch produces: the player chosen before the
        // switch is not a row of the model that came back.
        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model, players, 9_999, SimilarityFilters.None, null, RecruitmentSimilarity.DefaultTopN);

        Assert.Equal(SimilarityPanelState.NoReference, panel.State);
        Assert.Null(panel.Reference);
        Assert.Empty(panel.Highlighted);

        // Every eligible row is selectable, by name, so the user can choose again.
        Assert.Equal(
            model.Cohort.Eligible
                .Select(vector => players[vector.PlayerId].FullName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase),
            panel.Selectable.Select(player => player.Name));
    }

    [Fact]
    public void BuildPanel_Ready_HighlightsThreeAndLeavesTheRestExplorable()
    {
        var (model, players) = Cohort();

        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model, players, ReferenceId, SimilarityFilters.None, ReferenceTeamId, 8);

        Assert.Equal(SimilarityPanelState.Ready, panel.State);
        Assert.Equal("Alice Martin", panel.Reference!.Name);
        Assert.Equal("Scoreuses", panel.ReferenceProfileName);

        // Three put forward, the remaining five still listed: a topN of 8 must not come
        // back as three.
        Assert.Equal(RecruitmentSimilarity.HighlightCount, panel.Highlighted.Count);
        Assert.Equal(8 - RecruitmentSimilarity.HighlightCount, panel.Others.Count);

        // One continuous ranking across the two lists, numbered from 1.
        Assert.Equal(
            Enumerable.Range(1, 8),
            panel.Highlighted.Concat(panel.Others).Select(row => row.Rank));
        Assert.Equal(
            RankedFromReference.Take(8),
            panel.Highlighted.Concat(panel.Others).Select(row => row.Player.PlayerId));

        // The followed team is marked, and marked from the id alone.
        Assert.Equal(
            new[] { 103, 105 },
            panel.Highlighted.Concat(panel.Others)
                .Where(row => row.Player.IsHighlightTeam)
                .Select(row => row.Player.PlayerId)
                .OrderBy(id => id));

        // Each highlighted neighbour carries her profile and her gaps to the reference.
        Assert.All(panel.Highlighted, row => Assert.Equal("Scoreuses", row.ProfileName));
        Assert.All(
            panel.Highlighted,
            row => Assert.Equal(RecruitmentSimilarity.DifferenceCount, row.TopDifferences.Count));
    }

    [Fact]
    public void BuildPanel_WithoutValidClustering_DisablesTheProfileFilterAndStillRanks()
    {
        var (model, players) = CohortWithoutClustering();

        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model,
            players,
            ReferenceId,
            new SimilarityFilters(SameProfile: true, SamePosition: false, ExcludeSameTeam: false),
            null,
            RecruitmentSimilarity.DefaultTopN);

        // The requested filter is reported as not applied, and as unavailable, so the panel
        // can say so instead of showing a filter that silently does nothing.
        Assert.False(panel.IsProfileFilterAvailable);
        Assert.False(panel.EffectiveFilters.SameProfile);

        // And the search went ahead: this is the reading of the current season, not an error.
        Assert.Equal(SimilarityPanelState.Ready, panel.State);
        Assert.Equal(RecruitmentSimilarity.HighlightCount, panel.Highlighted.Count);
        Assert.All(panel.Highlighted.Concat(panel.Others), row => Assert.Null(row.ProfileName));

        // With a clustering, the same request is honoured.
        var (clustered, clusteredPlayers) = Cohort();
        SimilarityPanelModel withProfiles = RecruitmentSimilarity.BuildPanel(
            clustered,
            clusteredPlayers,
            ReferenceId,
            new SimilarityFilters(SameProfile: true, SamePosition: false, ExcludeSameTeam: false),
            null,
            RecruitmentSimilarity.DefaultTopN);

        Assert.True(withProfiles.IsProfileFilterAvailable);
        Assert.True(withProfiles.EffectiveFilters.SameProfile);
        Assert.Equal(5, withProfiles.Highlighted.Count + withProfiles.Others.Count);
    }

    [Fact]
    public void BuildPanel_FiltersLeaveNobody_ReportsNoNeighborAndKeepsTheReference()
    {
        var (model, players) = Cohort();

        // 108 is ARD in cluster 1, where the only other ARD — 110 — is also her team-mate,
        // so the three filters together leave her nobody.  Each of the three is needed: the
        // looser request below, with the team filter off, finds 110.
        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model,
            players,
            108,
            new SimilarityFilters(SameProfile: true, SamePosition: true, ExcludeSameTeam: true),
            null,
            RecruitmentSimilarity.DefaultTopN);

        Assert.Equal(SimilarityPanelState.NoNeighbor, panel.State);
        Assert.Equal(108, panel.Reference!.PlayerId);
        Assert.Empty(panel.Highlighted);
        Assert.Empty(panel.Others);

        // The reference is kept, and so is the picker, so the panel can name her while
        // asking for a filter back.
        Assert.NotEmpty(panel.Selectable);

        SimilarityPanelModel looser = RecruitmentSimilarity.BuildPanel(
            model,
            players,
            108,
            new SimilarityFilters(SameProfile: true, SamePosition: true, ExcludeSameTeam: false),
            null,
            RecruitmentSimilarity.DefaultTopN);

        Assert.Equal(SimilarityPanelState.Ready, looser.State);
        Assert.Equal(110, Assert.Single(looser.Highlighted).Player.PlayerId);
    }

    [Fact]
    public void BuildPanel_NamesEveryGapWithItsFeatureLabel()
    {
        var (model, players) = GapCohort();

        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model, players, 201, SimilarityFilters.None, null, RecruitmentSimilarity.DefaultTopN);

        SimilarityNeighborRow row = Assert.Single(
            panel.Highlighted.Concat(panel.Others),
            candidate => candidate.Player.PlayerId == 202);

        // The French label of the feature set, not the raw code: a lookup that fell back to
        // the code would read "GOALS_7M" on screen.
        var expected = RecruitmentFeatureSet.All(RecruitmentPopulation.Field)
            .ToDictionary(feature => feature.Code, feature => feature.Label, StringComparer.Ordinal);
        Assert.NotEmpty(row.TopDifferences);
        Assert.All(
            row.TopDifferences,
            gap => Assert.Equal(expected[gap.FeatureCode], gap.Label));
        Assert.Equal("Buts 7m", row.TopDifferences[0].Label);
    }

    // ── Fixtures ─────────────────────────────────────────────────────────────

    private sealed record Member(
        int PlayerId,
        int Cluster,
        string Name,
        int TeamId,
        string PositionCode,
        double[] Vector);

    private static readonly IReadOnlyList<string> FieldCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field)
            .Select(feature => feature.Code)
            .ToList();

    private static readonly IReadOnlyList<string> GoalkeeperCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Goalkeeper)
            .Select(feature => feature.Code)
            .ToList();

    /// <summary>
    /// Twelve field players in two clusters of six, every vector in the plane of the first
    /// two features so the ranking seen from 101 is <see cref="RankedFromReference"/>.
    /// 101 is in team 77 with 103 and 105, and plays ARG like 102, 105, 106, 107, 109, 111
    /// and 112 — two different sets, so neither identity filter can pass for the other.
    /// </summary>
    /// <param name="size">
    ///   Number of players kept, from the top of the list. The default is the whole cohort;
    ///   a smaller size is how the <c>MinCohortForSimilarity</c> floor is exercised.
    /// </param>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players)
        Cohort(int size = 12)
    {
        (int Id, int Cluster, double X, double Y, string Name, int Team, string Position)[] rows =
        [
            (101, 0,  1.0,  0.0, "Alice Martin",   ReferenceTeamId, "ARG"),
            (102, 0,  0.9,  0.1, "Berthe Dubois",  OtherTeamId,     "ARG"),
            (103, 0,  0.8,  0.2, "Chloe Lefevre",  ReferenceTeamId, "ARD"),
            (104, 0,  0.6,  0.4, "Diane Roux",     OtherTeamId,     "ARD"),
            (105, 0,  0.4,  0.6, "Elise Garnier",  ReferenceTeamId, "ARG"),
            (106, 0,  0.2,  0.8, "Fanny Moreau",   OtherTeamId,     "ARG"),
            (107, 1, -1.0,  0.0, "Gaelle Simon",   ThirdTeamId,     "ARG"),
            (108, 1, -0.9, -0.1, "Hanna Caron",    ThirdTeamId,     "ARD"),
            (109, 1, -0.8, -0.2, "Ines Blanc",     OtherTeamId,     "ARG"),
            (110, 1, -0.6, -0.4, "Jade Noir",      ThirdTeamId,     "ARD"),
            (111, 1, -0.4, -0.6, "Kenza Vert",     ThirdTeamId,     "ARG"),
            (112, 1, -0.2, -0.8, "Lea Bleu",       OtherTeamId,     "ARG")
        ];

        var members = rows
            .Take(size)
            .Select(row => new Member(
                row.Id, row.Cluster, row.Name, row.Team, row.Position, Plane(FieldCodes, row.X, row.Y)))
            .ToList();

        return Build(members, RecruitmentPopulation.Field, FieldCodes, ["Scoreuses", "Defenseuses"]);
    }

    /// <summary>
    /// The same twelve players with no clustering at all: K is null, there is no profile,
    /// and every row carries the <c>NoCluster</c> sentinel — which is exactly what
    /// <c>RecruitmentModelService</c> publishes when no k survives the silhouette guard.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players)
        CohortWithoutClustering()
    {
        var (model, players) = Cohort();
        var clusters = new int[model.ClusterOfRow.Length];
        Array.Fill(clusters, RecruitmentModelService.NoCluster);

        return (
            model with
            {
                KSelection = new KSelection(null, 0.0, []),
                Profiles = [],
                ClusterOfRow = clusters
            },
            players);
    }

    /// <summary>
    /// Ten goalkeepers, on the goalkeeper feature set, with no clustering.  Ten is the
    /// floor, so this fixture also stands for the smallest searchable cohort.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players)
        GoalkeeperCohort()
    {
        var members = Enumerable.Range(0, 10)
            .Select(offset => new Member(
                901 + offset,
                RecruitmentModelService.NoCluster,
                $"Gardienne {901 + offset}",
                OtherTeamId,
                "GB",
                Plane(GoalkeeperCodes, 1.0 - offset * 0.15, offset * 0.1)))
            .ToList();

        return Build(
            members, RecruitmentPopulation.Goalkeeper, GoalkeeperCodes, [], isGoalkeeper: true);
    }

    /// <summary>
    /// Ten field players whose first two rows differ on four named features by known z
    /// gaps: +0.5 on GOALS_IN_PLAY, -2.0 on GOALS_7M, +1.25 on ASSISTS and -0.5 on
    /// INTERCEPTIONS, with the two 0.5 gaps tied so the tie-break is exercised.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players)
        GapCohort()
    {
        double[] reference = Feature(FieldCodes, ("GOALS_IN_PLAY", 1.0));
        double[] neighbor = Feature(
            FieldCodes,
            ("GOALS_IN_PLAY", 1.5),
            ("GOALS_7M", -2.0),
            ("ASSISTS", 1.25),
            ("INTERCEPTIONS", -0.5));

        var members = new List<Member>
        {
            new(201, 0, "Reference Zero", OtherTeamId, "ARG", reference),
            new(202, 0, "Voisine Ecart", OtherTeamId, "ARG", neighbor)
        };

        // Eight more rows so the cohort clears the search floor. They are spread on the
        // plane of the first two features and play no part in the gap assertions.
        members.AddRange(Enumerable.Range(0, 8).Select(offset => new Member(
            203 + offset,
            0,
            $"Figurante {203 + offset}",
            OtherTeamId,
            "ARG",
            Plane(FieldCodes, 1.0 - offset * 0.2, 0.2 + offset * 0.1))));

        return Build(members, RecruitmentPopulation.Field, FieldCodes, ["Scoreuses"]);
    }

    /// <summary>A vector carrying <paramref name="x"/> and <paramref name="y"/> on the first two features.</summary>
    private static double[] Plane(IReadOnlyList<string> codes, double x, double y)
    {
        var vector = new double[codes.Count];
        vector[0] = x;
        vector[1] = y;
        return vector;
    }

    /// <summary>A vector carrying the named features and zero — the cohort mean — elsewhere.</summary>
    private static double[] Feature(
        IReadOnlyList<string> codes,
        params (string Code, double Z)[] values)
    {
        var vector = new double[codes.Count];
        foreach ((string code, double z) in values)
        {
            int index = codes.ToList().IndexOf(code);
            Assert.True(index >= 0, $"Unknown feature code '{code}'.");
            vector[index] = z;
        }

        return vector;
    }

    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players) Build(
        IReadOnlyList<Member> members,
        RecruitmentPopulation population,
        IReadOnlyList<string> codes,
        IReadOnlyList<string> profileNames,
        bool isGoalkeeper = false)
    {
        double[][] values = members.Select(member => member.Vector).ToArray();
        int[] clusterOfRow = members.Select(member => member.Cluster).ToArray();

        var profiles = new List<ClusterProfile>(profileNames.Count);
        for (int cluster = 0; cluster < profileNames.Count; cluster++)
        {
            int[] rows = Enumerable.Range(0, members.Count)
                .Where(row => clusterOfRow[row] == cluster)
                .ToArray();
            Assert.NotEmpty(rows);

            var centroid = new double[codes.Count];
            foreach (int row in rows)
            {
                for (int feature = 0; feature < centroid.Length; feature++)
                {
                    centroid[feature] += values[row][feature] / rows.Length;
                }
            }

            // AxisScores stays empty: nothing in the Similarite sub-tab reads an axis, and
            // filling it would claim this fixture exercises the labeller, which it does not.
            profiles.Add(new ClusterProfile(
                cluster,
                profileNames[cluster],
                rows.Length,
                centroid,
                new Dictionary<string, double>(),
                rows.Take(3).Select(row => members[row].PlayerId).ToList()));
        }

        var model = new RecruitmentModel(
            new RecruitmentCohort(
                population,
                NormalizationMode.Per60,
                EligibilityPreset.Large,
                members.Select(member => new FeatureVector(member.PlayerId, [], 0)).ToList().AsReadOnly(),
                [],
                1.0),
            new ScaledMatrix(
                values,
                new double[codes.Count],
                Enumerable.Repeat(1.0, codes.Count).ToArray(),
                codes),
            new KSelection(profileNames.Count == 0 ? null : (int?)profileNames.Count, 0.42, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players = members.ToDictionary(
            member => member.PlayerId,
            member => new PlayerGlobalStatsDto
            {
                PlayerId = member.PlayerId,
                FullName = member.Name,
                TeamId = member.TeamId,
                TeamName = $"Club {member.TeamId}",
                PositionCode = member.PositionCode,
                PositionName = member.PositionCode == "ARG" ? "Arriere gauche"
                    : member.PositionCode == "ARD" ? "Arriere droite"
                    : "Gardienne",
                IsGoalkeeper = isGoalkeeper
            });

        return (model, players);
    }
}
