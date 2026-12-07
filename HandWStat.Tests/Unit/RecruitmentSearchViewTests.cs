using System.Reflection;
using HandWStat.Components.Shared;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for RecruitmentSearch (Task 13) — the engine and the view model of the
// Recherche sub-tab.
//
// The fixture is a cohort of twelve field players whose weighted columns are all
// CONSTANT except TOTAL_GOALS and SHOT_RATE, so a constant column takes Score's
// 0.5 path and the whole ranking is a function of those two features alone.  It
// is written out in RankedByScore rather than recomputed by the tests.
//
// Two players sit at the bottom with identical rows, and they stand in the
// cohort in DESCENDING PlayerId order, which is what makes the tie-break
// observable.
//
// Broken-impl column (what a wrong implementation produces instead):
//   Run_FiltersByPosition                          → every position kept, or ARD kept too
//   Run_FiltersByMaxAge                            → 106, whose age is unknown, let through
//   Run_FiltersByCluster                           → cluster 0 read as "no criterion", or
//                                                    111 (NoCluster) swept into a cluster
//   Run_FiltersByTeamIds                           → an empty set read as "no club matches",
//                                                    or a null TeamId let through
//   Run_AppliesRateThresholdOnZeroToHundredScale   → a 55 threshold matching all eleven
//                                                    players who have a rate at all
//   Run_DoesNotRecomputeScoresWhenFiltersChange    → 102 scores 69.3 unfiltered and 72.6
//                                                    once her club is the only one kept
//   Run_NoMatch_ReturnsEmpty                       → a candidate invented, or an
//                                                    always-empty function
//   Run_OrdersByScoreDescendingThenPlayerId        → 112 before 111, or ascending scores
//   WeightEditor_Reset_RestoresNotebookDefaults    → the shared default table mutated by an
//                                                    edit, so a reset restores the edit
//   Run_NeverExposesContractAvailabilityField      → a sixth criterion, or a candidate field,
//                                                    naming an end-of-contract status the API
//                                                    does not carry
//   Run_UnknownThresholdCode_Throws                → the threshold silently dropped, so the
//                                                    coach's filter stops applying in silence
//   Run_TopN_TruncatesToTheBest                    → the whole cohort returned
//   ScoreCohort_BestPossiblePlayerReachesOneHundred→ 55.56 with Clustered(population), or 90
//                                                    with an unnormalised weight table
//   ScoreCohort_EveryWeightZero_...                → a KeyNotFoundException in the breakdown
//   ScoreCohort_Goalkeepers_...                    → the field feature columns read on a
//                                                    goalkeeper cohort, or the field
//                                                    threshold codes accepted there
//   Sanitize_*                                     → see each test
//   BuildPanel_*                                   → see each test
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentSearchViewTests
{
    private const int FollowedTeamId = 77;
    private const int OtherTeamId = 12;
    private const int ThirdTeamId = 31;

    /// <summary>
    /// The whole cohort ranked by compatibility score, best first.  TOTAL_GOALS (weight
    /// 0.2778 once normalized) and SHOT_RATE (0.1667) are the only weighted columns whose
    /// values differ, so this order is theirs — ASSISTS has one player with no value, and
    /// the cohort median it is imputed to is the value every other player carries, which
    /// leaves that column constant too.  111 and 112 are tied and separated by PlayerId.
    /// </summary>
    private static readonly int[] RankedByScore =
        [101, 102, 103, 106, 108, 104, 105, 107, 109, 110, 111, 112];

    // ── The four identity and profile criteria ───────────────────────────────

    [Fact]
    public void Run_FiltersByPosition()
    {
        var (model, players, scores) = Cohort();

        IReadOnlyList<ScoreBreakdown> filtered = RecruitmentSearch.Run(
            model,
            players,
            scores,
            RecruitmentSearchCriteria.None with { PositionCode = "ARG" },
            50);

        Assert.Equal(
            new[] { 101, 102, 106, 105, 107, 109, 111, 112 },
            filtered.Select(candidate => candidate.PlayerId));
        Assert.All(
            filtered,
            candidate => Assert.Equal("ARG", players[candidate.PlayerId].PositionCode));

        // The four ARD players are reachable on the same cohort, so it is this criterion
        // that removed them and not the cohort that lacks them.
        Assert.Equal(
            RankedByScore,
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 50)
                .Select(candidate => candidate.PlayerId));
    }

    [Fact]
    public void Run_FiltersByMaxAge()
    {
        var (model, players, scores) = Cohort();
        Assert.Null(players[106].Age);

        IReadOnlyList<ScoreBreakdown> filtered = RecruitmentSearch.Run(
            model,
            players,
            scores,
            RecruitmentSearchCriteria.None with { MaxAge = 22 },
            50);

        Assert.Equal(
            new[] { 101, 104, 107, 109, 111, 112 },
            filtered.Select(candidate => candidate.PlayerId));

        // 106 has no age at all: null is NotApplicable, so she can neither clear the
        // ceiling nor be guessed at.  Without the ceiling she is in the result, so it is
        // the criterion that drops her.
        Assert.DoesNotContain(106, filtered.Select(candidate => candidate.PlayerId));
        Assert.Contains(
            106,
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 50)
                .Select(candidate => candidate.PlayerId));
    }

    [Fact]
    public void Run_FiltersByCluster()
    {
        var (model, players, scores) = Cohort();

        // 0 is a real cluster id: an implementation testing the id for truthiness, rather
        // than the nullable for presence, would read this as "no criterion".
        IReadOnlyList<ScoreBreakdown> first = RecruitmentSearch.Run(
            model, players, scores, RecruitmentSearchCriteria.None with { ClusterId = 0 }, 50);
        Assert.Equal(
            new[] { 101, 102, 103, 106, 104, 105 },
            first.Select(candidate => candidate.PlayerId));

        IReadOnlyList<ScoreBreakdown> second = RecruitmentSearch.Run(
            model, players, scores, RecruitmentSearchCriteria.None with { ClusterId = 1 }, 50);
        Assert.Equal(
            new[] { 108, 107, 109, 110, 112 },
            second.Select(candidate => candidate.PlayerId));

        // 111 belongs to no cluster — the NoCluster sentinel, which is -1 and not 0 — so
        // she is in neither group, while the unfiltered search finds her.
        Assert.Equal(RecruitmentModelService.NoCluster, model.ClusterOfRow[^1]);
        Assert.DoesNotContain(111, first.Concat(second).Select(candidate => candidate.PlayerId));
        Assert.Contains(
            111,
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 50)
                .Select(candidate => candidate.PlayerId));
    }

    [Fact]
    public void Run_FiltersByTeamIds()
    {
        var (model, players, scores) = Cohort();

        IReadOnlyList<ScoreBreakdown> filtered = RecruitmentSearch.Run(
            model,
            players,
            scores,
            RecruitmentSearchCriteria.None with { TeamIds = new[] { FollowedTeamId, ThirdTeamId } },
            50);

        Assert.Equal(
            new[] { 101, 103, 108, 105, 107, 110, 111 },
            filtered.Select(candidate => candidate.PlayerId));

        // An empty set is no constraint, the reading every chip filter of this app gives it,
        // and not "no club matches".
        Assert.Equal(
            RankedByScore,
            RecruitmentSearch.Run(
                    model,
                    players,
                    scores,
                    RecruitmentSearchCriteria.None with { TeamIds = Array.Empty<int>() },
                    50)
                .Select(candidate => candidate.PlayerId));

        // A player the API returned without a club cannot be in a chosen club, so she is
        // dropped rather than let through.
        var directory = new Dictionary<int, PlayerGlobalStatsDto>(players)
        {
            [101] = Clone(players[101], teamId: null)
        };
        Assert.DoesNotContain(
            101,
            RecruitmentSearch.Run(
                    model,
                    directory,
                    scores,
                    RecruitmentSearchCriteria.None with { TeamIds = new[] { FollowedTeamId } },
                    50)
                .Select(candidate => candidate.PlayerId));
    }

    // ── Thresholds are on the feature scale ──────────────────────────────────

    [Fact]
    public void Run_AppliesRateThresholdOnZeroToHundredScale()
    {
        var (model, players, scores) = Cohort();

        // SHOT_RATE is 80 for five players, 40 for six and absent for 107, because
        // RecruitmentFeatureSet.NormalizeRate passes the API's own 0-100 value through.
        Assert.Equal(80.0, Raw(model, 101, "SHOT_RATE"));
        Assert.Equal(40.0, Raw(model, 104, "SHOT_RATE"));
        Assert.Null(Raw(model, 107, "SHOT_RATE"));

        IReadOnlyList<ScoreBreakdown> filtered = RecruitmentSearch.Run(
            model,
            players,
            scores,
            Thresholds(("SHOT_RATE", 55.0)),
            50);

        Assert.Equal(
            new[] { 101, 102, 103, 106, 108 },
            filtered.Select(candidate => candidate.PlayerId));

        // The same number read as a 0-1 rate would be cleared by every player who has a
        // rate at all: 0.55 on the feature's own scale is what that reading amounts to, and
        // it does match eleven of the twelve here.
        Assert.Equal(
            11,
            RecruitmentSearch.Run(model, players, scores, Thresholds(("SHOT_RATE", 0.55)), 50).Count);

        // 107 has no rate: an unverifiable threshold is not a satisfied one, and the
        // missing value is never read as a zero either — both readings would be wrong here,
        // and without a threshold she is in the result.
        Assert.DoesNotContain(107, filtered.Select(candidate => candidate.PlayerId));
        Assert.Contains(
            107,
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 50)
                .Select(candidate => candidate.PlayerId));

        // A count threshold is on the count's own scale, which is the cohort's /60 values.
        Assert.Equal(
            new[] { 101, 102, 103 },
            RecruitmentSearch.Run(model, players, scores, Thresholds(("TOTAL_GOALS", 8.0)), 50)
                .Select(candidate => candidate.PlayerId));

        // Every threshold must hold, not just one of them.
        Assert.Equal(
            new[] { 101, 102, 103 },
            RecruitmentSearch.Run(
                    model,
                    players,
                    scores,
                    Thresholds(("TOTAL_GOALS", 8.0), ("SHOT_RATE", 55.0)),
                    50)
                .Select(candidate => candidate.PlayerId));
    }

    [Fact]
    public void Run_UnknownThresholdCode_Throws()
    {
        var (model, players, scores) = Cohort();

        // A goalkeeper code on a field cohort — what a population switch leaves behind.
        // It is refused, not skipped: a criterion that silently stops applying is the
        // defect class RecruitmentScoring.Score already rejects for weights.
        ArgumentException thrown = Assert.Throws<ArgumentException>(() =>
            RecruitmentSearch.Run(model, players, scores, Thresholds(("GK_SAVE_RATE", 60.0)), 50));
        Assert.Contains("GK_SAVE_RATE", thrown.Message, StringComparison.Ordinal);

        // And so is a threshold that is not a number: it would match nobody without saying so.
        Assert.Throws<ArgumentException>(() =>
            RecruitmentSearch.Run(model, players, scores, Thresholds(("SHOT_RATE", double.NaN)), 50));
    }

    // ── §7.6: a score does not move because another player was filtered out ──

    [Fact]
    public void Run_DoesNotRecomputeScoresWhenFiltersChange()
    {
        var (model, players, scores) = Cohort();

        // Club 12 keeps five players and removes 101, who holds the cohort's TOTAL_GOALS
        // maximum — so a search that re-min-maxed its own subset would move every kept
        // score, 102's most of all, since she becomes the new maximum.
        RecruitmentSearchCriteria criteria =
            RecruitmentSearchCriteria.None with { TeamIds = new[] { OtherTeamId } };

        // Captured as plain numbers BEFORE the search, so what follows compares values and
        // not object identity: a search that recomputed would hand back other numbers.
        Dictionary<int, double> wholeCohort =
            scores.ToDictionary(score => score.PlayerId, score => score.Score);
        Dictionary<int, double> wholeGoals = scores.ToDictionary(
            score => score.PlayerId, score => score.Contributions["TOTAL_GOALS"]);

        IReadOnlyList<ScoreBreakdown> filtered =
            RecruitmentSearch.Run(model, players, scores, criteria, 50);
        Assert.Equal(
            new[] { 102, 106, 104, 109, 112 },
            filtered.Select(candidate => candidate.PlayerId));

        // Every kept score is the score of the whole cohort, to the bit, and so is the
        // contribution of the feature the removed player held the maximum of.
        foreach (ScoreBreakdown candidate in filtered)
        {
            Assert.Equal(wholeCohort[candidate.PlayerId], candidate.Score);
            Assert.Equal(wholeGoals[candidate.PlayerId], candidate.Contributions["TOTAL_GOALS"]);
        }

        // And the fixture really does discriminate: scoring those five players as a cohort
        // of their own gives 102 a different number, which is the defect this pins.
        IReadOnlyList<FeatureVector> subset = model.Cohort.Eligible
            .Where(row => filtered.Any(candidate => candidate.PlayerId == row.PlayerId))
            .ToList();
        RecruitmentModel subModel =
            model with { Cohort = model.Cohort with { Eligible = subset } };

        IReadOnlyList<ScoreBreakdown> recomputed = RecruitmentSearch.ScoreCohort(
            subModel, RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field));

        Assert.NotEqual(
            scores.Single(score => score.PlayerId == 102).Score,
            recomputed.Single(score => score.PlayerId == 102).Score);
    }

    // ── The two refusals, and the order ──────────────────────────────────────

    [Fact]
    public void Run_NoMatch_ReturnsEmpty()
    {
        var (model, players, scores) = Cohort();

        // The youngest ARD player is 19, so an ARD under 18 is nobody.
        Assert.Empty(RecruitmentSearch.Run(
            model,
            players,
            scores,
            RecruitmentSearchCriteria.None with { PositionCode = "ARD", MaxAge = 18 },
            50));

        // One year of slack and the same search finds her, so the empty list above is the
        // criteria and not an always-empty function.
        Assert.Equal(
            104,
            Assert.Single(RecruitmentSearch.Run(
                    model,
                    players,
                    scores,
                    RecruitmentSearchCriteria.None with { PositionCode = "ARD", MaxAge = 19 },
                    50))
                .PlayerId);
    }

    [Fact]
    public void Run_OrdersByScoreDescendingThenPlayerId()
    {
        var (model, players, scores) = Cohort();

        IReadOnlyList<ScoreBreakdown> ranked =
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 50);

        Assert.Equal(RankedByScore, ranked.Select(candidate => candidate.PlayerId));
        Assert.Equal(
            ranked.Select(candidate => candidate.Score).OrderByDescending(score => score),
            ranked.Select(candidate => candidate.Score));

        // 111 and 112 have identical rows and therefore identical scores, and they stand in
        // the cohort as 112 then 111 — so an implementation that left tied players in the
        // cohort's own order would answer 112 before 111.
        Assert.Equal(
            new[] { 112, 111 },
            model.Cohort.Eligible.TakeLast(2).Select(row => row.PlayerId));
        Assert.Equal(
            scores.Single(score => score.PlayerId == 111).Score,
            scores.Single(score => score.PlayerId == 112).Score);
        Assert.Equal(new[] { 111, 112 }, ranked.TakeLast(2).Select(candidate => candidate.PlayerId));
    }

    [Fact]
    public void Run_TopN_TruncatesToTheBest()
    {
        var (model, players, scores) = Cohort();

        Assert.Equal(
            RankedByScore.Take(4),
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 4)
                .Select(candidate => candidate.PlayerId));

        Assert.Empty(
            RecruitmentSearch.Run(model, players, scores, RecruitmentSearchCriteria.None, 0));
    }

    // ── The scorer is driven correctly ───────────────────────────────────────

    [Fact]
    public void ScoreCohort_BestPossiblePlayerReachesOneHundred()
    {
        // Three players: one at the cohort's best on every weighted feature, one at its
        // worst, one between.  The best possible score is 100 only if ScoreCohort passes
        // All(population) — Clustered(population) drops TOTAL_GOALS and SHOT_RATE, which
        // Score rejects outright — and only if it normalizes the table first, because the
        // raw field table sums to 0.90 and would cap her at 90.
        IReadOnlyDictionary<string, double> weights =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field);
        Assert.Equal(0.90, weights.Values.Sum(), 10);

        RecruitmentModel model = ModelOf(
        [
            Vector(301, Extremes(best: true)),
            Vector(302, Extremes(best: false)),
            Vector(303, Middle())
        ]);

        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(model, weights);

        Assert.Equal(100.0, scores.Single(score => score.PlayerId == 301).Score, 6);
        Assert.Equal(0.0, scores.Single(score => score.PlayerId == 302).Score, 6);

        // Every weighted criterion is in the breakdown, and they sum to the score.
        foreach (ScoreBreakdown score in scores)
        {
            Assert.Equal(
                weights.Keys.OrderBy(code => code, StringComparer.Ordinal),
                score.Contributions.Keys.OrderBy(code => code, StringComparer.Ordinal));
            Assert.Equal(score.Score, score.Contributions.Values.Sum(), 6);
        }
    }

    [Fact]
    public void ScoreCohort_EveryWeightZero_KeepsAContributionForEveryCriterion()
    {
        var (model, players, _) = Cohort();

        // A coach who drags every slider to zero. The panel indexes Contributions[code] for
        // every weighted criterion with no ContainsKey check, so an empty breakdown here
        // would be a KeyNotFoundException on screen.
        IReadOnlyDictionary<string, double> zeroed = RecruitmentSearch
            .DefaultWeights(RecruitmentPopulation.Field)
            .Keys
            .ToDictionary(code => code, _ => 0.0, StringComparer.Ordinal);

        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(model, zeroed);

        Assert.All(scores, score => Assert.Equal(0.0, score.Score));
        Assert.All(
            scores,
            score => Assert.Equal(
                zeroed.Keys.OrderBy(code => code, StringComparer.Ordinal),
                score.Contributions.Keys.OrderBy(code => code, StringComparer.Ordinal)));
        Assert.All(scores, score => Assert.All(score.Contributions.Values, value => Assert.Equal(0.0, value)));

        // And the panel reports no coverage rather than a zero coverage: with no weighted
        // criterion left, there is no denominator to divide by.
        SearchPanelModel panel = RecruitmentSearch.BuildPanel(
            model, players, scores, zeroed, RecruitmentSearchCriteria.None, null,
            RecruitmentSearch.DefaultTopN);

        Assert.Equal(SearchPanelState.Ready, panel.State);
        Assert.All(panel.Candidates, row => Assert.Null(row.FeatureCoverage));
        Assert.All(panel.Candidates, row => Assert.Empty(row.MissingFeatures));
        Assert.All(
            panel.Candidates,
            row => Assert.Equal(zeroed.Count, row.Contributions.Count));
    }

    [Fact]
    public void ScoreCohort_Goalkeepers_UsesTheGoalkeeperTableAndItsOwnFeatureColumns()
    {
        // The goalkeeper population has nine features of its own, in their own index
        // namespace, and six of them carry weight. A scorer that resolved columns against
        // the field feature set would read the wrong ones here.
        IReadOnlyList<FeatureDefinition> features =
            RecruitmentFeatureSet.All(RecruitmentPopulation.Goalkeeper);
        IReadOnlyDictionary<string, double> weights =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Goalkeeper);

        double?[] Row(bool? best)
        {
            var raw = new double?[features.Count];
            Array.Fill(raw, 1.0);

            for (int column = 0; column < features.Count; column++)
            {
                if (!weights.ContainsKey(features[column].Code))
                {
                    continue;
                }

                raw[column] = best is not { } extreme
                    ? 50.0
                    : features[column].LowerIsBetter == extreme ? 0.0 : 100.0;
            }

            return raw;
        }

        var model = new RecruitmentModel(
            new RecruitmentCohort(
                RecruitmentPopulation.Goalkeeper,
                NormalizationMode.PerMatch,
                EligibilityPreset.Large,
                new List<FeatureVector>
                {
                    Vector(901, Row(true)),
                    Vector(902, Row(false)),
                    Vector(903, Row(null))
                }.AsReadOnly(),
                [],
                1.0),
            new ScaledMatrix(
                Enumerable.Range(0, 3).Select(_ => new double[features.Count]).ToArray(),
                new double[features.Count],
                Enumerable.Repeat(1.0, features.Count).ToArray(),
                features.Select(feature => feature.Code).ToList()),
            new KSelection(null, 0.0, []),
            [],
            Enumerable.Repeat(RecruitmentModelService.NoCluster, 3).ToArray());

        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(model, weights);
        Assert.Equal(100.0, scores.Single(score => score.PlayerId == 901).Score, 6);
        Assert.Equal(0.0, scores.Single(score => score.PlayerId == 902).Score, 6);

        SearchPanelModel panel = RecruitmentSearch.BuildPanel(
            model, null, scores, weights, RecruitmentSearchCriteria.None, null, 12);

        Assert.Equal(SearchPanelState.Ready, panel.State);
        Assert.Equal(RecruitmentPopulation.Goalkeeper, panel.Population);
        Assert.Equal(9, panel.FeatureCount);
        Assert.Equal(6, panel.WeightedFeatures.Count);
        Assert.Equal(
            new[] { "GK_SAVES", "GK_SAVE_RATE", "GK_PENALTY_SAVE_RATE", "GK_RELAUNCH_ASSISTS" },
            panel.ThresholdFeatures.Select(feature => feature.Code));

        // The directory is null here, so every candidate is named by her id rather than
        // left blank, and the count unit is this cohort's own mode.
        Assert.Equal("Joueuse #901", panel.Candidates[0].Player.Name);
        Assert.Equal(
            "100 /match",
            panel.Candidates[0].Contributions.Single(part => part.FeatureCode == "GK_SAVES").RawText);

        // And a field code is refused on this cohort, the mirror of the goalkeeper code
        // refused on a field one.
        Assert.Throws<ArgumentException>(() =>
            RecruitmentSearch.Run(model, null, scores, Thresholds(("SHOT_RATE", 50.0)), 12));
    }

    // ── The weight editor ────────────────────────────────────────────────────

    [Fact]
    public void WeightEditor_Reset_RestoresNotebookDefaults()
    {
        foreach (RecruitmentPopulation population in Enum.GetValues<RecruitmentPopulation>())
        {
            IReadOnlyDictionary<string, double> expected =
                population == RecruitmentPopulation.Field
                    ? RecruitmentScoring.DefaultFieldWeights
                    : RecruitmentScoring.DefaultGoalkeeperWeights;

            // A snapshot taken before anything is edited, so the comparison below is against
            // values captured from the table and not against the table itself.
            var snapshot = expected.ToDictionary(
                entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

            IReadOnlyDictionary<string, double> defaults = RecruitmentSearch.DefaultWeights(population);
            AssertWeights(snapshot, defaults);
            Assert.True(RecruitmentSearch.IsDefaultWeights(population, defaults));

            string edited = snapshot.Keys.OrderBy(code => code, StringComparer.Ordinal).First();
            IReadOnlyDictionary<string, double> changed =
                RecruitmentSearch.WithWeight(defaults, edited, RecruitmentSearch.MaxWeight);

            Assert.Equal(RecruitmentSearch.MaxWeight, changed[edited]);
            Assert.False(RecruitmentSearch.IsDefaultWeights(population, changed));

            // The edit went to a copy: WithWeight casting its input back to a Dictionary
            // would have changed the shared default table, and the reset below would then
            // restore the edit instead of the notebook.
            AssertWeights(snapshot, RecruitmentSearch.DefaultWeights(population));
            Assert.True(
                RecruitmentSearch.IsDefaultWeights(
                    population, RecruitmentSearch.DefaultWeights(population)));
        }

        // The two populations do not share a table, so a reset in one cannot hand the other
        // population's codes to the scorer.
        Assert.False(RecruitmentSearch.IsDefaultWeights(
            RecruitmentPopulation.Field,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Goalkeeper)));

        // The field table is the raw notebook table — sum 0.90, not 1 — because
        // ScoreCohort normalizes it. The goalkeeper preset already sums to 1.
        Assert.Equal(
            0.90,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field).Values.Sum(),
            10);
        Assert.Equal(
            1.0,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Goalkeeper).Values.Sum(),
            10);
    }

    [Fact]
    public void WeightEditor_NegativeOrNonFiniteWeight_IsRejected()
    {
        IReadOnlyDictionary<string, double> defaults =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field);

        // Direction belongs on FeatureDefinition.LowerIsBetter; Normalize and Score both
        // reject a negative weight, so the editor must not be able to build one.
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RecruitmentSearch.WithWeight(defaults, "ASSISTS", -0.1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RecruitmentSearch.WithWeight(defaults, "ASSISTS", double.NaN));

        // Zero is a legitimate setting and is not refused.
        Assert.Equal(0.0, RecruitmentSearch.WithWeight(defaults, "ASSISTS", 0.0)["ASSISTS"]);
    }

    [Fact]
    public void WeightEditor_NormalizedShare_IsTheWeightTheScoreUsed()
    {
        IReadOnlyDictionary<string, double> defaults =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field);

        // 0.25 of a raw total of 0.90.
        Assert.Equal(0.25 / 0.90, RecruitmentSearch.NormalizedShare(defaults, "TOTAL_GOALS")!.Value, 10);
        Assert.Null(RecruitmentSearch.NormalizedShare(defaults, "GK_SAVE_RATE"));

        // Every weight at zero leaves no share to report, and no division by zero.
        IReadOnlyDictionary<string, double> zeroed =
            defaults.Keys.ToDictionary(code => code, _ => 0.0, StringComparer.Ordinal);
        Assert.Null(RecruitmentSearch.NormalizedShare(zeroed, "TOTAL_GOALS"));
        Assert.Equal("n/a", RecruitmentSearch.ShareText(null));
    }

    // ── End-of-contract availability is out of scope and stays out ───────────

    [Fact]
    public void Run_NeverExposesContractAvailabilityField()
    {
        // The user ruled end-of-contract availability — "libre en fin de saison" — out of
        // scope because the API carries no such field. This test exists so that nobody
        // surfaces one, and so that no proxy is derived for it.
        Assert.Equal(
            new[] { "ClusterId", "MaxAge", "MinThresholds", "PositionCode", "TeamIds" },
            typeof(RecruitmentSearchCriteria)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal));

        // Vocabulary an end-of-contract field would be named in, and nothing wider: a
        // legitimate member such as IsClusterFilterAvailable must not trip this.
        string[] forbidden =
            ["contrat", "contract", "libre", "freeagent", "expir", "findesaison", "endofseason"];

        foreach (Type type in new[]
                 {
                     typeof(RecruitmentSearchCriteria),
                     typeof(SearchCandidateRow),
                     typeof(SearchContribution),
                     typeof(SearchPlayer),
                     typeof(SearchPanelModel)
                 })
        {
            foreach (PropertyInfo property in type.GetProperties(
                         BindingFlags.Public | BindingFlags.Instance))
            {
                string name = new string(
                    property.Name.Where(char.IsLetter).ToArray()).ToLowerInvariant();
                Assert.DoesNotContain(
                    forbidden,
                    token => name.Contains(token, StringComparison.Ordinal));
            }
        }
    }

    // ── Sanitize: what the loaded model cannot honour ────────────────────────

    [Fact]
    public void Sanitize_DropsAClusterTheModelHasNoProfileFor()
    {
        var (model, _, _) = Cohort();

        // Cluster 1 exists, so it survives — and the same instance comes back, which is
        // what keeps a caller's memoisation on the criteria from missing every render.
        RecruitmentSearchCriteria kept = RecruitmentSearchCriteria.None with { ClusterId = 1 };
        Assert.Same(kept, RecruitmentSearch.Sanitize(kept, model, [], []));

        // Cluster 7 does not: a population or preset switch retrains with its own k.
        Assert.Null(RecruitmentSearch
            .Sanitize(RecruitmentSearchCriteria.None with { ClusterId = 7 }, model, [], [])
            .ClusterId);

        // Nor does any cluster on a cohort that carries no clustering at all.
        RecruitmentModel unclustered = model with
        {
            KSelection = new KSelection(null, 0.0, []),
            Profiles = []
        };
        Assert.Null(RecruitmentSearch.Sanitize(kept, unclustered, [], []).ClusterId);
    }

    [Fact]
    public void Sanitize_DropsThresholdsOfTheOtherPopulation()
    {
        var (model, players, scores) = Cohort();

        RecruitmentSearchCriteria stale =
            Thresholds(("SHOT_RATE", 55.0), ("GK_SAVE_RATE", 60.0));

        RecruitmentSearchCriteria clean = RecruitmentSearch.Sanitize(stale, model, [], []);

        Assert.Equal(new[] { "SHOT_RATE" }, clean.MinThresholds!.Keys);

        // Which is exactly what keeps Run from throwing on a table left over from the other
        // population: the same criteria it refuses, sanitized, is applied.
        Assert.Throws<ArgumentException>(
            () => RecruitmentSearch.Run(model, players, scores, stale, 50));
        Assert.Equal(
            new[] { 101, 102, 103, 106, 108 },
            RecruitmentSearch.Run(model, players, scores, clean, 50)
                .Select(candidate => candidate.PlayerId));
    }

    // ── Sanitize: criteria the controls can no longer display ────────────────
    //
    // The defect these pin: position and club used to be kept on the reasoning
    // that, being checked against the player directory, they "can only fail to
    // match, never fail to apply". That premise is wrong once the control cannot
    // display the value. Pick a position on the field cohort, switch to
    // Gardiennes, and the choice list rebuilds to {GB}: neither the stale option
    // nor "Tous les postes" carries `selected`, so the browser shows the first
    // one, while Run still applies the stale code and the panel reports "aucune
    // des N joueuses eligibles ne passe les criteres retenus" — with every
    // visible control reading "no criterion".

    [Fact]
    public void Sanitize_DropsAPositionTheCohortCannotOffer()
    {
        var (model, _, _) = Cohort();
        var keeperChoices = new[] { new ChipOption<string>("GB", "Gardienne") };

        RecruitmentSearchCriteria stale =
            RecruitmentSearchCriteria.None with { PositionCode = "ARG" };

        Assert.Null(RecruitmentSearch
            .Sanitize(stale, model, keeperChoices, [])
            .PositionCode);

        // Offered by the cohort: kept, and the same instance comes back so a
        // caller's memoisation on the criteria does not miss every render.
        var fieldChoices = new[]
        {
            new ChipOption<string>("ARG", "Arriere gauche"),
            new ChipOption<string>("ARD", "Arriere droite"),
        };
        Assert.Same(stale, RecruitmentSearch.Sanitize(stale, model, fieldChoices, []));
    }

    [Fact]
    public void Sanitize_DropsClubsTheCohortCannotOffer()
    {
        var (model, _, _) = Cohort();
        var choices = new[]
        {
            new ChipOption<int>(OtherTeamId, "Other"),
            new ChipOption<int>(ThirdTeamId, "Third"),
        };

        // 9999 left the cohort when the scope changed. MultiChipFilter renders no
        // chip for it AND leaves "Tous les clubs" inactive, so the filter would be
        // invisible and unremovable.
        RecruitmentSearchCriteria stale =
            RecruitmentSearchCriteria.None with { TeamIds = [OtherTeamId, 9999] };

        RecruitmentSearchCriteria clean =
            RecruitmentSearch.Sanitize(stale, model, [], choices);

        Assert.Equal(new[] { OtherTeamId }, clean.TeamIds);

        // All offered: kept as-is.
        RecruitmentSearchCriteria valid =
            RecruitmentSearchCriteria.None with { TeamIds = [OtherTeamId, ThirdTeamId] };
        Assert.Same(valid, RecruitmentSearch.Sanitize(valid, model, [], choices));
    }

    [Fact]
    public void Sanitize_WithNoModel_KeepsPositionAndClubs()
    {
        // During a load the choice lists are empty because nothing is known, not
        // because nothing matches. Dropping here would discard a coach's criteria
        // on every transient reload.
        RecruitmentSearchCriteria criteria = RecruitmentSearchCriteria.None with
        {
            PositionCode = "ARG",
            TeamIds = [OtherTeamId],
        };

        Assert.Same(criteria, RecruitmentSearch.Sanitize(criteria, null, [], []));
    }

    [Fact]
    public void BuildPanel_PositionTheCohortCannotOffer_RanksInsteadOfReportingNoMatch()
    {
        // The end-to-end reading. "PIV" is held by nobody in this cohort, which is
        // the state a population switch leaves behind. Before the fix the panel
        // reported NoMatch while the select displayed "Tous les postes".
        var (model, players, scores) = Cohort();

        SearchPanelModel panel = RecruitmentSearch.BuildPanel(
            model,
            players,
            scores,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            RecruitmentSearchCriteria.None with { PositionCode = "PIV" },
            null,
            12);

        Assert.Null(panel.EffectiveCriteria.PositionCode);
        Assert.Equal(SearchPanelState.Ready, panel.State);
        Assert.Equal(12, panel.MatchCount);

        // And the dropped code is absent from the options, which is precisely why
        // it had to be dropped rather than left to "fail to match".
        Assert.DoesNotContain("PIV", panel.PositionChoices.Select(option => option.Value));
    }

    // ── BuildPanel ───────────────────────────────────────────────────────────

    [Fact]
    public void BuildPanel_NoCohortToRank_ReportsNothingToScore()
    {
        var (model, players, scores) = Cohort();
        IReadOnlyDictionary<string, double> weights =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field);

        foreach (SearchPanelModel panel in new[]
                 {
                     RecruitmentSearch.BuildPanel(
                         null, players, scores, weights, RecruitmentSearchCriteria.None, null, 12),
                     RecruitmentSearch.BuildPanel(
                         model, players, null, weights, RecruitmentSearchCriteria.None, null, 12),
                     RecruitmentSearch.BuildPanel(
                         model, players, scores, weights, RecruitmentSearchCriteria.None, null, 0)
                 })
        {
            Assert.Equal(SearchPanelState.NothingToScore, panel.State);
            Assert.Empty(panel.Candidates);
            Assert.Empty(panel.PositionChoices);
            Assert.Empty(panel.TeamChoices);
            Assert.Empty(panel.ClusterChoices);
        }

        // The same inputs with a model, its scores and a positive topN do rank, so the
        // three readings above are the refusals and not an always-empty panel.
        Assert.Equal(
            SearchPanelState.Ready,
            RecruitmentSearch.BuildPanel(
                    model, players, scores, weights, RecruitmentSearchCriteria.None, null, 12)
                .State);
    }

    [Fact]
    public void BuildPanel_Ready_ReportsWhatWasFoundAndWhatIsMissing()
    {
        var (model, players, scores) = Cohort();

        SearchPanelModel panel = RecruitmentSearch.BuildPanel(
            model,
            players,
            scores,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            RecruitmentSearchCriteria.None,
            FollowedTeamId,
            5);

        Assert.Equal(SearchPanelState.Ready, panel.State);
        Assert.Equal(12, panel.EligibleCount);

        // Twelve pass, five are described: a topN that came back as the match count would
        // make the panel claim it is showing everything.
        Assert.Equal(12, panel.MatchCount);
        Assert.Equal(5, panel.Candidates.Count);
        Assert.Equal(Enumerable.Range(1, 5), panel.Candidates.Select(row => row.Rank));
        Assert.Equal(RankedByScore.Take(5), panel.Candidates.Select(row => row.Player.PlayerId));

        // Each candidate carries her whole breakdown, her own readings, and her profile.
        SearchCandidateRow top = panel.Candidates[0];
        Assert.Equal("Alice Martin", top.Player.Name);
        Assert.Equal("Scoreuses", top.ProfileName);
        Assert.Equal(21, top.Player.Age);
        Assert.Equal(9, top.Contributions.Count);
        Assert.Equal(top.Score, top.Contributions.Sum(part => part.Contribution), 6);
        Assert.Equal(
            top.Contributions.Select(part => part.Contribution).OrderByDescending(value => value),
            top.Contributions.Select(part => part.Contribution));
        Assert.Equal(80.0, top.Contributions.Single(part => part.FeatureCode == "SHOT_RATE").RawValue);
        Assert.Equal("80 %", top.Contributions.Single(part => part.FeatureCode == "SHOT_RATE").RawText);
        Assert.Equal(
            "10 /60",
            top.Contributions.Single(part => part.FeatureCode == "TOTAL_GOALS").RawText);

        // Nothing is missing for her, so coverage is complete and the list is empty — not a
        // zero coverage, which would read as "no data at all".
        Assert.Empty(top.MissingFeatures);
        Assert.Equal(1.0, top.FeatureCoverage);
        Assert.Equal(0, top.ImputedCount);

        // 108 has no assists recorded: her score imputed the cohort median, and the panel
        // says which feature and reports the coverage that follows from it.
        SearchPanelModel wide = RecruitmentSearch.BuildPanel(
            model,
            players,
            scores,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            RecruitmentSearchCriteria.None,
            FollowedTeamId,
            RecruitmentSearch.DefaultTopN);

        SearchCandidateRow gaps = wide.Candidates.Single(row => row.Player.PlayerId == 108);
        Assert.Equal(new[] { "Passes decisives" }, gaps.MissingFeatures);
        Assert.Equal(8.0 / 9.0, gaps.FeatureCoverage!.Value, 10);
        Assert.Equal(1, gaps.ImputedCount);
        Assert.Equal("n/a", gaps.Contributions.Single(part => part.FeatureCode == "ASSISTS").RawText);
        Assert.Equal(17, wide.FeatureCount);

        // The followed team is marked, and marked from the id alone.
        Assert.Equal(
            new[] { 101, 103, 105 },
            wide.Candidates
                .Where(row => row.Player.IsHighlightTeam)
                .Select(row => row.Player.PlayerId)
                .OrderBy(id => id));

        // The criteria choices are the cohort's own, each in a total order.
        Assert.Equal(new[] { "ARD", "ARG" }, wide.PositionChoices.Select(option => option.Value));
        Assert.Equal(new[] { 12, 31, 77 }, wide.TeamChoices.Select(option => option.Value).OrderBy(id => id));
        Assert.Equal(new[] { 0, 1 }, wide.ClusterChoices.Select(option => option.Value));
        Assert.Equal(1.0, wide.TimeCoverage);

        // A minimum is offered on the favourable criteria only: "at least this many
        // turnovers" would select the worst players.
        Assert.Equal(
            new[] { "ASSISTS", "INTERCEPTIONS", "BLOCKS", "NEUTRALISATIONS", "TOTAL_GOALS", "SHOT_RATE" },
            wide.ThresholdFeatures.Select(feature => feature.Code));
        Assert.Equal(9, wide.WeightedFeatures.Count);
    }

    [Fact]
    public void BuildPanel_FiltersLeaveNobody_ReportsNoMatchAndKeepsTheCriteriaChoices()
    {
        var (model, players, scores) = Cohort();

        SearchPanelModel panel = RecruitmentSearch.BuildPanel(
            model,
            players,
            scores,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            RecruitmentSearchCriteria.None with { PositionCode = "ARD", MaxAge = 18 },
            null,
            RecruitmentSearch.DefaultTopN);

        Assert.Equal(SearchPanelState.NoMatch, panel.State);
        Assert.Equal(0, panel.MatchCount);
        Assert.Empty(panel.Candidates);

        // The choices stay, so the coach can widen the search from the same controls.
        Assert.NotEmpty(panel.PositionChoices);
        Assert.NotEmpty(panel.TeamChoices);
        Assert.Equal(12, panel.EligibleCount);
    }

    [Fact]
    public void BuildPanel_WithoutValidClustering_DropsTheProfileCriterionAndStillRanks()
    {
        var (clustered, players, scores) = Cohort();
        RecruitmentModel model = clustered with
        {
            KSelection = new KSelection(null, 0.0, []),
            Profiles = []
        };

        SearchPanelModel panel = RecruitmentSearch.BuildPanel(
            model,
            players,
            scores,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            RecruitmentSearchCriteria.None with { ClusterId = 0 },
            null,
            RecruitmentSearch.DefaultTopN);

        // The criterion is reported as not applied, and as unavailable, so the panel can
        // say so instead of showing a control that silently does nothing.
        Assert.False(panel.IsClusterFilterAvailable);
        Assert.Null(panel.EffectiveCriteria.ClusterId);
        Assert.Empty(panel.ClusterChoices);

        // And the ranking went ahead on the whole cohort: the score is a weighted min-max
        // and needs no segmentation.
        Assert.Equal(SearchPanelState.Ready, panel.State);
        Assert.Equal(12, panel.MatchCount);
        Assert.All(panel.Candidates, row => Assert.Null(row.ProfileName));

        // With a clustering, the same request is honoured.
        SearchPanelModel withProfiles = RecruitmentSearch.BuildPanel(
            clustered,
            players,
            scores,
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            RecruitmentSearchCriteria.None with { ClusterId = 0 },
            null,
            RecruitmentSearch.DefaultTopN);

        Assert.True(withProfiles.IsClusterFilterAvailable);
        Assert.Equal(0, withProfiles.EffectiveCriteria.ClusterId);
        Assert.Equal(6, withProfiles.MatchCount);
        Assert.All(withProfiles.Candidates, row => Assert.Equal("Scoreuses", row.ProfileName));
    }

    // ── Fixtures ─────────────────────────────────────────────────────────────

    private static readonly IReadOnlyList<FeatureDefinition> FieldFeatures =
        RecruitmentFeatureSet.All(RecruitmentPopulation.Field);

    private static readonly IReadOnlyList<string> ClusteredCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field)
            .Select(feature => feature.Code)
            .ToList();

    /// <summary>
    /// Asserts two weight tables carry the same keys and the same values, key by key, so
    /// the comparison does not rest on how a dictionary happens to enumerate.
    /// </summary>
    private static void AssertWeights(
        IReadOnlyDictionary<string, double> expected,
        IReadOnlyDictionary<string, double> actual)
    {
        Assert.Equal(
            expected.Keys.OrderBy(code => code, StringComparer.Ordinal),
            actual.Keys.OrderBy(code => code, StringComparer.Ordinal));

        foreach (KeyValuePair<string, double> entry in expected)
        {
            Assert.Equal(entry.Value, actual[entry.Key]);
        }
    }

    private static RecruitmentSearchCriteria Thresholds(params (string Code, double Value)[] entries) =>
        RecruitmentSearchCriteria.None with
        {
            MinThresholds = entries.ToDictionary(
                entry => entry.Code, entry => entry.Value, StringComparer.Ordinal)
        };

    private static double? Raw(RecruitmentModel model, int playerId, string code) =>
        model.Cohort.Eligible.Single(row => row.PlayerId == playerId).Raw[ColumnOf(code)];

    private static int ColumnOf(string code)
    {
        for (int column = 0; column < FieldFeatures.Count; column++)
        {
            if (FieldFeatures[column].Code == code)
            {
                return column;
            }
        }

        Assert.Fail($"Unknown feature code '{code}'.");
        return -1;
    }

    /// <summary>
    /// Twelve field players, in two profiles of six and five plus one attached to none.
    /// Every weighted column is constant across the cohort — a constant column takes
    /// Score's 0.5 path — except TOTAL_GOALS and SHOT_RATE, so the ranking is
    /// <see cref="RankedByScore"/> and is readable from those two columns alone.
    /// 107 has no shot rate and 108 no assists, so the missing-data disclosure has
    /// something real to report; 106 has no age; 111 and 112 are identical and stand in
    /// descending PlayerId order.
    /// </summary>
    private static (
        RecruitmentModel Model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players,
        IReadOnlyList<ScoreBreakdown> Scores) Cohort()
    {
        (int Id, int Cluster, string Name, int Team, string Position, int? Age, double Goals,
            double? Rate, double? Assists)[] rows =
        [
            (101, 0, "Alice Martin",  FollowedTeamId, "ARG", 21,  10.0, 80.0, 2.0),
            (102, 0, "Berthe Dubois", OtherTeamId,    "ARG", 23,   9.0, 80.0, 2.0),
            (103, 0, "Chloe Lefevre", FollowedTeamId, "ARD", 25,   8.0, 80.0, 2.0),
            (104, 0, "Diane Roux",    OtherTeamId,    "ARD", 19,   7.0, 40.0, 2.0),
            (105, 0, "Elise Garnier", FollowedTeamId, "ARG", 31,   6.0, 40.0, 2.0),
            (106, 0, "Fanny Moreau",  OtherTeamId,    "ARG", null, 5.0, 80.0, 2.0),
            (107, 1, "Gaelle Simon",  ThirdTeamId,    "ARG", 22,   3.5, null, 2.0),
            (108, 1, "Hanna Caron",   ThirdTeamId,    "ARD", 24,   3.0, 80.0, null),
            (109, 1, "Ines Blanc",    OtherTeamId,    "ARG", 20,   2.0, 40.0, 2.0),
            (110, 1, "Jade Noir",     ThirdTeamId,    "ARD", 26,   1.0, 40.0, 2.0),
            (112, 1, "Lea Bleu",      OtherTeamId,    "ARG", 22,   0.5, 40.0, 2.0),
            (111, RecruitmentModelService.NoCluster,
                     "Kenza Vert",    ThirdTeamId,    "ARG", 22,   0.5, 40.0, 2.0)
        ];

        var vectors = new List<FeatureVector>(rows.Length);
        foreach (var row in rows)
        {
            var raw = new double?[FieldFeatures.Count];
            Array.Fill(raw, 1.0);
            raw[ColumnOf("TOTAL_GOALS")] = row.Goals;
            raw[ColumnOf("SHOT_RATE")] = row.Rate;
            raw[ColumnOf("ASSISTS")] = row.Assists;

            vectors.Add(new FeatureVector(
                row.Id, raw, raw.Count(value => value is null)));
        }

        int[] clusterOfRow = rows.Select(row => row.Cluster).ToArray();

        var profiles = new List<ClusterProfile>();
        foreach ((int cluster, string name) in new[] { (0, "Scoreuses"), (1, "Defenseuses") })
        {
            int[] members = Enumerable.Range(0, rows.Length)
                .Where(row => clusterOfRow[row] == cluster)
                .ToArray();
            Assert.NotEmpty(members);

            // AxisScores stays empty: nothing in the Recherche sub-tab reads an axis, and
            // filling it would claim this fixture exercises the labeller, which it does not.
            profiles.Add(new ClusterProfile(
                cluster,
                name,
                members.Length,
                new double[ClusteredCodes.Count],
                new Dictionary<string, double>(),
                members.Take(3).Select(row => rows[row].Id).ToList()));
        }

        var model = new RecruitmentModel(
            new RecruitmentCohort(
                RecruitmentPopulation.Field,
                NormalizationMode.Per60,
                EligibilityPreset.Large,
                vectors.AsReadOnly(),
                [],
                1.0),
            ScaledOf(rows.Length),
            new KSelection(2, 0.42, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players = rows.ToDictionary(
            row => row.Id,
            row => new PlayerGlobalStatsDto
            {
                PlayerId = row.Id,
                FullName = row.Name,
                TeamId = row.Team,
                TeamName = $"Club {row.Team}",
                PositionCode = row.Position,
                PositionName = row.Position == "ARG" ? "Arriere gauche" : "Arriere droite",
                Age = row.Age
            });

        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(
            model, RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field));

        return (model, players, scores);
    }

    /// <summary>
    /// A field model over the given rows, with no clustering: the three-row fixtures below
    /// exercise the scorer and read no profile.
    /// </summary>
    private static RecruitmentModel ModelOf(IReadOnlyList<FeatureVector> rows) =>
        new(
            new RecruitmentCohort(
                RecruitmentPopulation.Field,
                NormalizationMode.Per60,
                EligibilityPreset.Large,
                rows,
                [],
                1.0),
            ScaledOf(rows.Count),
            new KSelection(null, 0.0, []),
            [],
            Enumerable.Repeat(RecruitmentModelService.NoCluster, rows.Count).ToArray());

    /// <summary>
    /// A standardised matrix of the right shape.  Nothing in RecruitmentSearch reads it —
    /// the score is computed from <c>FeatureVector.Raw</c> — so it carries zeros rather
    /// than values a test might be read as depending on.
    /// </summary>
    private static ScaledMatrix ScaledOf(int rows) =>
        new(
            Enumerable.Range(0, rows).Select(_ => new double[ClusteredCodes.Count]).ToArray(),
            new double[ClusteredCodes.Count],
            Enumerable.Repeat(1.0, ClusteredCodes.Count).ToArray(),
            ClusteredCodes);

    private static FeatureVector Vector(int playerId, double?[] raw) =>
        new(playerId, raw, raw.Count(value => value is null));

    /// <summary>
    /// A row at one end of every weighted feature: 100 on each favourable one and 0 on each
    /// unfavourable one for the best, and the reverse for the worst.  The unfavourable
    /// features are inverted by Score before the min-max, so the best row is the one with
    /// none of them.
    /// </summary>
    private static double?[] Extremes(bool best)
    {
        var raw = new double?[FieldFeatures.Count];
        Array.Fill(raw, 1.0);

        foreach (string code in RecruitmentScoring.DefaultFieldWeights.Keys)
        {
            FeatureDefinition feature = FieldFeatures.Single(candidate => candidate.Code == code);
            raw[ColumnOf(code)] = feature.LowerIsBetter == best ? 0.0 : 100.0;
        }

        return raw;
    }

    private static double?[] Middle()
    {
        var raw = new double?[FieldFeatures.Count];
        Array.Fill(raw, 1.0);

        foreach (string code in RecruitmentScoring.DefaultFieldWeights.Keys)
        {
            raw[ColumnOf(code)] = 50.0;
        }

        return raw;
    }

    private static PlayerGlobalStatsDto Clone(PlayerGlobalStatsDto source, int? teamId) =>
        new()
        {
            PlayerId = source.PlayerId,
            FullName = source.FullName,
            TeamId = teamId,
            TeamName = source.TeamName,
            PositionCode = source.PositionCode,
            PositionName = source.PositionName,
            Age = source.Age
        };
}
