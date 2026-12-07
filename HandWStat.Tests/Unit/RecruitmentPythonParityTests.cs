using System.Globalization;
using System.Text.Json;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;
using Xunit;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Task 15 — scikit-learn parity.
//
// The recruitment engine is a hand-rolled C# reimplementation of the model from
// the user's master's thesis, which was built in Python on scikit-learn. Nothing
// in the app imports scikit-learn, so "it behaves like the thesis" is an
// unchecked claim unless the numbers are compared against the real library.
//
// These tests close that gap. Fixtures/gen_parity.py reads the thesis dataset
// (Data/players_clean.csv, 201 players), projects it onto the 15 clustered field
// features in RecruitmentFeatureSet.FieldClustered order, and writes both the
// raw cohort and scikit-learn's own answers. The reference values are frozen in
// Fixtures/; regenerating them requires running the script, which is documented
// in docs/recruitment/PYTHON_PARITY.md.
//
// What is and is not compared:
//  - StandardScaler, cosine distance, the K-Means assignment step, cluster
//    centroids and the mean silhouette are compared to scikit-learn directly.
//  - K-Means *cluster membership* is NOT compared. K-Means++ draws from an RNG,
//    and .NET's Random and NumPy's Generator are different streams, so identical
//    partitions are not achievable and demanding them would be a false claim.
//    What is pinned instead is every deterministic piece the clustering is built
//    from, plus the objective function it minimises.
//  - PENALTY_RATE is empty for 129 of the 201 players in the thesis data — the
//    same players who never took a 7m. That is exactly the app's null rule, so
//    the reference reproduces it (fit on non-null values, null scales to 0.0)
//    rather than dropping those rows. ScaledMatrix_NullFeature_ScalesToExactZero
//    pins the half of that rule scikit-learn cannot express.
// ──────────────────────────────────────────────────────────────────────────────

public class RecruitmentPythonParityTests
{
    // Absolute tolerance for values that are O(1) after standardisation.
    // Observed disagreement is ~1e-14 (NumPy uses pairwise summation, the C#
    // accumulates in row order), so 1e-9 leaves five orders of headroom while
    // still catching a real algorithmic difference: using the sample standard
    // deviation instead of the population one would shift every z-score by
    // sqrt(201/200) - 1 ≈ 2.5e-3.
    private const double Tolerance = 1e-9;

    // The silhouette sums 201 ratios of distance means, so it accumulates more
    // rounding than a single z-score. 1e-6 is the plan's figure.
    private const double SilhouetteTolerance = 1e-6;

    // Inertia is ~2.8e3, so a relative bound is the meaningful one; 1e-9
    // relative is ~2.8e-6 absolute.
    private const double InertiaRelativeTolerance = 1e-9;

    private static readonly ParityFixture Fixture = ParityFixture.Load();

    // ── The guard that makes every other test in this file trustworthy ────────

    [Fact]
    public void Fixture_ColumnOrder_StillMatchesFieldClusteredDeclarationOrder()
    {
        // Every comparison below indexes FeatureVector.Raw positionally. If
        // RecruitmentFeatureSet.FieldClustered is ever reordered or renamed, the
        // fixture would be silently compared against the wrong columns and the
        // parity tests would keep passing while measuring nonsense. Fail here
        // instead, with the mismatch named.
        var expected = RecruitmentFeatureSet
            .Clustered(RecruitmentPopulation.Field)
            .Select(f => f.Code)
            .ToArray();

        Assert.Equal(expected, Fixture.FeatureCodes);
    }

    [Fact]
    public void Fixture_CarriesTheWholeThesisCohort()
    {
        // 201 is the row count of Data/players_clean.csv. A truncated fixture
        // would weaken every tolerance below without failing anything.
        Assert.Equal(201, Fixture.Rows.Count);
        Assert.Equal(15, Fixture.FeatureCodes.Count);
        Assert.Equal(Fixture.Rows.Count, Fixture.ExpectedScaled.Count);
    }

    // ── 1. StandardScaler ─────────────────────────────────────────────────────

