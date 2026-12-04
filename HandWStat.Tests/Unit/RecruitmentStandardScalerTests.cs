using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for StandardScaler (Task 3).
//
// Column selection uses real feature codes from RecruitmentFeatureSet:
//   "GOALS_IN_PLAY" → index 0 in field Raw (FieldClustered[0])
//   "GOALS_7M"      → index 1 in field Raw (FieldClustered[1])
//
// Raw arrays in fixtures are sized to the highest column index used in that test;
// unused columns beyond the max index tested can be omitted.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentStandardScalerTests
{
    // ── Fixture helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// "GOALS_IN_PLAY" maps to column 0 in a field-player Raw array.
    /// </summary>
    private static readonly IReadOnlyList<string> Col0 = ["GOALS_IN_PLAY"];

    /// <summary>
    /// Two-column selection: col 0 and col 1 (GOALS_IN_PLAY, GOALS_7M).
    /// </summary>
    private static readonly IReadOnlyList<string> Col0And1 = ["GOALS_IN_PLAY", "GOALS_7M"];

    private static FeatureVector Row(int id, params double?[] values)
        => new(id, values, 0);

    // ── Fit: basic centering and scaling ─────────────────────────────────────

    /// <summary>
    /// Two-row cohort [1.0, 3.0]: mean=2, population-std=1 → z=[-1, +1].
    /// Also verifies that Means, StdDevs and FeatureCodes are populated.
    /// </summary>
    [Fact]
    public void Fit_CentersAndScalesColumn()
    {
        var rows = new[] { Row(1, 1.0), Row(2, 3.0) };

        var result = StandardScaler.Fit(rows, Col0);

        Assert.Equal(-1.0, result.Values[0][0], precision: 9);
        Assert.Equal( 1.0, result.Values[1][0], precision: 9);
        Assert.Equal( 2.0, result.Means[0],     precision: 9);
        Assert.Equal( 1.0, result.StdDevs[0],   precision: 9);
        Assert.Equal("GOALS_IN_PLAY", result.FeatureCodes[0]);
    }

    // ── Fit: constant column → all zeros ─────────────────────────────────────

    /// <summary>
    /// All values equal 5.0: population std = 0 → degenerate → all scaled values 0.
    /// </summary>
    [Fact]
    public void Fit_ConstantColumn_ProducesZeros()
    {
        var rows = new[] { Row(1, 5.0), Row(2, 5.0), Row(3, 5.0) };

        var result = StandardScaler.Fit(rows, Col0);

        Assert.All(result.Values, row => Assert.Equal(0.0, row[0]));
        Assert.Equal(0.0, result.StdDevs[0]);
    }

    // ── Fit: all-null column → all zeros ─────────────────────────────────────

    /// <summary>
    /// All values null → no non-null values → degenerate → all scaled values 0.
    /// </summary>
    [Fact]
    public void Fit_AllNullColumn_ProducesZeros()
    {
        var rows = new[] { Row(1, (double?)null), Row(2, (double?)null), Row(3, (double?)null) };

        var result = StandardScaler.Fit(rows, Col0);

        Assert.All(result.Values, row => Assert.Equal(0.0, row[0]));
        Assert.Equal(0.0, result.StdDevs[0]);
    }

    // ── Fit: fewer than 2 non-null values → all zeros ─────────────────────────

    /// <summary>
    /// Exactly one non-null value: std is undefined (N&lt;2) → degenerate → all scaled values 0.
    /// </summary>
    [Fact]
    public void Fit_SingleNonNullValue_ProducesZeros()
    {
        var rows = new[] { Row(1, 10.0), Row(2, (double?)null), Row(3, (double?)null) };

        var result = StandardScaler.Fit(rows, Col0);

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

        var result = StandardScaler.Fit(rows, Col0);

        Assert.Equal(-1.0, result.Values[0][0], precision: 9); // 1.0 → (1−2)/1
        Assert.Equal( 0.0, result.Values[1][0], precision: 9); // null → cohort mean → 0
        Assert.Equal( 1.0, result.Values[2][0], precision: 9); // 3.0 → (3−2)/1
    }

    // ── Fit: nulls excluded from mean calculation ─────────────────────────────

    /// <summary>
    /// Column [null, 2.0, 4.0]: mean computed over {2.0, 4.0} only → mean=3, std=1.
    /// A naive implementation that substitutes 0 for null before computing the mean
    /// would yield mean=2.0, std≠1 and z(2.0)≠−1.
    /// </summary>
    [Fact]
    public void Fit_IgnoresNullsWhenComputingMean()
    {
        var rows = new[] { Row(1, (double?)null), Row(2, 2.0), Row(3, 4.0) };

        var result = StandardScaler.Fit(rows, Col0);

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
    /// Neither column should produce NaN or infinity.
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

        var result = StandardScaler.Fit(rows, Col0And1);

        foreach (var row in result.Values)
        foreach (var v in row)
        {
            Assert.False(double.IsNaN(v),      $"NaN found in scaled values");
            Assert.False(double.IsInfinity(v), $"Infinity found in scaled values");
        }
        Assert.All(result.Means,   m => Assert.False(double.IsNaN(m)));
        Assert.All(result.StdDevs, s => Assert.False(double.IsNaN(s)));
        Assert.All(result.Means,   m => Assert.False(double.IsInfinity(m)));
        Assert.All(result.StdDevs, s => Assert.False(double.IsInfinity(s)));
    }

    // ── Transform: unseen row uses the fitted parameters ──────────────────────

    /// <summary>
    /// Fit on [1.0, 3.0] → mean=2, std=1. Transform a new value 5.0 → z=(5−2)/1=3.
    /// </summary>
    [Fact]
    public void Transform_UnseenRow_UsesFittedMeansAndStdDevs()
    {
        var fitted = StandardScaler.Fit(
            new[] { Row(1, 1.0), Row(2, 3.0) },
            Col0);

        var scaled = StandardScaler.Transform(new double?[] { 5.0 }, fitted);

        Assert.Equal(3.0, scaled[0], precision: 9);
    }

    // ── Fit: single-row cohort must not throw ─────────────────────────────────

    /// <summary>
    /// A cohort of one row has N=1 non-null value → degenerate → result is all zeros.
    /// Must not throw, must not produce NaN.
    /// </summary>
    [Fact]
    public void Fit_SingleRowCohort_DoesNotThrow()
    {
        var rows = new[] { Row(1, 42.0) };

        var ex = Record.Exception(() => StandardScaler.Fit(rows, Col0));
        Assert.Null(ex);

        var result = StandardScaler.Fit(rows, Col0);
        Assert.Equal(0.0, result.Values[0][0]);
        Assert.False(double.IsNaN(result.Values[0][0]));
    }
}
