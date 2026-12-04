using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — Compatibility scoring (Task 8)
//
// Corrects two defects from thesis notebook 05 (§7.6):
//   1. Min-max is computed over the ENTIRE eligible cohort passed in, not over
//      a filtered subset. A player's score depends only on herself and the league.
//   2. Unfavourable features are INVERTED before the min-max (using LowerIsBetter),
//      so every weight is positive and the score is strictly in [0, 100].
//
// Unknown weight keys (not in the features list) are silently ignored.
// Features present in the list but absent from normalizedWeights contribute nothing.
//
// House contract (AnalyticsCalculationService lines 3-15):
//   null means NotApplicable. null is imputed to the MEDIAN (not the mean or zero)
//   of the cohort for that feature, before the min-max.
//   This differs deliberately from StandardScaler, which imputes to the mean.
//
// Score() has two overloads:
//   - 3-param: Raw column index = feature-list position. Use only when FeatureVectors
//     are built with Raw indexed identically to the passed features list (tests).
//   - 4-param: Raw column index resolved via All(population) — Ruling 1 fix.
//     The order of the features list never affects Raw column selection, so a
//     reordered or subset list cannot silently read the wrong column.
//     Pass All(population), not Clustered(population): TOTAL_GOALS and SHOT_RATE
//     carry 0.25 + 0.15 of the 0.90 raw field weight (44% of weight mass); passing
//     Clustered would drop them, which Ruling 1 now makes loud via ArgumentException.
// ──────────────────────────────────────────────────────────────────────────────

public static class RecruitmentScoring
{
    // ── Default field weights — thesis notebook 05, §7.6 ────────────────────
    // Raw sum = 0.90: the thesis had 11 features; two (C3 and C10 of the original
    // numbering) were unavailable in this dataset and were dropped. Renormalize
    // with Normalize() before passing to Score().
    // Direction is encoded in FeatureDefinition.LowerIsBetter; weights are always positive.
    public static IReadOnlyDictionary<string, double> DefaultFieldWeights { get; } =
        new Dictionary<string, double>
        {
            ["TOTAL_GOALS"]        = 0.25,
            ["ASSISTS"]            = 0.15,
            ["SHOT_RATE"]          = 0.15,
            ["INTERCEPTIONS"]      = 0.10,
            ["NEUTRALISATIONS"]    = 0.10,
            ["BLOCKS"]             = 0.05,
            ["TURNOVERS"]          = 0.05,
            ["MISSED_SHOTS"]       = 0.03,
            ["SANCTIONS_CONCEDED"] = 0.02,
        };

    // ── Default goalkeeper weights — EXPERIMENTAL PRESET, NOT a thesis result ─
    // These weights do not exist in the thesis. They were proposed by the author
    // and explicitly accepted by the user as an experimental starting preset.
    // They are NOT scientifically validated research findings.
    // The UI lets a coach override them; treat this table as an editable default.
    public static IReadOnlyDictionary<string, double> DefaultGoalkeeperWeights { get; } =
        new Dictionary<string, double>
        {
            ["GK_SAVE_RATE"]         = 0.35,
            ["GK_SAVES"]             = 0.20,
            ["GK_PENALTY_SAVE_RATE"] = 0.20,
            ["GK_RELAUNCH_ASSISTS"]  = 0.10,
            ["GK_GOALS_CONCEDED"]    = 0.10,
            ["GK_BALL_LOSSES"]       = 0.05,
        };

    /// <summary>
    /// Normalizes raw weights so they sum to 1.
    /// Throws <see cref="ArgumentException"/> on any negative weight — direction must be
    /// declared on the feature via <see cref="FeatureDefinition.LowerIsBetter"/>, not by sign.
    /// A weight set whose total is zero returns a copy of the input (all zeros, no exception).
    /// </summary>
    public static IReadOnlyDictionary<string, double> Normalize(
        IReadOnlyDictionary<string, double> rawWeights)
    {
        foreach (var kvp in rawWeights)
        {
            if (kvp.Value < 0.0)
                throw new ArgumentException(
                    $"Negative weight for feature '{kvp.Key}': {kvp.Value}. " +
                    "Declare unfavourable direction via FeatureDefinition.LowerIsBetter.",
                    nameof(rawWeights));
        }

        double sum = 0.0;
        foreach (var kvp in rawWeights)
            sum += kvp.Value;

        if (sum == 0.0)
            return new Dictionary<string, double>(rawWeights);

        var result = new Dictionary<string, double>(rawWeights.Count);
        foreach (var kvp in rawWeights)
            result[kvp.Key] = kvp.Value / sum;
        return result;
    }

