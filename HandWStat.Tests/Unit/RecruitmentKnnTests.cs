using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for KnnIndex (Task 6).
//
// Design decisions documented here:
//   - Mismatched vector lengths: ArgumentException (precondition, same ScaledMatrix).
//   - topN < 1: returns empty list (lenient, matches "fewer than topN without throw").
//   - null (not 100) for zero-norm: a player exactly average on every feature does
//     not resemble everyone perfectly; the distance is geometrically undefined.
//   - Formula: (1 - cosineDistance / 2) * 100.  cosineDistance in [0,2] on mean-
//     centred data, so result is bounded [0,100]. This fixes the thesis bug where
//     (1 - cosineDistance) * 100 returns negative values for opposite vectors.
//   - excludePlayerId is a required non-defaulted int?. Every call site must state
//     its intent; callers who want no exclusion write null explicitly.
//
// Broken-impl column (what a wrong implementation produces instead):
//   Similarity_IdenticalVectors_Is100               → < 100 or NaN
//   Similarity_OppositeVectors_IsZeroNotNegative    → −100 (thesis formula)
//   Similarity_OrthogonalVectors_Is50               → 0 or 100 (wrong mapping)
//   Similarity_ZeroNormVector_ReturnsNull            → 100 or NaN/Infinity
//   Similarity_NeverReturnsNaNOrInfinity             → NaN when all-zero vector
//   Similarity_StaysWithinZeroToHundred              → values outside [0,100]
//   Nearest_ExcludesPlayerIdWhenRequested            → reference player appears in results
//   Nearest_NullExcludePlayerId_ReturnsAllCandidates → PlayerId 0 accidentally excluded
//   Nearest_ExcludedPlayerIdNotInCandidates          → throws or silently drops a candidate
//   Nearest_TiedSimilarity_OrdersByPlayerIdAscending → higher PlayerId wins ties
//   Nearest_FewerCandidatesThanTopN_ReturnsAllAvailable → throws or returns topN
//   Nearest_AllCandidatesUndefined_ReturnsEmpty      → throws or returns non-empty
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentKnnTests
{
    // ── Similarity ────────────────────────────────────────────────────────────

    [Fact]
    public void Similarity_IdenticalVectors_Is100()
    {
        double[] v = [1.0, 2.0, 3.0];
        double? result = KnnIndex.Similarity(v, v);
        Assert.NotNull(result);
        Assert.Equal(100.0, result!.Value, precision: 10);
    }

    [Fact]
    public void Similarity_OppositeVectors_IsZeroNotNegative()
    {
        // cosineDistance([1,0,0], [-1,0,0]) = 1 - (-1) = 2
        // Thesis formula: (1 - 2)*100 = -100 ← the bug
        // Correct formula: (1 - 2/2)*100 = 0
        double[] a = [1.0, 0.0, 0.0];
        double[] b = [-1.0, 0.0, 0.0];
        double? result = KnnIndex.Similarity(a, b);
        Assert.NotNull(result);
        Assert.Equal(0.0, result!.Value, precision: 10);
    }

    [Fact]
    public void Similarity_OrthogonalVectors_Is50()
    {
        // cosDistance([1,0], [0,1]) = 1 - 0 = 1 → (1 - 1/2)*100 = 50
        double[] a = [1.0, 0.0];
        double[] b = [0.0, 1.0];
        double? result = KnnIndex.Similarity(a, b);
        Assert.NotNull(result);
        Assert.Equal(50.0, result!.Value, precision: 10);
    }

    [Fact]
    public void Similarity_ZeroNormVector_ReturnsNull()
    {
        double[] zero = [0.0, 0.0, 0.0];
        double[] v    = [1.0, 2.0, 3.0];

        // zero as first argument
        Assert.Null(KnnIndex.Similarity(zero, v));
        // zero as second argument
        Assert.Null(KnnIndex.Similarity(v, zero));
        // both zero
        Assert.Null(KnnIndex.Similarity(zero, zero));
    }

    [Fact]
    public void Similarity_NeverReturnsNaNOrInfinity()
    {
        // All-zero vector must yield null, not NaN/Infinity
        double[] zero = [0.0, 0.0];
        double[] v    = [1.0, 1.0];
        double? r1 = KnnIndex.Similarity(zero, v);
        double? r2 = KnnIndex.Similarity(v, v);

        // If not null, must be a finite number in [0,100]
        if (r1.HasValue) Assert.True(double.IsFinite(r1.Value));
        if (r2.HasValue) Assert.True(double.IsFinite(r2.Value));
    }

    [Fact]
    public void Similarity_StaysWithinZeroToHundred_OnRandomStandardizedVectors()
    {
        // Seeded generator — test is deterministic.
        var rng = new Random(42);
        for (int i = 0; i < 1000; i++)
        {
            double[] a = Enumerable.Range(0, 8).Select(_ => rng.NextGaussian()).ToArray();
            double[] b = Enumerable.Range(0, 8).Select(_ => rng.NextGaussian()).ToArray();
            double? sim = KnnIndex.Similarity(a, b);
            if (sim.HasValue)
            {
                Assert.True(sim.Value >= 0.0 && sim.Value <= 100.0,
                    $"Out of range: {sim.Value}");
            }
        }
    }

    // ── Nearest ───────────────────────────────────────────────────────────────

    [Fact]
    public void Nearest_ExcludesPlayerIdWhenRequested()
    {
        // Pass a CLONE of the reference vector as target so the test proves that
        // exclusion works via PlayerId comparison, not ReferenceEquals — the exact
        // failure path of the previous implementation.
        double[] referenceVector = [1.0, 0.0];
        double[] target = (double[])referenceVector.Clone();  // different object, same values

        var candidates = new List<(int, double[])>
        {
            (1, referenceVector),  // different reference from target → ReferenceEquals would miss this
            (2, [0.9, 0.1]),
            (3, [0.8, 0.2]),
        };
        var result = KnnIndex.Nearest(target, excludePlayerId: 1, candidates, topN: 5);
        Assert.DoesNotContain(result, n => n.PlayerId == 1);
        // Other candidates must still appear
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Nearest_NullExcludePlayerId_ReturnsAllCandidates()
    {
        // null means "exclude nothing" — not accidentally excluding PlayerId 0.
        double[] target = [1.0, 0.0];
        var candidates = new List<(int, double[])>
        {
            (0, [0.9, 0.1]),   // PlayerId 0 — must NOT be excluded
            (1, [0.8, 0.2]),
            (2, [0.7, 0.3]),
        };
        var result = KnnIndex.Nearest(target, excludePlayerId: null, candidates, topN: 10);
        Assert.Equal(3, result.Count);
        Assert.Contains(result, n => n.PlayerId == 0);
    }

    [Fact]
    public void Nearest_ExcludedPlayerIdNotInCandidates_ReturnsAllCandidates()
    {
        // excludePlayerId that doesn't appear → no candidate silently dropped.
        double[] target = [1.0, 0.0];
        var candidates = new List<(int, double[])>
        {
            (2, [0.9, 0.1]),
            (3, [0.8, 0.2]),
        };
        var result = KnnIndex.Nearest(target, excludePlayerId: 99, candidates, topN: 10);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Nearest_TiedSimilarity_OrdersByPlayerIdAscending()
    {
        // Both candidates have the identical vector → bit-exact same similarity.
        // Supplied in descending PlayerId order to expose a missing tie-break.
        double[] target = [1.0, 0.0, 0.0];
        double[] tied   = [0.0, 1.0, 0.0];  // orthogonal → sim = 50 for all
        var candidates = new List<(int, double[])>
        {
            (10, (double[])tied.Clone()),
            (5,  (double[])tied.Clone()),
            (3,  (double[])tied.Clone()),
        };
        var result = KnnIndex.Nearest(target, excludePlayerId: null, candidates, topN: 3);
        Assert.Equal(3, result.Count);
        // Ascending PlayerId: 3, 5, 10
        Assert.Equal(3,  result[0].PlayerId);
        Assert.Equal(5,  result[1].PlayerId);
        Assert.Equal(10, result[2].PlayerId);
    }

    [Fact]
    public void Nearest_FewerCandidatesThanTopN_ReturnsAllAvailable()
    {
        double[] target = [1.0, 0.0];
        var candidates = new List<(int, double[])>
        {
            (2, [0.9, 0.1]),
            (3, [0.8, 0.2]),
        };
        var result = KnnIndex.Nearest(target, excludePlayerId: null, candidates, topN: 10);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Nearest_AllCandidatesUndefined_ReturnsEmpty()
    {
        // Zero-norm vectors → Similarity returns null → all candidates dropped.
        double[] target    = [1.0, 0.0];
        double[] zeroNorm  = [0.0, 0.0];
        var candidates = new List<(int, double[])>
        {
            (2, (double[])zeroNorm.Clone()),
            (3, (double[])zeroNorm.Clone()),
        };
        var result = KnnIndex.Nearest(target, excludePlayerId: null, candidates, topN: 5);
        Assert.Empty(result);
    }
}

// ── Extension helpers (local to test assembly) ───────────────────────────────

file static class RandomExtensions
{
    // Box-Muller transform; produces standard-normal samples.
    public static double NextGaussian(this Random rng)
    {
        double u1 = 1.0 - rng.NextDouble();
        double u2 = 1.0 - rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }
}
