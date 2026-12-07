using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for ClusterLabeler (Task 7).
//
// Design decisions documented here:
//   - Absent feature code in axis: skip it, average over those present.
//     If no features from the axis are present → axis score = 0.0 (neutral).
//   - Equal absolute value tie-break for dominant axis: the axis that appears
//     first in the axis definition list (FieldAxes / GkAxes order) wins.
//     This ensures Label is deterministic regardless of Dictionary iteration.
//   - GK_EXPOSURE is neutral: never the primary name when another axis exceeds
//     the threshold, but may appear as a secondary qualifier.
//   - Secondary qualifier appended lowercase (first char lowercased).
//
// Broken-impl column (what a wrong implementation produces instead):
//   ComputeAxes_UsesMeanNotSum
//       → CREATION and DEFENSIVE_VOLUME would be equal (both 2.0 by sum)
//   ComputeAxes_InvertedFeaturesCountNegatively
//       → BALL_SECURITY = +1.0 instead of -1.0
//   ComputeAxes_Goalkeeper_ExposureIsShotsFacedOnly
//       → Axis score differs from raw GK_SHOTS_FACED z if extra codes counted
//   Label_MapsDominantAxisAndSign (each row)
//       → Wrong French string or sign-flipped string
//   Label_AllAxesBelowThreshold_IsProfilMedian
//       → Returns a profile name (e.g. "Scoreuse") instead of "Profil médian"
//   Label_NegativeDominantAxis_NeverNamesMur
//       → Returns "Mur" (ignores sign)
//   Label_NegativeShotStopping_IsGardienneEnDifficulte
//       → Returns "Mur" (ignores sign)
//   Label_ExposureDominant_OnlyWhenNoOtherAxisQualifies
//       → Case 1: returns "Profil médian" or wrong name;
//         Case 2: "Gardienne très sollicitée" as primary (or just "Mur" with no qualifier)
//   Label_ExposureAsSecondaryQualifier_IsRetained
//       → Returns "Mur" (exposure suppressed as secondary) instead of full composite string
//   Label_SecondAxisAboveThreshold_IsAppendedAsQualifier
//       → Returns "Scoreuse" without qualifier
//   CanonicalOrder_SortsFieldByOffensiveProduction
//       → Returns [0, 1] instead of [1, 0]
//   CanonicalOrder_SortsGoalkeepersBySaveRate
//       → Wrong order of cluster indices
//   CanonicalOrder_IdenticalCentroids_IsTotalAndStable
//       → Non-total sort; could return [2, 1, 0] or be unstable across calls
//   CanonicalOrder_IsInvariantToInputClusterNumbering
//       → Different centroids land in canonical position after permuting input
// ──────────────────────────────────────────────────────────────────────────────

public class RecruitmentClusterLabelerTests
{
    private static readonly IReadOnlyList<string> FieldCodes =
        RecruitmentFeatureSet.FieldClustered.Select(f => f.Code).ToList().AsReadOnly();

    private static readonly IReadOnlyList<string> GkCodes =
        RecruitmentFeatureSet.GoalkeeperClustered.Select(f => f.Code).ToList().AsReadOnly();

    // ── ComputeAxes ──────────────────────────────────────────────────────────

    [Fact]
    public void ComputeAxes_UsesMeanNotSum()
    {
        // CREATION has 2 features (ASSISTS, ASSIST_TURNOVER_RATIO), all positive.
        // DEFENSIVE_VOLUME has 4 features (INTERCEPTIONS, BLOCKS, NEUTRALISATIONS, FOULS_PROVOKED).
        // Set all CREATION features to 1.0 and all DEFENSIVE_VOLUME features to 0.5.
        //   Mean: CREATION=1.0, DEFENSIVE_VOLUME=0.5  (they differ)
        //   Sum:  CREATION=2.0, DEFENSIVE_VOLUME=2.0  (bug: they appear equal)
        var centroid = FieldCodes.Select(c => c switch
        {
            "ASSISTS" or "ASSIST_TURNOVER_RATIO" => 1.0,
            "INTERCEPTIONS" or "BLOCKS" or "NEUTRALISATIONS" or "FOULS_PROVOKED" => 0.5,
            _ => 0.0
        }).ToArray();

        var axes = ClusterLabeler.ComputeAxes(centroid, FieldCodes, RecruitmentPopulation.Field);

        Assert.Equal(1.0, axes["CREATION"], precision: 10);
        Assert.Equal(0.5, axes["DEFENSIVE_VOLUME"], precision: 10);
    }