    /// <summary>
    /// Scores every player in the cohort and returns a <see cref="ScoreBreakdown"/> per player.
    /// <para>
    /// Contract:
    /// <list type="bullet">
    ///   <item>Min-max over the entire cohort, not a filtered subset.</item>
    ///   <item>LowerIsBetter features are inverted (negated) before the min-max.</item>
    ///   <item>Null values are imputed to the median of the cohort (before min-max).</item>
    ///   <item>Constant columns contribute 0.5 × weight × 100 for every player.</item>
    ///   <item>Zero total weight → score = 0 for everyone, no exception.</item>
    ///   <item>Score ∈ [0, 100]. Contributions sum to Score.</item>
    ///   <item>Unknown weight keys are silently ignored.</item>
    ///   <item>Features absent from normalizedWeights contribute nothing.</item>
    /// </list>
    /// </para>
    /// <para>
    /// Position-based overload: the Raw column index for <c>features[i]</c> is <c>i</c>.
    /// Use only when <paramref name="cohort"/> rows are built with Raw indexed identically
    /// to the passed <paramref name="features"/> list (e.g. unit tests with synthetic vectors).
    /// For production usage, prefer the population-aware overload.
    /// </para>
    /// Precondition: <paramref name="normalizedWeights"/> must not contain negative values
    /// (use <see cref="Normalize"/> first).
    /// </summary>
    public static IReadOnlyList<ScoreBreakdown> Score(
        IReadOnlyList<FeatureVector> cohort,
        IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, double> normalizedWeights)
    {
        // Position-based: code at features-list position i → Raw[i].
        var codeToRawIndex = new Dictionary<string, int>(features.Count, StringComparer.Ordinal);
        for (int i = 0; i < features.Count; i++)
            codeToRawIndex[features[i].Code] = i;

        return ScoreCore(cohort, features, normalizedWeights, codeToRawIndex);
    }

    /// <summary>
    /// Population-aware overload. Resolves Raw column indices via
    /// <see cref="RecruitmentFeatureSet.All(RecruitmentPopulation)"/>, so the result is
    /// correct regardless of the order features are passed — a reordered or subset list
    /// cannot silently read the wrong column.
    /// <para>
    /// <paramref name="features"/> must be a subset of codes defined for
    /// <paramref name="population"/>; any unknown code throws
    /// <see cref="ArgumentException"/> immediately (loud, not silent).
    /// Pass <c>All(population)</c>, not <c>Clustered(population)</c>, to ensure
    /// TOTAL_GOALS and SHOT_RATE contribute their weight share.
    /// </para>
    /// All other contracts from the 3-param overload apply.
    /// </summary>
    public static IReadOnlyList<ScoreBreakdown> Score(
        IReadOnlyList<FeatureVector> cohort,
        IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, double> normalizedWeights,
        RecruitmentPopulation population)
    {
        // Build per-population Code → Raw-column-index lookup from All(population).
        var allFeatures = RecruitmentFeatureSet.All(population);
        var populationIndex = new Dictionary<string, int>(allFeatures.Count, StringComparer.Ordinal);
        for (int i = 0; i < allFeatures.Count; i++)
            populationIndex[allFeatures[i].Code] = i;

        // Validate every passed code is known for this population — loud, not silent.
        foreach (var fd in features)
        {
            if (!populationIndex.ContainsKey(fd.Code))
                throw new ArgumentException(
                    $"Unknown feature code '{fd.Code}' for population {population}. " +
                    "Must be a code defined in RecruitmentFeatureSet for that population.",
                    nameof(features));
        }

        return ScoreCore(cohort, features, normalizedWeights, populationIndex);
    }

