using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — K selection via silhouette score
//
// Algorithm summary:
//   SelectK sweeps k = MinK..min(MaxK, n-1).
//   For each k it calls KMeansClusterer.Fit and computes MeanSilhouette.
//   Any k whose result contains a cluster with fewer than MinClusterMembers
//   members OR below MinClusterShare of the cohort is rejected (reason stored).
//   Among accepted k the one with the highest MeanSilhouette is returned;
//   ties are broken in favour of the smallest k (sweep is ascending).
//   If no k is accepted, K=null and Trace carries reasons for every tried k.
//
// MeanSilhouette:
//   s(i) = (b(i) - a(i)) / max(a(i), b(i))
//   a(i) = mean Euclidean distance from i to other points in the same cluster.
//   b(i) = minimum over other clusters of mean Euclidean distance from i to
//          that cluster's points.
//   A point in a singleton cluster contributes s=0.
//   The mean is over all n points.
//
// Determinism guarantees:
//   - Sweep order is ascending (k=MinK first) which makes first-encounter
//     the tie-breaking rule for equal silhouettes.
//   - MeanSilhouette is computed in a deterministic row-index order.
//   - No Dictionary/HashSet enumeration order is used in the hot path.
//
// Validation for MeanSilhouette:
//   - If x is null/empty or labels.Length != x.Length → ArgumentException.
//   - If n == 0 returns 0.0.
//   - If all points are in a single cluster (no b(i) exists) every s(i) = 0
//     → returns 0.0.
//
// Degenerate cohort (Fit returns fewer distinct labels than k):
//   The guard counts actual members per distinct label.  A label that no row
//   carries has count 0 < MinClusterMembers → rejected with reason
//   "empty cluster (k-means collapsed)".  The same code path that checks
//   MinClusterMembers also catches it; no special branch needed.
//
// Sweep upper bound:
//   min(MaxK, n-1) — matches the brief. KMeansClusterer.Fit throws on k>n;
//   k==n is accepted by Fit but would typically produce n singleton clusters
//   which all fail the guard anyway, so bounding at n-1 is safe and avoids
//   the degenerate n-cluster case. When n < MinK no k is tried.
// ──────────────────────────────────────────────────────────────────────────────

public static class SilhouetteSelector
{
    public const int    MinK             = 3;
    public const int    MaxK             = 8;
    public const int    MinClusterMembers = 3;
    public const double MinClusterShare  = 0.03;

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Computes the mean silhouette score for the partition defined by
    /// <paramref name="labels"/> over the row matrix <paramref name="x"/>.
    /// Uses Euclidean (not squared) distances.
    /// A point in a cluster of size 1 contributes s=0.
    /// Returns 0.0 for an empty input.
    /// </summary>
    /// <exception cref="ArgumentNullException">x or labels is null.</exception>
    /// <exception cref="ArgumentException">
    /// x is empty, ragged, or labels.Length != x.Length.
    /// </exception>
    public static double MeanSilhouette(double[][] x, int[] labels)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(labels);

        int n = x.Length;
        if (n == 0) return 0.0;

        if (labels.Length != n)
            throw new ArgumentException(
                $"labels.Length ({labels.Length}) must equal x.Length ({n}).", nameof(labels));

        int d = x[0]?.Length
            ?? throw new ArgumentException("x must not contain null rows.", nameof(x));

        for (int i = 1; i < n; i++)
        {
            if (x[i] is null)
                throw new ArgumentException($"x row {i} is null.", nameof(x));
            if (x[i].Length != d)
                throw new ArgumentException(
                    $"x is ragged: row 0 has {d} cols but row {i} has {x[i].Length}.", nameof(x));
        }

        // Collect unique cluster labels in ascending order (deterministic).
        int maxLabel = 0;
        for (int i = 0; i < n; i++)
            if (labels[i] > maxLabel) maxLabel = labels[i];

        int numClusters = maxLabel + 1; // labels are 0-based from KMeansClusterer

        // Count members per cluster.
        int[] sizes = new int[numClusters];
        for (int i = 0; i < n; i++) sizes[labels[i]]++;

        // Compute silhouette for each point.
        double total = 0.0;

        for (int i = 0; i < n; i++)
        {
            int ci = labels[i];

            // Singleton → contributes 0.
            if (sizes[ci] <= 1)
                continue;

            // a(i): mean intra-cluster distance (Euclidean).
            double sumA = 0.0;
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue;
                if (labels[j] != ci) continue;
                sumA += EuclidDist(x[i], x[j], d);
            }
            double a = sumA / (sizes[ci] - 1);

            // b(i): minimum mean distance to any other cluster.
            double b = double.PositiveInfinity;

