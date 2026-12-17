using System.Collections.ObjectModel;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Components.Shared;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentProfilesView — Task 11: the view models of the Profils sub-tab.
//
// The two components of this sub-tab (RecruitmentClusterMap and
// RecruitmentClusterCard) are [Parameter]-driven and hold no logic; everything
// they display is computed here, where it can be tested.
//
// What this file deliberately does NOT do:
//  - It computes no axis: RecruitmentPlotAxes.Project calls
//    ClusterLabeler.ComputeAxes, so the map is drawn on the very scores the
//    profile names come from.
//  - It selects and ranks no representative: ClusterProfile.Representative-
//    PlayerIds is Task 7's output, already ordered by (distance to centroid,
//    PlayerId), and is surfaced in that order.
//  - It orders no cluster: ClusterProfile.ClusterId is the canonical rank
//    (ClusterLabeler.CanonicalOrder, applied in RecruitmentModelService.Build),
//    Model.Profiles arrives in that order, and colour and marker shape are keyed
//    on that id — so both are stable for a given model.
//
// House rules honoured:
//  - ClusterOfRow uses -1 for "no cluster" and 0 is a real cluster id, so
//    absence is tested against RecruitmentModelService.NoCluster and never
//    against 0 (RecruitmentModelService.cs:98-99).
//  - A z-score of 0 is a real reading — the cohort mean, which is also the value
//    neutral imputation produces (StandardScaler.cs:15) — so it is never used as
//    a stand-in for a missing value.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>One cohort member, placed on the two plotted axes in SVG user units.</summary>
public sealed record RecruitmentPlotPoint(
    int PlayerId,
    int ClusterId,
    double X,
    double Y,
    bool IsHighlightTeam);

/// <summary>One cluster: its members and its centroid, in SVG user units.</summary>
public sealed record RecruitmentPlotSeries(
    int ClusterId,
    string Name,
    int Size,
    double CentroidX,
    double CentroidY,
    IReadOnlyList<RecruitmentPlotPoint> Points);

/// <summary>
/// Everything the scatter plot draws.  <see cref="Description"/> is its text
/// alternative, and <see cref="ZeroX"/> / <see cref="ZeroY"/> locate the cohort mean,
/// which the bounds always contain.
/// </summary>
public sealed record RecruitmentPlotModel(
    IReadOnlyList<RecruitmentPlotSeries> Series,
    string XLabel,
    string YLabel,
    double ZeroX,
    double ZeroY,
    int PlottedCount,
    int UnplottedCount,
    string Description,
    IReadOnlyDictionary<int, RecruitmentPointLabel> Labels);

/// <summary>
/// One axis of a cluster centroid. <paramref name="PlotAxis"/> is "X" or "Y" for the
/// two axes the map is drawn on, and null for the axes that only drive the name.
/// </summary>
public sealed record RecruitmentClusterAxisReading(
    string Code,
    string Label,
    double Score,
    string? PlotAxis);

/// <summary>A player listed on a cluster card.</summary>
public sealed record RecruitmentClusterMember(
    int PlayerId,
    string Name,
    string? TeamName,
    bool IsHighlightTeam);

/// <summary>
/// One cluster card: the non-visual path to everything the map shows, plus the
/// detail the map cannot carry.
/// </summary>
public sealed record RecruitmentClusterCardModel(
    int ClusterId,
    string Name,
    int Size,
    double PlotX,
    double PlotY,
    string XLabel,
    string YLabel,
    IReadOnlyList<RecruitmentClusterAxisReading> Axes,
    IReadOnlyList<RecruitmentClusterMember> Representatives,
    IReadOnlyList<RecruitmentClusterMember> HighlightTeamMembers);

/// <summary>
/// What the map reports about one plotted player when she is pointed at.  The axis
/// figures are the z-scores the plot is drawn from, not the SVG coordinates the marker
/// sits at: the readout is a reading of the cohort, and a pixel is not.
/// </summary>
public sealed record RecruitmentPointLabel(
    int PlayerId,
    string Name,
    string? TeamName,
    string? PositionName,
    int? Age,
    int ClusterId,
    string ProfileName,
    double AxisX,
    double AxisY,
    bool IsHighlightTeam);

