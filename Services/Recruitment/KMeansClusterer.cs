using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — Deterministic K-Means++ clusterer
//
// Determinism is maintained through three independent mechanisms:
//
//   1. Seed
//      A fixed seed (Seed = 42) makes the full set of nInit restarts
//      reproducible across app reloads.  Each restart uses
//      new Random(Seed + restartIndex), so the restarts differ from each other
//      while remaining reproducible as a set.
//
//   2. Row order
//      The API does not guarantee a stable delivery order, so a canonical sort
//      is applied to a COPY of the input rows before any computation.  Rows are
//      ordered lexicographically element-by-element; ties are broken by the
//      original row index (a total order — no two distinct rows are
//      incomparable).  Labels produced in canonical order are re-mapped to the
//      caller's original order before the result is returned.
//
//   3. Tie-breaking
//      Assignment:          equidistant points go to the lowest centroid index
//                           (strict less-than in the inner loop preserves the
//                            current best, so the first centroid wins on ties).
//      Empty-cluster reseed: the furthest point from its current centroid is
//                            chosen.  Forward iteration with strict greater-than
//                            update guarantees the LOWEST canonical row index
//                            wins among equidistant points.
//
// Convergence criterion (tol):
//   Squared Frobenius norm of the centroid shift matrix — the same quantity
//   scikit-learn computes internally (np.sum((centers_old - centers)**2)).
//   Convergence is declared when this value is ≤ tol.
//
// Input validation:
//   Consistent with StandardScaler.ResolveIndices: invalid arguments throw
//   ArgumentException (or ArgumentNullException).
//     - x null → ArgumentNullException
//     - x empty → ArgumentException
//     - ragged x → ArgumentException
//     - k < 1 or k > n → ArgumentException
// ──────────────────────────────────────────────────────────────────────────────

public static class KMeansClusterer
{
    /// <summary>Shared reproducibility seed; each restart offsets by its index.</summary>
    public const int Seed = 42;

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Clusters <paramref name="x"/> into <paramref name="k"/> groups using
    /// K-Means++ initialisation.  Returns the restart with the lowest inertia
    /// (first on tie).
    /// </summary>
    /// <param name="x">Pre-standardised feature matrix; must not be ragged.
    /// The array and its rows are never mutated.</param>
    /// <param name="k">Number of clusters; must be in [1, x.Length].</param>
    /// <param name="nInit">Number of independent restarts (default 10).</param>
    /// <param name="maxIter">Maximum iterations per restart (default 300).</param>
    /// <param name="tol">Convergence threshold on the squared Frobenius norm
    /// of the centroid shift (default 1e-6; matches scikit-learn's criterion).</param>
    public static ClusterAssignment Fit(
        double[][] x,
        int        k,
        int        nInit   = 10,
        int        maxIter = 300,
        double     tol     = 1e-6)
    {
        // ── Validation ────────────────────────────────────────────────────────
        ArgumentNullException.ThrowIfNull(x);
        if (x.Length == 0)
            throw new ArgumentException("x must not be empty.", nameof(x));

        int n = x.Length;
        int d = x[0].Length;

        for (int i = 1; i < n; i++)
            if (x[i].Length != d)
                throw new ArgumentException(
                    $"x is ragged: row 0 has {d} columns but row {i} has {x[i].Length}.",
                    nameof(x));

        if (k < 1 || k > n)
            throw new ArgumentException(
                $"k must be in [1, {n}] but was {k}.", nameof(k));

        // ── Canonical sort (copy — never mutate caller's array) ───────────────
        int[] canonOrder = BuildCanonicalOrder(x, n, d);

        double[][] xs = new double[n][];
        for (int i = 0; i < n; i++)
            xs[i] = x[canonOrder[i]];

        // ── nInit restarts; keep the first minimum ────────────────────────────
        ClusterAssignment? best = null;

        for (int restart = 0; restart < nInit; restart++)
        {
            var rng       = new Random(Seed + restart);
            var candidate = RunOnce(xs, k, rng, maxIter, tol, n, d);

            if (best is null || candidate.Inertia < best.Inertia)
                best = candidate;
        }

        // ── Re-map labels from canonical → caller order ───────────────────────
        int[] callerLabels = new int[n];
        for (int i = 0; i < n; i++)
            callerLabels[canonOrder[i]] = best!.Labels[i];

        return new ClusterAssignment(callerLabels, best!.Centroids, best.Inertia);
    }

    // ── Canonical sort ────────────────────────────────────────────────────────

    /// <summary>
    /// Returns an index permutation that sorts rows of <paramref name="x"/>
    /// into lexicographic order.  Ties among equal rows are broken by original
    /// row index, making the order a strict total order.
    /// </summary>
    private static int[] BuildCanonicalOrder(double[][] x, int n, int d)
    {
        int[] order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;

        Array.Sort(order, (a, b) =>
        {
            double[] ra = x[a], rb = x[b];
            for (int j = 0; j < d; j++)
            {
                int cmp = ra[j].CompareTo(rb[j]);
                if (cmp != 0) return cmp;
            }
            // Final tie-break: original index — ensures total order.
            return a.CompareTo(b);
        });

        return order;
    }

    // ── Single restart ────────────────────────────────────────────────────────

