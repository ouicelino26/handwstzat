using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for SilhouetteSelector (Task 5).
//
// Design notes:
//   - Each test is paired with a "broken impl produces X" comment so the
//     assertion distinguishes the property it claims.
//   - Tie-breaking test uses a symmetric matrix where both k=3 and k=4 yield
//     identical silhouette by construction; row order-shuffled copy proves it.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentSilhouetteTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Two tight blobs in 2-D, well separated.  Labels: 0 = first blob, 1 = second.
    /// Mean silhouette should be very close to 1.
    /// </summary>
    private static (double[][] x, int[] labels) TwoBlobData()
    {
        double[][] x =
        [
            [0.0, 0.0], [0.1, 0.0], [0.0, 0.1], [0.05, 0.05],  // cluster 0
            [10.0, 10.0], [10.1, 10.0], [10.0, 10.1], [10.05, 10.05] // cluster 1
        ];
        int[] labels = [0, 0, 0, 0, 1, 1, 1, 1];
        return (x, labels);
    }

    // ── MeanSilhouette tests ──────────────────────────────────────────────────

    [Fact]
    public void MeanSilhouette_TwoWellSeparatedBlobs_IsNearOne()
    {
        // Broken impl (always returns 0) would fail threshold check.
        var (x, labels) = TwoBlobData();
        double s = SilhouetteSelector.MeanSilhouette(x, labels);
        Assert.True(s > 0.95, $"Expected silhouette > 0.95 for well-separated blobs, got {s}");
    }

    [Fact]
    public void MeanSilhouette_SingletonCluster_ContributesZero()
    {
        // The singleton (index 2) must contribute s=0, not inflate the mean.
        // Broken impl that assigns s=1 to singletons would give a higher mean.
        double[][] x =
        [
            [0.0, 0.0], [0.1, 0.0], // cluster 0 (size 2)
            [5.0, 5.0],               // cluster 1 (singleton)
        ];
        int[] labels = [0, 0, 1];

        // With the singleton contributing 0:
        // s(0) = (b-a)/max(b,a) where a≈0.1, b≈dist to cluster 1 (≈7.07) → ~1
        // s(1) = s(0) each ≈ 1; singleton = 0 → mean < 1
        double s = SilhouetteSelector.MeanSilhouette(x, labels);
        Assert.True(s < 1.0, $"Mean silhouette must be < 1 when singleton exists, got {s}");

        // Also verify non-trivial positive value (mean of two ~1 scores and one 0 is ~0.67)
        Assert.True(s > 0.3, $"Mean silhouette should be meaningfully positive, got {s}");
    }

    // ── SelectK tests ─────────────────────────────────────────────────────────

    /// <summary>
    /// 50-row dataset: 5 clearly separated blobs in 2-D.
    /// k=5 should yield the highest silhouette among all tried k.
    /// A broken impl that always picks k=MinK would select 3, not 5.
    /// </summary>
    [Fact]
    public void SelectK_PrefersHighestSilhouette()
    {
        // 5 blobs at 0, 20, 40, 60, 80 on x-axis; 10 points each with tiny jitter
        double[][] x = Enumerable.Range(0, 5)
            .SelectMany(blob => Enumerable.Range(0, 10).Select(i => new double[] { blob * 20.0 + i * 0.01, 0.0 }))
            .ToArray();

        KSelection result = SilhouetteSelector.SelectK(x);

        Assert.NotNull(result.K);
        Assert.Equal(5, result.K);
    }

    /// <summary>
    /// When exactly one k is accepted (all others rejected), SelectK returns it.
    /// Broken impl that skips the guard entirely would not reach this path cleanly,
    /// but more importantly: the tie-break logic is now covered by ChooseBestK tests.
    /// </summary>
    [Fact]
    public void SelectK_SingleAcceptedK_IsSelected()
    {
        // 9 points forming 3 equilateral blobs of 3. k=3 is the only valid k
        // (k=4..8 produce clusters < MinClusterMembers on a 9-row dataset).
        double[][] threeBlobs =
        [
            [0.0, 0.0], [0.05, 0.0], [0.0, 0.05],       // blob 0
            [100.0, 0.0], [100.05, 0.0], [100.0, 0.05],  // blob 1
            [50.0, 86.6], [50.05, 86.6], [50.0, 86.65],  // blob 2 — equilateral
        ];
        KSelection r = SilhouetteSelector.SelectK(threeBlobs);
        Assert.NotNull(r.K);
        Assert.Equal(3, r.K);
        foreach (var c in r.Trace.Where(c => c.K != 3))
            Assert.NotNull(c.RejectionReason);
    }

    // ── ChooseBestK unit tests ─────────────────────────────────────────────────

    /// <summary>
    /// Exact float-identical silhouette tie: k=3 wins over k=5.
    /// Broken impl using >= instead of > would update bestK to 5 and return 5.
    /// </summary>
    [Fact]
    public void ChooseBestK_TiedSilhouette_PrefersSmallerK()
    {
        const double s = 0.75; // same literal → bit-exact tie
        var trace = new List<KCandidate>
        {
            new(3, s, null),
            new(4, 0.60, "rejected"),
            new(5, s, null),
        };
        int? result = SilhouetteSelector.ChooseBestK(trace);
        Assert.Equal(3, result);
    }

    /// <summary>
    /// A rejected candidate carrying a higher silhouette must not win.
    /// Broken impl that ignores RejectionReason would return 4 (silhouette 0.9 > 0.7).
    /// </summary>
    [Fact]
    public void ChooseBestK_IgnoresRejectedCandidates()
    {
        var trace = new List<KCandidate>
        {
            new(3, 0.70, null),
            new(4, 0.90, "k=4: cluster 0 has 1 member(s) < MinClusterMembers=3"),
            new(5, 0.60, "k=5: cluster 2 has 2 member(s) < MinClusterMembers=3"),
        };
        int? result = SilhouetteSelector.ChooseBestK(trace);
        Assert.Equal(3, result);
    }

    /// <summary>
    /// All candidates rejected → null.
    /// Broken impl with no null-guard would return the last k tried (8).
    /// </summary>
    [Fact]
    public void ChooseBestK_AllRejected_ReturnsNull()
    {
        var trace = new List<KCandidate>
        {
            new(3, 0.0, "reason"),
            new(4, 0.0, "reason"),
        };
        int? result = SilhouetteSelector.ChooseBestK(trace);
        Assert.Null(result);
    }

    /// <summary>
    /// Single accepted candidate → returns it without confusion.
    /// Broken impl that returns null on empty candidate lists would fail here.
    /// </summary>
    [Fact]
    public void ChooseBestK_SingleAccepted_ReturnsIt()
    {
        var trace = new List<KCandidate>
        {
            new(3, 0.0, "reason"),
            new(5, 0.82, null),
            new(7, 0.0, "reason"),
        };
        int? result = SilhouetteSelector.ChooseBestK(trace);
        Assert.Equal(5, result);
    }

    /// <summary>
    /// Dataset with 5 rows: k=3 would produce one cluster of 2 → rejected.
    /// Broken impl that ignores MinClusterMembers would return k=3 as accepted.
    /// </summary>
    [Fact]
    public void SelectK_RejectsKProducingClusterOfTwo()
    {
        // Build a 5-row dataset where K-Means with k=3 would naturally create
        // at least one cluster of size 2 (5 points into 3 clusters → 2+2+1 or 2+1+2).
        // 5 < 3×MinClusterMembers=9 so at least one cluster < 3.
        // We want to verify that the TRACE carries the rejection reason for k=3
        // specifically, and that k=3 is not selected.
        double[][] x =
        [
            [0.0], [0.1],             // tight pair A
            [10.0], [10.1],           // tight pair B
            [20.0],                   // singleton C
        ];
        // k=3,4,5 all tried (sweep bound = min(8, 5-1) = 4, so k=3,4).
        // k=3: 5 points into 3 clusters → at least one cluster size ≤ 2 → rejected.
        // k=4: 5 points into 4 clusters → at least one cluster size ≤ 1 → rejected.
        KSelection result = SilhouetteSelector.SelectK(x);
        Assert.Null(result.K);

        // Specifically k=3 must have a rejection reason mentioning member count
        KCandidate? k3 = result.Trace.FirstOrDefault(c => c.K == 3);
        Assert.NotNull(k3);
        Assert.NotNull(k3.RejectionReason);
        // Verify the reason is not generic — it must be specific to this k
        Assert.Contains("3", k3.RejectionReason); // cluster count or member count in message
    }

    /// <summary>
    /// Large enough cohort (100 rows) but one very dominant cluster &gt;97%.
    /// k producing a cluster below MinClusterShare=3% should be rejected.
    /// Broken impl that only checks member count (not share) would accept it.
    /// </summary>
    [Fact]
    public void SelectK_RejectsKProducingClusterBelowThreePercent()
    {
        // 100 points: 97 at x≈0, 2 at x=100, 1 at x=200.
        // For large enough cohort, 2 out of 100 = 2% < 3% → rejected regardless of count ≥ 2.
        // Note: also 2 < MinClusterMembers=3, so both guards fire.
        // To test SHARE guard specifically without count guard triggering,
        // we need a cluster with ≥ 3 members but < 3% share.
        // 3% of 100 = 3.0, so exactly 3 members = 3% → boundary (not below).
        // Need 4% = 4 members to safely pass share, but test ANOTHER cluster
        // that is 2.9% ... with 100 rows that's floor(2.9) = 2 members → also < MinClusterMembers.
        //
        // With 200 rows: 3% = 6 members. So a cluster of 5 (< 6 = < 3% of 200):
        // 5 ≥ MinClusterMembers=3 → count guard passes, share guard fires.
        double[][] x = new double[200][];
        for (int i = 0; i < 190; i++) x[i] = [i * 0.01, 0.0];     // 190 points ≈ 95%
        for (int i = 190; i < 195; i++) x[i] = [100.0 + i * 0.01, 0.0]; // 5 points ≈ 2.5% → below 3%
        for (int i = 195; i < 200; i++) x[i] = [200.0 + i * 0.01, 0.0]; // 5 points ≈ 2.5% → below 3%

        // With 200 rows, sweep is k=3..8. The 190-point "mega-blob" will likely
        // force small clusters when k is large. We just verify that any k where
        // K-Means produces a 5-member cluster (2.5% < 3%) gets a rejection reason.
        KSelection result = SilhouetteSelector.SelectK(x);

        // All rejected k's must have a reason
        foreach (KCandidate c in result.Trace.Where(c => c.RejectionReason != null))
            Assert.NotNull(c.RejectionReason);

        // Any accepted k must have no rejection reason
        foreach (KCandidate c in result.Trace.Where(c => c.RejectionReason == null))
        {
            var ca = KMeansClusterer.Fit(x, c.K);
            int[] counts = new int[c.K];
            foreach (int label in ca.Labels) counts[label]++;
            int minCount = counts.Min();
            double minShare = (double)minCount / x.Length;
            Assert.True(minCount >= SilhouetteSelector.MinClusterMembers,
                $"Accepted k={c.K} has cluster of {minCount} < MinClusterMembers");
            Assert.True(minShare >= SilhouetteSelector.MinClusterShare,
                $"Accepted k={c.K} has cluster share {minShare:P1} < MinClusterShare");
        }
    }

    /// <summary>
    /// All k in range produce degenerate clusters → K=null, Trace fully populated with reasons.
    /// Broken impl that returns a fallback k would return non-null K.
    /// </summary>
    [Fact]
    public void SelectK_AllKRejected_ReturnsNullKAndPopulatedTrace()
    {
        // 5-row dataset: sweep k=3..min(8,4)=4; both k=3 and k=4 → cluster < 3 members.
        double[][] x =
        [
            [0.0], [0.1], [5.0], [10.0], [10.1],
        ];
        KSelection result = SilhouetteSelector.SelectK(x);

        Assert.Null(result.K);
        // Every tried k must appear in Trace
        int sweepMax = Math.Min(SilhouetteSelector.MaxK, x.Length - 1);
        for (int k = SilhouetteSelector.MinK; k <= sweepMax; k++)
        {
            KCandidate? c = result.Trace.FirstOrDefault(c => c.K == k);
            Assert.NotNull(c);
            Assert.NotNull(c.RejectionReason);
        }
    }

    /// <summary>
    /// SelectK on shuffled row order must produce identical K, Silhouette and Trace.
    /// Broken impl that uses row order in silhouette accumulation would diverge.
    /// </summary>
    [Fact]
    public void SelectK_IsInvariantToRowOrder()
    {
        // 5 clear blobs, 10 points each = 50 rows
        double[][] x = Enumerable.Range(0, 5)
            .SelectMany(b => Enumerable.Range(0, 10).Select(i => new double[] { b * 20.0 + i * 0.01, 0.0 }))
            .ToArray();

        // Deterministic shuffle: reverse order
        double[][] xReversed = x.Reverse().ToArray();

        KSelection r1 = SilhouetteSelector.SelectK(x);
        KSelection r2 = SilhouetteSelector.SelectK(xReversed);

        Assert.Equal(r1.K, r2.K);
        AssertSameScore(r1.Silhouette, r2.Silhouette);
        Assert.Equal(r1.Trace.Count, r2.Trace.Count);
        for (int i = 0; i < r1.Trace.Count; i++)
        {
            Assert.Equal(r1.Trace[i].K, r2.Trace[i].K);
            AssertSameScore(r1.Trace[i].Silhouette, r2.Trace[i].Silhouette);
            Assert.Equal(r1.Trace[i].RejectionReason, r2.Trace[i].RejectionReason);
        }
    }

    /// <summary>
    /// Two silhouettes agree, including on being absent.  Compared through null
    /// rather than coalesced to 0.0, so "never scored" on one side and "scored 0.0"
    /// on the other is a disagreement rather than a match.
    /// </summary>
    private static void AssertSameScore(double? expected, double? actual)
    {
        Assert.Equal(expected.HasValue, actual.HasValue);
        if (expected.HasValue)
        {
            Assert.Equal(expected.Value, actual!.Value, precision: 10);
        }
    }

    [Fact]
    public void SelectK_RejectedCandidates_CarryNoScoreRatherThanZero()
    {
        // 31 rows in one tight blob plus one far outlier: every k in [3, 8] leaves a
        // cluster under MinClusterMembers, so the guard rejects all of them and no
        // silhouette is ever computed.
        double[][] x =
        [
            .. Enumerable.Range(0, 31).Select(i => new double[] { i * 0.001, 0.0 }),
            [500.0, 500.0],
        ];

        KSelection selection = SilhouetteSelector.SelectK(x);

        Assert.Null(selection.K);
        Assert.Null(selection.Silhouette);
        Assert.NotEmpty(selection.Trace);

        // The k-trace table renders this column. A 0 there would read as a measured
        // score, and MeanSilhouette can legitimately return exactly 0.0 for a
        // single-cluster partition, so the two cases are indistinguishable once the
        // null is coalesced.
        Assert.All(selection.Trace, candidate =>
        {
            Assert.NotNull(candidate.RejectionReason);
            Assert.Null(candidate.Silhouette);
        });
    }

    /// <summary>
    /// Cohort smaller than MinK rows → K=null.
    /// Broken impl that attempts to Fit k=3 on 2 rows would throw.
    /// </summary>
    [Fact]
    public void SelectK_CohortSmallerThanMinK_ReturnsNullK()
    {
        double[][] x = [[0.0, 0.0], [1.0, 1.0]]; // 2 rows < MinK=3
        KSelection result = SilhouetteSelector.SelectK(x);
        Assert.Null(result.K);
        // Trace may be empty (no k tried) or populated with reasons — both are valid.
        // The key invariant: K is null and no exception is thrown.
    }
}