/// <summary>
/// One clustered feature as the pinned sheet shows it: what the player measured, the
/// cohort mean she is compared to, and the signed deviation in standard deviations.
/// <para>
/// <see cref="Value"/> and <see cref="Z"/> are null together, and exactly when the
/// feature was not measured for this player.  That case is unreadable from the z-score:
/// <c>StandardScaler</c> imputes an absent value to the cohort mean, which puts its
/// z at exactly 0.0 — and a genuine reading at the mean is also 0.0.  So absence is
/// taken from <c>FeatureVector.Raw</c> and never from the z, per this file's header.
/// </para>
/// <para>
/// <see cref="HasSpread"/> is false for a degenerate column, where the cohort has no
/// dispersion at all and <c>StandardScaler</c> outputs zeros for everyone.  A z of 0.00
/// there says nothing about the player, so the sheet must not read it as "at the cohort
/// mean" either.
/// </para>
/// </summary>
public sealed record RecruitmentSheetFeature(
    string Code,
    string Label,
    double? Value,
    double CohortMean,
    double? Z,
    bool HasSpread,
    bool IsRate,
    bool LowerIsBetter)
{
    /// <summary>
    /// True when the deviation favours the player, false when it counts against her, and
    /// null when there is nothing to judge: an unmeasured feature, a cohort with no
    /// dispersion, or a deviation inside the neutral band.
    /// <para>
    /// <c>LowerIsBetter</c> decides the sign, which is the whole point of carrying it:
    /// a turnover rate one standard deviation ABOVE the cohort is a worse player, and a
    /// sheet that painted every positive deviation as a strength would invert the reading
    /// of the four features the feature set marks that way.
    /// </para>
    /// </summary>
    public bool? IsFavourable =>
        !HasSpread || Z is not { } z || Math.Abs(z) < RecruitmentProfilesView.SheetNeutralBand
            ? null
            : LowerIsBetter ? z < 0.0 : z > 0.0;
}

/// <summary>
/// The pinned sheet of one plotted player: who she is, which profile she fell in, how
/// typical of it she is, and every clustered feature against the cohort.
/// </summary>
public sealed record RecruitmentPlayerSheetModel(
    int PlayerId,
    string Name,
    string? TeamName,
    string? PositionName,
    int? Age,
    bool IsHighlightTeam,
    int ClusterId,
    string ProfileName,
    string XLabel,
    double AxisX,
    string YLabel,
    double AxisY,
    double DistanceToCentroid,
    int MeasuredCount,
    NormalizationMode Mode,
    IReadOnlyList<RecruitmentSheetFeature> Features);

public static class RecruitmentProfilesView
{
    /// <summary>
    /// |z| under which the sheet calls a deviation neither a strength nor a weakness.
    /// It only decides <see cref="RecruitmentSheetFeature.IsFavourable"/> — the signed
    /// number is always shown, and never rounded to zero.
    /// </summary>
    public const double SheetNeutralBand = 0.25;

    // ── Plot geometry, in SVG user units ─────────────────────────────────────

    public const double ViewWidth = 760.0;
    public const double ViewHeight = 480.0;
    public const double FrameLeft = 76.0;
    public const double FrameRight = 744.0;
    public const double FrameTop = 20.0;
    public const double FrameBottom = 420.0;

    /// <summary>
    /// Padding added around the extreme values, as a share of the data range, with a
    /// floor so that a tight cluster still gets some margin.
    /// </summary>
    private const double PaddingShare = 0.08;
    private const double MinimumPadding = 0.2;

    /// <summary>
    /// |z| under which an axis is described as "at the cohort mean" in the text
    /// alternative.  It only affects that prose: the plotted coordinates and the
    /// numbers on the cards are never rounded to zero.
    /// </summary>
    private const double NeutralBand = 0.05;

    // ── Cluster marker: colour AND shape, never colour alone ─────────────────

