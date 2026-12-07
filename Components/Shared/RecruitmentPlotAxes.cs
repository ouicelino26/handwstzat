using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Components.Shared;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentPlotAxes — Task 11: the two axes the cluster map is drawn on.
//
// This type selects two axes out of ClusterLabeler.ComputeAxes and gives them
// French labels.  It contains no arithmetic of its own, and that is the point:
// the profile NAMES ("Scoreuse", "Specialiste defense", "Mur") come from
// ClusterLabeler's axis scores, so the map has to be drawn on those same
// scores.  A second definition of "offensive volume" here would let a cluster
// named "Scoreuse" sit at the low end of the map's offensive axis, and the
// screen would contradict itself.
//
// Axis assignment (§7.7), never a PCA component — a coach has to be able to
// read the axis aloud:
//   Field       X = DEFENSIVE_VOLUME   Y = OFFENSIVE_VOLUME
//   Goalkeeper  X = GK_EXPOSURE        Y = GK_SHOT_STOPPING
//
// GK_EXPOSURE is a neutral volume axis (ClusterLabeler.cs:13, :168-176): a
// keeper who faces many shots is not thereby good or bad, so its label says
// "sollicitation" and never names a performance.
// ──────────────────────────────────────────────────────────────────────────────

public static class RecruitmentPlotAxes
{
    public const string FieldX = "DEFENSIVE_VOLUME";
    public const string FieldY = "OFFENSIVE_VOLUME";
    public const string GoalkeeperX = "GK_EXPOSURE";
    public const string GoalkeeperY = "GK_SHOT_STOPPING";

    /// <summary>
    /// The two axis codes the population is plotted on, X first.
    /// </summary>
    public static (string X, string Y) AxisCodes(RecruitmentPopulation population) =>
        population == RecruitmentPopulation.Field ? (FieldX, FieldY) : (GoalkeeperX, GoalkeeperY);

    /// <summary>
    /// Projects a z-score vector — a cohort row or a cluster centroid — onto the two
    /// plotted axes, by computing every axis with
    /// <see cref="ClusterLabeler.ComputeAxes"/> and selecting two of them.  The axis
    /// semantics (mean over the axis's features, inverted features negated, absent
    /// codes skipped) are ClusterLabeler's and are documented there.
    /// </summary>
    public static (double X, double Y) Project(
        double[] vectorZ, IReadOnlyList<string> featureCodes, RecruitmentPopulation population)
    {
        IReadOnlyDictionary<string, double> axes =
            ClusterLabeler.ComputeAxes(vectorZ, featureCodes, population);

        var (x, y) = AxisCodes(population);

        // ComputeAxes assigns every axis of the population, so both codes are present.
        return (axes[x], axes[y]);
    }

    /// <summary>
    /// Labels for the X and Y axes of the population, built from
    /// <see cref="AxisCodes"/> so that a label can never describe the other axis.
    /// </summary>
    public static (string XLabel, string YLabel) AxisLabels(RecruitmentPopulation population)
    {
        var (x, y) = AxisCodes(population);
        return ($"{AxisLabel(x)} (z)", $"{AxisLabel(y)} (z)");
    }

    /// <summary>
    /// French label of one <see cref="ClusterLabeler"/> axis code, for the map axes and
    /// for the axis readings on the cluster cards.  An unknown code is returned
    /// unchanged rather than dropped: an axis added to ClusterLabeler later must still
    /// appear, visibly unlabelled, instead of silently vanishing from the cards.
    /// </summary>
    public static string AxisLabel(string axisCode) => axisCode switch
    {
        // Field
        "OFFENSIVE_VOLUME" => "Volume offensif",
        "CREATION" => "Creation",
        "SHOT_EFFICIENCY" => "Efficacite de tir",
        "BALL_SECURITY" => "Securite de balle",
        "DEFENSIVE_VOLUME" => "Volume defensif",
        "DISCIPLINE" => "Discipline",

        // Goalkeeper
        "GK_SHOT_STOPPING" => "Arrets, volume et taux",
        "GK_PENALTY_SPECIALTY" => "Specialite 7m",
        "GK_EXPOSURE" => "Sollicitation, tirs subis",
        "GK_TIGHTNESS" => "Etancheite",
        "GK_RELAUNCH" => "Relance",

        _ => axisCode
    };
}
