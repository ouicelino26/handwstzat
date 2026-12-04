using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for RecruitmentScoring (Task 8).
//
// Broken-impl column — what a wrong implementation would produce instead:
//   DefaultFieldWeights_RawSumIs090
//     → sum ≠ 0.90, e.g. 1.0 if unnormalized table was used
//   Normalize_SumsToOne
//     → sum ≠ 1.0
//   Normalize_AllZeroWeights_DoesNotThrow
//     → throws DivideByZeroException
//   Normalize_NegativeWeight_IsRejected
//     → no exception; negative weight propagates silently
//   Score_BestPossiblePlayer_Is100
//     → < 100 (inverted features not inverted, or min-max on wrong values)
//   Score_WorstPossiblePlayer_IsZero
//     → > 0
//   Score_StaysWithinZeroToHundred_OnRandomCohort
//     → values < 0 (unfavourable feature with negative weight, thesis formula)
//   Score_InvertedFeature_HigherRawValueLowersScore
//     → player with higher raw value scores HIGHER (inversion not applied)
//   Score_IsUnchangedWhenCohortIsFilteredAndRestored
//     → scores differ (thesis bug: min-max was over the filtered subset)
//   Score_ConstantColumn_ContributesHalfOfItsWeight
//     → NaN or 0 (division by zero without guard)
//   Score_NullFeature_IsImputedToMedianNotZero
//     → score = 0 (zero-imputation brings the player to the min of the range)
//   Score_ContributionsSumToScore
//     → contributions do not sum to score (floating-point rounding aside)
//   Score_NeverProducesNaN
//     → NaN when entire column is null
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentScoringTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Single feature, LowerIsBetter = false (favourable, higher is better).
    /// Raw[0] is the feature value.
    /// </summary>
    private static FeatureDefinition FavFeature(string code = "F") =>
        new(code, code, false, false, (_, _) => null);

    /// <summary>
    /// Single feature, LowerIsBetter = true (unfavourable, lower is better).
    /// </summary>
    private static FeatureDefinition UnfavFeature(string code = "U") =>
        new(code, code, false, true, (_, _) => null);

    private static FeatureVector Vec(int id, params double?[] values) =>
        new(id, values, 0);

    /// <summary>
    /// Builds a code→Raw-index map where features[i].Code maps to Raw[i].
    /// For use with ScoreCore in tests that use synthetic feature codes not present
    /// in RecruitmentFeatureSet (which rejects unknown codes via ArgumentException).
    /// </summary>
    private static IReadOnlyDictionary<string, int> PositionMap(
        IReadOnlyList<FeatureDefinition> features)
    {
        var map = new Dictionary<string, int>(features.Count, StringComparer.Ordinal);
        for (int i = 0; i < features.Count; i++)
            map[features[i].Code] = i;
        return map;
    }

    // ── Weight table tests ─────────────────────────────────────────────────────

    [Fact]
    public void DefaultFieldWeights_RawSumIs090()
    {
        double sum = RecruitmentScoring.DefaultFieldWeights.Values.Sum();
        Assert.Equal(0.90, sum, precision: 10);
    }

    // ── Normalize tests ────────────────────────────────────────────────────────

    [Fact]
    public void Normalize_SumsToOne()
    {
        var raw = new Dictionary<string, double> { ["A"] = 1.0, ["B"] = 3.0 };
        var normalized = RecruitmentScoring.Normalize(raw);
        double sum = normalized.Values.Sum();
        Assert.Equal(1.0, sum, precision: 10);
    }

    [Fact]
    public void Normalize_AllZeroWeights_DoesNotThrow()
    {
        var raw = new Dictionary<string, double> { ["A"] = 0.0, ["B"] = 0.0 };
        var ex = Record.Exception(() => RecruitmentScoring.Normalize(raw));
        Assert.Null(ex);
    }

    [Fact]
    public void Normalize_NegativeWeight_IsRejected()
    {
        var raw = new Dictionary<string, double> { ["A"] = 1.0, ["B"] = -0.1 };
        Assert.Throws<ArgumentException>(() => RecruitmentScoring.Normalize(raw));
    }

    // ── Score boundary tests ────────────────────────────────────────────────────

    [Fact]
    public void Score_BestPossiblePlayer_Is100()
    {
        // 2 features: one favourable (F), one unfavourable (U).
        // Player 1 (best): high on F, low on U.
        // Player 2 (worst): low on F, high on U.
        // After inversion of U: best player has highest inverted value on both.
        // Min-max → best = 1.0 on both → score = 100.
        var features = new[] { FavFeature("F"), UnfavFeature("U") };
        var weights = new Dictionary<string, double> { ["F"] = 0.5, ["U"] = 0.5 };

        var cohort = new[]
        {
            Vec(1, 10.0, 1.0),   // best: high F, low U
            Vec(2,  1.0, 10.0),  // worst
        };

        var normed = RecruitmentScoring.Normalize(weights);
        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));

        Assert.Equal(100.0, scores.First(s => s.PlayerId == 1).Score, precision: 8);
    }

    [Fact]
    public void Score_WorstPossiblePlayer_IsZero()
    {
        var features = new[] { FavFeature("F"), UnfavFeature("U") };
        var weights = new Dictionary<string, double> { ["F"] = 0.5, ["U"] = 0.5 };

        var cohort = new[]
        {
            Vec(1, 10.0, 1.0),   // best
            Vec(2,  1.0, 10.0),  // worst: low F, high U
        };

        var normed = RecruitmentScoring.Normalize(weights);
        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));

        Assert.Equal(0.0, scores.First(s => s.PlayerId == 2).Score, precision: 8);
    }

    [Fact]
    public void Score_StaysWithinZeroToHundred_OnRandomCohort()
    {
        // Deterministic pseudo-random cohort with two features (one unfav).
        var features = new[] { FavFeature("F"), UnfavFeature("U") };
        var weights = new Dictionary<string, double> { ["F"] = 0.6, ["U"] = 0.4 };
        var normed = RecruitmentScoring.Normalize(weights);

        // 7 players with varied values including null
        var cohort = new[]
        {
            Vec(1,  5.0,  2.0),
            Vec(2, 12.0,  8.0),
            Vec(3,  null, 3.0),
            Vec(4,  7.0,  null),
            Vec(5,  1.0, 15.0),
            Vec(6, 20.0,  1.0),
            Vec(7,  3.0,  7.0),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));
        foreach (var sb in scores)
        {
            Assert.False(double.IsNaN(sb.Score), $"Player {sb.PlayerId}: NaN");
            Assert.True(sb.Score >= 0.0 && sb.Score <= 100.0,
                $"Player {sb.PlayerId}: {sb.Score} outside [0, 100]");
        }
    }

    [Fact]
    public void Score_InvertedFeature_HigherRawValueLowersScore()
    {
        // Single unfavourable feature. Player with higher raw value should score lower.
        var features = new[] { UnfavFeature("U") };
        var weights = new Dictionary<string, double> { ["U"] = 1.0 };
        var normed = RecruitmentScoring.Normalize(weights);

        var cohort = new[]
        {
            Vec(1, 5.0),   // lower raw → better
            Vec(2, 10.0),  // higher raw → worse
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));
        double score1 = scores.First(s => s.PlayerId == 1).Score;
        double score2 = scores.First(s => s.PlayerId == 2).Score;

        Assert.True(score1 > score2,
            $"Expected player 1 (raw=5, LowerIsBetter) to score higher than player 2 (raw=10). Got {score1} vs {score2}.");
    }

    [Fact]
    public void Score_MinMaxUsesWholeSuppliedCohort_NotASubset()
    {
        // Guard for defect 1 (§7.6): Score must min-max over exactly the cohort it was
        // handed, never an internal subset. We score the same two players in a full cohort
        // (anchored by range extremes) and in a two-player subset, then assert the
        // full-cohort results match hand-computed values based on the full range [1, 15].
        var features = new[] { FavFeature("F") };
        var weights = new Dictionary<string, double> { ["F"] = 1.0 };
        var normed = RecruitmentScoring.Normalize(weights);

        var fullCohort = new[]
        {
            Vec(1,  5.0),
            Vec(2, 10.0),
            Vec(3, 15.0),   // max anchor — determines the range
            Vec(4,  1.0),   // min anchor — determines the range
        };

        // Subset that includes player 2 but drops the range anchors.
        var subset = new[]
        {
            Vec(1,  5.0),
            Vec(2, 10.0),
        };

        var fullScores   = RecruitmentScoring.ScoreCore(fullCohort, features, normed, PositionMap(features));
        var subsetScores = RecruitmentScoring.ScoreCore(subset,     features, normed, PositionMap(features));

        double fullP1 = fullScores.First(s => s.PlayerId == 1).Score;
        double fullP2 = fullScores.First(s => s.PlayerId == 2).Score;
        double subP1  = subsetScores.First(s => s.PlayerId == 1).Score;
        double subP2  = subsetScores.First(s => s.PlayerId == 2).Score;

        // Ordering must hold within each cohort.
        Assert.True(fullP1 < fullP2, "Full cohort: player 2 (F=10) must beat player 1 (F=5).");
        Assert.True(subP1  < subP2,  "Subset: player 2 (F=10) must beat player 1 (F=5).");

        // All scores in [0, 100].
        Assert.InRange(fullP1, 0.0, 100.0);
        Assert.InRange(fullP2, 0.0, 100.0);
        Assert.InRange(subP1,  0.0, 100.0);
        Assert.InRange(subP2,  0.0, 100.0);

        // Exact values for the full cohort (range [1, 15] = 14).
        // If the implementation incorrectly sub-filtered the cohort, these would differ.
        const double expectedFullP1 = (5.0  - 1.0) / (15.0 - 1.0) * 100.0;  // ≈ 28.57
        const double expectedFullP2 = (10.0 - 1.0) / (15.0 - 1.0) * 100.0;  // ≈ 64.29
        Assert.Equal(expectedFullP1, fullP1, precision: 8);
        Assert.Equal(expectedFullP2, fullP2, precision: 8);
    }

    [Fact]
    public void Score_ConstantColumn_ContributesHalfOfItsWeight()
    {
        // Feature F is constant across all players. G varies, so total scores differ.
        // We check that F's contribution specifically equals 0.5 × w_F × 100 = 30.
        // Using w_F = 0.6 (not 1.0) is essential: with a single weight of 1.0 normalized
        // to 1.0 the formula 0.5 × 1.0 × 100 = 50 cannot be distinguished from any other
        // coincidental constant; 0.5 × 0.6 × 100 = 30 is unambiguous.
        var features = new[] { FavFeature("F"), FavFeature("G") };
        var weights = new Dictionary<string, double> { ["F"] = 0.6, ["G"] = 0.4 };
        var normed = RecruitmentScoring.Normalize(weights);  // F = 0.6, G = 0.4

        var cohort = new[]
        {
            Vec(1, 7.0,  1.0),
            Vec(2, 7.0, 10.0),
            Vec(3, 7.0,  5.0),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));

        // F is constant → contribution = 0.5 × 0.6 × 100 = 30 for every player.
        foreach (var sb in scores)
            Assert.Equal(30.0, sb.Contributions["F"], precision: 8);
    }

    [Fact]
    public void Score_NullFeature_IsImputedToMedianNotZero()
    {
        // 3 players; feature values [10, 20, null].
        // Median of [10, 20] = 15.  Imputed = [10, 20, 15].
        // Min=10, max=20.  Player 3 normalized = (15-10)/10 = 0.5 → score = 50.
        // With zero-imputation: imputed = [10, 20, 0] → min=0, max=20 → score = 0.
        // With mean-imputation: imputed = [10, 20, 15] (same as median here, so choose
        // an asymmetric dataset where median ≠ mean to really distinguish them).
        //
        // Asymmetric check: values [2, 10, 20, null].
        // Median of [2, 10, 20] = 10.  Mean = 32/3 ≈ 10.67.
        // Imputed player 4 (null): median → 10, mean → 10.67.
        // Min=2, max=20, range=18.
        // Median imputation score = (10-2)/18 * 100 ≈ 44.44.
        // Zero-imputation would give (0-2)/18 → negative, clearly wrong.
        var features = new[] { FavFeature("F") };
        var weights = new Dictionary<string, double> { ["F"] = 1.0 };
        var normed = RecruitmentScoring.Normalize(weights);

        var cohort = new[]
        {
            Vec(1,  2.0),
            Vec(2, 10.0),
            Vec(3, 20.0),
            Vec(4, (double?)null),   // null — should be imputed to median = 10
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));
        double p4Score = scores.First(s => s.PlayerId == 4).Score;

        // Median = 10 → normalized = (10-2)/18 × 100 ≈ 44.44…
        double expected = (10.0 - 2.0) / (20.0 - 2.0) * 100.0;
        Assert.Equal(expected, p4Score, precision: 8);

        // Also assert it is not zero (zero-imputation would give negative after min-max).
        Assert.True(p4Score > 0.0, $"Score should be > 0 (median imputation), got {p4Score}");
    }

    [Fact]
    public void Score_ContributionsSumToScore()
    {
        // 3 features (2 favourable, 1 unfavourable), 4 players with varied values.
        var features = new[]
        {
            FavFeature("A"),
            FavFeature("B"),
            UnfavFeature("C"),
        };
        var weights = new Dictionary<string, double>
        {
            ["A"] = 0.4, ["B"] = 0.35, ["C"] = 0.25,
        };
        var normed = RecruitmentScoring.Normalize(weights);

        var cohort = new[]
        {
            Vec(1,  5.0,  3.0, 10.0),
            Vec(2, 12.0,  8.0,  2.0),
            Vec(3,  null, 6.0,  7.0),
            Vec(4,  9.0,  null, 4.0),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));
        foreach (var sb in scores)
        {
            double contribSum = sb.Contributions.Values.Sum();
            // Tolerance: 1e-9 (tighter than a rounding epsilon, proves contributions
            // are computed from the same calculation path as the score, not separately).
            Assert.Equal(sb.Score, contribSum, precision: 9);
        }
    }

    [Fact]
    public void Score_NeverProducesNaN()
    {
        // All-null column, single feature — constant-column path must not produce NaN.
        var features = new[] { FavFeature("F") };
        var weights = new Dictionary<string, double> { ["F"] = 1.0 };
        var normed = RecruitmentScoring.Normalize(weights);

        var cohort = new[]
        {
            Vec(1, (double?)null),
            Vec(2, (double?)null),
            Vec(3, (double?)null),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, normed, PositionMap(features));
        foreach (var sb in scores)
            Assert.False(double.IsNaN(sb.Score), $"Player {sb.PlayerId}: NaN");
    }

    // ── Additional tests from Ruling 2 ────────────────────────────────────────

    [Fact]
    public void DefaultGoalkeeperWeights_RawSumIsOne()
    {
        // 0.35 + 0.20 + 0.20 + 0.10 + 0.10 + 0.05 = 1.00
        double sum = RecruitmentScoring.DefaultGoalkeeperWeights.Values.Sum();
        Assert.Equal(1.0, sum, precision: 10);
    }

    [Fact]
    public void Score_ZeroTotalWeight_ReturnsZeroForEveryone()
    {
        // Contract: zero total weight → score = 0 for everyone, no exception.
        var features = new[] { FavFeature("F"), FavFeature("G") };
        var zeroWeights = new Dictionary<string, double> { ["F"] = 0.0, ["G"] = 0.0 };

        var cohort = new[]
        {
            Vec(1,  5.0, 3.0),
            Vec(2, 10.0, 7.0),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, zeroWeights, PositionMap(features));
        foreach (var sb in scores)
            Assert.Equal(0.0, sb.Score, precision: 8);
    }

    [Fact]
    public void Score_IsInvariantToFeatureListOrder()
    {
        // Discriminating test for Ruling 1: Score(population) must resolve Raw column
        // indices from All(population), not from the passed features-list position.
        // If resolution were position-based, reordering the list would swap which column
        // gets which weight, producing different scores. Population-aware: order is irrelevant.
        var allField = RecruitmentFeatureSet.All(RecruitmentPopulation.Field);

        // Find the Raw indices for two features that sit far apart in All(Field).
        int idxAssists = -1, idxTotalGoals = -1;
        for (int i = 0; i < allField.Count; i++)
        {
            if (allField[i].Code == "ASSISTS")     idxAssists    = i;
            if (allField[i].Code == "TOTAL_GOALS") idxTotalGoals = i;
        }
        Assert.True(idxAssists >= 0 && idxTotalGoals >= 0,
            "Test setup: ASSISTS or TOTAL_GOALS not found in All(Field).");
        Assert.NotEqual(idxAssists, idxTotalGoals);

        // Deliberately unequal weights so a column-swap changes scores.
        var canonical = new[] { allField[idxAssists], allField[idxTotalGoals] };
        var reordered = new[] { allField[idxTotalGoals], allField[idxAssists] };

        var weights = new Dictionary<string, double>
        {
            ["ASSISTS"]     = 0.4,
            ["TOTAL_GOALS"] = 0.6,
        };
        var normed = RecruitmentScoring.Normalize(weights);

        // Build Raw arrays of full population width.
        // "Trap" values at positions 0 and 1 (what position-based code would read for a
        // 2-feature list) are distinct from the real values so a wrong implementation
        // gives different results when the list is reordered.
        int fullWidth = allField.Count; // 17
        FeatureVector MakeVec(int id, double assists, double totalGoals)
        {
            var raw = new double?[fullWidth];
            raw[0] = assists    + 100.0;   // trap — position-based feature-0 slot
            raw[1] = totalGoals + 100.0;   // trap — position-based feature-1 slot
            raw[idxAssists]    = assists;
            raw[idxTotalGoals] = totalGoals;
            return new FeatureVector(id, raw, 0);
        }

        var cohort = new[]
        {
            MakeVec(1,  3.0,  5.0),
            MakeVec(2,  8.0, 10.0),
            MakeVec(3,  1.0,  1.0),
        };

        var scoresCanonical = RecruitmentScoring.Score(cohort, canonical, normed, RecruitmentPopulation.Field);
        var scoresReordered = RecruitmentScoring.Score(cohort, reordered, normed, RecruitmentPopulation.Field);

        for (int i = 0; i < cohort.Length; i++)
        {
            Assert.Equal(
                scoresCanonical[i].Score,
                scoresReordered[i].Score,
                precision: 8);
        }
    }
}