    /// <summary>
    /// Okabe-Ito qualitative palette (the eight non-black entries), chosen because it
    /// stays distinguishable under deuteranopia, protanopia and tritanopia.  It is
    /// indexed by the canonical cluster id, so a cluster keeps its colour for a given
    /// model.  Eight entries cover every k the selector can return
    /// (<c>SilhouetteSelector.MaxK</c> = 8) without wrapping.
    /// </summary>
    private static readonly string[] Palette =
    [
        "#e69f00", "#56b4e9", "#009e73", "#f0e442",
        "#0072b2", "#d55e00", "#cc79a7", "#999999"
    ];

    /// <summary>
    /// Marker shape names, in the same order as the <c>recruitment-marker-N</c> shapes
    /// defined in RecruitmentClusterMap's SVG defs.  Shape is the second, colour-free
    /// encoding of cluster identity.
    /// </summary>
    private static readonly string[] ShapeNames =
    [
        "rond", "carre", "triangle", "losange",
        "triangle inverse", "croix", "etoile", "hexagone"
    ];

    /// <summary>
    /// The same eight shapes as SVG paths, centred on (0, 0), one per entry of
    /// <see cref="ShapeNames"/> and in the same order.  Literal strings: an SVG number
    /// written with a decimal comma is invalid, so no coordinate here is formatted at
    /// runtime.
    /// </summary>
    private static readonly string[] ShapePaths =
    [
        "M -4.6 0 A 4.6 4.6 0 1 0 4.6 0 A 4.6 4.6 0 1 0 -4.6 0 Z",
        "M -3.9 -3.9 H 3.9 V 3.9 H -3.9 Z",
        "M 0 -5 L 4.4 2.7 L -4.4 2.7 Z",
        "M 0 -5.2 L 4.6 0 L 0 5.2 L -4.6 0 Z",
        "M 0 5 L -4.4 -2.7 L 4.4 -2.7 Z",
        "M -4.8 -1.5 H -1.5 V -4.8 H 1.5 V -1.5 H 4.8 V 1.5 H 1.5 V 4.8 H -1.5 V 1.5 H -4.8 Z",
        "M 0 -5.4 L 1.5 -1.5 L 5.4 0 L 1.5 1.5 L 0 5.4 L -1.5 1.5 L -5.4 0 L -1.5 -1.5 Z",
        "M -2.4 -4.2 H 2.4 L 4.8 0 L 2.4 4.2 H -2.4 L -4.8 0 Z"
    ];

    public static int MarkerCount => Palette.Length;

    /// <summary>
    /// Colour of a cluster, derived from its canonical id alone — so it is stable for a
    /// given model and independent of the profile's name, size or render order.
    /// </summary>
    public static string ClusterColor(int canonicalClusterId) =>
        Palette[MarkerIndex(canonicalClusterId)];

    /// <summary>Index of the cluster's marker shape, from the same canonical id.</summary>
    public static int ClusterShape(int canonicalClusterId) => MarkerIndex(canonicalClusterId);

    /// <summary>Name of that shape, so the legend can name it in text.</summary>
    public static string ClusterShapeName(int canonicalClusterId) =>
        ShapeNames[MarkerIndex(canonicalClusterId)];

    /// <summary>SVG path of one marker shape, by shape index.</summary>
    public static string MarkerPathOfShape(int shape) => ShapePaths[MarkerIndex(shape)];

    /// <summary>SVG path of a cluster's marker shape, by canonical cluster id.</summary>
    public static string MarkerPath(int canonicalClusterId) =>
        MarkerPathOfShape(ClusterShape(canonicalClusterId));

    // Euclidean remainder: a negative id — which no model produces, but which a caller
    // could pass — maps into range instead of throwing.
    private static int MarkerIndex(int canonicalClusterId) =>
        ((canonicalClusterId % Palette.Length) + Palette.Length) % Palette.Length;

    // ── Can this model be plotted at all? ────────────────────────────────────