    [Fact]
    public void StandardScaler_MatchesScikitLearn_OnTheThesisCohort()
    {
        var actual = StandardScaler.Fit(
            Fixture.Rows, Fixture.FeatureCodes, RecruitmentPopulation.Field);

        for (int i = 0; i < Fixture.Rows.Count; i++)
        {
            double[] expectedRow = Fixture.ExpectedScaled[Fixture.Rows[i].PlayerId];

            for (int j = 0; j < Fixture.FeatureCodes.Count; j++)
            {
                double delta = Math.Abs(actual.Values[i][j] - expectedRow[j]);
                Assert.True(
                    delta <= Tolerance,
                    $"player {Fixture.Rows[i].PlayerId}, feature {Fixture.FeatureCodes[j]}: " +
                    $"C# {actual.Values[i][j]:R} vs scikit-learn {expectedRow[j]:R} " +
                    $"(delta {delta:E3} > {Tolerance:E0})");
            }
        }
    }

    [Fact]
    public void StandardScaler_FitParameters_MatchScikitLearn()
    {
        // Pins the fitted mean and scale per column, not just the transformed
        // output. A matching transform with wrong parameters is possible when a
        // column is degenerate, and this separates the two failure modes.
        var actual = StandardScaler.Fit(
            Fixture.Rows, Fixture.FeatureCodes, RecruitmentPopulation.Field);

        for (int j = 0; j < Fixture.FeatureCodes.Count; j++)
        {
            var reference = Fixture.Columns[j];

            Assert.True(
                Math.Abs(actual.Means[j] - reference.Mean) <= Tolerance,
                $"{reference.Code} mean: C# {actual.Means[j]:R} vs " +
                $"scikit-learn {reference.Mean:R}");

            Assert.True(
                Math.Abs(actual.StdDevs[j] - reference.Scale) <= Tolerance,
                $"{reference.Code} scale: C# {actual.StdDevs[j]:R} vs " +
                $"scikit-learn {reference.Scale:R}");
        }
    }

    [Fact]
    public void ScaledMatrix_NullFeature_ScalesToExactZero()
    {
        // The app's §7.3 neutral-imputation rule, and the one part of the
        // pipeline scikit-learn has no equivalent for: a player with no value
        // for a feature sits at the cohort centre rather than being treated as
        // a zero. The thesis data exercises it for real — 129 of 201 players
        // never took a 7m — so this is not a synthetic edge case.
        int penaltyRateIndex = Fixture.FeatureCodes
            .ToList().IndexOf("PENALTY_RATE");
        Assert.InRange(penaltyRateIndex, 0, Fixture.FeatureCodes.Count - 1);

        var actual = StandardScaler.Fit(
            Fixture.Rows, Fixture.FeatureCodes, RecruitmentPopulation.Field);

        int nullRows = 0;
        for (int i = 0; i < Fixture.Rows.Count; i++)
        {
            if (Fixture.Rows[i].Raw[penaltyRateIndex].HasValue)
                continue;

            nullRows++;
            // Exact equality, not a tolerance: the contract is the literal 0.0,
            // and a near-zero would mean the null travelled through the
            // arithmetic instead of short-circuiting it.
            Assert.Equal(0.0, actual.Values[i][penaltyRateIndex]);
        }

        Assert.Equal(201 - Fixture.Columns[penaltyRateIndex].NonNull, nullRows);
        Assert.True(nullRows > 0, "fixture no longer exercises the null rule");
    }

    // ── 2. Cosine distance ────────────────────────────────────────────────────

    [Fact]
    public void Similarity_MatchesScikitLearnCosineDistance_OnFixedPairs()
    {
        // KnnIndex.Similarity returns (1 - d/2) x 100 rather than the distance,
        // so the comparison inverts it exactly: d = 2 x (1 - sim/100). The app
        // scales the cohort itself here, so this is end-to-end against
        // scikit-learn's cosine_distances, not a comparison of one step.
        var byPlayer = ScaleCohortByPlayerId();

        Assert.NotEmpty(Fixture.CosinePairs);

        foreach (var (a, b, expectedDistance) in Fixture.CosinePairs)
        {
            double? similarity = KnnIndex.Similarity(byPlayer[a], byPlayer[b]);
            Assert.NotNull(similarity);

            double actualDistance = 2.0 * (1.0 - similarity.Value / 100.0);
            double delta = Math.Abs(actualDistance - expectedDistance);

            Assert.True(
                delta <= Tolerance,
                $"players {a}/{b}: C# cosine distance {actualDistance:R} vs " +
                $"scikit-learn {expectedDistance:R} (delta {delta:E3})");
        }
    }