    [Fact]
    public void ComputeAxes_InvertedFeaturesCountNegatively()
    {
        // BALL_SECURITY: TURNOVERS, MISSED_SHOTS, MISSED_7M are inverted.
        // All three features at z=1.0 → mean = (-1 -1 -1) / 3 = -1.0
        var centroid = FieldCodes.Select(c => c is "TURNOVERS" or "MISSED_SHOTS" or "MISSED_7M"
            ? 1.0 : 0.0).ToArray();

        var axes = ClusterLabeler.ComputeAxes(centroid, FieldCodes, RecruitmentPopulation.Field);

        Assert.Equal(-1.0, axes["BALL_SECURITY"], precision: 10);
    }

    [Fact]
    public void ComputeAxes_Goalkeeper_ExposureIsShotsFacedOnly()
    {
        // GK_EXPOSURE has exactly one feature: GK_SHOTS_FACED.
        // Any other features mistakenly included would dilute the score.
        var centroid = GkCodes.Select(c => c == "GK_SHOTS_FACED" ? 2.0 : 0.0).ToArray();

        var axes = ClusterLabeler.ComputeAxes(centroid, GkCodes, RecruitmentPopulation.Goalkeeper);

        Assert.Equal(2.0, axes["GK_EXPOSURE"], precision: 10);
    }

    // ── Label — (axis, sign) table, all 22 pairs ─────────────────────────────

    public static IEnumerable<object[]> LabelData()
    {
        // Field axes — 12 pairs
        yield return ["OFFENSIVE_VOLUME",   0.9, RecruitmentPopulation.Field,       "Scoreuse"];
        yield return ["OFFENSIVE_VOLUME",  -0.9, RecruitmentPopulation.Field,       "Faible volume offensif"];
        yield return ["CREATION",           0.9, RecruitmentPopulation.Field,       "Créatrice"];
        yield return ["CREATION",          -0.9, RecruitmentPopulation.Field,       "Peu créatrice"];
        yield return ["SHOT_EFFICIENCY",    0.9, RecruitmentPopulation.Field,       "Finisseuse efficace"];
        yield return ["SHOT_EFFICIENCY",   -0.9, RecruitmentPopulation.Field,       "Finition fragile"];
        yield return ["BALL_SECURITY",      0.9, RecruitmentPopulation.Field,       "Joueuse sûre"];
        yield return ["BALL_SECURITY",     -0.9, RecruitmentPopulation.Field,       "Joueuse déchet"];
        yield return ["DEFENSIVE_VOLUME",   0.9, RecruitmentPopulation.Field,       "Spécialiste défense"];
        yield return ["DEFENSIVE_VOLUME",  -0.9, RecruitmentPopulation.Field,       "Apport défensif limité"];
        yield return ["DISCIPLINE",         0.9, RecruitmentPopulation.Field,       "Joueuse disciplinée"];
        yield return ["DISCIPLINE",        -0.9, RecruitmentPopulation.Field,       "Joueuse sanctionnée"];
        // GK axes — 10 pairs
        yield return ["GK_SHOT_STOPPING",   0.9, RecruitmentPopulation.Goalkeeper, "Mur"];
        yield return ["GK_SHOT_STOPPING",  -0.9, RecruitmentPopulation.Goalkeeper, "Gardienne en difficulté"];
        yield return ["GK_PENALTY_SPECIALTY", 0.9, RecruitmentPopulation.Goalkeeper, "Spécialiste 7m"];
        yield return ["GK_PENALTY_SPECIALTY", -0.9, RecruitmentPopulation.Goalkeeper, "Vulnérable sur 7m"];
        yield return ["GK_TIGHTNESS",       0.9, RecruitmentPopulation.Goalkeeper, "Gardienne étanche"];
        yield return ["GK_TIGHTNESS",      -0.9, RecruitmentPopulation.Goalkeeper, "Gardienne perméable"];
        yield return ["GK_RELAUNCH",        0.9, RecruitmentPopulation.Goalkeeper, "Relanceuse"];
        yield return ["GK_RELAUNCH",       -0.9, RecruitmentPopulation.Goalkeeper, "Relance limitée"];
        // GK_EXPOSURE — only dominant when no other GK axis exceeds threshold (others left at 0.0)
        yield return ["GK_EXPOSURE",        0.9, RecruitmentPopulation.Goalkeeper, "Gardienne très sollicitée"];
        yield return ["GK_EXPOSURE",       -0.9, RecruitmentPopulation.Goalkeeper, "Gardienne peu sollicitée"];
    }

