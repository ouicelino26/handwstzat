using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — Feature standardiser
//
// Rules (extends house contract from AnalyticsCalculationService lines 3-15):
//  - Fit computes mean and population standard deviation over non-null values only.
//    A null value is neutral (missing data) and must not drag the mean toward zero.
//  - Population std (divide by N), not sample std (N−1) — matches scikit-learn's
//    StandardScaler exactly (Task 15 compares numerically to tolerance 1e-9).
//  - A degenerate column (std = 0, all-null, or fewer than 2 non-null values) is
//    output as all zeros. No NaN or infinity is ever produced.
//  - A null input value becomes 0 after scaling — the z-score of the cohort mean.
//    This is the §7.3 neutral-imputation rule: a player with no data for a feature
//    is placed at the cohort centre, not penalised.
//  - Column selection is driven by the featureCodes list, never by position.
//    Codes are resolved to column indices in FeatureVector.Raw via a per-population
//    lookup built from RecruitmentFeatureSet.All(population).
//
// Population parameter:
//  - Field features occupy Raw indices 0–16 (15 clustered + 2 display-only).
//  - Goalkeeper features occupy Raw indices 0–8 (9 clustered).
//  - These are SEPARATE index namespaces. Callers always know which population
//    they are scaling (Task 9 fetches field and goalkeeper rows separately),
//    so resolution is scoped to that population. Passing a goalkeeper code while
//    scaling field rows — or vice versa — throws ArgumentException with the
//    population named, rather than silently reading the wrong column.
//
// Degenerate column storage in ScaledMatrix:
//  - Means[j]   = actual mean over non-null values; 0.0 if no non-null values.
//  - StdDevs[j] = 0.0 for any degenerate column.
//  Rationale: a future invert step can recover original ≈ mean + scaled × std.
//  For a degenerate column all scaled values are 0, so invert gives mean, which
//  is the best available estimate (or 0 when the column is entirely null).
// ──────────────────────────────────────────────────────────────────────────────

public static class StandardScaler
{
    // ── Per-population Code → Raw-column-index lookups ────────────────────────
    // Each population's feature codes map to their own index namespace within
    // FeatureVector.Raw. Never merged — no cross-population index collisions.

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

    // ── Fit ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Fits a scaler on the supplied cohort and returns a <see cref="ScaledMatrix"/>
    /// whose <c>Values[i][j]</c> is the z-score of <c>rows[i]</c> for feature <c>j</c>.
    /// </summary>
    /// <param name="rows">Cohort rows; each <c>Raw</c> array must span the column
    /// indices that the requested <paramref name="featureCodes"/> map to.</param>
    /// <param name="featureCodes">Ordered list of feature codes to extract and scale.
    /// Must be a subset of codes known for <paramref name="population"/>.</param>
    /// <param name="population">The population whose Raw-column ordering to use.
    /// Field features (indices 0–16) and goalkeeper features (indices 0–8) occupy
    /// separate index namespaces; resolution is always scoped to this value.</param>
    public static ScaledMatrix Fit(
        IReadOnlyList<FeatureVector> rows,
        IReadOnlyList<string> featureCodes,
        RecruitmentPopulation population)
    {
        int n = rows.Count;
        int k = featureCodes.Count;

        int[] colIndices = ResolveIndices(featureCodes, population);

        double[] means   = new double[k];
        double[] stdDevs = new double[k];

        // ── Pass 1: compute per-column mean and population std ─────────────────
        for (int j = 0; j < k; j++)
        {
            int col = colIndices[j];

            // Accumulate non-null values only — nulls must not bias the mean.
            double sum   = 0.0;
            int    count = 0;
            foreach (var row in rows)
            {
                double? v = row.Raw[col];
                if (v.HasValue) { sum += v.Value; count++; }
            }

            if (count < 2)
            {
                // Degenerate: store actual mean (or 0.0) and zero std.
                // sum equals the single non-null value when count == 1.
                means[j]   = count == 1 ? sum : 0.0;
                stdDevs[j] = 0.0;
                continue;
            }

            double mean = sum / count;

            // Population variance: divide by N (matches scikit-learn StandardScaler).
            double varSum = 0.0;
            foreach (var row in rows)
            {
                double? v = row.Raw[col];
                if (v.HasValue)
                {
                    double diff = v.Value - mean;
                    varSum += diff * diff;
                }
            }

            // varSum ≥ 0 and count ≥ 2, so Math.Sqrt returns a non-negative finite value.
            double std = Math.Sqrt(varSum / count);

            means[j]   = mean;
            stdDevs[j] = std;
        }

        // ── Pass 2: standardise each row ──────────────────────────────────────
        var values = new double[n][];
        for (int i = 0; i < n; i++)
        {
            values[i] = new double[k];
            for (int j = 0; j < k; j++)
            {
                // Degenerate column → 0 for all rows (including non-null ones).
                if (stdDevs[j] == 0.0)
                {
                    values[i][j] = 0.0;
                    continue;
                }

                double? raw = rows[i].Raw[colIndices[j]];
                // null → cohort mean → z = 0 (§7.3 neutral imputation).
                values[i][j] = raw.HasValue ? (raw.Value - means[j]) / stdDevs[j] : 0.0;
            }
        }

        return new ScaledMatrix(values, means, stdDevs, featureCodes.ToList().AsReadOnly());
    }

    // ── Transform ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Applies an already-fitted <see cref="ScaledMatrix"/> to an unseen raw row.
    /// null values become 0 (the cohort mean) for the same reason as in <see cref="Fit"/>.
    /// </summary>
    /// <param name="raw">Raw feature array in the same column layout as the rows
    /// that were passed to <see cref="Fit"/>.</param>
    /// <param name="fitted">Scaler parameters produced by <see cref="Fit"/>.</param>
    /// <param name="population">The population whose Raw-column ordering to use;
    /// must match the population passed to <see cref="Fit"/>.</param>
    public static double[] Transform(
        double?[] raw,
        ScaledMatrix fitted,
        RecruitmentPopulation population)
    {
        int k = fitted.FeatureCodes.Count;

        int[] colIndices = ResolveIndices(fitted.FeatureCodes, population);

        var result = new double[k];
        for (int j = 0; j < k; j++)
        {
            if (fitted.StdDevs[j] == 0.0)
            {
                result[j] = 0.0;
                continue;
            }

            double? v = raw[colIndices[j]];
            result[j] = v.HasValue ? (v.Value - fitted.Means[j]) / fitted.StdDevs[j] : 0.0;
        }

        return result;
    }

    // ── Internal helpers ──────────────────────────────────────────────────────

    private static int[] ResolveIndices(
        IReadOnlyList<string> codes,
        RecruitmentPopulation population)
    {
        var index   = IndexFor(population);
        var indices = new int[codes.Count];
        for (int j = 0; j < codes.Count; j++)
        {
            if (!index.TryGetValue(codes[j], out int idx))
                throw new ArgumentException(
                    $"Unknown feature code '{codes[j]}' for population {population}. " +
                    "Must be a code defined in RecruitmentFeatureSet for that population.",
                    nameof(codes));
            indices[j] = idx;
        }
        return indices;
    }
}