    /// <summary>
    /// True when the model carries a clustering this view can draw.  The page already
    /// routes a null <c>KSelection.K</c> to its own NoValidClustering state before this
    /// sub-tab renders, so in normal operation this only guards against a model whose
    /// parallel arrays disagree, or whose axis scores belong to the other population —
    /// readings that would otherwise be an index-out-of-range, or a missing axis shown
    /// as a score of 0, halfway through the view.  RecruitmentClusterMap branches on it
    /// and renders a StateCard when it is false.
    /// </summary>
    public static bool IsPlottable(RecruitmentModel? model)
    {
        if (model is null || model.KSelection.K is null || model.Profiles.Count == 0)
        {
            return false;
        }

        int rows = model.Cohort.Eligible.Count;
        if (model.ClusterOfRow.Length != rows || model.Scaled.Values.Length != rows)
        {
            return false;
        }

        int features = model.Scaled.FeatureCodes.Count;
        var (xCode, yCode) = RecruitmentPlotAxes.AxisCodes(model.Cohort.Population);

        return model.Profiles.All(profile =>
            profile.CentroidZ.Length >= features
            && profile.AxisScores.ContainsKey(xCode)
            && profile.AxisScores.ContainsKey(yCode));
    }

    // ── The scatter plot ─────────────────────────────────────────────────────

    /// <summary>
    /// Builds the scatter plot, or returns null when <see cref="IsPlottable"/> is false.
    /// </summary>
    /// <param name="highlightTeamId">
    /// Team selected in the global scope.  It never filters the cohort (§7.1); it only
    /// marks its own players.
    /// </param>
    /// <param name="players">
    /// Identity of the rows the cohort was built from, keyed by PlayerId.  Only the team
    /// is read here; the cards read the names.
    /// </param>
    public static RecruitmentPlotModel? BuildPlot(
        RecruitmentModel? model,
        int? highlightTeamId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players)
    {
        if (!IsPlottable(model))
        {
            return null;
        }

        RecruitmentPopulation population = model!.Cohort.Population;
        IReadOnlyList<string> codes = model.Scaled.FeatureCodes;
        var (xLabel, yLabel) = RecruitmentPlotAxes.AxisLabels(population);

        // Profiles arrive in canonical order and keep it; the lookup exists so a point is
        // attached by cluster id rather than by position in the list.
        var byCluster = new Dictionary<int, List<RecruitmentPlotPoint>>(model.Profiles.Count);
        foreach (ClusterProfile profile in model.Profiles)
        {
            byCluster[profile.ClusterId] = [];
        }

        var raw = new List<(int ClusterId, int PlayerId, double X, double Y, bool Highlight)>(
            model.Cohort.Eligible.Count);
        int unplotted = 0;

        for (int row = 0; row < model.ClusterOfRow.Length; row++)
        {
            int cluster = model.ClusterOfRow[row];

            // -1 is "no cluster"; 0 is a real cluster id and must never be read as absent.
            if (cluster == RecruitmentModelService.NoCluster
                || !byCluster.ContainsKey(cluster)
                || model.Scaled.Values[row].Length < codes.Count)
            {
                unplotted++;
                continue;
            }

            int playerId = model.Cohort.Eligible[row].PlayerId;
            var (x, y) = RecruitmentPlotAxes.Project(model.Scaled.Values[row], codes, population);
            raw.Add((cluster, playerId, x, y, IsHighlightTeam(playerId, highlightTeamId, players)));
        }

        var centroids = new Dictionary<int, (double X, double Y)>(model.Profiles.Count);
        foreach (ClusterProfile profile in model.Profiles)
        {
            centroids[profile.ClusterId] =
                RecruitmentPlotAxes.Project(profile.CentroidZ, codes, population);
        }

        // Bounds over points and centroids, always widened to contain z = 0 so the cohort
        // mean is on screen: "above or below the cohort" is the whole reading of the map.
        // Enumerated through Profiles rather than through the dictionary's values, so no
        // result depends on hash order.
        var (minX, maxX) = Bounds(raw.Select(point => point.X)
            .Concat(model.Profiles.Select(profile => centroids[profile.ClusterId].X)));
        var (minY, maxY) = Bounds(raw.Select(point => point.Y)
            .Concat(model.Profiles.Select(profile => centroids[profile.ClusterId].Y)));

        foreach (var point in raw)
        {
            byCluster[point.ClusterId].Add(new RecruitmentPlotPoint(
                point.PlayerId,
                point.ClusterId,
                ScaleX(point.X, minX, maxX),
                ScaleY(point.Y, minY, maxY),
                point.Highlight));
        }

        var series = model.Profiles
            .Select(profile => new RecruitmentPlotSeries(
                profile.ClusterId,
                profile.Name,
                profile.Size,
                ScaleX(centroids[profile.ClusterId].X, minX, maxX),
                ScaleY(centroids[profile.ClusterId].Y, minY, maxY),
                byCluster[profile.ClusterId].AsReadOnly()))
            .ToList()
            .AsReadOnly();

        // The marked points come from highlightTeamId alone — no team NAME reaches this
        // layer — so the text alternative has to report them from the same count the
        // markers are drawn from, and nothing about the followed team may hang on a name.
        int followed = raw.Count(point => point.Highlight);

        // Built here rather than on demand because the axis z-scores a readout needs are
        // the ones already computed above: recomputing them per hover would re-run
        // ClusterLabeler.ComputeAxes on every mouse move across the plot.
        var profileNames = model.Profiles.ToDictionary(
            profile => profile.ClusterId, profile => profile.Name);
        var labels = new Dictionary<int, RecruitmentPointLabel>(raw.Count);
        foreach (var point in raw)
        {
            PlayerGlobalStatsDto? player =
                players is not null && players.TryGetValue(point.PlayerId, out PlayerGlobalStatsDto? found)
                    ? found
                    : null;

            labels[point.PlayerId] = new RecruitmentPointLabel(
                point.PlayerId,
                NameOf(player, point.PlayerId),
                player?.TeamName,
                player?.PositionName,
                player?.Age,
                point.ClusterId,
                profileNames[point.ClusterId],
                point.X,
                point.Y,
                point.Highlight);
        }

        return new RecruitmentPlotModel(
            series,
            xLabel,
            yLabel,
            ScaleX(0.0, minX, maxX),
            ScaleY(0.0, minY, maxY),
            raw.Count,
            unplotted,
            Describe(model, population, centroids, raw.Count, unplotted, followed, xLabel, yLabel),
            labels);
    }