    [Theory]
    [MemberData(nameof(LabelData))]
    public void Label_MapsDominantAxisAndSign(
        string axis, double z, RecruitmentPopulation pop, string expected)
    {
        // One axis dominant, all others at 0.0 (below threshold)
        var allAxes = ClusterLabeler.AxisNames(pop);
        var axes = allAxes.ToDictionary(a => a, a => a == axis ? z : 0.0);

        Assert.Equal(expected, ClusterLabeler.Label(axes, pop));
    }

    [Fact]
    public void Label_AllAxesBelowThreshold_IsProfilMedian()
    {
        var axes = ClusterLabeler.AxisNames(RecruitmentPopulation.Field)
            .ToDictionary(a => a, _ => 0.3);

        Assert.Equal("Profil médian", ClusterLabeler.Label(axes, RecruitmentPopulation.Field));
    }

    [Fact]
    public void Label_NegativeDominantAxis_NeverNamesMur()
    {
        // GK_SHOT_STOPPING strongly negative → must NOT return "Mur"
        var axes = ClusterLabeler.AxisNames(RecruitmentPopulation.Goalkeeper)
            .ToDictionary(a => a, _ => 0.0);
        axes["GK_SHOT_STOPPING"] = -0.9;

        var label = ClusterLabeler.Label(axes, RecruitmentPopulation.Goalkeeper);

        Assert.DoesNotContain("Mur", label);
    }

    [Fact]
    public void Label_NegativeShotStopping_IsGardienneEnDifficulte()
    {
        var axes = ClusterLabeler.AxisNames(RecruitmentPopulation.Goalkeeper)
            .ToDictionary(a => a, _ => 0.0);
        axes["GK_SHOT_STOPPING"] = -0.9;

        Assert.Equal("Gardienne en difficulté", ClusterLabeler.Label(axes, RecruitmentPopulation.Goalkeeper));
    }

    [Fact]
    public void Label_ExposureDominant_OnlyWhenNoOtherAxisQualifies()
    {
        // Case 1: only GK_EXPOSURE above threshold → exposure names it
        var axes1 = ClusterLabeler.AxisNames(RecruitmentPopulation.Goalkeeper)
            .ToDictionary(a => a, _ => 0.0);
        axes1["GK_EXPOSURE"] = 0.9;

        Assert.Equal("Gardienne très sollicitée",
            ClusterLabeler.Label(axes1, RecruitmentPopulation.Goalkeeper));

        // Case 2: GK_EXPOSURE dominant in absolute value, but GK_SHOT_STOPPING also above threshold
        // → GK_SHOT_STOPPING must be the PRIMARY name (exposure is NOT the primary)
        var axes2 = ClusterLabeler.AxisNames(RecruitmentPopulation.Goalkeeper)
            .ToDictionary(a => a, _ => 0.0);
        axes2["GK_EXPOSURE"]      = 0.9;
        axes2["GK_SHOT_STOPPING"] = 0.7;

        var label2 = ClusterLabeler.Label(axes2, RecruitmentPopulation.Goalkeeper);
        // Full string: GK_SHOT_STOPPING primary, GK_EXPOSURE secondary qualifier
        Assert.Equal("Mur · gardienne très sollicitée", label2);
    }

    [Fact]
    public void Label_ExposureAsSecondaryQualifier_IsRetained()
    {
        // GK_SHOT_STOPPING=0.9 dominant → "Mur"
        // GK_EXPOSURE=0.7 secondary (above threshold) → "gardienne très sollicitée"
        // A broken implementation that suppresses GK_EXPOSURE as secondary would return "Mur".
        var axes = ClusterLabeler.AxisNames(RecruitmentPopulation.Goalkeeper)
            .ToDictionary(a => a, _ => 0.0);
        axes["GK_SHOT_STOPPING"] = 0.9;
        axes["GK_EXPOSURE"]      = 0.7;

        Assert.Equal("Mur · gardienne très sollicitée",
            ClusterLabeler.Label(axes, RecruitmentPopulation.Goalkeeper));
    }

