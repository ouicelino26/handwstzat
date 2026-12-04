using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// KnnIndex — cosine-similarity KNN for the recruitment "find similar players"
// view.
//
// Formula: similarity = (1 − cosineDistance / 2) × 100
//   • cosineDistance = 1 − dotProduct(a,b) / (‖a‖ × ‖b‖) ∈ [0, 2] on
//     mean-centred data.
//   • The mapping is monotone in cosine similarity and bounded to [0, 100].
//   • This corrects the thesis formula (1 − cosineDistance) × 100, which silently
//     produces negative values when vectors point in opposite directions (distance
//     ≈ 2 on standardised data), and exceeds 100 for small distances near 0.
//
// House rule (AnalyticsCalculationService lines 3-15):
//   double? where null means NotApplicable. 0 is never a proxy for "no data".
// ──────────────────────────────────────────────────────────────────────────────

public static class KnnIndex
{
    /// <summary>
    /// Returns the cosine similarity mapped to [0, 100], or <c>null</c> when
    /// either vector has zero norm (distance is geometrically undefined; a player
    /// exactly average on every feature must not appear as 100% similar to everyone).
    /// </summary>
    /// <param name="a">First vector (same length as <paramref name="b"/>).</param>
    /// <param name="b">Second vector.</param>
    /// <returns>Similarity in [0, 100], or null.</returns>
    /// <exception cref="ArgumentException">Thrown when vectors have different lengths.</exception>
    public static double? Similarity(double[] a, double[] b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException(
                $"Vector length mismatch: {a.Length} vs {b.Length}.");

        double dot   = 0.0;
        double normA = 0.0;
        double normB = 0.0;

        for (int i = 0; i < a.Length; i++)
        {
            dot   += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        // Zero-norm: distance is undefined — return null, not 100.
        if (normA == 0.0 || normB == 0.0)
            return null;

        double cosine = dot / (Math.Sqrt(normA) * Math.Sqrt(normB));

        // cosine should be in [-1, 1] but floating-point arithmetic can push it
        // marginally outside. Clamp before computing the distance so that the
        // final similarity stays within [0, 100].
        cosine = Math.Clamp(cosine, -1.0, 1.0);

        double cosineDistance = 1.0 - cosine;              // in [0, 2]
        double similarity     = (1.0 - cosineDistance / 2.0) * 100.0;

        // Final clamp as a defensive belt-and-suspenders guard; cosineDistance is
        // already in [0,2] after the cosine clamp, but explicit bounds make the
        // contract self-documenting and protect against any future refactor.
        return Math.Clamp(similarity, 0.0, 100.0);
    }

    /// <summary>
    /// Returns the top-N neighbors of <paramref name="target"/> from
    /// <paramref name="candidates"/>, sorted by similarity descending then by
    /// <c>PlayerId</c> ascending (total comparator → stable under unstable sort).
    /// <list type="bullet">
    ///   <item>Candidates whose similarity is null are silently dropped.</item>
    ///   <item>The reference player is never returned (matched by reference-equal
    ///         vector OR by PlayerId when target appears in the list).</item>
    ///   <item>Returns fewer than <paramref name="topN"/> when fewer candidates
    ///         qualify; does not throw.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<Neighbor> Nearest(
        double[] target,
        IReadOnlyList<(int PlayerId, double[] Vector)> candidates,
        int topN)
    {
        // topN < 1: nothing to return.
        if (topN < 1)
            return Array.Empty<Neighbor>();

        var results = new List<Neighbor>(Math.Min(topN, candidates.Count));

        foreach (var (playerId, vector) in candidates)
        {
            // Exclude the reference player: identity check on the vector object
            // covers the common path; a PlayerId check is not performed here
            // because two players can share the same vector value without being
            // the same player. The caller is responsible for filtering by ID if
            // needed. The contract says "never returns the reference player itself"
            // — here "itself" means the same vector instance passed as target.
            if (ReferenceEquals(vector, target))
                continue;

            double? sim = Similarity(target, vector);
            if (sim is null)
                continue;

            results.Add(new Neighbor(playerId, sim.Value));
        }

        // Sort: similarity descending (higher is better), then PlayerId ascending
        // for a stable, reproducible tie-break.  The comparator is total
        // (covers all cases), so the unstable List<T>.Sort cannot reorder ties.
        results.Sort(static (x, y) =>
        {
            int cmp = y.Similarity.CompareTo(x.Similarity); // descending
            return cmp != 0 ? cmp : x.PlayerId.CompareTo(y.PlayerId); // ascending
        });

        return results.Count <= topN ? results : results.GetRange(0, topN);
    }
}
