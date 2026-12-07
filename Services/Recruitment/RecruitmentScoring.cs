using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — Compatibility scoring (Task 8)
//
// Corrects two defects from thesis notebook 05 (§7.6):
//   1. Min-max is computed over the ENTIRE eligible cohort passed in, not over
//      a filtered subset. A player's score depends only on herself and the league.
//   2. Unfavourable features are INVERTED before the min-max (using LowerIsBetter),
//      so every weight stays positive. The notebook carried negative weights for
//      those features, which can drive a score below 0.
//
// House contract (AnalyticsCalculationService lines 3-15):
//   null means NotApplicable. null is imputed to the MEDIAN (not the mean or zero)
//   of the cohort for that feature, before the min-max.
//   This differs deliberately from StandardScaler, which imputes to the mean.
//
// Raw column indices are resolved via All(population), so the order of the
//   features list never affects which column is read (Ruling 8-A).
//
// Score() validates its inputs before scoring anything and throws
// ArgumentException, naming the offender, for each of:
//   - a feature code not defined for the population;
//   - the same feature code passed twice — it would be weighted twice;
//   - a weight key carrying weight > 0 that no passed feature covers — its weight
//     mass vanishes from every score. Scoring Clustered(population) with
//     Normalize(DefaultFieldWeights) is exactly that case: TOTAL_GOALS and
//     SHOT_RATE hold 0.2778 + 0.1667 of the normalized field weight, and dropping
//     them caps every score at 55.56 instead of 100. Pass All(population).
//   - a negative weight — direction belongs on FeatureDefinition.LowerIsBetter.
// A weight key whose weight is exactly 0.0 may be absent from the features list:
//   it contributes nothing either way. A feature present in the list but absent
//   from normalizedWeights is skipped and gets no Contributions entry.
//
// ScoreCore() is internal so tests can score synthetic feature codes that do not
//   exist in RecruitmentFeatureSet, by passing an explicit code→Raw-index map.
//   It performs NO validation — every check above lives in Score(). KMeansClusterer
//   (AssignLabels, ComputeCentroids) and SilhouetteSelector (ChooseBestK) expose
//   internal statics for the same reason.
// ──────────────────────────────────────────────────────────────────────────────

public static class RecruitmentScoring
{
    // ── Default field weights — thesis notebook 05, §7.6 ────────────────────
    // Raw sum = 0.90: the notebook's table had 11 entries; two — "7m obtenus" and
    // "sanctions obtenues" (design §6.3) — are unavailable in this dataset and were
    // dropped. Renormalize with Normalize() before passing to Score().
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

    // ── Per-population Code → Raw-column-index lookups ────────────────────────
    // Built once per population, not once per Score() call. Each population's codes
    // map to their own index namespace within FeatureVector.Raw; never merged, so
    // there are no cross-population index collisions.
    // Same cached-statics shape as StandardScaler (StandardScaler.cs:45-61).

    private static readonly IReadOnlyDictionary<string, int> _fieldIndex
        = BuildIndex(RecruitmentPopulation.Field);

    private static readonly IReadOnlyDictionary<string, int> _gkIndex
        = BuildIndex(RecruitmentPopulation.Goalkeeper);

    private static Dictionary<string, int> BuildIndex(RecruitmentPopulation pop)
    {
        var features = RecruitmentFeatureSet.All(pop);
        var dict = new Dictionary<string, int>(features.Count, StringComparer.Ordinal);
        for (int i = 0; i < features.Count; i++)
            dict[features[i].Code] = i;
        return dict;
    }

    private static IReadOnlyDictionary<string, int> IndexFor(RecruitmentPopulation pop)
        => pop == RecruitmentPopulation.Field ? _fieldIndex : _gkIndex;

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

        // Accumulate over ordinally sorted keys, not dictionary enumeration order.
        // Floating-point addition is not associative, so summing the same weight set in a
        // different insertion order can shift the total by an ulp and with it every
        // normalized weight and every score. Design §7.6 has the UI renormalize after each
        // weight edit, which is precisely where insertion order varies.
        var orderedKeys = rawWeights.Keys.ToList();
        orderedKeys.Sort(StringComparer.Ordinal);