    /// <summary>
    /// How a plotted player is named when the directory has no entry for her: by id, and
    /// visibly so.  The alternative — an empty name — would put a nameless row on the
    /// readout and on the sheet, which reads as a rendering fault rather than as the
    /// missing directory entry it is.
    /// </summary>
    private static string NameOf(PlayerGlobalStatsDto? player, int playerId) =>
        string.IsNullOrWhiteSpace(player?.FullName) ? $"Joueuse #{playerId}" : player!.FullName;

    /// <summary>
    /// The pinned sheet of one cohort member, or null when the model holds no clustered
    /// row for her.  Null is the honest answer rather than an empty sheet: a player with
    /// no cluster has no marker on the plot and no line on a card, so nothing in the UI
    /// offers her sheet, and a caller that asks for one is asking about a player this
    /// model does not place.
    /// </summary>
    public static RecruitmentPlayerSheetModel? BuildSheet(
        RecruitmentModel? model,
        int playerId,
        int? highlightTeamId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players)
    {
        if (!IsPlottable(model))
        {
            return null;
        }

        RecruitmentModel built = model!;
        int row = IndexOfPlayer(built, playerId);
        if (row < 0)
        {
            return null;
        }

        int cluster = built.ClusterOfRow[row];
        ClusterProfile? profile = cluster == RecruitmentModelService.NoCluster
            ? null
            : built.Profiles.FirstOrDefault(candidate => candidate.ClusterId == cluster);

        if (profile is null)
        {
            return null;
        }

        RecruitmentPopulation population = built.Cohort.Population;
        IReadOnlyList<string> codes = built.Scaled.FeatureCodes;
        double[] z = built.Scaled.Values[row];
        double?[] raw = built.Cohort.Eligible[row].Raw;

        if (z.Length < codes.Count)
        {
            return null;
        }

        // Raw is indexed by RecruitmentFeatureSet.All(population) — 17 columns for field
        // players — while z is indexed by Scaled.FeatureCodes. Today those agree for every
        // clustered feature, because All is "clustered first then display-only"
        // (RecruitmentFeatureSet.cs:226-228) and Scaled keeps exactly that clustered
        // prefix, so raw[column] would currently read the right number.
        //
        // Resolving by code anyway, because the agreement is a coincidence of the current
        // order and not a contract: StandardScaler takes the feature list as an argument
        // and states that "column selection is driven by the featureCodes list, never by
        // position" (StandardScaler.cs:19-21). A model fitted on a reordered or partial
        // list is a supported input, and under one of those raw[column] would put one
        // feature's value under another feature's label.
        // BuildSheet_ReadsRawByCodeAndNotByColumn pins it with a reordered list.
        //
        // This is the third copy of that resolution — StandardScaler.BuildIndex and
        // RecruitmentSearch.IndexOf are the other two — and it earns its place only by
        // building the definition lookup the labels need in the same pass. Worth
        // collapsing onto RecruitmentFeatureSet, which owns the list, but not from here:
        // StandardScaler's copy carries population-scoped throw semantics that the
        // scikit-learn parity suite pins.
        IReadOnlyList<FeatureDefinition> all = RecruitmentFeatureSet.All(population);
        var rawIndex = new Dictionary<string, int>(all.Count, StringComparer.Ordinal);
        var definitions = new Dictionary<string, FeatureDefinition>(all.Count, StringComparer.Ordinal);
        for (int i = 0; i < all.Count; i++)
        {
            rawIndex[all[i].Code] = i;
            definitions[all[i].Code] = all[i];
        }

        var features = new List<RecruitmentSheetFeature>(codes.Count);
        int measured = 0;

        for (int column = 0; column < codes.Count; column++)
        {
            string code = codes[column];
            bool known = definitions.TryGetValue(code, out FeatureDefinition? definition);

            // An absent value is read from Raw, never from a z of 0: neutral imputation
            // and a genuine reading at the cohort mean produce the same 0.0.
            double? value =
                rawIndex.TryGetValue(code, out int index) && index < raw.Length
                    ? raw[index]
                    : null;

            bool hasSpread = built.Scaled.StdDevs[column] > 0.0;
            if (value is not null)
            {
                measured++;
            }

            features.Add(new RecruitmentSheetFeature(
                code,
                // An unlabelled code appears under its code rather than vanishing, the
                // same choice RecruitmentPlotAxes.AxisLabel makes for an unknown axis.
                known ? definition!.Label : code,
                value,
                built.Scaled.Means[column],
                value is null ? null : z[column],
                hasSpread,
                known && definition!.IsRate,
                known && definition!.LowerIsBetter));
        }

        PlayerGlobalStatsDto? player =
            players is not null && players.TryGetValue(playerId, out PlayerGlobalStatsDto? found)
                ? found
                : null;

        var (xLabel, yLabel) = RecruitmentPlotAxes.AxisLabels(population);
        var (axisX, axisY) = RecruitmentPlotAxes.Project(z, codes, population);

        return new RecruitmentPlayerSheetModel(
            playerId,
            NameOf(player, playerId),
            player?.TeamName,
            player?.PositionName,
            player?.Age,
            IsHighlightTeam(playerId, highlightTeamId, players),
            profile.ClusterId,
            profile.Name,
            xLabel,
            axisX,
            yLabel,
            axisY,
            Distance(z, profile.CentroidZ),
            measured,
            built.Cohort.Mode,
            features.AsReadOnly());
    }

