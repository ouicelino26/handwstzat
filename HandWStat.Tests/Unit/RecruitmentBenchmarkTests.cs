using System.Diagnostics;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;
using Xunit.Abstractions;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Task 9 Step 5 — measured cost of the recruitment engine on synthetic cohorts
// of 200, 500 and 800 players.
//
// The point of this file is to replace the design's unverified "a few
// milliseconds" with numbers, and to answer one concrete question: does the
// Task.Run hop in RecruitmentModelService.GetModelAsync protect the UI thread
// from something real, or is it merely prudent?
//
// Only one hard assertion (800 players under 2 s) so a loaded CI box cannot make
// this flaky. The durations are written to test output, and the figures recorded
// in docs/recruitment/BENCHMARKS.md come from a run of this test.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentBenchmarkTests
{
    private const int FieldFeatureCount = 17;

    private readonly ITestOutputHelper _output;

    public RecruitmentBenchmarkTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Deterministic synthetic cohort: Random(42), three blobs so k selection has
    /// something to find, and one null every 50th cell so the scaler's
    /// null-handling path is exercised rather than skipped.
    /// </summary>
    private static List<FeatureVector> SyntheticCohort(int count)
    {
        var random = new Random(42);
        var vectors = new List<FeatureVector>(count);

        for (int i = 0; i < count; i++)
        {
            int blob = i % 3;
            var raw = new double?[FieldFeatureCount];
            for (int j = 0; j < FieldFeatureCount; j++)
            {
                if ((i * FieldFeatureCount + j) % 50 == 0)
                {
                    raw[j] = null;
                    continue;
                }
                raw[j] = blob * 4.0 + random.NextDouble();
            }
            vectors.Add(new FeatureVector(i + 1, raw, raw.Count(value => value is null)));
        }

        return vectors;
    }

    private static List<string> FieldClusteredCodes() =>
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field).Select(f => f.Code).ToList();

    private sealed record Measurement(
        int Players,
        double FitMs,
        double SelectKMs,
        double FinalFitMs,
        double KnnMs,
        int? K)
    {
        public double TotalMs => FitMs + SelectKMs + FinalFitMs + KnnMs;
    }

    private static Measurement Measure(int players)
    {
        List<FeatureVector> cohort = SyntheticCohort(players);
        List<string> codes = FieldClusteredCodes();

        var clock = Stopwatch.StartNew();
        ScaledMatrix scaled = StandardScaler.Fit(cohort, codes, RecruitmentPopulation.Field);
        double fitMs = clock.Elapsed.TotalMilliseconds;

        clock.Restart();
        KSelection selection = SilhouetteSelector.SelectK(scaled.Values);
        double selectKMs = clock.Elapsed.TotalMilliseconds;

        clock.Restart();
        if (selection.K is int k)
        {
            KMeansClusterer.Fit(scaled.Values, k);
        }
        double finalFitMs = clock.Elapsed.TotalMilliseconds;

        // KnnIndex holds no index structure, so "building the index" is materialising
        // the candidate list the similarity view ranks against, plus one full query
        // over the cohort — the cost a user actually waits for.
        clock.Restart();
        var candidates = new List<(int PlayerId, double[] Vector)>(cohort.Count);
        for (int i = 0; i < cohort.Count; i++)
        {
            candidates.Add((cohort[i].PlayerId, scaled.Values[i]));
        }
        KnnIndex.Nearest(scaled.Values[0], cohort[0].PlayerId, candidates, topN: 10);
        double knnMs = clock.Elapsed.TotalMilliseconds;

        return new Measurement(players, fitMs, selectKMs, finalFitMs, knnMs, selection.K);
    }

    [Fact]
    public void RecruitmentEngine_ScalesTo800Players_UnderTwoSeconds()
    {
        // Warm-up: JIT the whole pipeline once so the 200-player figure measures the
        // pipeline and not the first-call compilation of it.
        Measure(50);

        var measurements = new List<Measurement>();
        foreach (int players in new[] { 200, 500, 800 })
        {
            measurements.Add(Measure(players));
        }

        foreach (Measurement m in measurements)
        {
            _output.WriteLine(
                $"n={m.Players,4}  Fit={m.FitMs,8:F2}ms  SelectK(3..8)={m.SelectKMs,9:F2}ms  "
                + $"FinalFit={m.FinalFitMs,8:F2}ms  KNN={m.KnnMs,7:F2}ms  Total={m.TotalMs,9:F2}ms  k={m.K}");
        }

        Measurement largest = measurements.Single(m => m.Players == 800);
        Assert.True(
            largest.TotalMs < 2000.0,
            $"800-player pipeline took {largest.TotalMs:F2}ms, over the 2000ms budget.");
    }
}
