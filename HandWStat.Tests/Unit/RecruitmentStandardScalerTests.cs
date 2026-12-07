using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for StandardScaler (Task 3).
//
// Column selection uses real feature codes from RecruitmentFeatureSet:
//   "GOALS_IN_PLAY" → index  0 in field Raw  (FieldClustered[0])
//   "GOALS_7M"      → index  1 in field Raw  (FieldClustered[1])
//   "BLOCKS"        → index 11 in field Raw  (FieldClustered[11])
//
// Raw arrays are sized to cover the highest column index used in that test;
// columns that are not under test are set to 0.0.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentStandardScalerTests
{
    // ── Fixture helpers ───────────────────────────────────────────────────────

    private const RecruitmentPopulation Field = RecruitmentPopulation.Field;

    /// <summary>"GOALS_IN_PLAY" maps to column 0 in a field-player Raw array.</summary>
    private static readonly IReadOnlyList<string> Col0 = ["GOALS_IN_PLAY"];

    /// <summary>Two-column selection: col 0 (GOALS_IN_PLAY) and col 1 (GOALS_7M).</summary>
    private static readonly IReadOnlyList<string> Col0And1 = ["GOALS_IN_PLAY", "GOALS_7M"];

    private static FeatureVector Row(int id, params double?[] values)
        => new(id, values, 0);

    // ── Fit: basic centering and scaling ─────────────────────────────────────

    /// <summary>
    /// Two-row cohort [1.0, 3.0]: mean=2, population-std=1 → z=[−1, +1].
    /// Also verifies that Means, StdDevs and FeatureCodes are populated.
    /// </summary>
    [Fact]
    public void Fit_CentersAndScalesColumn()
    {
        var rows = new[] { Row(1, 1.0), Row(2, 3.0) };

        var result = StandardScaler.Fit(rows, Col0, Field);

        Assert.Equal(-1.0, result.Values[0][0], precision: 9);
        Assert.Equal( 1.0, result.Values[1][0], precision: 9);
        Assert.Equal( 2.0, result.Means[0],     precision: 9);
        Assert.Equal( 1.0, result.StdDevs[0],   precision: 9);
        Assert.Equal("GOALS_IN_PLAY", result.FeatureCodes[0]);
    }

    // ── Fit: constant column → all zeros ─────────────────────────────────────

    /// <summary>All values equal 5.0: population std = 0 → degenerate → all 0.</summary>
    [Fact]
    public void Fit_ConstantColumn_ProducesZeros()
    {
        var rows = new[] { Row(1, 5.0), Row(2, 5.0), Row(3, 5.0) };

        var result = StandardScaler.Fit(rows, Col0, Field);

        Assert.All(result.Values, row => Assert.Equal(0.0, row[0]));
        Assert.Equal(0.0, result.StdDevs[0]);
    }

    // ── Fit: all-null column → all zeros ─────────────────────────────────────

    /// <summary>All values null → no non-null values → degenerate → all 0.</summary>
    [Fact]
    public void Fit_AllNullColumn_ProducesZeros()
    {
        var rows = new[] { Row(1, (double?)null), Row(2, (double?)null), Row(3, (double?)null) };

        var result = StandardScaler.Fit(rows, Col0, Field);

        Assert.All(result.Values, row => Assert.Equal(0.0, row[0]));
        Assert.Equal(0.0, result.StdDevs[0]);
    }

    // ── Fit: fewer than 2 non-null values → all zeros ─────────────────────────

    /// <summary>Exactly one non-null value: std undefined (N&lt;2) → degenerate → all 0.</summary>
    [Fact]
    public void Fit_SingleNonNullValue_ProducesZeros()
    {
        var rows = new[] { Row(1, 10.0), Row(2, (double?)null), Row(3, (double?)null) };

        var result = StandardScaler.Fit(rows, Col0, Field);

        Assert.All(result.Values, row => Assert.Equal(0.0, row[0]));
        Assert.Equal(0.0, result.StdDevs[0]);
    }

    // ── Fit: null imputation is cohort mean (z=0), not raw zero ───────────────

    /// <summary>
    /// Column [1.0, null, 3.0]: mean=2, std=1. The null row must become 0 (the
    /// z-score of the mean), NOT (0 − mean)/std = −2 (which would result from
    /// treating null as a raw 0 before computing the mean).
    /// </summary>
    [Fact]
    public void Fit_NullValue_BecomesZeroNotColumnMinimum()
    {
        var rows = new[] { Row(1, 1.0), Row(2, (double?)null), Row(3, 3.0) };

        var result = StandardScaler.Fit(rows, Col0, Field);

        Assert.Equal(-1.0, result.Values[0][0], precision: 9); // 1.0 → (1−2)/1
        Assert.Equal( 0.0, result.Values[1][0], precision: 9); // null → cohort mean → 0
        Assert.Equal( 1.0, result.Values[2][0], precision: 9); // 3.0 → (3−2)/1
    }

    // ── Fit: nulls excluded from mean calculation ─────────────────────────────

    /// <summary>
    /// Column [null, 2.0, 4.0]: mean computed over {2.0, 4.0} only → mean=3, std=1.
    /// A naive implementation that substitutes 0 for null before computing the mean
    /// would yield mean=2.0 and z(2.0) = −1.0/std ≠ −1.0.
    /// </summary>
    [Fact]
    public void Fit_IgnoresNullsWhenComputingMean()
    {
        var rows = new[] { Row(1, (double?)null), Row(2, 2.0), Row(3, 4.0) };

        var result = StandardScaler.Fit(rows, Col0, Field);

        Assert.Equal(3.0, result.Means[0],     precision: 9);
        Assert.Equal(1.0, result.StdDevs[0],   precision: 9);
        Assert.Equal( 0.0, result.Values[0][0], precision: 9); // null → 0
        Assert.Equal(-1.0, result.Values[1][0], precision: 9); // 2.0 → (2−3)/1
        Assert.Equal( 1.0, result.Values[2][0], precision: 9); // 4.0 → (4−3)/1
    }

    // ── Fit: no NaN or infinity in any output ─────────────────────────────────

    /// <summary>
    /// col 0 (GOALS_IN_PLAY): all null → degenerate.
    /// col 1 (GOALS_7M):      constant 7.0 → std=0 → degenerate.
    /// Neither column should produce NaN or infinity in values, means, or stddevs.
    /// </summary>
    [Fact]
    public void Fit_NeverProducesNaNOrInfinity()
    {
        var rows = new[]
        {
            new FeatureVector(1, new double?[] { null, 7.0 }, 0),
            new FeatureVector(2, new double?[] { null, 7.0 }, 0),
            new FeatureVector(3, new double?[] { null, 7.0 }, 0),
        };

        var result = StandardScaler.Fit(rows, Col0And1, Field);

        foreach (var row in result.Values)
        foreach (var v in row)
        {
            Assert.False(double.IsNaN(v),      "NaN found in scaled values");
            Assert.False(double.IsInfinity(v), "Infinity found in scaled values");
        }
        Assert.All(result.Means,   m => Assert.False(double.IsNaN(m)));
        Assert.All(result.Means,   m => Assert.False(double.IsInfinity(m)));
        Assert.All(result.StdDevs, s => Assert.False(double.IsNaN(s)));
        Assert.All(result.StdDevs, s => Assert.False(double.IsInfinity(s)));
    }

    // ── Transform: unseen row uses the fitted parameters ──────────────────────

    /// <summary>Fit on [1.0, 3.0] → mean=2, std=1. Transform value 5.0 → z=3.</summary>
    [Fact]
    public void Transform_UnseenRow_UsesFittedMeansAndStdDevs()
    {
        var fitted = StandardScaler.Fit(
            new[] { Row(1, 1.0), Row(2, 3.0) },
            Col0,
            Field);

        var scaled = StandardScaler.Transform(new double?[] { 5.0 }, fitted, Field);

        Assert.Equal(3.0, scaled[0], precision: 9);
    }

    // ── Fit: single-row cohort must not throw ─────────────────────────────────

    /// <summary>
    /// A cohort of one row has N=1 non-null value → degenerate → all zeros.
    /// Must not throw, must not produce NaN.
    /// </summary>
    [Fact]
    public void Fit_SingleRowCohort_DoesNotThrow()
    {
        var rows = new[] { Row(1, 42.0) };

        var ex = Record.Exception(() => StandardScaler.Fit(rows, Col0, Field));
        Assert.Null(ex);

        var result = StandardScaler.Fit(rows, Col0, Field);
        Assert.Equal(0.0, result.Values[0][0]);
        Assert.False(double.IsNaN(result.Values[0][0]));
    }

    // ── Code-based selection: reversed order proves selection is not positional ─

    /// <summary>
    /// Passes codes in reversed order ["GOALS_7M", "GOALS_IN_PLAY"] against rows
    /// where Raw[0]=GOALS_IN_PLAY and Raw[1]=GOALS_7M.
    ///
    /// A positional implementation (reading Raw[0] for the first code, Raw[1] for
    /// the second) would swap the means: Means[0]=2 and Means[1]=30, while correct
    /// code-driven selection yields Means[0]=30 (GOALS_7M) and Means[1]=2 (GOALS_IN_PLAY).
    ///
    /// Derivation:
    ///   GOALS_IN_PLAY col: {1, 3} → mean=2, pop-std=1
    ///   GOALS_7M      col: {10,50} → mean=30, pop-std=20
    /// </summary>
    [Fact]
    public void Fit_ReversedCodeOrder_OutputColumnsMatchCodeOrder()
    {
        // Raw[0] = GOALS_IN_PLAY, Raw[1] = GOALS_7M
        var rows = new[]
        {
            new FeatureVector(1, new double?[] {  1.0, 10.0 }, 0),
            new FeatureVector(2, new double?[] {  3.0, 50.0 }, 0),
        };
        IReadOnlyList<string> reversed = ["GOALS_7M", "GOALS_IN_PLAY"];

        var result = StandardScaler.Fit(rows, reversed, Field);

        // Output column 0 must carry GOALS_7M statistics (from Raw[1])
        Assert.Equal("GOALS_7M",      result.FeatureCodes[0]);
        Assert.Equal(30.0,            result.Means[0],   precision: 9);
        Assert.Equal(20.0,            result.StdDevs[0], precision: 9);

        // Output column 1 must carry GOALS_IN_PLAY statistics (from Raw[0])
        Assert.Equal("GOALS_IN_PLAY", result.FeatureCodes[1]);
        Assert.Equal( 2.0,            result.Means[1],   precision: 9);
        Assert.Equal( 1.0,            result.StdDevs[1], precision: 9);
    }

    // ── Code-based selection: non-consecutive indices in Raw ──────────────────

    /// <summary>
    /// Selects "GOALS_IN_PLAY" (Raw index 0) and "BLOCKS" (Raw index 11) —
    /// two columns that are far apart and non-consecutive in Raw.
    ///
    /// A positional implementation would read Raw[0] and Raw[1] (the second Raw
    /// column is 0.0 for all rows), giving Means[1]=0 and StdDevs[1]=0.
    /// Correct code-driven selection reads Raw[11] and gives Means[1]=30, StdDevs[1]=20.
    ///
    /// Derivation:
    ///   GOALS_IN_PLAY (index  0): {1, 3}  → mean=2,  pop-std=1
    ///   BLOCKS        (index 11): {10,50} → mean=30, pop-std=20
    /// </summary>
    [Fact]
    public void Fit_NonConsecutiveCodes_SelectsCorrectColumns()
    {
        // Raw must be at least 12 elements long; slots 2-10 are irrelevant.
        static FeatureVector Make(int id, double goalInPlay, double blocks)
            => new(id, new double?[]
            {
                goalInPlay,          // Raw[0]  = GOALS_IN_PLAY
                0.0, 0.0, 0.0, 0.0, // Raw[1-4]  irrelevant
                0.0, 0.0, 0.0, 0.0, // Raw[5-8]  irrelevant
                0.0, 0.0,            // Raw[9-10] irrelevant
                blocks,              // Raw[11] = BLOCKS
            }, 0);

        var rows = new[] { Make(1, 1.0, 10.0), Make(2, 3.0, 50.0) };
        IReadOnlyList<string> codes = ["GOALS_IN_PLAY", "BLOCKS"];

        var result = StandardScaler.Fit(rows, codes, Field);

        Assert.Equal("GOALS_IN_PLAY", result.FeatureCodes[0]);
        Assert.Equal( 2.0,            result.Means[0],   precision: 9);
        Assert.Equal( 1.0,            result.StdDevs[0], precision: 9);

        Assert.Equal("BLOCKS", result.FeatureCodes[1]);
        Assert.Equal(30.0,     result.Means[1],   precision: 9);
        Assert.Equal(20.0,     result.StdDevs[1], precision: 9);
    }

    // ── Cross-population column resolution ────────────────────────────────────
    // ResolveIndices is the guard against this feature's worst bug class: field
    // features live at Raw indices 0-16 and goalkeeper features at 0-8, in
    // SEPARATE index namespaces. Without the throw, asking a field-scaled cohort
    // for a goalkeeper code would read whatever field feature happens to sit at
    // that position and return a plausible, wrong number.

    [Fact]
    public void Fit_GoalkeeperCodeAgainstFieldRows_Throws()
    {
        // "GK_SAVES" is GoalkeeperClustered[0]. If resolution were not scoped to
        // the population, it would silently read index 0 of the field namespace,
        // which is GOALS_IN_PLAY: saves reported as open-play goals.
        var rows = new[]
        {
            new FeatureVector(1, [1.0, 2.0], 0),
            new FeatureVector(2, [3.0, 4.0], 0),
        };

        var ex = Assert.Throws<ArgumentException>(
            () => StandardScaler.Fit(rows, ["GK_SAVES"], Field));

        // The population must be named, otherwise the message sends the reader
        // looking for a typo in a code that is perfectly valid elsewhere.
        Assert.Contains("GK_SAVES", ex.Message);
        Assert.Contains("Field", ex.Message);
    }

    [Fact]
    public void Fit_UnknownCode_Throws()
    {
        var rows = new[] { new FeatureVector(1, [1.0], 0) };

        var ex = Assert.Throws<ArgumentException>(
            () => StandardScaler.Fit(rows, ["NOT_A_FEATURE"], Field));

        Assert.Contains("NOT_A_FEATURE", ex.Message);
    }

    [Fact]
    public void Transform_GoalkeeperCodeAgainstFieldFit_Throws()
    {
        // Transform resolves indices independently of Fit, so it needs its own
        // coverage: a caller that fits on field rows and then transforms with
        // the goalkeeper population would otherwise read the wrong columns.
        var rows = new[]
        {
            new FeatureVector(1, [1.0, 2.0], 0),
            new FeatureVector(2, [3.0, 4.0], 0),
        };

        var fitted = StandardScaler.Fit(rows, Col0, Field);

        Assert.Throws<ArgumentException>(
            () => StandardScaler.Transform(
                [1.0, 2.0], fitted, RecruitmentPopulation.Goalkeeper));
    }
}