    private static int IndexOfPlayer(RecruitmentModel model, int playerId)
    {
        for (int row = 0; row < model.ClusterOfRow.Length && row < model.Cohort.Eligible.Count; row++)
        {
            if (model.Cohort.Eligible[row].PlayerId == playerId)
            {
                return row;
            }
        }

        return -1;
    }

    /// <summary>
    /// Euclidean distance between a player's z vector and her profile's centroid, over
    /// the columns the two share.  It answers "how typical of this profile is she", which
    /// is the question a named group invites and the cards cannot currently answer.
    /// </summary>
    private static double Distance(double[] z, double[] centroid)
    {
        double sum = 0.0;
        int shared = Math.Min(z.Length, centroid.Length);

        for (int column = 0; column < shared; column++)
        {
            double delta = z[column] - centroid[column];
            sum += delta * delta;
        }

        return Math.Sqrt(sum);
    }

    private static bool IsHighlightTeam(
        int playerId,
        int? highlightTeamId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players) =>
        highlightTeamId is { } team
        && players is not null
        && players.TryGetValue(playerId, out PlayerGlobalStatsDto? player)
        && player.TeamId == team;

    private static (double Min, double Max) Bounds(IEnumerable<double> values)
    {
        double min = 0.0;
        double max = 0.0;

        foreach (double value in values)
        {
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }

        double padding = Math.Max((max - min) * PaddingShare, MinimumPadding);
        return (min - padding, max + padding);
    }