    [Fact]
    public void Nearest_ReproducesScikitLearnTopFive_ForEveryAnchor()
    {
        // Pins the ranking, not only the distances. A wrong tie-break or an
        // off-by-one in the exclusion of the anchor would leave the distances
        // correct and the list wrong, which is what a scout actually reads.
        var byPlayer = ScaleCohortByPlayerId();
        var candidates = byPlayer
            .OrderBy(kv => kv.Key)
            .Select(kv => (PlayerId: kv.Key, Vector: kv.Value))
            .ToList();

        Assert.NotEmpty(Fixture.KnnAnchors);

        foreach (var (anchor, expected) in Fixture.KnnAnchors)
        {
            var actual = KnnIndex.Nearest(
                byPlayer[anchor], anchor, candidates, topN: 5);

            Assert.Equal(
                expected.Select(e => e.NeighborId).ToArray(),
                actual.Select(n => n.PlayerId).ToArray());

            for (int rank = 0; rank < expected.Count; rank++)
            {
                double actualDistance =
                    2.0 * (1.0 - actual[rank].Similarity / 100.0);
                double delta =
                    Math.Abs(actualDistance - expected[rank].CosineDistance);

                Assert.True(
                    delta <= Tolerance,
                    $"anchor {anchor} rank {rank} (player {expected[rank].NeighborId}): " +
                    $"C# {actualDistance:R} vs scikit-learn " +
                    $"{expected[rank].CosineDistance:R} (delta {delta:E3})");
            }
        }
    }

    // ── 3. K-Means pieces ─────────────────────────────────────────────────────

    [Theory]
    [InlineData("player_id_mod_3")]
    [InlineData("player_id_mod_4")]
    public void ComputeCentroids_MatchScikitLearnClusterMeans_OnAForcedPartition(
        string partitionKey)
    {
        // The partition is player_id modulo 3 or 4: deliberately arbitrary, so
        // that the comparison is of the centroid arithmetic and not of any
        // clustering decision. Both libraries are handed the same labels.
        var partition = Fixture.Partitions[partitionKey];
        double[][] x = ScaleCohortMatrix();
        int[] labels = LabelsFor(partition);
        int n = x.Length, d = x[0].Length;

        double[][] actual = KMeansClusterer.ComputeCentroids(
            x, labels, new double[n], n, partition.K, d);

        for (int c = 0; c < partition.K; c++)
        {
            for (int j = 0; j < d; j++)
            {
                double delta = Math.Abs(actual[c][j] - partition.Centroids[c][j]);
                Assert.True(
                    delta <= Tolerance,
                    $"{partitionKey} centroid {c}, feature {Fixture.FeatureCodes[j]}: " +
                    $"C# {actual[c][j]:R} vs scikit-learn " +
                    $"{partition.Centroids[c][j]:R} (delta {delta:E3})");
            }
        }
    }

    [Theory]
    [InlineData("player_id_mod_3")]
    [InlineData("player_id_mod_4")]
    public void AssignLabels_MatchScikitLearnArgmin_AgainstReferenceCentroids(
        string partitionKey)
    {
        // The assignment step is where a wrong-column or wrong-centroid index
        // would hide: the inertia would stay plausible while the membership was
        // wrong. scikit-learn's pairwise_distances_argmin_min breaks ties on the
        // lowest centroid index, which is also this code's rule (strict < in the
        // inner loop), so the labels themselves are comparable.
        var partition = Fixture.Partitions[partitionKey];
        double[][] x = ScaleCohortMatrix();
        int n = x.Length, d = x[0].Length;

        var labels = new int[n];
        var dists2 = new double[n];

        KMeansClusterer.AssignLabels(
            x, partition.Centroids, labels, dists2, n, partition.K, d);

        Assert.Equal(partition.ReassignedLabels, labels);

        double actualInertia = dists2.Sum();
        double tolerance = partition.ReassignedInertia * InertiaRelativeTolerance;
        Assert.True(
            Math.Abs(actualInertia - partition.ReassignedInertia) <= tolerance,
            $"{partitionKey} reassignment inertia: C# {actualInertia:R} vs " +
            $"scikit-learn {partition.ReassignedInertia:R}");
    }