    private static ClusterAssignment RunOnce(
        double[][] xs,
        int        k,
        Random     rng,
        int        maxIter,
        double     tol,
        int        n,
        int        d)
    {
        double[][] centroids = InitKMeansPlusPlus(xs, k, rng, n, d);

        int[]    labels = new int[n];
        double[] dists2 = new double[n]; // squared distances to assigned centroid

        for (int iter = 0; iter < maxIter; iter++)
        {
            AssignLabels(xs, centroids, labels, dists2, n, k, d);

            double[][] newCentroids = ComputeCentroids(xs, labels, dists2, n, k, d);

            // Convergence: squared Frobenius norm of centroid shift ≤ tol
            double shift = 0.0;
            for (int c = 0; c < k; c++)
            {
                for (int j = 0; j < d; j++)
                {
                    double diff = newCentroids[c][j] - centroids[c][j];
                    shift += diff * diff;
                }
            }

            centroids = newCentroids;

            if (shift <= tol) break;
        }

        // Final assignment with converged centroids
        AssignLabels(xs, centroids, labels, dists2, n, k, d);

        double inertia = 0.0;
        foreach (double d2 in dists2) inertia += d2;

        return new ClusterAssignment(labels, centroids, inertia);
    }

    // ── K-Means++ initialisation ──────────────────────────────────────────────

    /// <summary>
    /// Selects <paramref name="k"/> initial centroids from the canonically
    /// sorted <paramref name="xs"/> using the k-means++ algorithm.
    /// Each subsequent centre is drawn proportionally to the squared distance
    /// from the nearest already-chosen centre.  When all distances are zero
    /// (all points already on a centre) a uniform random choice is made.
    /// </summary>
    private static double[][] InitKMeansPlusPlus(
        double[][] xs,
        int        k,
        Random     rng,
        int        n,
        int        d)
    {
        double[][] centers = new double[k][];

        // First centre: uniform random
        centers[0] = (double[])xs[rng.Next(n)].Clone();

        double[] minDist2 = new double[n];

        for (int c = 1; c < k; c++)
        {
            // Squared distance from each point to the nearest existing centre
            double total = 0.0;
            for (int i = 0; i < n; i++)
            {
                double best = double.PositiveInfinity;
                for (int cc = 0; cc < c; cc++)
                {
                    double d2 = Dist2(xs[i], centers[cc], d);
                    if (d2 < best) best = d2;
                }
                minDist2[i] = best;
                total += best;
            }

            // Sample next centre proportional to d²; fall back to uniform when total=0.
            int chosen;
            if (total == 0.0)
            {
                chosen = rng.Next(n);
            }
            else
            {
                double threshold = rng.NextDouble() * total;
                chosen = n - 1; // safe fallback for floating-point overshoot
                double cumsum = 0.0;
                for (int i = 0; i < n; i++)
                {
                    cumsum += minDist2[i];
                    if (cumsum >= threshold)
                    {
                        chosen = i;
                        break;
                    }
                }
            }

            centers[c] = (double[])xs[chosen].Clone();
        }

        return centers;
    }

    // ── Assignment step ───────────────────────────────────────────────────────

    /// <summary>
    /// Assigns each point in <paramref name="xs"/> to its nearest centroid.
    /// Ties (equidistant points) go to the lowest centroid index — strict
    /// less-than in the inner loop achieves this by never updating on a tie.
    /// </summary>
    private static void AssignLabels(
        double[][] xs,
        double[][] centroids,
        int[]      labels,
        double[]   dists2,
        int        n,
        int        k,
        int        d)
    {
        for (int i = 0; i < n; i++)
        {
            int    bestLabel = 0;
            double bestDist  = Dist2(xs[i], centroids[0], d);

            for (int c = 1; c < k; c++)
            {
                double dist = Dist2(xs[i], centroids[c], d);
                // Strict less-than: ties are NOT updated → lower index wins.
                if (dist < bestDist)
                {
                    bestDist  = dist;
                    bestLabel = c;
                }
            }

            labels[i]  = bestLabel;
            dists2[i]  = bestDist;
        }
    }

    // ── Update step ───────────────────────────────────────────────────────────

    /// <summary>
    /// Computes new centroids as the mean of each cluster's points.
    /// An empty cluster is reseeded to the point with the highest squared
    /// distance from its assigned centroid; lowest canonical row index breaks
    /// ties (achieved by forward iteration with strict greater-than update).
    /// </summary>
    private static double[][] ComputeCentroids(
        double[][] xs,
        int[]      labels,
        double[]   dists2,
        int        n,
        int        k,
        int        d)
    {
        double[][] sums   = new double[k][];
        int[]      counts = new int[k];

        for (int c = 0; c < k; c++)
            sums[c] = new double[d];

        for (int i = 0; i < n; i++)
        {
            int c = labels[i];
            counts[c]++;
            double[] row = xs[i], sum = sums[c];
            for (int j = 0; j < d; j++)
                sum[j] += row[j];
        }

        double[][] newCentroids = new double[k][];

        for (int c = 0; c < k; c++)
        {
            if (counts[c] > 0)
            {
                double[] mean = new double[d];
                double inv = 1.0 / counts[c];
                double[] sum = sums[c];
                for (int j = 0; j < d; j++)
                    mean[j] = sum[j] * inv;
                newCentroids[c] = mean;
            }
            else
            {
                // Empty cluster: reseed to the point furthest from its centroid.
                // Forward iteration + strict > gives lowest canonical index on ties.
                int    furthest  = 0;
                double maxDist2  = dists2[0];
                for (int i = 1; i < n; i++)
                {
                    if (dists2[i] > maxDist2)
                    {
                        maxDist2 = dists2[i];
                        furthest = i;
                    }
                }
                newCentroids[c] = (double[])xs[furthest].Clone();
            }
        }

        return newCentroids;
    }

    // ── Euclidean helpers ─────────────────────────────────────────────────────

    /// <summary>Squared Euclidean distance between two equal-length vectors.</summary>
    private static double Dist2(double[] a, double[] b, int d)
    {
        double sum = 0.0;
        for (int j = 0; j < d; j++)
        {
            double diff = a[j] - b[j];
            sum += diff * diff;
        }
        return sum;
    }
}