    private static double ScaleX(double value, double min, double max) =>
        FrameLeft + ((value - min) / (max - min) * (FrameRight - FrameLeft));

    // SVG y grows downwards, so the maximum sits at the top of the frame.
    private static double ScaleY(double value, double min, double max) =>
        FrameTop + ((max - value) / (max - min) * (FrameBottom - FrameTop));

    /// <summary>
    /// Text alternative for the SVG.  It names the axes and, for each profile, its
    /// effectif and which side of the cohort mean it sits on, and it reports the
    /// followed team's marked points — the plot must not distinguish a group no text
    /// names.  The centroid z-scores it receives are read out as a side of the mean
    /// rather than as numbers: the signed two-decimal readings are on the cards, each
    /// next to the axis it measures.
    /// </summary>
    private static string Describe(
        RecruitmentModel model,
        RecruitmentPopulation population,
        IReadOnlyDictionary<int, (double X, double Y)> centroids,
        int plotted,
        int unplotted,
        int followed,
        string xLabel,
        string yLabel)
    {
        var (xCode, yCode) = RecruitmentPlotAxes.AxisCodes(population);
        string xAxis = Lower(RecruitmentPlotAxes.AxisLabel(xCode));
        string yAxis = Lower(RecruitmentPlotAxes.AxisLabel(yCode));

        var sentences = new List<string>
        {
            $"Nuage de {plotted} joueuses eligibles, reparties en {model.Profiles.Count} profils types.",
            $"Axe horizontal : {xLabel}. Axe vertical : {yLabel}. Le zero des deux axes est la moyenne de la cohorte."
        };

        foreach (ClusterProfile profile in model.Profiles)
        {
            var (x, y) = centroids[profile.ClusterId];
            sentences.Add(
                $"{profile.Name} : {profile.Size} joueuses, {xAxis} {Side(x)} et {yAxis} {Side(y)}, "
                + $"marqueur {ClusterShapeName(profile.ClusterId)}.");
        }

        if (unplotted > 0)
        {
            sentences.Add(
                $"{unplotted} joueuses ne sont rattachees a aucun profil et ne sont pas tracees.");
        }

        // Only when such a marker is actually on the plot, and said without the team's
        // name because this layer never receives one: the cards name these players.
        if (followed > 0)
        {
            sentences.Add(
                $"{followed} joueuses de l'equipe suivie portent un marqueur plus grand, "
                + "avec un contour contraste ; les cartes les nomment.");
        }

        sentences.Add("Chaque profil est detaille dans les cartes qui suivent.");

        return string.Join(" ", sentences);
    }

    private static string Side(double score) => score switch
    {
        > NeutralBand => "au-dessus de la moyenne",
        < -NeutralBand => "sous la moyenne",
        _ => "a la moyenne"
    };

    private static string Lower(string label) =>
        label.Length == 0 ? label : char.ToLowerInvariant(label[0]) + label[1..];

    // ── The cluster cards ────────────────────────────────────────────────────

