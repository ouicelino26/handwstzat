using HandWStat.Models.Contracts;

namespace HandWStat.Models.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — Data contracts
//
// Rules (extend the house rule from AnalyticsCalculationService):
//  - double? where null means NotApplicable. Never return 0 as a proxy for N/A.
//  - FeatureVector.Raw holds ALL features for the population:
//    17 for field players (15 clustered + 2 display-only), 9 for goalkeepers.
//    The two display-only features (TOTAL_GOALS, SHOT_RATE) are present because
//    the compatibility score weights them (0.25 + 0.15 out of 0.90, 44% of the
//    total weight), while clustering ignores them (§6.5 of the spec).
//    StandardScaler.Fit receives only the clustered feature codes.
//  - RecruitmentModel.Profiles is empty when KSelection.K is null — this is the
//    legitimate "no valid clustering" state; KNN similarity and the weighted
//    compatibility score both still work, since neither reads a cluster.
//    RecruitmentModel.HasUsableClustering is the single predicate for "may a
//    caller name a group", which is what that state takes away.
//  - RecruitmentCohort.TimeCoverage is double? under the same rule: null when the
//    population has no played match to divide by (an empty population always), so a
//    UI renders "n/a" and not "0 % de couverture temporelle". The per-row
//    RecruitmentFeatureSet.TimeCoverage is a separate measure and keeps its own
//    contract.
// ──────────────────────────────────────────────────────────────────────────────

public enum NormalizationMode { Per60, PerMatch }
public enum EligibilityPreset { Large, Strict }
public enum RecruitmentPopulation { Field, Goalkeeper }

public sealed record RecruitmentSourceRow(
    PlayerGlobalStatsDto Global,
    PlayerOffenseStatsDto? Offense,
    PlayerDefenseStatsDto? Defense,
    PlayerSanctionStatsDto? Sanctions,
    PlayerGoalkeeperStatsDto? Goalkeeper);

public sealed record FeatureDefinition(
    string Code,
    string Label,
    bool IsRate,
    bool LowerIsBetter,
    Func<RecruitmentSourceRow, NormalizationMode, double?> Extract);

public sealed record FeatureVector(int PlayerId, double?[] Raw, int ImputedCount);

public sealed record EligibilityResult(bool IsEligible, string? Reason);

public sealed record ScaledMatrix(
    double[][] Values,
    double[] Means,
    double[] StdDevs,
    IReadOnlyList<string> FeatureCodes);

public sealed record ClusterAssignment(int[] Labels, double[][] Centroids, double Inertia);

// Silhouette is null when the score was never computed: a k rejected by the
// member/share guard is not a k that scored zero. A legitimately computed
// silhouette CAN be exactly 0.0 (a single-cluster partition), so a double here
// made the k-trace table conflate "not measured" with "measured at zero".
public sealed record KCandidate(int K, double? Silhouette, string? RejectionReason);

// Silhouette is null exactly when K is null: no k survived, so nothing scored.
public sealed record KSelection(int? K, double? Silhouette, IReadOnlyList<KCandidate> Trace);

public sealed record ClusterProfile(
    int ClusterId,
    string Name,
    int Size,
    double[] CentroidZ,
    IReadOnlyDictionary<string, double> AxisScores,
    IReadOnlyList<int> RepresentativePlayerIds);

public sealed record Neighbor(int PlayerId, double Similarity);

public sealed record ScoreBreakdown(
    int PlayerId,
    double Score,
    IReadOnlyDictionary<string, double> Contributions);

public sealed record RecruitmentCohort(
    RecruitmentPopulation Population,
    NormalizationMode Mode,
    EligibilityPreset Preset,
    IReadOnlyList<FeatureVector> Eligible,
    IReadOnlyList<(int PlayerId, string Reason)> Excluded,
    double? TimeCoverage);

public sealed record RecruitmentModel(
    RecruitmentCohort Cohort,
    ScaledMatrix Scaled,
    KSelection KSelection,
    IReadOnlyList<ClusterProfile> Profiles,
    int[] ClusterOfRow)
{
    /// <summary>
    /// True when this model carries a clustering a caller can name a group with: a selected
    /// <c>KSelection.K</c>, at least one profile, and a <c>ClusterOfRow</c> that lines up
    /// with the eligible rows it indexes.
    /// <para>
    /// It lives on the model rather than in a view because both the Similarite and the
    /// Recherche sub-tabs gate one filter on it — "meme profil type" and the profile
    /// criterion — and two copies of the predicate would drift. Every other part of those
    /// two views works without it: ranking cosine distances and min-maxing weighted
    /// features need no segmentation.
    /// </para>
    /// <para>
    /// A false reading is legitimate, not an error: with playing-time coverage at 4.1 % for
    /// season 2025-2026 a cohort that does not segment is the ordinary reading of the
    /// current season.
    /// </para>
    /// </summary>
    public bool HasUsableClustering =>
        KSelection.K is not null
        && Profiles.Count > 0
        && ClusterOfRow.Length == Cohort.Eligible.Count;
}