    [Theory]
    [InlineData("player_id_mod_3")]
    [InlineData("player_id_mod_4")]
    public void MeanSilhouette_MatchesScikitLearn_OnAForcedPartition(
        string partitionKey)
    {
        // Both partitions score slightly negative, which is the expected result
        // for an arbitrary split and is NOT a quality claim about the real
        // clusters. What is being checked is that the two implementations agree
        // on the number, including the convention that a singleton contributes 0
        // and that the mean is taken over all points.
        var partition = Fixture.Partitions[partitionKey];
        double[][] x = ScaleCohortMatrix();

        double actual = SilhouetteSelector.MeanSilhouette(x, LabelsFor(partition));
        double delta = Math.Abs(actual - partition.MeanSilhouette);

        Assert.True(
            delta <= SilhouetteTolerance,
            $"{partitionKey} mean silhouette: C# {actual:R} vs scikit-learn " +
            $"{partition.MeanSilhouette:R} (delta {delta:E3} > {SilhouetteTolerance:E0})");
    }

    [Fact]
    public void Fit_ReportedInertia_IsTheScikitLearnObjective()
    {
        // K-Means membership cannot be compared across RNGs, but the quantity
        // Fit minimises can be: scikit-learn's inertia_ is the sum of squared
        // Euclidean distances from each point to its assigned centroid. This
        // recomputes that definition over Fit's OWN output and requires the
        // reported Inertia to equal it, so a different objective — for example
        // unsquared distances, or a mean instead of a sum — would fail even
        // though no Python number is involved.
        double[][] x = ScaleCohortMatrix();
        var result = KMeansClusterer.Fit(x, k: 4);

        double recomputed = 0.0;
        for (int i = 0; i < x.Length; i++)
        {
            double[] centroid = result.Centroids[result.Labels[i]];
            for (int j = 0; j < x[i].Length; j++)
            {
                double diff = x[i][j] - centroid[j];
                recomputed += diff * diff;
            }
        }

        double tolerance = recomputed * InertiaRelativeTolerance;
        Assert.True(
            Math.Abs(result.Inertia - recomputed) <= tolerance,
            $"reported inertia {result.Inertia:R} is not the sum of squared " +
            $"distances to assigned centroids ({recomputed:R})");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static double[][] ScaleCohortMatrix() =>
        StandardScaler.Fit(
                Fixture.Rows, Fixture.FeatureCodes, RecruitmentPopulation.Field)
            .Values;

    private static Dictionary<int, double[]> ScaleCohortByPlayerId()
    {
        double[][] values = ScaleCohortMatrix();
        var map = new Dictionary<int, double[]>(Fixture.Rows.Count);
        for (int i = 0; i < Fixture.Rows.Count; i++)
            map[Fixture.Rows[i].PlayerId] = values[i];
        return map;
    }

    private static int[] LabelsFor(ParityPartition partition)
    {
        var labels = new int[Fixture.Rows.Count];
        for (int i = 0; i < Fixture.Rows.Count; i++)
            labels[i] = Fixture.Rows[i].PlayerId % partition.Modulus;
        return labels;
    }

    // ── Fixture loading ───────────────────────────────────────────────────────

    private sealed record ParityColumn(string Code, int NonNull, double Mean, double Scale);

    private sealed record ParityPartition(
        int Modulus,
        int K,
        double[][] Centroids,
        double MeanSilhouette,
        int[] ReassignedLabels,
        double ReassignedInertia);

    private sealed record KnnExpectation(int NeighborId, double CosineDistance);

    private sealed class ParityFixture
    {
        public required IReadOnlyList<FeatureVector> Rows { get; init; }
        public required IReadOnlyList<string> FeatureCodes { get; init; }
        public required IReadOnlyDictionary<int, double[]> ExpectedScaled { get; init; }
        public required IReadOnlyList<ParityColumn> Columns { get; init; }
        public required IReadOnlyList<(int A, int B, double Distance)> CosinePairs { get; init; }
        public required IReadOnlyDictionary<int, IReadOnlyList<KnnExpectation>> KnnAnchors { get; init; }
        public required IReadOnlyDictionary<string, ParityPartition> Partitions { get; init; }

        public static ParityFixture Load()
        {
            var cohortLines = ReadFixture("recruitment-parity-cohort.csv");
            string[] header = cohortLines[0].Split(',');
            var codes = header.Skip(1).ToArray();

            // FeatureVector.Raw must span the whole field population, which is
            // the 15 clustered features plus 2 display-only ones. The fixture
            // carries the clustered 15; the trailing 2 stay null and are never
            // requested, because featureCodes drives column resolution.
            int rawWidth = RecruitmentFeatureSet.All(RecruitmentPopulation.Field).Count;

            var rows = new List<FeatureVector>(cohortLines.Count - 1);
            foreach (string line in cohortLines.Skip(1))
            {
                string[] cells = line.Split(',');
                int playerId = int.Parse(cells[0], CultureInfo.InvariantCulture);

                var raw = new double?[rawWidth];
                int imputed = 0;
                for (int j = 0; j < codes.Length; j++)
                {
                    if (cells[j + 1].Length == 0) { raw[j] = null; imputed++; }
                    else raw[j] = ParseDouble(cells[j + 1]);
                }

                rows.Add(new FeatureVector(playerId, raw, imputed));
            }

            var scaled = new Dictionary<int, double[]>(rows.Count);
            foreach (string line in ReadFixture("recruitment-parity-scaled.csv").Skip(1))
            {
                string[] cells = line.Split(',');
                scaled[int.Parse(cells[0], CultureInfo.InvariantCulture)] =
                    cells.Skip(1).Select(ParseDouble).ToArray();
            }

            var cosine = ReadFixture("recruitment-parity-cosine.csv")
                .Skip(1)
                .Select(line => line.Split(','))
                .Select(c => (
                    A: int.Parse(c[0], CultureInfo.InvariantCulture),
                    B: int.Parse(c[1], CultureInfo.InvariantCulture),
                    Distance: ParseDouble(c[2])))
                .ToList();

            var knn = ReadFixture("recruitment-parity-knn.csv")
                .Skip(1)
                .Select(line => line.Split(','))
                .GroupBy(c => int.Parse(c[0], CultureInfo.InvariantCulture))
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<KnnExpectation>)g
                        .OrderBy(c => int.Parse(c[1], CultureInfo.InvariantCulture))
                        .Select(c => new KnnExpectation(
                            int.Parse(c[2], CultureInfo.InvariantCulture),
                            ParseDouble(c[3])))
                        .ToList());

            using var doc = JsonDocument.Parse(
                File.ReadAllText(FixturePath("recruitment-parity-reference.json")));
            JsonElement root = doc.RootElement;

            var columns = root.GetProperty("columns").EnumerateArray()
                .Select(c => new ParityColumn(
                    c.GetProperty("code").GetString()!,
                    c.GetProperty("non_null").GetInt32(),
                    ParseDouble(c.GetProperty("mean").GetString()!),
                    ParseDouble(c.GetProperty("scale").GetString()!)))
                .ToList();

            var partitions = new Dictionary<string, ParityPartition>();
            foreach (JsonProperty p in root.GetProperty("partitions").EnumerateObject())
            {
                JsonElement v = p.Value;
                partitions[p.Name] = new ParityPartition(
                    Modulus: v.GetProperty("modulus").GetInt32(),
                    K: v.GetProperty("k").GetInt32(),
                    Centroids: v.GetProperty("centroids").EnumerateArray()
                        .Select(r => r.EnumerateArray()
                            .Select(x => ParseDouble(x.GetString()!)).ToArray())
                        .ToArray(),
                    MeanSilhouette: ParseDouble(
                        v.GetProperty("mean_silhouette").GetString()!),
                    ReassignedLabels: v.GetProperty("reassigned_labels")
                        .EnumerateArray().Select(x => x.GetInt32()).ToArray(),
                    ReassignedInertia: ParseDouble(
                        v.GetProperty("reassigned_inertia").GetString()!));
            }

            return new ParityFixture
            {
                Rows = rows,
                FeatureCodes = codes,
                ExpectedScaled = scaled,
                Columns = columns,
                CosinePairs = cosine,
                KnnAnchors = knn,
                Partitions = partitions,
            };
        }

        private static string FixturePath(string name) =>
            Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

        private static List<string> ReadFixture(string name) =>
            File.ReadAllLines(FixturePath(name))
                .Where(l => l.Length > 0)
                .ToList();

        private static double ParseDouble(string s) =>
            double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}