    [Fact]
    public void Label_SecondAxisAboveThreshold_IsAppendedAsQualifier()
    {
        // OFFENSIVE_VOLUME=0.9 (primary), BALL_SECURITY=0.7 (secondary, above threshold)
        // → "Scoreuse · joueuse sûre"  (secondary lowercased first char)
        var axes = ClusterLabeler.AxisNames(RecruitmentPopulation.Field)
            .ToDictionary(a => a, _ => 0.0);
        axes["OFFENSIVE_VOLUME"] = 0.9;
        axes["BALL_SECURITY"]    = 0.7;

        Assert.Equal("Scoreuse · joueuse sûre",
            ClusterLabeler.Label(axes, RecruitmentPopulation.Field));
    }

    // ── CanonicalOrder ───────────────────────────────────────────────────────

    [Fact]
    public void CanonicalOrder_SortsFieldByOffensiveProduction()
    {
        // Cluster 0: low offensive production (GOALS_IN_PLAY = -1)
        // Cluster 1: high offensive production (GOALS_IN_PLAY = +1)
        // Expected canonical order: [1, 0]
        double[][] centroids =
        [
            FieldCodes.Select(c => c == "GOALS_IN_PLAY" ? -1.0 : 0.0).ToArray(),
            FieldCodes.Select(c => c == "GOALS_IN_PLAY" ?  1.0 : 0.0).ToArray(),
        ];
        int[] sizes = [5, 5];

        var order = ClusterLabeler.CanonicalOrder(centroids, sizes, FieldCodes, RecruitmentPopulation.Field);

        Assert.Equal(1, order[0]);
        Assert.Equal(0, order[1]);
    }

    [Fact]
    public void CanonicalOrder_SortsGoalkeepersBySaveRate()
    {
        // Three GK clusters with distinct GK_SAVE_RATE z-scores: 0.5, -0.5, 1.5
        // Expected canonical order: [2 (1.5), 0 (0.5), 1 (-0.5)]
        double[][] centroids =
        [
            GkCodes.Select(c => c == "GK_SAVE_RATE" ?  0.5 : 0.0).ToArray(),
            GkCodes.Select(c => c == "GK_SAVE_RATE" ? -0.5 : 0.0).ToArray(),
            GkCodes.Select(c => c == "GK_SAVE_RATE" ?  1.5 : 0.0).ToArray(),
        ];
        int[] sizes = [5, 5, 5];

        var order = ClusterLabeler.CanonicalOrder(centroids, sizes, GkCodes, RecruitmentPopulation.Goalkeeper);

        Assert.Equal(2, order[0]);
        Assert.Equal(0, order[1]);
        Assert.Equal(1, order[2]);
    }

    [Fact]
    public void CanonicalOrder_IdenticalCentroids_IsTotalAndStable()
    {
        // All three clusters have identical centroids (all zeros) and identical sizes.
        // Only the ascending-index tie-break can distinguish them → [0, 1, 2].
        // Run twice to verify stability (non-total order could produce different permutations).
        var zero = FieldCodes.Select(_ => 0.0).ToArray();
        double[][] centroids = [zero, zero, zero];
        int[] sizes = [5, 5, 5];

        var order1 = ClusterLabeler.CanonicalOrder(centroids, sizes, FieldCodes, RecruitmentPopulation.Field);
        var order2 = ClusterLabeler.CanonicalOrder(centroids, sizes, FieldCodes, RecruitmentPopulation.Field);

        Assert.Equal(order1, order2);
        Assert.Equal<int[]>([0, 1, 2], order1);
    }