            for (int c = 0; c < numClusters; c++)
            {
                if (c == ci) continue;
                if (sizes[c] == 0) continue;

                double sumB = 0.0;
                for (int j = 0; j < n; j++)
                {
                    if (labels[j] != c) continue;
                    sumB += EuclidDist(x[i], x[j], d);
                }
                double mean = sumB / sizes[c];
                if (mean < b) b = mean;
            }

            // If no other cluster exists (single-cluster partition), s(i) = 0.
            if (double.IsPositiveInfinity(b))
                continue;

            double ab = a > b ? a : b; // max(a, b)
            if (ab == 0.0) continue;   // guard against division by zero

            total += (b - a) / ab;
        }

        return total / n;
    }

    /// <summary>
    /// Selects the best k in [MinK, min(MaxK, n-1)] using the silhouette score.
    /// Returns <c>K=null</c> when no valid k exists (cohort too small or all k
    /// produce degenerate clusters).  <c>Trace</c> always contains one entry
    /// per tried k, in ascending k order.
    /// </summary>
    public static KSelection SelectK(double[][] x)
    {
        ArgumentNullException.ThrowIfNull(x);

        int n = x.Length;
        int kMax = Math.Min(MaxK, n - 1);

        List<KCandidate> trace = [];

        for (int k = MinK; k <= kMax; k++)
        {
            ClusterAssignment ca = KMeansClusterer.Fit(x, k);

            // Count members per label (labels are 0-based; count up to k).
            // Fit may return fewer than k distinct labels (degenerate cohort).
            int[] sizes = new int[k];
            for (int i = 0; i < n; i++) sizes[ca.Labels[i]]++;

            // Guard: reject if any cluster (including empty ones) is degenerate.
            string? reason = CheckGuard(sizes, k, n);

            // null, not 0.0: a k the guard rejected was never scored, and
            // MeanSilhouette can legitimately return 0.0 for a single-cluster
            // partition, so 0.0 would be indistinguishable from a real result.
            double? silhouette = reason is null
                ? MeanSilhouette(x, ca.Labels)
                : null;

            trace.Add(new KCandidate(k, silhouette, reason));
        }

        IReadOnlyList<KCandidate> readonlyTrace = trace.AsReadOnly();
        int? bestK = ChooseBestK(readonlyTrace);
        double? returnedSilhouette = bestK.HasValue
            ? readonlyTrace.First(c => c.K == bestK.Value).Silhouette
            : null;
        return new KSelection(bestK, returnedSilhouette, readonlyTrace);
    }

    /// <summary>
    /// Picks the accepted candidate with the highest silhouette; smallest k on a tie.
    /// Candidates with a non-null <c>RejectionReason</c> are ignored.
    /// Returns <c>null</c> when no accepted candidate exists.
    /// Visible to the test assembly (compiled via &lt;Compile Include&gt;).
    /// </summary>
    internal static int? ChooseBestK(IReadOnlyList<KCandidate> trace)
    {
        int?   bestK         = null;
        double bestSilhouette = double.NegativeInfinity;

        // Ascending iteration: on exact tie the first (smaller) k is already
        // stored, so strict > correctly keeps the smaller k.
        foreach (KCandidate c in trace)
        {
            if (c.RejectionReason is not null) continue;
            // An accepted candidate always carries a score; the pattern keeps the
            // comparison honest rather than letting a null compare as 0.
            if (c.Silhouette is { } score && score > bestSilhouette)
            {
                bestSilhouette = score;
                bestK          = c.K;
            }
        }

        return bestK;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns a rejection reason string if any cluster fails the guard, null otherwise.
    /// Clusters with zero members are reported as "empty cluster (k-means collapsed)".
    /// </summary>
    private static string? CheckGuard(int[] sizes, int k, int n)
    {
        for (int c = 0; c < k; c++)
        {
            int sz = sizes[c];

            if (sz == 0)
                return $"k={k}: cluster {c} is empty (k-means collapsed to fewer than k clusters)";

            if (sz < MinClusterMembers)
                return $"k={k}: cluster {c} has {sz} member(s) < MinClusterMembers={MinClusterMembers}";

            double share = (double)sz / n;
            if (share < MinClusterShare)
                return $"k={k}: cluster {c} has share {share:P1} < MinClusterShare={MinClusterShare:P0}";
        }
        return null;
    }

    /// <summary>Euclidean (L2) distance between two equal-length vectors.</summary>
    private static double EuclidDist(double[] a, double[] b, int d)
    {
        double sum = 0.0;
        for (int j = 0; j < d; j++)
        {
            double diff = a[j] - b[j];
            sum += diff * diff;
        }
        return Math.Sqrt(sum);
    }
}
