using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for RecruitmentScoring (Task 8).
//
// Broken-impl column — what a wrong implementation would produce instead.
// This map lists every test in this file, in file order; keep it exact so that
// grepping a name here finds a test that exists and vice versa.
//
//   DefaultFieldWeights_RawSumIs090
//     → sum ≠ 0.90, e.g. 1.0 if the already-renormalized table was used
//   Normalize_SumsToOne
//     → sum ≠ 1.0
//   Normalize_AllZeroWeights_DoesNotThrow
//     → every weight comes back NaN (0.0 / 0.0) and leaks to a caller, which the
//       house contract forbids; .NET does not throw on double division by zero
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
//   Score_MinMaxUsesWholeSuppliedCohort_NotASubset
//     → min-max taken over an internal subset rather than the cohort handed in,
//       so the hand-computed full-cohort and subset values both shift
//   Score_ConstantColumn_ContributesHalfOfItsWeight
//     → NaN or 0 (division by a zero range without the 0.5 guard)
//   Score_NullFeature_IsImputedToMedianNotZero
//     → 0 with zero-imputation, or ≈48.15 with mean-imputation
//   Score_ContributionsSumToScore
//     → contributions do not sum to score (e.g. recomputed on a second pass)
//   Score_NeverProducesNaN
//     → NaN when the entire column is null
//   DefaultGoalkeeperWeights_RawSumIsOne
//     → sum ≠ 1.0 (the goalkeeper preset is already normalized)
//   Score_ZeroTotalWeight_ReturnsZeroForEveryone
//     → NaN, or an exception, instead of 0 for everyone
//   Score_IsInvariantToFeatureListOrder
//     → reordering the features list changes the scores (Raw column resolved from
//       the list position instead of All(population))
//   Score_ZeroWeightFeature_HasZeroContributionEntry
//     → no Contributions entry for the zero-weight feature, so a UI reading
//       Contributions[code] throws KeyNotFoundException
//   Score_GoalkeeperCodeWithFieldPopulation_Throws
//     → no ArgumentException; a KeyNotFoundException deeper in, or a silently
//       wrong column read
//   Score_DuplicateFeatureCode_Throws
//     → no exception; the duplicated weight is applied twice (top player 200)
//   Score_PositiveWeightNotCoveredByFeatures_Throws
//     → no exception; the uncovered weight mass vanishes and caps the cohort
//       (55.56 for Clustered(Field) with the default field weights)
//   Score_NegativeWeight_IsRejected
//     → no exception; negative contributions push scores below 0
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

    /// <summary>
    /// Returns the real field FeatureDefinition for a code, for tests that exercise the
    /// public population-aware Score (which only accepts codes known to the population).
    /// </summary>
    private static FeatureDefinition FieldFeature(string code) =>
        RecruitmentFeatureSet.All(RecruitmentPopulation.Field).First(f => f.Code == code);

    /// <summary>
    /// Builds a FeatureVector whose Raw array spans the full Field population width (17),
    /// with each named code set at its All(Field) column index and every other column null.
    /// </summary>
    private static FeatureVector FieldVec(int id, params (string Code, double Value)[] values)
    {
        var allField = RecruitmentFeatureSet.All(RecruitmentPopulation.Field);
        var raw = new double?[allField.Count];
        foreach (var (code, value) in values)
        {
            int idx = -1;
            for (int i = 0; i < allField.Count; i++)
                if (allField[i].Code == code) { idx = i; break; }
            Assert.True(idx >= 0, $"Test setup: code '{code}' not found in All(Field).");
            raw[idx] = value;
        }
        return new FeatureVector(id, raw, 0);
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
        // A throw fails this test outright, so the name is still pinned — but the throw is
        // not the real risk. In .NET `double / 0.0` never throws (DivideByZeroException is
        // integer-only); it yields NaN. With the sum == 0 guard removed from Normalize, this
        // input returns { A: NaN, B: NaN } and NaN escapes to a caller, which the house
        // contract forbids. Asserting the returned values is the only form of this test that
        // fails when that guard goes away.
        var raw = new Dictionary<string, double> { ["A"] = 0.0, ["B"] = 0.0 };

        var normalized = RecruitmentScoring.Normalize(raw);

        Assert.All(normalized.Values, v => Assert.Equal(0.0, v));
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
        // handed, never an internal subset. The same two players are scored in a full cohort
        // (anchored by range extremes) and in a two-player subset; both halves are asserted
        // against hand-computed values, so a cohort that was internally re-filtered —
        // in either direction — fails.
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

        // Exact values for the full cohort (range [1, 15] = 14).
        const double expectedFullP1 = (5.0  - 1.0) / (15.0 - 1.0) * 100.0;  // ≈ 28.57
        const double expectedFullP2 = (10.0 - 1.0) / (15.0 - 1.0) * 100.0;  // ≈ 64.29
        Assert.Equal(expectedFullP1, fullP1, precision: 8);
        Assert.Equal(expectedFullP2, fullP2, precision: 8);

        // Exact values for the subset (range [5, 10]): the two supplied players ARE the
        // extremes, so they must land on the ends of the scale. Nothing about the larger
        // cohort may leak in.
        Assert.Equal(0.0,   subP1, precision: 8);
        Assert.Equal(100.0, subP2, precision: 8);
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
        // Dataset [2, 10, 20, null] is deliberately asymmetric, so median, mean and zero
        // imputation give three different answers for player 4 and the assertion below
        // separates all three:
        //   median = 10    → (10    − 2) / 18 × 100 ≈ 44.44   ← the house contract
        //   mean   ≈ 10.67 → (10.67 − 2) / 18 × 100 ≈ 48.15
        //   zero           → imputed [2, 10, 20, 0], min 0, max 20 → exactly 0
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

        // Also assert it is not zero — zero-imputation would give exactly 0 here, which is
        // the "0 stands in for no data" mistake the house contract forbids.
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
            // As implemented, Contributions is filled in the same `active` order the score
            // is accumulated in, so these two sums are bitwise equal and the tolerance is
            // belt-and-braces. What the test guards is an implementation that recomputes
            // Contributions on a separate pass, or omits a feature from one of the two.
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
        // Contract: zero total weight → score = 0 for everyone, no exception. Delivered by
        // the ordinary path (every contribution is weight × normed × 100 = 0), not by a
        // special-case guard.
        var features = new[] { FavFeature("F"), FavFeature("G") };
        var zeroWeights = new Dictionary<string, double> { ["F"] = 0.0, ["G"] = 0.0 };

        var cohort = new[]
        {
            Vec(1,  5.0, 3.0),
            Vec(2, 10.0, 7.0),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, zeroWeights, PositionMap(features));
        foreach (var sb in scores)
        {
            Assert.Equal(0.0, sb.Score, precision: 8);

            // The contribution half of the contract: a zero-weight feature must still have an
            // entry, so a UI reading Contributions[code] does not throw when every slider is
            // at zero. This also fails if a zero-total-weight early return is ever restored,
            // since that path hands back an empty dictionary.
            Assert.Equal(0.0, sb.Contributions["F"], precision: 8);
            Assert.Equal(0.0, sb.Contributions["G"], precision: 8);
        }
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

    // ── Contributions coverage and the validation guards on Score ──────────────

    [Fact]
    public void Score_ZeroWeightFeature_HasZeroContributionEntry()
    {
        // A feature present in both `features` and `normalizedWeights` must get a
        // Contributions entry even when its weight is exactly 0, because the weight-editor
        // UI (tasks 11-13) renders one bar per weighted feature via Contributions[code] and
        // would otherwise throw KeyNotFoundException the moment a coach drags a slider to 0.
        // A feature with no weight entry at all is still excluded.
        var features = new[] { FavFeature("F"), FavFeature("G"), FavFeature("H") };
        var weights = new Dictionary<string, double> { ["F"] = 1.0, ["G"] = 0.0 };
        //                                            H deliberately has no weight entry

        var cohort = new[]
        {
            Vec(1,  5.0, 3.0, 1.0),
            Vec(2, 10.0, 7.0, 2.0),
        };

        var scores = RecruitmentScoring.ScoreCore(cohort, features, weights, PositionMap(features));

        foreach (var sb in scores)
        {
            Assert.True(sb.Contributions.ContainsKey("G"),
                $"Player {sb.PlayerId}: zero-weight feature G must still have an entry.");
            Assert.Equal(0.0, sb.Contributions["G"], precision: 8);
            Assert.False(sb.Contributions.ContainsKey("H"),
                $"Player {sb.PlayerId}: H has no weight entry and must not appear.");
        }
    }

    [Fact]
    public void Score_GoalkeeperCodeWithFieldPopulation_Throws()
    {
        // Ruling 8-A: a code from the other population's index namespace must be loud, not
        // a silently wrong column read. Without the guard this reaches ScoreCore and dies on
        // a bare KeyNotFoundException instead.
        var gkFeature = RecruitmentFeatureSet.All(RecruitmentPopulation.Goalkeeper)
            .First(f => f.Code == "GK_SAVE_RATE");
        var weights = new Dictionary<string, double> { ["GK_SAVE_RATE"] = 1.0 };
        var cohort = new[] { FieldVec(1), FieldVec(2) };

        var ex = Assert.Throws<ArgumentException>(() => RecruitmentScoring.Score(
            cohort, new[] { gkFeature }, weights, RecruitmentPopulation.Field));

        Assert.Contains("GK_SAVE_RATE", ex.Message);
        Assert.Contains("Field", ex.Message);
    }

    [Fact]
    public void Score_DuplicateFeatureCode_Throws()
    {
        // A code passed twice puts two entries in `active` for one Raw column, so its weight
        // is applied twice: without the guard the top player here scores 200 while
        // Contributions (keyed by code) shows a single 100.
        var assists = FieldFeature("ASSISTS");
        var weights = new Dictionary<string, double> { ["ASSISTS"] = 1.0 };
        var cohort = new[]
        {
            FieldVec(1, ("ASSISTS", 1.0)),
            FieldVec(2, ("ASSISTS", 9.0)),
        };

        var ex = Assert.Throws<ArgumentException>(() => RecruitmentScoring.Score(
            cohort, new[] { assists, assists }, weights, RecruitmentPopulation.Field));

        Assert.Contains("ASSISTS", ex.Message);
    }

    [Fact]
    public void Score_PositiveWeightNotCoveredByFeatures_Throws()
    {
        // The demonstrated failure: Clustered(Field) omits TOTAL_GOALS and SHOT_RATE, which
        // hold 0.2778 + 0.1667 of the normalized field weight. Without the guard this
        // returned silently with every score capped at 55.56 instead of 100.
        var clustered = RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field);
        var normed = RecruitmentScoring.Normalize(RecruitmentScoring.DefaultFieldWeights);
        var cohort = new[]
        {
            FieldVec(1, ("ASSISTS", 1.0)),
            FieldVec(2, ("ASSISTS", 9.0)),
        };

        var ex = Assert.Throws<ArgumentException>(() => RecruitmentScoring.Score(
            cohort, clustered, normed, RecruitmentPopulation.Field));

        Assert.True(ex.Message.Contains("TOTAL_GOALS") || ex.Message.Contains("SHOT_RATE"),
            $"The message must name the uncovered weight key. Got: {ex.Message}");

        // The complement, which fixes the guard's threshold at `> 0` rather than `!= 0`:
        // a weight key of exactly 0.0 may be absent from the features list.
        var withZeroKey = new Dictionary<string, double>
        {
            ["ASSISTS"]     = 1.0,
            ["TOTAL_GOALS"] = 0.0,   // not covered by `features` below — and allowed
        };
        var scores = RecruitmentScoring.Score(
            cohort, new[] { FieldFeature("ASSISTS") }, withZeroKey, RecruitmentPopulation.Field);

        Assert.Equal(0.0,   scores.First(s => s.PlayerId == 1).Score, precision: 8);
        Assert.Equal(100.0, scores.First(s => s.PlayerId == 2).Score, precision: 8);
        Assert.All(scores, sb => Assert.False(sb.Contributions.ContainsKey("TOTAL_GOALS")));
    }

    [Fact]
    public void Score_NegativeWeight_IsRejected()
    {
        // Normalize already throws on a negative weight; Score must agree. Without the guard
        // a caller who skipped Normalize gets negative contributions and scores below 0 —
        // exactly the thesis-formula defect this type exists to correct.
        var assists = FieldFeature("ASSISTS");
        var weights = new Dictionary<string, double> { ["ASSISTS"] = -0.5 };
        var cohort = new[]
        {
            FieldVec(1, ("ASSISTS", 1.0)),
            FieldVec(2, ("ASSISTS", 9.0)),
        };

        var ex = Assert.Throws<ArgumentException>(() => RecruitmentScoring.Score(
            cohort, new[] { assists }, weights, RecruitmentPopulation.Field));

        Assert.Contains("ASSISTS", ex.Message);
    }
}
