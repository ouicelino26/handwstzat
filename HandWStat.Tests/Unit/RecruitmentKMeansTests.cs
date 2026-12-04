using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for KMeansClusterer (Task 4).
//
// Determinism is the central invariant.  Three sources are covered:
//   (a) seed — Fit_SameInput_ProducesIdenticalPartitionAcrossRuns
//   (b) row order — Fit_IsInvariantToRowOrder
//   (c) tie-breaks — Fit_TiedAssignment_GoesToLowestCentroidIndex,
//                    Fit_EmptyClusterDuringIteration_IsReseededDeterministically
//
// Partition comparison (used by Fit_IsInvariantToRowOrder):
//   Two label arrays describe the same partition iff, for every pair of rows
//   (i, j) in ORIGINAL order, they are co-clustered in both results.
//   The comparison is done by canonicalising each label vector — relabelling
//   clusters so the first cluster encountered gets id 0, the second gets id 1,
//   etc. — then comparing element-wise.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentKMeansTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Relabels clusters in first-encounter order so that two label arrays
    /// can be compared for identical partitioning regardless of which
    /// cluster number is assigned to which group.
    /// </summary>
    private static int[] CanonicalizeLabels(int[] labels)
    {
        var map  = new Dictionary<int, int>();
        var result = new int[labels.Length];
        int next = 0;
        for (int i = 0; i < labels.Length; i++)
        {
            if (!map.TryGetValue(labels[i], out int mapped))
            {
                mapped = next++;
                map[labels[i]] = mapped;
            }
            result[i] = mapped;
        }
        return result;
    }

    /// <summary>
    /// Applies an integer permutation to a label array: the returned array has
    /// result[i] = labels[perm[i]], which is what happens when rows are shuffled
    /// by perm before Fit and the caller wants labels back in original order.
    /// </summary>
    private static int[] ApplyInversePerm(int[] labels, int[] perm)
    {
        int n       = labels.Length;
        int[] inv   = new int[n];
        int[] result = new int[n];
        for (int j = 0; j < n; j++) inv[perm[j]] = j;
        for (int i = 0; i < n; i++) result[i] = labels[inv[i]];
        return result;
    }

    // ── Test data builders ────────────────────────────────────────────────────

    /// <summary>
    /// Two well-separated 2-D clusters of 5 points each.
    ///   Cluster A: points near (0, 0)   — indices 0–4
    ///   Cluster B: points near (100, 100) — indices 5–9
    /// The separation (≈100 units) is large enough that no restart should mis-assign
    /// any point.
    /// </summary>
    private static double[][] TwoBlobMatrix() =>
    [
        [0.0,   0.0 ], [0.1,  0.0 ], [0.0,  0.1 ], [0.1, 0.1 ], [0.05, 0.05],
        [100.0, 100.0], [100.1, 100.0], [100.0, 100.1], [100.1, 100.1], [100.05, 100.05],
    ];

    /// <summary>
    /// Three well-separated 2-D clusters of 4 points each.
    ///   A: near (0,0); B: near (100,0); C: near (50,100)
    /// </summary>
    private static double[][] ThreeBlobMatrix() =>
    [
        [0.0, 0.0], [0.2, 0.0], [0.0, 0.2], [0.2, 0.2],
        [100.0, 0.0], [100.2, 0.0], [100.0, 0.2], [100.2, 0.2],
        [50.0, 100.0], [50.2, 100.0], [50.0, 100.2], [50.2, 100.2],
    ];

    // ── 1. Bit-for-bit reproducibility ───────────────────────────────────────

    [Fact]
    public void Fit_SameInput_ProducesIdenticalPartitionAcrossRuns()
    {
        double[][] x = TwoBlobMatrix();

        var r1 = KMeansClusterer.Fit(x, 2);
        var r2 = KMeansClusterer.Fit(x, 2);

        Assert.Equal(r1.Labels,  r2.Labels);
        Assert.Equal(r1.Inertia, r2.Inertia);

        // Centroids element-by-element
        Assert.Equal(r1.Centroids.Length, r2.Centroids.Length);
        for (int c = 0; c < r1.Centroids.Length; c++)
            Assert.Equal(r1.Centroids[c], r2.Centroids[c]);
    }

    // ── 2. Row-order invariance ───────────────────────────────────────────────

    [Fact]
    public void Fit_IsInvariantToRowOrder()
    {
        // Fixed permutation — not Random, so the test itself is deterministic.
        // Applied to 10 rows.
        int[] perm = [7, 2, 9, 0, 5, 1, 8, 3, 6, 4];

        double[][] original = TwoBlobMatrix();

        // Build shuffled copy (does NOT mutate original)
        double[][] shuffled = new double[original.Length][];
        for (int j = 0; j < perm.Length; j++)
            shuffled[j] = original[perm[j]];

        var r1 = KMeansClusterer.Fit(original, 2);
        var r2 = KMeansClusterer.Fit(shuffled, 2);

        // Map r2.Labels back to original row order, then compare canonical forms.
        int[] r2InOriginalOrder = ApplyInversePerm(r2.Labels, perm);

        int[] canon1 = CanonicalizeLabels(r1.Labels);
        int[] canon2 = CanonicalizeLabels(r2InOriginalOrder);

        Assert.Equal(canon1, canon2);
    }

    // ── 3. Separated blobs are recovered ─────────────────────────────────────

    [Fact]
    public void Fit_SeparatedBlobs_RecoversThem()
    {
        double[][] x = TwoBlobMatrix();

        var result = KMeansClusterer.Fit(x, 2);

        // All 5 points of blob A must share one label; all 5 of blob B another.
        int labelA = result.Labels[0];
        for (int i = 1; i <= 4; i++)
            Assert.Equal(labelA, result.Labels[i]);

        int labelB = result.Labels[5];
        Assert.NotEqual(labelA, labelB);
        for (int i = 6; i <= 9; i++)
            Assert.Equal(labelB, result.Labels[i]);
    }

    // ── 4. Identical rows do not throw ───────────────────────────────────────

    [Fact]
    public void Fit_IdenticalRows_DoesNotThrow()
    {
        // 5 copies of [1.0, 2.0]; k-means++ d² = 0 for all points after first center.
        double[][] x =
        [
            [1.0, 2.0], [1.0, 2.0], [1.0, 2.0], [1.0, 2.0], [1.0, 2.0],
        ];

        var ex = Record.Exception(() => KMeansClusterer.Fit(x, 2));
        Assert.Null(ex);
    }

    // ── 5. Empty-cluster reseed is deterministic ──────────────────────────────

    [Fact]
    public void Fit_EmptyClusterDuringIteration_IsReseededDeterministically()
    {
        // 10 points at (0,0) and 10 points at (10,0); k=3.
        // With only 2 distinct locations, one of the 3 centroids must become empty
        // during iteration and be reseeded.  Running twice must produce identical output.
        double[][] x = new double[20][];
        for (int i = 0; i <  10; i++) x[i]      = [0.0,  0.0];
        for (int i = 10; i < 20; i++) x[i]      = [10.0, 0.0];

        var r1 = KMeansClusterer.Fit(x, 3);
        var r2 = KMeansClusterer.Fit(x, 3);

        Assert.Equal(r1.Labels, r2.Labels);
        Assert.Equal(r1.Inertia, r2.Inertia);
    }

    // ── 6. Tie-breaking goes to the lowest centroid index ─────────────────────

    [Fact]
    public void Fit_TiedAssignment_GoesToLowestCentroidIndex()
    {
        // 1-D input: 4 points at x=-1, 4 at x=1, plus special point at x=0.
        // After convergence centroids should settle at -1 and 1.
        // The midpoint 0 is equidistant and must be assigned to the LOWER index.
        // Run twice — the tie-break result must be identical both times.
        double[][] x =
        [
            [-1.0], [-1.0], [-1.0], [-1.0],
            [ 0.0],
            [ 1.0], [ 1.0], [ 1.0], [ 1.0],
        ];

        var r1 = KMeansClusterer.Fit(x, 2);
        var r2 = KMeansClusterer.Fit(x, 2);

        // Determinism: both runs agree
        Assert.Equal(r1.Labels, r2.Labels);

        // The midpoint (index 4) should be co-clustered with the LOWER-index cluster.
        // Since canonical sort puts -1 before 0 before 1, the lower-index centroid is
        // the one for x=-1.  Verify x=0 shares its label with x=-1 (not x=1).
        int midLabel   = r1.Labels[4];
        int negLabel   = r1.Labels[0];  // one of the x=-1 points
        int posLabel   = r1.Labels[5];  // one of the x=+1 points
        Assert.Equal(negLabel, midLabel);
        Assert.NotEqual(posLabel, midLabel);
    }

    // ── 7. k == n: each row gets its own cluster ──────────────────────────────

    [Fact]
    public void Fit_KEqualsRowCount_EachRowIsItsOwnCluster()
    {
        double[][] x =
        [
            [1.0, 0.0],
            [2.0, 0.0],
            [3.0, 0.0],
        ];

        var result = KMeansClusterer.Fit(x, k: 3);

        // All labels must be distinct
        Assert.Equal(3, result.Labels.Distinct().Count());

        // Inertia must be (exactly) 0 — each point is its own centroid
        Assert.Equal(0.0, result.Inertia, precision: 9);
    }

    // ── 8. Best-of-n restarts is returned ────────────────────────────────────

    [Fact]
    public void Fit_ReturnsLowestInertiaAcrossInits()
    {
        // More restarts can only equal or improve inertia — never make it worse.
        double[][] x = ThreeBlobMatrix();

        var r1  = KMeansClusterer.Fit(x, 3, nInit:  1);
        var r10 = KMeansClusterer.Fit(x, 3, nInit: 10);

        Assert.True(r10.Inertia <= r1.Inertia,
            $"nInit=10 inertia ({r10.Inertia:F6}) must be ≤ nInit=1 inertia ({r1.Inertia:F6}).");
    }

    // ── 9. No NaN or infinity in centroid or inertia ──────────────────────────

    [Fact]
    public void Fit_NeverProducesNaNCentroid()
    {
        // All-zero input: canonical sort is a no-op; all distances are 0.
        double[][] x = new double[6][];
        for (int i = 0; i < 6; i++) x[i] = [0.0, 0.0, 0.0];

        var result = KMeansClusterer.Fit(x, k: 2);

        Assert.False(double.IsNaN(result.Inertia),      "Inertia is NaN");
        Assert.False(double.IsInfinity(result.Inertia), "Inertia is Infinite");

        foreach (var centroid in result.Centroids)
        foreach (double v in centroid)
        {
            Assert.False(double.IsNaN(v),      "Centroid contains NaN");
            Assert.False(double.IsInfinity(v), "Centroid contains Infinity");
        }
    }

    // ── 10. Fit does not mutate caller's array ────────────────────────────────

    [Fact]
    public void Fit_DoesNotMutateInput()
    {
        double[][] x =
        [
            [3.0, 1.0],
            [1.0, 3.0],
            [5.0, 2.0],
            [2.0, 5.0],
        ];

        // Deep-copy to compare afterward
        double[][] snapshot = x.Select(r => (double[])r.Clone()).ToArray();

        KMeansClusterer.Fit(x, 2);

        for (int i = 0; i < x.Length; i++)
            Assert.Equal(snapshot[i], x[i]);
    }
}