    // ── Core scoring logic ────────────────────────────────────────────────────

    private static IReadOnlyList<ScoreBreakdown> ScoreCore(
        IReadOnlyList<FeatureVector> cohort,
        IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, double> normalizedWeights,
        IReadOnlyDictionary<string, int> codeToRawIndex)
    {
        // Zero-weight guard: return 0 for everyone without throwing.
        double weightSum = 0.0;
        foreach (var kvp in normalizedWeights) weightSum += kvp.Value;
        if (weightSum == 0.0)
        {
            IReadOnlyDictionary<string, double> empty =
                new Dictionary<string, double>();
            return cohort
                .Select(v => new ScoreBreakdown(v.PlayerId, 0.0, empty))
                .ToList();
        }

        int n = cohort.Count;
        if (n == 0) return [];

        // Active features: those present in both features list and normalizedWeights,
        // in features-list order (deterministic, no dictionary enumeration in result).
        var active = new List<(int RawIdx, FeatureDefinition Def, double Weight)>();
        foreach (var fd in features)
        {
            if (normalizedWeights.TryGetValue(fd.Code, out double w) && w > 0.0)
                active.Add((codeToRawIndex[fd.Code], fd, w));
        }

        int ac = active.Count;

        // Per-active-feature: collect → invert → impute median → min-max → normalize.
        var normedColumns = new double[ac][];

        for (int ai = 0; ai < ac; ai++)
        {
            var (rawIdx, fd, _) = active[ai];

            // Step 1: collect raw values and invert if LowerIsBetter.
            var inverted = new double?[n];
            for (int pi = 0; pi < n; pi++)
            {
                double? raw = cohort[pi].Raw[rawIdx];
                if (raw.HasValue)
                    inverted[pi] = fd.LowerIsBetter ? -raw.Value : raw.Value;
            }

            // Step 2: compute median of non-null inverted values.
            var nonNull = new List<double>(n);
            for (int pi = 0; pi < n; pi++)
                if (inverted[pi].HasValue) nonNull.Add(inverted[pi]!.Value);

            double median;
            if (nonNull.Count == 0)
            {
                median = 0.0; // all null → constant column; any finite value works
            }
            else
            {
                nonNull.Sort();
                int mid = nonNull.Count / 2;
                median = nonNull.Count % 2 == 1
                    ? nonNull[mid]
                    : (nonNull[mid - 1] + nonNull[mid]) / 2.0;
            }

            // Step 3: impute nulls to median.
            var imputed = new double[n];
            for (int pi = 0; pi < n; pi++)
                imputed[pi] = inverted[pi] ?? median;

            // Step 4: find min and max.
            double min = imputed[0], max = imputed[0];
            for (int pi = 1; pi < n; pi++)
            {
                if (imputed[pi] < min) min = imputed[pi];
                if (imputed[pi] > max) max = imputed[pi];
            }

            // Step 5: min-max normalization; constant column → 0.5 for all.
            var normed = new double[n];
            if (max == min)
            {
                for (int pi = 0; pi < n; pi++) normed[pi] = 0.5;
            }
            else
            {
                double range = max - min;
                for (int pi = 0; pi < n; pi++)
                    normed[pi] = (imputed[pi] - min) / range;
            }

            normedColumns[ai] = normed;
        }

        // Assemble ScoreBreakdown per player.
        var result = new List<ScoreBreakdown>(n);
        for (int pi = 0; pi < n; pi++)
        {
            double score = 0.0;
            var contributions = new Dictionary<string, double>(ac);
            for (int ai = 0; ai < ac; ai++)
            {
                var (_, fd, w) = active[ai];
                double contrib = w * normedColumns[ai][pi] * 100.0;
                contributions[fd.Code] = contrib;
                score += contrib;
            }
            result.Add(new ScoreBreakdown(cohort[pi].PlayerId, score, contributions));
        }
        return result;
    }
}