    /// <summary>
    /// Builds one card per profile, in the canonical order <c>Model.Profiles</c> already
    /// carries.  Empty when <see cref="IsPlottable"/> is false, so the cards and the map
    /// appear and disappear together.
    /// </summary>
    public static IReadOnlyList<RecruitmentClusterCardModel> BuildCards(
        RecruitmentModel? model,
        int? highlightTeamId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players)
    {
        if (!IsPlottable(model))
        {
            return [];
        }

        RecruitmentPopulation population = model!.Cohort.Population;
        var (xCode, yCode) = RecruitmentPlotAxes.AxisCodes(population);
        var (xLabel, yLabel) = RecruitmentPlotAxes.AxisLabels(population);

        // Members of the highlighted team, grouped by cluster in one pass over the cohort.
        var highlighted = new Dictionary<int, List<RecruitmentClusterMember>>();
        for (int row = 0; row < model.ClusterOfRow.Length; row++)
        {
            int cluster = model.ClusterOfRow[row];
            if (cluster == RecruitmentModelService.NoCluster)
            {
                continue;
            }

            int playerId = model.Cohort.Eligible[row].PlayerId;
            if (!IsHighlightTeam(playerId, highlightTeamId, players))
            {
                continue;
            }

            if (!highlighted.TryGetValue(cluster, out List<RecruitmentClusterMember>? members))
            {
                members = [];
                highlighted[cluster] = members;
            }

            members.Add(Member(playerId, players, isHighlightTeam: true));
        }

        var cards = new List<RecruitmentClusterCardModel>(model.Profiles.Count);
        foreach (ClusterProfile profile in model.Profiles)
        {
            // AxisScores is ComputeAxes(CentroidZ) as Task 7 stored it, so the readings on
            // the card and the position on the map come from one computation.
            var axes = profile.AxisScores
                .OrderByDescending(axis => Math.Abs(axis.Value))
                .ThenBy(axis => axis.Key, StringComparer.Ordinal)
                .Select(axis => new RecruitmentClusterAxisReading(
                    axis.Key,
                    RecruitmentPlotAxes.AxisLabel(axis.Key),
                    axis.Value,
                    axis.Key == xCode ? "X" : axis.Key == yCode ? "Y" : null))
                .ToList()
                .AsReadOnly();

            var representatives = profile.RepresentativePlayerIds
                .Select(id => Member(id, players, IsHighlightTeam(id, highlightTeamId, players)))
                .ToList()
                .AsReadOnly();

            List<RecruitmentClusterMember> teamMembers =
                highlighted.TryGetValue(profile.ClusterId, out List<RecruitmentClusterMember>? found)
                    ? found
                    : [];

            teamMembers.Sort(static (left, right) =>
            {
                int byName = string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
                return byName != 0 ? byName : left.PlayerId.CompareTo(right.PlayerId);
            });

            // Indexed, not TryGetValue with a 0.0 default: IsPlottable has already
            // established that both axes are there, and 0.0 is a real reading — the cohort
            // mean — so it must never stand in for an axis that is missing.
            cards.Add(new RecruitmentClusterCardModel(
                profile.ClusterId,
                profile.Name,
                profile.Size,
                profile.AxisScores[xCode],
                profile.AxisScores[yCode],
                xLabel,
                yLabel,
                axes,
                representatives,
                teamMembers.AsReadOnly()));
        }

        return cards.AsReadOnly();
    }

    /// <summary>
    /// A listed player.  A row absent from the directory, or one the API returned without
    /// a name, is shown by id rather than as a blank line — the cohort is keyed on ids and
    /// the staff can still look the player up.
    /// </summary>
    private static RecruitmentClusterMember Member(
        int playerId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        bool isHighlightTeam)
    {
        PlayerGlobalStatsDto? player = null;
        if (players is not null && players.TryGetValue(playerId, out PlayerGlobalStatsDto? found))
        {
            player = found;
        }

        string name = string.IsNullOrWhiteSpace(player?.FullName)
            ? $"Joueuse #{playerId}"
            : player!.FullName;

        return new RecruitmentClusterMember(playerId, name, player?.TeamName, isHighlightTeam);
    }

    /// <summary>Empty directory, for a page with nothing loaded.</summary>
    public static IReadOnlyDictionary<int, PlayerGlobalStatsDto> EmptyDirectory { get; } =
        ReadOnlyDictionary<int, PlayerGlobalStatsDto>.Empty;
}
