using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for KMeansClusterer (Task 4).
//
// Determinism is the central invariant.  Three sources are covered:
//   (a) seed — Fit_SameInput_ProducesIdenticalPartitionAcrossRuns
//   (b) row order — Fit_IsInvariantToRowOrder
//   (c) tie-breaks — Fit_TiedAssignment_GoesToLowestCentroidIndex (direct),
//                    Fit_EmptyClusterDuringIteration_IsReseededDeterministically
//
// Row-order invariance (Fit_IsInvariantToRowOrder):
//   Because KMeansClusterer.cs is compiled INTO the test assembly via
//   <Compile Include>, AssignLabels and ComputeCentroids are `internal static`
//   and callable directly from these tests with no InternalsVisibleTo.
//
//   The row-order test checks BIT-IDENTICAL inertia and centroids (not
//   approximate), because the canonical sort pins the floating-point summation
//   order.  TwoBlobMatrix uses clean integer-ish values that happen to be order-
//   independent; RowOrderBlobs() uses decimal fractions not exactly
//   representable in IEEE 754 (1/3, 1/7, …) so that summation order affects
//   the last bits.  Without the canonical sort those bits diverge; with it, both
//   runs compute in the same order and are bit-identical.
//
// Partition comparison helper (CanonicalizeLabels):
//   Two label arrays describe the same partition iff, for every pair of rows
//   (i, j), they are co-clustered in both results.  Canonicalisation relabels
//   clusters by first-encounter order and then compares element-wise.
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
        var map    = new Dictionary<int, int>();
        var result = new int[labels.Length];
        int next   = 0;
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
    /// Given <paramref name="labels"/> from a Fit call on shuffled rows,
    /// returns the labels in original row order.
    /// <c>perm[j]</c> is the original row that occupies position j in the
    /// shuffled array, so <c>result[i] = labels[inv[i]]</c> where inv is
    /// the inverse permutation.
    /// </summary>
    private static int[] ApplyInversePerm(int[] labels, int[] perm)
    {
        int n        = labels.Length;
        int[] inv    = new int[n];
        int[] result = new int[n];
        for (int j = 0; j < n; j++) inv[perm[j]] = j;
        for (int i = 0; i < n; i++) result[i]    = labels[inv[i]];
        return result;
    }

    // ── Test data builders ────────────────────────────────────────────────────

    /// <summary>
    /// Two well-separated 2-D clusters of 5 points each.
    ///   Blob A: near (0, 0)     — indices 0–4
    ///   Blob B: near (100, 100) — indices 5–9
    /// </summary>
    private static double[][] TwoBlobMatrix() =>
    [
        [0.0,   0.0 ], [0.1,  0.0 ], [0.0,  0.1 ], [0.1, 0.1 ], [0.05, 0.05],
        [100.0, 100.0], [100.1, 100.0], [100.0, 100.1], [100.1, 100.1], [100.05, 100.05],
    ];

    /// <summary>
    /// Six 2-D points in two blobs using decimal fractions not exactly
    /// representable in IEEE 754 (1/3, 1/7, …) so that summation order affects
    /// the last floating-point bits of centroid means.
    ///   Blob A: 3 points near origin
    ///   Blob B: 3 points near (100, 200)
    /// </summary>
    private static double[][] RowOrderBlobs() =>
    [
        [1.0/3.0,   2.0/7.0 ], [5.0/11.0, 7.0/13.0 ], [3.0/17.0, 11.0/19.0],
        [100.0 + 1.0/3.0, 200.0 + 2.0/7.0],
        [100.0 + 5.0/11.0, 200.0 + 7.0/13.0],
        [100.0 + 3.0/17.0, 200.0 + 11.0/19.0],
    ];

    /// <summary>
    /// 20 natural 1-D clusters of 5 points each, spaced 10 apart (100 points
    /// total).  With k=4, some k-means++ initialisations merge sub-groups
    /// differently, producing genuinely distinct local optima.  Seeds 42+0..4
    /// converge to inertia ≈ 21 252; seed 42+5 converges to ≈ 20 002.
    /// </summary>
    private static double[][] BuildChain20()
    {
        var rows = new List<double[]>();
        for (int g = 0; g < 20; g++)
        for (int i = 0; i < 5; i++)
            rows.Add([g * 10.0 + i * 0.1]);
        return rows.ToArray();
    }

    // ── 1. Bit-for-bit reproducibility ───────────────────────────────────────

    [Fact]
    public void Fit_SameInput_ProducesIdenticalPartitionAcrossRuns()
    {
        double[][] x = TwoBlobMatrix();

        var r1 = KMeansClusterer.Fit(x, 2);
        var r2 = KMeansClusterer.Fit(x, 2);

        Assert.Equal(r1.Labels,  r2.Labels);
        Assert.Equal(r1.Inertia, r2.Inertia);  // exact (no precision) — bitwise

        Assert.Equal(r1.Centroids.Length, r2.Centroids.Length);
        for (int c = 0; c < r1.Centroids.Length; c++)
            Assert.Equal(r1.Centroids[c], r2.Centroids[c]);
    }

    // ── 2. Row-order invariance ───────────────────────────────────────────────
    //
    // The canonical sort's real guarantee is BIT-IDENTITY of the numerical
    // result — it pins the floating-point summation order.  The exact inertia
    // and centroid assertions below would fail for an implementation that
    // removed BuildCanonicalOrder and ran on the caller's row order directly,
    // because the centroid means would then accumulate in different orders and
    // the last bits would diverge.  Approximate comparison (with a precision
    // parameter) would mask that divergence.

    [Fact]
    public void Fit_IsInvariantToRowOrder()
    {
        // Fixed permutation — not Random, so the test itself is deterministic.
        // Applied to 6 rows.
        int[] perm = [4, 1, 3, 0, 5, 2];

        double[][] original = RowOrderBlobs();

        // Build shuffled copy (does NOT mutate original)
        double[][] shuffled = new double[original.Length][];
        for (int j = 0; j < perm.Length; j++)
            shuffled[j] = original[perm[j]];

        var r1 = KMeansClusterer.Fit(original, 2);
        var r2 = KMeansClusterer.Fit(shuffled, 2);

        // Map r2.Labels back to original row order.
        int[] r2InOriginalOrder = ApplyInversePerm(r2.Labels, perm);

        // Partition check: same co-clustering regardless of cluster-id numbering.
        Assert.Equal(CanonicalizeLabels(r1.Labels), CanonicalizeLabels(r2InOriginalOrder));

        // Bit-identity: canonical sort makes both runs compute in the same order.
        // A broken implementation (sort removed) would produce different last bits
        // for the irrational-valued RowOrderBlobs centroids and inertia.
        Assert.Equal(r1.Inertia, r2.Inertia);  // exact — no precision parameter

        Assert.Equal(r1.Centroids.Length, r2.Centroids.Length);
        for (int c = 0; c < r1.Centroids.Length; c++)
            Assert.Equal(r1.Centroids[c], r2.Centroids[c]);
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

    // ── 5. Empty-cluster reseed ───────────────────────────────────────────────
    //
    // This replaces a test that asserted only r1.Labels == r2.Labels and
    // r1.Inertia == r2.Inertia for two calls of a pure, fixed-seed static over
    // the same array. That cannot fail: it proved the function is pure, which the
    // seed already guarantees and Fit_SameInput_ProducesIdenticalPartitionAcrossRuns
    // already covers. Its comment described a mechanism ("the outlier at (100, 0)
    // has a genuinely non-zero dists2") that the assertions never observed, so the
    // reseed branch of ComputeCentroids — the furthest-point choice, the
    // lowest-canonical-index tie-break and the duplicate-reseed prevention — had
    // no coverage anywhere. Verified by breaking all three at once: every one of
    // the 1746 tests still passed.
    //
    // That path is not exotic. It is reached by the degenerate cohorts this
    // project treats as the ordinary 2025-2026 reading, where k exceeds the number
    // of natural groups.
    //
    // ComputeCentroids is called directly rather than through Fit, because only a
    // forced label assignment makes a cluster reliably empty; driving it through
    // K-Means++ would leave the test hoping the branch is reached, which is the
    // defect being corrected.

    [Fact]
    public void ComputeCentroids_EmptyCluster_ReseedsToTheFurthestPointWithoutDuplicating()
    {
        double[][] xs = [[0.0, 0.0], [1.0, 0.0], [2.0, 0.0], [3.0, 0.0]];

        // Every point in cluster 0; clusters 1 and 2 are empty and must be reseeded.
        int[] labels = [0, 0, 0, 0];

        // Deliberately tied at the maximum on indices 1 and 2, so the tie-break is
        // observed and not merely assumed.
        double[] dists2 = [1.0, 5.0, 5.0, 2.0];

        double[][] centroids =
            KMeansClusterer.ComputeCentroids(xs, labels, dists2, n: 4, k: 3, d: 2);

        // Cluster 0 is the mean of all four points.
        Assert.Equal(1.5, centroids[0][0], precision: 12);
        Assert.Equal(0.0, centroids[0][1], precision: 12);

        // Cluster 1 takes the furthest point. Indices 1 and 2 tie at 5.0, and the
        // forward scan with a strict > keeps the lower canonical index.
        Assert.Equal(1.0, centroids[1][0], precision: 12);

        // Cluster 2 must NOT take the same point again: index 1's dists2 was zeroed
        // after being chosen, so the next maximum is index 2. Without that, two
        // clusters would start from one point and one of them would stay empty for
        // every remaining iteration.
        Assert.Equal(2.0, centroids[2][0], precision: 12);

        // The chosen points are copies, not aliases: a later iteration mutates
        // centroids in place and must not write through into the data.
        Assert.NotSame(xs[1], centroids[1]);
        Assert.NotSame(xs[2], centroids[2]);
    }

    [Fact]
    public void ComputeCentroids_EmptyClustersWithAllDistancesZero_ShareOnePoint()
    {
        // The limit of the duplicate prevention, pinned so nobody trusts the
        // guarantee further than it goes. Zeroing dists2[furthest] cannot separate
        // two empty clusters when every entry is ALREADY zero — the converged case,
        // where each point sits exactly on its centroid. Both then reseed to index 0.
        //
        // The consequence is contained and already documented one level up: Fit's
        // own summary warns that Labels.Distinct().Count() may be under k on a
        // degenerate cohort. Two identical centroids simply mean one of them keeps
        // losing every assignment tie to the lower index and stays empty. Left as
        // is on purpose: changing reseed semantics is riskier than an outcome the
        // public contract already covers.
        double[][] xs = [[0.0], [1.0], [2.0]];
        int[] labels = [0, 0, 0];
        double[] dists2 = [0.0, 0.0, 0.0];

        double[][] centroids =
            KMeansClusterer.ComputeCentroids(xs, labels, dists2, n: 3, k: 3, d: 1);

        Assert.Equal(1.0, centroids[0][0], precision: 12);   // mean of 0, 1, 2
        Assert.Equal(0.0, centroids[1][0], precision: 12);   // index 0, all tied at 0
        Assert.Equal(0.0, centroids[2][0], precision: 12);   // index 0 again

        // Distinct arrays even though the values coincide, so a later in-place
        // update of one centroid cannot silently move the other.
        Assert.NotSame(centroids[1], centroids[2]);
    }

    [Fact]
    public void Fit_MoreClustersThanNaturalGroups_ConvergesWithoutNaN()
    {
        // The end-to-end reading of the same path: k = 4 over two tight groups and a
        // far outlier forces at least one empty cluster during iteration. Asserted on
        // the output's finiteness and shape rather than on run-to-run equality, which
        // the seed already guarantees and which proves nothing about the reseed.
        double[][] x =
        [
            [0.0, 0.0], [0.5, 0.0], [0.0, 0.5], [0.5, 0.5], [0.25, 0.25],  // near (0,0)
            [5.0, 0.0], [5.5, 0.0], [5.0, 0.5], [5.5, 0.5], [5.25, 0.25],  // near (5,0)
            [100.0, 0.0],                                                   // far outlier
        ];

        var result = KMeansClusterer.Fit(x, k: 4);

        Assert.Equal(4, result.Centroids.Length);
        Assert.All(result.Centroids, centroid =>
            Assert.All(centroid, value => Assert.True(double.IsFinite(value))));
        Assert.True(double.IsFinite(result.Inertia));
        Assert.All(result.Labels, label => Assert.InRange(label, 0, 3));

        // The outlier is 100 units from everything else, so any partition that does
        // not isolate it carries an inertia above 1000. This is what makes the test
        // sensitive to a reseed that picks an arbitrary point instead of the
        // furthest one.
        Assert.True(result.Inertia < 100.0,
            $"inertia {result.Inertia:R} suggests the outlier was not isolated");
    }

    // ── 6. Tie-breaking goes to the lowest centroid index — direct test ───────
    //
    // Because KMeansClusterer.cs is compiled into the test assembly, the
    // internal AssignLabels method is directly callable.  This test bypasses
    // k-means convergence entirely and asserts the tie-break property at the
    // source: when two centroids are equidistant from a point, the assignment
    // must go to the LOWER centroid index (strict < in the inner loop, not <=).

    [Fact]
    public void Fit_TiedAssignment_GoesToLowestCentroidIndex()
    {
        // centroid 0 at (-5, 0), centroid 1 at (5, 0).
        // Point (0, 0) has d² = 25 to both centroids — an exact tie.
        var centroids = new double[][] { [-5.0, 0.0], [5.0, 0.0] };
        var xs        = new double[][] { [0.0,  0.0] };  // 1 point
        var labels    = new int[1];
        var dists2    = new double[1];

        KMeansClusterer.AssignLabels(xs, centroids, labels, dists2, n: 1, k: 2, d: 2);

        // Must go to centroid 0 (lower index).  A wrong implementation using
        // '<=' (update on equality) would give labels[0] = 1.
        Assert.Equal(0, labels[0]);

        // Distance must be exact: 5² + 0² = 25.
        Assert.Equal(25.0, dists2[0]);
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
    //
    // BuildChain20 produces 20 natural 1-D clusters of 5 points each; k = 4
    // must merge them.  Seeds 42+0..4 converge to inertia ≈ 21 252 (a local
    // optimum); seed 42+5 converges to ≈ 20 002 (the global optimum for this
    // seeding).  Therefore:
    //   • The nInit sequence must be monotonically non-increasing — a "keep
    //     last restart" implementation would violate monotonicity if any
    //     subsequent restart is worse than the best found so far.
    //   • Fit(nInit=10) must be strictly lower than Fit(nInit=1) — a "keep
    //     first restart always" implementation would return 21 252 for all
    //     nInit values, failing this strict inequality.

    [Fact]
    public void Fit_ReturnsLowestInertiaAcrossInits()
    {
        double[][] x = BuildChain20();
        const int k  = 4;

        double[] inertias = new double[11]; // indices 1..10
        for (int n = 1; n <= 10; n++)
            inertias[n] = KMeansClusterer.Fit(x, k, nInit: n).Inertia;

        // 1. Monotonically non-increasing — selecting the minimum across
        //    restarts 0..i-1 can never produce a result worse than 0..i-2.
        for (int n = 2; n <= 10; n++)
            Assert.True(inertias[n] <= inertias[n - 1],
                $"Inertia increased at nInit={n}: {inertias[n - 1]:F3} → {inertias[n]:F3}");

        // 2. Strict decrease somewhere — seed 42+5 finds a better optimum than
        //    seed 42+0.  A "keep first" implementation returns seed 42+0's
        //    result for all nInit, so inertias[10] == inertias[1] and this fails.
        Assert.True(inertias[10] < inertias[1],
            $"Expected Fit(nInit=10) = {inertias[10]:F3} < Fit(nInit=1) = {inertias[1]:F3}");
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

        double[][] snapshot = x.Select(r => (double[])r.Clone()).ToArray();

        KMeansClusterer.Fit(x, 2);

        for (int i = 0; i < x.Length; i++)
            Assert.Equal(snapshot[i], x[i]);
    }

    // ── 11. nInit ≤ 0 throws ArgumentException ───────────────────────────────

    [Fact]
    public void Fit_NInitZero_ThrowsArgumentException()
    {
        double[][] x = [[1.0], [2.0], [3.0]];
        Assert.Throws<ArgumentException>(() => KMeansClusterer.Fit(x, 2, nInit: 0));
        Assert.Throws<ArgumentException>(() => KMeansClusterer.Fit(x, 2, nInit: -1));
    }
}