    [Fact]
    public void CanonicalOrder_IsInvariantToInputClusterNumbering()
    {
        // Three field centroids with clearly different offensive production:
        //   "high" (GOALS_IN_PLAY=2), "mid" (all zeros), "low" (GOALS_IN_PLAY=-2)
        //
        // Original ordering:  [high=0, mid=1, low=2]  → canonical [0,1,2]
        // Permuted ordering:  [mid=0,  low=1, high=2] → canonical [2,0,1]
        //
        // In both cases the centroid VALUES at each canonical position must be identical.
        double[] high = FieldCodes.Select(c => c == "GOALS_IN_PLAY" ?  2.0 : 0.0).ToArray();
        double[] mid  = FieldCodes.Select(_ => 0.0).ToArray();
        double[] low  = FieldCodes.Select(c => c == "GOALS_IN_PLAY" ? -2.0 : 0.0).ToArray();
        int[] sizes   = [5, 5, 5];

        double[][] original = [high, mid, low];
        double[][] permuted = [mid,  low, high];

        var o1 = ClusterLabeler.CanonicalOrder(original, sizes, FieldCodes, RecruitmentPopulation.Field);
        var o2 = ClusterLabeler.CanonicalOrder(permuted, sizes, FieldCodes, RecruitmentPopulation.Field);

        // Canonical position 0 → same centroid values
        Assert.Equal(original[o1[0]], permuted[o2[0]]);
        Assert.Equal(original[o1[1]], permuted[o2[1]]);
        Assert.Equal(original[o1[2]], permuted[o2[2]]);
    }

    // ── Cross-population code resolution ─────────────────────────────────────
    //
    // ComputeAxes was the last code-to-index resolution in the feature that
    // resolved silently. StandardScaler.ResolveIndices, RecruitmentScoring.Score
    // and RecruitmentSearch.ResolveThresholds all throw on a code that does not
    // belong to the population; this one skipped, and an axis left with no
    // present feature was emitted as 0.0.
    //
    // All current call sites pass the model's own FeatureCodes, so there was no
    // live bug. The point is the failure mode if one ever stops: every axis 0.0,
    // so every centroid plots exactly on the line labelled "moyenne de la
    // cohorte", every profile is named "Profil médian" and every card's bar sits
    // at zero — a complete, plausible-looking screen with no exception anywhere.
    // RecruitmentProfilesView.IsPlottable cannot catch it either: ComputeAxes
    // always emits all of its own population's axis keys, so its ContainsKey
    // check is vacuous.

    [Fact]
    public void ComputeAxes_FieldCodesAgainstGoalkeeperAxes_Throws()
    {
        var centroid = new double[FieldCodes.Count];

        var ex = Assert.Throws<ArgumentException>(() => ClusterLabeler.ComputeAxes(
            centroid, FieldCodes, RecruitmentPopulation.Goalkeeper));

        // The population has to be named: the codes are perfectly valid, just not
        // for this population, so a message about an unknown code would send the
        // reader hunting for a typo that is not there.
        Assert.Contains("Goalkeeper", ex.Message);
    }

    [Fact]
    public void ComputeAxes_GoalkeeperCodesAgainstFieldAxes_Throws()
    {
        var gkCodes = RecruitmentFeatureSet
            .Clustered(RecruitmentPopulation.Goalkeeper)
            .Select(f => f.Code)
            .ToList();
        var centroid = new double[gkCodes.Count];

        var ex = Assert.Throws<ArgumentException>(() => ClusterLabeler.ComputeAxes(
            centroid, gkCodes, RecruitmentPopulation.Field));

        Assert.Contains("Field", ex.Message);
    }

    [Fact]
    public void ComputeAxes_PartiallyCoveredAxis_StillAveragesOverWhatIsPresent()
    {
        // The guard is on an axis with NO present feature, not on a partial one.
        // GOALS_7M is dropped, so OFFENSIVE_VOLUME keeps only GOALS_IN_PLAY while
        // every other axis stays fully covered. Averaging over what is present
        // remains legitimate, and this pins that the throw did not tighten into
        // rejecting partial coverage.
        var codes = FieldCodes.Where(code => code != "GOALS_7M").ToList();
        Assert.Equal(FieldCodes.Count - 1, codes.Count);

        var centroid = new double[codes.Count];
        for (int i = 0; i < centroid.Length; i++) centroid[i] = 2.0;

        var axes = ClusterLabeler.ComputeAxes(centroid, codes, RecruitmentPopulation.Field);

        // GOALS_IN_PLAY alone, so the mean is its own z-score rather than a value
        // halved by a feature that is not there.
        Assert.Equal(2.0, axes["OFFENSIVE_VOLUME"], precision: 9);
        Assert.All(axes.Values, value => Assert.True(double.IsFinite(value)));
    }
}
