# Recruitment engine — measured performance

Source: `HandWStat.Tests/Unit/RecruitmentBenchmarkTests.cs`
(`RecruitmentEngine_ScalesTo800Players_UnderTwoSeconds`). Every figure below comes
from a run of that test, not from an estimate. The design document guessed "a few
milliseconds"; that guess is wrong by two orders of magnitude and should not be
repeated.

## Measurement conditions

| | |
|---|---|
| CPU | Intel Xeon Platinum 8175M @ 2.50 GHz — 2 cores / 4 logical |
| OS | Windows Server 2022 Datacenter (10.0.20348) |
| SDK | .NET 10.0.401, `net10.0` |
| Runner | `dotnet test HandWStat.Tests`, xUnit 2.9.3, no other load controlled for |
| Cohort | synthetic, `Random(42)`, 17 field features, 3 blobs, 1 null per 50 cells |
| Warm-up | one full pipeline at n=50 before the timed runs, so the 200 figure is not measuring JIT |

Measured: `StandardScaler.Fit` → `SilhouetteSelector.SelectK` over k = 3..8 →
final `KMeansClusterer.Fit` at the chosen k → KNN candidate-list materialisation
plus one full `Nearest` query. Not measured: feature extraction and eligibility
(`RecruitmentFeatureSet`), which read DTO fields once per player and are not the
cost centre, and the two HTTP calls, which dominate wall-clock time in the real
app and are unaffected by any of this.

`KnnIndex` has no build step — it holds no index structure — so "building the
index" is the candidate list the similarity view ranks against. It is measured
together with one query because that is the pair a user actually waits for.

## Results

Release (`dotnet test -c Release`), three runs, milliseconds:

| n | Fit | SelectK (k=3..8) | Final Fit | KNN | **Total** | k chosen |
|---|---|---|---|---|---|---|
| 200 | 0.4 – 0.7 | 61 – 100 | 3.1 – 6.4 | 0.2 | **65 – 105** | 3 |
| 500 | 0.8 – 23 | 89 – 152 | 4.2 – 10.4 | 0.5 | **101 – 176** | 3 |
| 800 | 0.5 | 167 – 193 | 6.9 – 11.6 | 0.6 – 1.0 | **175 – 206** | 3 |

Debug (the default for `dotnet test`, and what a developer sees running the app
from the IDE), one run:

| n | Fit | SelectK (k=3..8) | Final Fit | KNN | **Total** |
|---|---|---|---|---|---|
| 200 | 0.3 | 64 | 2.5 | 0.2 | **67** |
| 500 | 0.8 | 261 | 8.9 | 1.2 | **271** |
| 800 | 1.5 | 529 | 14.9 | 1.0 | **546** |

The 2-second budget asserted by the test is met with large margin in both
configurations, so the test should not go flaky on a loaded box.

Two notes on reading the table. The scatter in the 500-player `Fit` column
(0.8 ms to 23 ms for work that takes 0.5 ms at n=800) is scheduling and GC noise
on a 2-core box, not a property of the scaler. And `SelectK` is where essentially
all the time goes — 94 % of the Release total at n=800, 97 % of the Debug total:
it runs `KMeansClusterer.Fit` six times, once per k, each with 10 restarts, and
then a mean-silhouette pass that is O(n²) in distance computations. The measured
growth from 200 to 800 players is well under the 4× the player count would
suggest, but the run-to-run scatter at these sizes is far too large to fit a
scaling law to, so no curve is claimed here.

## Is the `Task.Run` in `GetModelAsync` necessary?

**Yes — necessary, not merely prudent.**

The engine costs 175–206 ms per model in Release and 546 ms in Debug for an
800-player cohort, and the Profils / Similarité / Recherche views build two models
(field and goalkeeper). Running that synchronously on the UI thread of a MAUI
Blazor Hybrid app blocks the WebView's render loop for well over the ~100 ms
threshold at which an interaction stops feeling immediate, and for over half a
second in the configuration developers run daily. Every mode or preset toggle pays
it again, because only the raw HTTP rows are reused across those toggles — the
features and the model are recomputed by design.

A league-wide scope is expected to be around 200 eligible players (the figure the
plan uses when it contrasts a league cohort with a single team's ~15), so the
common case is the 65–105 ms row rather than the 175–206 ms one. That is still
enough to be seen, and it is the cohort that grows, not shrinks, as more seasons
are loaded.

## If this ever needs to be faster

Not required today, recorded so the next reader does not have to rediscover it:
`SelectK` is 95 % of the cost and its six k values are independent, so the sweep
parallelises cleanly. It is deliberately left sequential — determinism is a hard
requirement for this engine (seed 42, fixed accumulation order), and a parallel
sweep must not be allowed to change which k wins or in what order candidates are
traced.