        double sum = 0.0;
        foreach (var key in orderedKeys)
            sum += rawWeights[key];

        if (sum == 0.0)
            return new Dictionary<string, double>(rawWeights);

        // The returned dictionary keeps rawWeights' own enumeration order.
        var result = new Dictionary<string, double>(rawWeights.Count);
        foreach (var kvp in rawWeights)
            result[kvp.Key] = kvp.Value / sum;
        return result;
    }

    /// <summary>
    /// Scores every player in the cohort and returns a <see cref="ScoreBreakdown"/> per player.
    /// <para>
    /// Population-aware: Raw column indices are resolved via
    /// <see cref="RecruitmentFeatureSet.All(RecruitmentPopulation)"/>, so the result is
    /// correct regardless of the order features are passed — a reordered or subset list
    /// cannot silently read the wrong column (Ruling 8-A).
    /// </para>
    /// <para>
    /// Rejected with <see cref="ArgumentException"/>, before any scoring:
    /// <list type="bullet">
    ///   <item>a code in <paramref name="features"/> not defined for
    ///         <paramref name="population"/>;</item>
    ///   <item>the same code twice in <paramref name="features"/> — it would be weighted
    ///         twice, breaking both the upper bound and the contributions-sum invariant;</item>
    ///   <item>a key of <paramref name="normalizedWeights"/> with weight &gt; 0 that no entry
    ///         of <paramref name="features"/> covers — its weight mass would vanish from
    ///         every score. Passing <c>Clustered(population)</c> with the default field
    ///         weights is this case, and used to cap every score at 55.56;</item>
    ///   <item>a negative weight in <paramref name="normalizedWeights"/>, for the same reason
    ///         <see cref="Normalize"/> rejects one.</item>
    /// </list>
    /// A weight key whose weight is exactly <c>0.0</c> may be absent from
    /// <paramref name="features"/>.
    /// </para>
    /// <para>
    /// Contract:
    /// <list type="bullet">
    ///   <item>Min-max over the entire cohort, not a filtered subset.</item>
    ///   <item>LowerIsBetter features are inverted (negated) before the min-max.</item>
    ///   <item>Null values are imputed to the median of the cohort (before min-max).</item>
    ///   <item>Constant columns — including an all-null one — take a 0.5 path instead of
    ///         dividing by a zero range, contributing 0.5 × weight × 100 for every player
    ///         and introducing no NaN.</item>
    ///   <item>Every feature present in both <paramref name="features"/> and
    ///         <paramref name="normalizedWeights"/> gets a <c>Contributions</c> entry,
    ///         including one whose weight is 0.0. A feature with no weight entry at all
    ///         gets none.</item>
    ///   <item>Contributions sum to Score.</item>
    ///   <item>Zero total weight → every score is 0, every contribution is 0, no exception.</item>
    /// </list>
    /// </para>
    /// <para>
    /// Precondition: <paramref name="normalizedWeights"/> must sum to 1 — put the table
    /// through <see cref="Normalize"/> first. The <c>Score ∈ [0, 100]</c> guarantee is
    /// conditional on that, because the upper bound is 100 × (sum of the weights of the
    /// scored features): the raw <see cref="DefaultFieldWeights"/> table sums to 0.90 and so
    /// caps every score at 90, while a coach table summing to 1.3 reaches 130. That sum is
    /// deliberately not checked for floating-point equality with 1; only negative weights,
    /// which are unambiguously wrong, are rejected.
    /// </para>
    /// </summary>
    /// <param name="cohort">Cohort rows; each <c>Raw</c> array must span the column indices
    /// that <paramref name="features"/> map to under <paramref name="population"/> — 17
    /// columns for Field, 9 for Goalkeeper. A narrower array throws
    /// <see cref="IndexOutOfRangeException"/>.</param>
    /// <param name="features">Features to score. Each code must be defined for
    /// <paramref name="population"/>, and no code may appear twice.</param>
    /// <param name="normalizedWeights">Code → weight, summing to 1 (see
    /// <see cref="Normalize"/>). No negative values.</param>
    /// <param name="population">The population whose Raw-column ordering to use.
    /// Field features (indices 0–16) and goalkeeper features (indices 0–8) occupy
    /// separate index namespaces; resolution is always scoped to this value.</param>
    public static IReadOnlyList<ScoreBreakdown> Score(
        IReadOnlyList<FeatureVector> cohort,
        IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, double> normalizedWeights,
        RecruitmentPopulation population)
    {
        var populationIndex = IndexFor(population);

        // ── Validate the features list — loud, not silent ─────────────────────
        var passedCodes = new HashSet<string>(features.Count, StringComparer.Ordinal);
        foreach (var fd in features)
        {
            if (!populationIndex.ContainsKey(fd.Code))
                throw new ArgumentException(
                    $"Unknown feature code '{fd.Code}' for population {population}. " +
                    "Must be a code defined in RecruitmentFeatureSet for that population.",
                    nameof(features));

            // A code passed twice puts two entries in `active` for the same Raw column, so
            // its weight is applied twice: the top player reaches 200 while Contributions,
            // keyed by code, shows a single 100. Both documented invariants break silently.
            if (!passedCodes.Add(fd.Code))
                throw new ArgumentException(
                    $"Duplicate feature code '{fd.Code}' in the features list. " +
                    "A code passed twice is weighted twice, which breaks both the score's " +
                    "upper bound and the contributions-sum-to-score invariant.",
                    nameof(features));
        }

        // ── Validate the weight table against that list ───────────────────────
        foreach (var kvp in normalizedWeights)
        {
            if (kvp.Value < 0.0)
                throw new ArgumentException(
                    $"Negative weight for feature '{kvp.Key}': {kvp.Value}. " +
                    "Declare unfavourable direction via FeatureDefinition.LowerIsBetter.",
                    nameof(normalizedWeights));

            // A positive weight whose feature was never passed cannot contribute, so the
            // whole cohort is silently capped below 100 with no signal anywhere. A weight of
            // exactly 0.0 is allowed to be absent: it contributes nothing either way.
            if (kvp.Value > 0.0 && !passedCodes.Contains(kvp.Key))
                throw new ArgumentException(
                    $"Weight key '{kvp.Key}' carries weight {kvp.Value} but the features " +
                    "list does not cover it, so that weight would vanish from every score " +
                    "and cap the whole cohort below 100. Pass " +
                    "RecruitmentFeatureSet.All(population), or set the weight to 0.",
                    nameof(normalizedWeights));
        }

        return ScoreCore(cohort, features, normalizedWeights, populationIndex);
    }

    // ── Core scoring logic ────────────────────────────────────────────────────

    internal static IReadOnlyList<ScoreBreakdown> ScoreCore(
        IReadOnlyList<FeatureVector> cohort,
        IReadOnlyList<FeatureDefinition> features,
        IReadOnlyDictionary<string, double> normalizedWeights,
        IReadOnlyDictionary<string, int> codeToRawIndex)
    {
        int n = cohort.Count;
        if (n == 0) return [];

        // Active features: those present in both the features list and normalizedWeights,
        // in features-list order (deterministic, no dictionary enumeration in the result).
        // A weight of exactly 0.0 stays active so a UI reading Contributions[code] for every
        // weighted feature always finds an entry; it simply contributes 0.
        // There is deliberately NO separate zero-total-weight branch: with every weight at 0
        // this path already produces a score of 0 and all-zero contributions for everyone,
        // which is the documented contract. Do not "restore" a guard here — an early return
        // would hand back an EMPTY Contributions dictionary, so a UI reading
        // Contributions[code] would throw KeyNotFoundException for the all-sliders-at-zero
        // case. That is observable, and it is the regression this comment exists to prevent.
        var active = new List<(int RawIdx, FeatureDefinition Def, double Weight)>();
        foreach (var fd in features)
        {
            if (normalizedWeights.TryGetValue(fd.Code, out double w))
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

        // Assemble ScoreBreakdown per player. Each gets its own Contributions dictionary —
        // never a shared instance, which a consumer casting back to Dictionary could mutate
        // for the whole cohort at once.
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
