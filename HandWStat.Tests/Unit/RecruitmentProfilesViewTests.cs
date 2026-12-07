using System.Text.RegularExpressions;
using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for the Profils sub-tab (Task 11): axis selection, cluster markers and
// the cluster cards.
//
// What each test is built to catch — the mutation it must not survive:
//  - Project_Field / Project_Goalkeeper: the X/Y axes swapped, the wrong axis
//    picked, or ClusterLabeler.ComputeAxes reimplemented instead of called.  The
//    second fixture of each test omits some of the axis's feature codes, because
//    ComputeAxes averages over the codes PRESENT: any reimplementation with a
//    fixed divisor gives a different number there and fails.
//  - AxisLabels: labels swapped between the two axes or between the two
//    populations, and an axis left without a label.
//  - ClusterMarkers: a palette or a shape table with duplicates (two clusters
//    indistinguishable), fewer markers than the selector's MaxK, a colour that is
//    not a colour, an SVG path with a decimal comma, and an id outside the table
//    mapped by anything other than the Euclidean remainder.
//  - RepresentativePlayers: the view re-ranking Task 7's representatives — by
//    PlayerId or by name — instead of surfacing them in the order given.  The
//    fixture's nearest-first order is deliberately neither of those two orders.
//  - ClusterCard: a heading built from the cluster number ("Profil 2") instead of
//    the profile name, or an axis shown by its internal code.
//  - ProfilesView_WithoutValidClustering: the defensive guard dropped.  The
//    readings then fail in three different ways — Scaled.Values one row short
//    throws out of BuildPlot's row loop, a short CentroidZ throws out of
//    ComputeAxes, AxisScores missing a plotted axis throws out of BuildCards'
//    indexing, and ClusterOfRow one row short throws nothing at all: BuildPlot
//    would return a plot silently missing that row without counting it unplotted.
//    The test therefore asserts IsPlottable, BuildPlot and BuildCards together,
//    which is what catches the silent reading too.
//  - FollowedTeam_IsCarriedByIdAlone: the followed team made to depend on a team
//    NAME.  The markers come from the id, which the scope can supply with no name
//    at all, so the count and the listed players must come from the id too.
//
// The fixtures are hand-built models, not service output, so they do not have to
// clear the service-level cohort floor (30 eligible); the view never re-checks it.
// These tests cover the view models only.  The markup that renders them is covered
// by RecruitmentProfilesRenderTests and RecruitmentPageRenderTests (Task 11b).
// ──────────────────────────────────────────────────────────────────────────────

public partial class RecruitmentProfilesViewTests
{
    private const int HighlightTeamId = 77;

    private static readonly IReadOnlyList<string> FieldCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field).Select(f => f.Code).ToList();

    private static readonly IReadOnlyList<string> GoalkeeperCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Goalkeeper).Select(f => f.Code).ToList();

    // ── Ruling 11-A: the two plotted axes come out of ComputeAxes ─────────────

    [Fact]
    public void Project_Field_UsesDefensiveAndOffensiveAxes()
    {
        // DEFENSIVE_VOLUME = mean(INTERCEPTIONS, BLOCKS, NEUTRALISATIONS, FOULS_PROVOKED) = 2.0
        // OFFENSIVE_VOLUME = mean(GOALS_IN_PLAY, GOALS_7M) = -1.0
        // CREATION = 5.0 — a third axis, larger than both, so picking "the dominant axis"
        // or any other axis instead of these two fails.
        var values = new Dictionary<string, double>
        {
            ["INTERCEPTIONS"] = 2.0,
            ["BLOCKS"] = 2.0,
            ["NEUTRALISATIONS"] = 2.0,
            ["FOULS_PROVOKED"] = 2.0,
            ["GOALS_IN_PLAY"] = -1.0,
            ["GOALS_7M"] = -1.0,
            ["ASSISTS"] = 5.0,
            ["ASSIST_TURNOVER_RATIO"] = 5.0
        };

        double[] vector = Vector(FieldCodes, values);
        IReadOnlyDictionary<string, double> axes =
            ClusterLabeler.ComputeAxes(vector, FieldCodes, RecruitmentPopulation.Field);

        var (x, y) = RecruitmentPlotAxes.Project(vector, FieldCodes, RecruitmentPopulation.Field);

        Assert.Equal(axes["DEFENSIVE_VOLUME"], x, 12);
        Assert.Equal(axes["OFFENSIVE_VOLUME"], y, 12);

        // Pinned independently of ComputeAxes, so the test also fails if the axis
        // definitions themselves drift.
        Assert.Equal(2.0, x, 12);
        Assert.Equal(-1.0, y, 12);

        // The fixture can tell the two axes apart, and neither equals another axis.
        Assert.NotEqual(x, y);
        foreach (string axis in ClusterLabeler.AxisNames(RecruitmentPopulation.Field)
            .Where(axis => axis is not "DEFENSIVE_VOLUME" and not "OFFENSIVE_VOLUME"))
        {
            Assert.NotEqual(axes[axis], x, 12);
            Assert.NotEqual(axes[axis], y, 12);
        }

        // Codes absent from featureCodes are skipped and the mean is taken over those
        // present (ComputeAxes' own contract): here DEFENSIVE_VOLUME = mean(2.0, 6.0) = 4.0,
        // which a reimplementation dividing by the four defined features would get wrong.
        IReadOnlyList<string> partial = FieldCodes
            .Where(code => code is not "BLOCKS" and not "NEUTRALISATIONS")
            .ToList();
        double[] partialVector = Vector(partial, new Dictionary<string, double>(values)
        {
            ["FOULS_PROVOKED"] = 6.0
        });

        var (partialX, partialY) = RecruitmentPlotAxes.Project(
            partialVector, partial, RecruitmentPopulation.Field);

        Assert.Equal(
            ClusterLabeler.ComputeAxes(partialVector, partial, RecruitmentPopulation.Field)["DEFENSIVE_VOLUME"],
            partialX,
            12);
        Assert.Equal(4.0, partialX, 12);
        Assert.Equal(-1.0, partialY, 12);
    }

    [Fact]
    public void Project_Goalkeeper_UsesExposureAndShotStopping()
    {
        // GK_EXPOSURE = GK_SHOTS_FACED = 1.5 (single feature, neutral volume axis)
        // GK_SHOT_STOPPING = mean(GK_SAVES, GK_SAVE_RATE) = -1.0
        // GK_TIGHTNESS = -(GK_GOALS_CONCEDED, GK_PENALTY_GOALS_CONCEDED) = 3.0 — an
        // inverted axis, so a projection that lost the sign rule lands here.
        var values = new Dictionary<string, double>
        {
            ["GK_SHOTS_FACED"] = 1.5,
            ["GK_SAVES"] = -2.0,
            ["GK_SAVE_RATE"] = 0.0,
            ["GK_GOALS_CONCEDED"] = -3.0,
            ["GK_PENALTY_GOALS_CONCEDED"] = -3.0
        };

        double[] vector = Vector(GoalkeeperCodes, values);
        IReadOnlyDictionary<string, double> axes =
            ClusterLabeler.ComputeAxes(vector, GoalkeeperCodes, RecruitmentPopulation.Goalkeeper);

        var (x, y) = RecruitmentPlotAxes.Project(
            vector, GoalkeeperCodes, RecruitmentPopulation.Goalkeeper);

        Assert.Equal(axes["GK_EXPOSURE"], x, 12);
        Assert.Equal(axes["GK_SHOT_STOPPING"], y, 12);
        Assert.Equal(1.5, x, 12);
        Assert.Equal(-1.0, y, 12);

        Assert.NotEqual(x, y);
        foreach (string axis in ClusterLabeler.AxisNames(RecruitmentPopulation.Goalkeeper)
            .Where(axis => axis is not "GK_EXPOSURE" and not "GK_SHOT_STOPPING"))
        {
            Assert.NotEqual(axes[axis], x, 12);
            Assert.NotEqual(axes[axis], y, 12);
        }

        // GK_SHOT_STOPPING averaged over the one feature left present = -2.0, not -1.0.
        IReadOnlyList<string> partial = GoalkeeperCodes
            .Where(code => code != "GK_SAVE_RATE")
            .ToList();
        double[] partialVector = Vector(partial, values);

        var (partialX, partialY) = RecruitmentPlotAxes.Project(
            partialVector, partial, RecruitmentPopulation.Goalkeeper);

        Assert.Equal(
            ClusterLabeler.ComputeAxes(partialVector, partial, RecruitmentPopulation.Goalkeeper)["GK_SHOT_STOPPING"],
            partialY,
            12);
        Assert.Equal(1.5, partialX, 12);
        Assert.Equal(-2.0, partialY, 12);
    }

    [Fact]
    public void AxisLabels_DifferBetweenPopulations()
    {
        var field = RecruitmentPlotAxes.AxisLabels(RecruitmentPopulation.Field);
        var keeper = RecruitmentPlotAxes.AxisLabels(RecruitmentPopulation.Goalkeeper);

        string[] all = [field.XLabel, field.YLabel, keeper.XLabel, keeper.YLabel];
        Assert.DoesNotContain(all, label => string.IsNullOrWhiteSpace(label));

        // Four axes, four different labels: no pair may collide, within or across
        // populations.
        Assert.Equal(4, all.Distinct(StringComparer.Ordinal).Count());

        // Each label describes ITS axis: a swap of the two codes, or of the two labels,
        // breaks this.
        var fieldCodes = RecruitmentPlotAxes.AxisCodes(RecruitmentPopulation.Field);
        var keeperCodes = RecruitmentPlotAxes.AxisCodes(RecruitmentPopulation.Goalkeeper);
        Assert.Equal(("DEFENSIVE_VOLUME", "OFFENSIVE_VOLUME"), fieldCodes);
        Assert.Equal(("GK_EXPOSURE", "GK_SHOT_STOPPING"), keeperCodes);

        Assert.StartsWith(RecruitmentPlotAxes.AxisLabel(fieldCodes.X), field.XLabel, StringComparison.Ordinal);
        Assert.StartsWith(RecruitmentPlotAxes.AxisLabel(fieldCodes.Y), field.YLabel, StringComparison.Ordinal);
        Assert.StartsWith(RecruitmentPlotAxes.AxisLabel(keeperCodes.X), keeper.XLabel, StringComparison.Ordinal);
        Assert.StartsWith(RecruitmentPlotAxes.AxisLabel(keeperCodes.Y), keeper.YLabel, StringComparison.Ordinal);

        // GK_EXPOSURE is a neutral volume axis (ClusterLabeler.cs:168-176): its label says
        // how much work came at the keeper, never how well she handled it.
        Assert.Contains("ollicitation", keeper.XLabel, StringComparison.Ordinal);

        // Every axis of both populations has a label of its own, so nothing on a cluster
        // card can fall through to its internal code.
        foreach (RecruitmentPopulation population in Enum.GetValues<RecruitmentPopulation>())
        {
            IReadOnlyList<string> axes = ClusterLabeler.AxisNames(population);
            List<string> labels = axes.Select(RecruitmentPlotAxes.AxisLabel).ToList();

            Assert.DoesNotContain(labels, label => string.IsNullOrWhiteSpace(label));
            Assert.Empty(labels.Where((label, index) => label == axes[index]));
            Assert.Equal(axes.Count, labels.Distinct(StringComparer.Ordinal).Count());
        }
    }

    /// <summary>
    /// What the marker table guarantees: one distinct colour, shape, shape name and SVG
    /// path per canonical cluster id, enough of them for every k the selector can return,
    /// and a defined mapping for an id outside the table.  Colour and shape are pure
    /// functions of that id — the signature leaves nothing else they could depend on —
    /// so stability for a given model follows from the canonical id being stable, which
    /// is ClusterLabeler.CanonicalOrder's own guarantee and is tested there.
    /// </summary>
    [Fact]
    public void ClusterMarkers_AreDistinctPerCanonicalId()
    {
        int markers = RecruitmentProfilesView.MarkerCount;

        // Every k the selector can choose must get its own marker without wrapping.
        Assert.True(
            markers >= SilhouetteSelector.MaxK,
            $"{markers} markers for up to k={SilhouetteSelector.MaxK} clusters.");

        var ascending = Enumerable.Range(0, markers)
            .Select(id => (Color: RecruitmentProfilesView.ClusterColor(id),
                           Shape: RecruitmentProfilesView.ClusterShape(id),
                           Name: RecruitmentProfilesView.ClusterShapeName(id),
                           Path: RecruitmentProfilesView.MarkerPath(id)))
            .ToList();

        // Two clusters must never share a colour, nor a shape: colour alone cannot carry
        // cluster identity, so the shapes have to be distinct too.
        Assert.Equal(markers, ascending.Select(marker => marker.Color).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(markers, ascending.Select(marker => marker.Shape).Distinct().Count());
        Assert.Equal(markers, ascending.Select(marker => marker.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(ascending, marker => Assert.Matches("^#[0-9a-fA-F]{6}$", marker.Color));
        Assert.All(ascending, marker => Assert.InRange(marker.Shape, 0, markers - 1));

        // Eight shapes drawn, one per marker: the shape names are only honest if the
        // geometry behind them differs, and an SVG path must carry no decimal comma.
        Assert.Equal(markers, ascending.Select(marker => marker.Path).Distinct(StringComparer.Ordinal).Count());
        Assert.All(ascending, marker =>
        {
            Assert.StartsWith("M ", marker.Path, StringComparison.Ordinal);
            Assert.DoesNotContain(",", marker.Path, StringComparison.Ordinal);
        });

        // Ids outside the table — which no model produces, but which a caller could pass —
        // map by Euclidean remainder rather than throwing: id = markers wraps to the first
        // marker and -1 to the last, which an Abs-then-modulo would get wrong.
        Assert.Equal(ascending[0].Color, RecruitmentProfilesView.ClusterColor(markers));
        Assert.Equal(ascending[markers - 1].Color, RecruitmentProfilesView.ClusterColor(-1));
        Assert.Equal(ascending[markers - 1].Shape, RecruitmentProfilesView.ClusterShape(-1));
        Assert.Equal(ascending[markers - 1].Name, RecruitmentProfilesView.ClusterShapeName(-1));
        Assert.Equal(ascending[markers - 1].Path, RecruitmentProfilesView.MarkerPath(-1));
    }

    [Fact]
    public void RepresentativePlayers_AreNearestToCentroid()
    {
        var (model, directory) = FieldFixture();
        IReadOnlyList<RecruitmentClusterCardModel> cards =
            RecruitmentProfilesView.BuildCards(model, HighlightTeamId, directory);

        Assert.Equal(model.Profiles.Count, cards.Count);

        foreach (ClusterProfile profile in model.Profiles)
        {
            RecruitmentClusterCardModel card = Assert.Single(cards, c => c.ClusterId == profile.ClusterId);

            // Task 7 ordered the representatives by (squared distance to centroid, PlayerId);
            // recomputed here from the model so the fixture cannot quietly define its own
            // truth, then compared to what the card shows.
            List<int> nearestFirst = MembersOf(model, profile.ClusterId)
                .OrderBy(member => SquaredDistance(model.Scaled.Values[member.Row], profile.CentroidZ))
                .ThenBy(member => member.PlayerId)
                .Take(profile.RepresentativePlayerIds.Count)
                .Select(member => member.PlayerId)
                .ToList();

            Assert.Equal(nearestFirst, profile.RepresentativePlayerIds);
            Assert.Equal(nearestFirst, card.Representatives.Select(member => member.PlayerId).ToList());

            // The view must be surfacing the given order, not re-sorting: the expected
            // order is neither ascending PlayerId nor alphabetical, so either re-sort fails.
            Assert.NotEqual(nearestFirst, nearestFirst.OrderBy(id => id).ToList());
            Assert.NotEqual(
                card.Representatives.Select(member => member.Name).ToList(),
                card.Representatives.Select(member => member.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList());

            // Named, not numbered: the card is the non-visual path to the plot.
            Assert.All(card.Representatives, member => Assert.Equal(directory[member.PlayerId].FullName, member.Name));
        }
    }

    [Fact]
    public void ClusterCard_NeverShowsBareClusterNumber()
    {
        var (model, directory) = FieldFixture();
        IReadOnlyList<RecruitmentClusterCardModel> cards =
            RecruitmentProfilesView.BuildCards(model, HighlightTeamId, directory);

        // Cards follow Model.Profiles, which is already in canonical order.
        Assert.Equal(
            model.Profiles.Select(profile => profile.ClusterId).ToList(),
            cards.Select(card => card.ClusterId).ToList());

        foreach (ClusterProfile profile in model.Profiles)
        {
            RecruitmentClusterCardModel card = Assert.Single(cards, c => c.ClusterId == profile.ClusterId);

            // The heading is the profile name from ClusterLabeler, never a cluster number.
            Assert.Equal(profile.Name, card.Name);
            Assert.Equal(profile.Size, card.Size);

            // Every axis is shown by its French label, never by its internal code.
            Assert.Equal(profile.AxisScores.Count, card.Axes.Count);
            Assert.All(card.Axes, axis =>
            {
                Assert.NotEqual(axis.Code, axis.Label);
                Assert.DoesNotContain("_", axis.Label, StringComparison.Ordinal);
            });

            // Both plotted axes are flagged, and nothing else is.
            Assert.Equal(
                new[] { "X", "Y" },
                card.Axes.Where(axis => axis.PlotAxis is not null)
                    .Select(axis => axis.PlotAxis!)
                    .OrderBy(axis => axis, StringComparer.Ordinal)
                    .ToArray());

            foreach (string text in TextsOf(card))
            {
                Assert.False(
                    BareClusterNumber().IsMatch(text),
                    $"Cluster {profile.ClusterId} shows a bare cluster number: '{text}'.");
            }
        }

        // The highlighted team's players are on the card of their own cluster, sorted by
        // name — which here is neither their row order nor their id order.
        RecruitmentClusterCardModel middle = cards.Single(card => card.ClusterId == 1);
        Assert.Equal(new[] { 106, 104 }, middle.HighlightTeamMembers.Select(member => member.PlayerId).ToArray());
        Assert.All(middle.HighlightTeamMembers, member => Assert.True(member.IsHighlightTeam));
    }

    [Fact]
    public void ProfilesView_WithoutValidClustering_ShowsStateCard()
    {
        // The page routes a null K to its own NoValidClustering state before any sub-tab
        // renders; these are the defensive readings of the component itself, which shows a
        // StateCard rather than an empty axis whenever BuildPlot returns null.
        var (valid, directory) = FieldFixture();

        // Guard against a predicate that is simply always false.
        Assert.True(RecruitmentProfilesView.IsPlottable(valid));
        Assert.NotNull(RecruitmentProfilesView.BuildPlot(valid, HighlightTeamId, directory));
        Assert.NotEmpty(RecruitmentProfilesView.BuildCards(valid, HighlightTeamId, directory));

        RecruitmentModel noClustering = RecruitmentTestData.ModelWithoutClustering();
        Assert.Null(noClustering.KSelection.K);

        var unplottable = new List<RecruitmentModel?>
        {
            null,
            noClustering,

            // K chosen but no profile: nothing to draw and nothing to name.
            valid with { Profiles = [] },

            // Parallel arrays that disagree, and they fail differently without the guard:
            // one row fewer in ClusterOfRow drops the ninth player from the plot silently,
            // without counting her unplotted, while one row fewer in Scaled.Values throws
            // out of the row loop. IsPlottable rejects both.
            valid with { ClusterOfRow = valid.ClusterOfRow[..^1] },
            valid with { Scaled = valid.Scaled with { Values = valid.Scaled.Values[..^1] } },

            // A centroid shorter than the feature list, which ComputeAxes would index past.
            valid with
            {
                Profiles = valid.Profiles
                    .Select(profile => profile with { CentroidZ = profile.CentroidZ[..^1] })
                    .ToList()
            },

            // A plotted axis missing from the profile's own scores: DEFENSIVE_VOLUME, the
            // field X axis, dropped from a field model's AxisScores. Without the guard
            // BuildCards' AxisScores[xCode] throws, and the only other way out would be a
            // TryGetValue default of 0.0 — the cohort mean standing in for a reading that
            // is absent.
            valid with
            {
                Profiles = valid.Profiles
                    .Select(profile => profile with
                    {
                        AxisScores = profile.AxisScores
                            .Where(axis => axis.Key != "DEFENSIVE_VOLUME")
                            .ToDictionary(axis => axis.Key, axis => axis.Value)
                    })
                    .ToList()
            }
        };

        foreach (RecruitmentModel? model in unplottable)
        {
            Assert.False(RecruitmentProfilesView.IsPlottable(model));
            Assert.Null(RecruitmentProfilesView.BuildPlot(model, HighlightTeamId, directory));
            Assert.Empty(RecruitmentProfilesView.BuildCards(model, HighlightTeamId, directory));
        }
    }

    /// <summary>
    /// The followed team is carried by its id alone.  The map enlarges and outlines these
    /// players from <c>highlightTeamId</c>, and a global scope can hold a team id whose
    /// name it never resolved — a deep link to a team outside the loaded list — so the
    /// plot's text alternative and the cards' listing must both come from the id.  Were
    /// either gated on a name, the plot would single out a group that nothing on the page
    /// names, which is the one thing the cards exist to prevent.
    /// The markup's own gates are not reachable from here: this project links sources and
    /// declares no bUnit, so no .razor is rendered by any test.
    /// </summary>
    [Fact]
    public void FollowedTeam_IsCarriedByIdAlone_WithoutATeamName()
    {
        var (model, named) = FieldFixture();

        // Same cohort, same team ids, but no team NAME anywhere: the state a deep-linked
        // team outside AvailableTeams produces.
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> anonymous = named.ToDictionary(
            entry => entry.Key,
            entry => new PlayerGlobalStatsDto
            {
                PlayerId = entry.Value.PlayerId,
                FullName = entry.Value.FullName,
                TeamId = entry.Value.TeamId,
                TeamName = null
            });

        RecruitmentPlotModel? plot = RecruitmentProfilesView.BuildPlot(model, HighlightTeamId, anonymous);
        Assert.NotNull(plot);

        int[] followed = plot!.Series
            .SelectMany(series => series.Points)
            .Where(point => point.IsHighlightTeam)
            .Select(point => point.PlayerId)
            .Order()
            .ToArray();

        // The three fixture rows on the followed team, marked from the id with no name.
        Assert.Equal(new[] { 102, 104, 106 }, followed);

        // The text alternative reports them, and names the team as "l'equipe suivie"
        // because no name reaches this layer at all.
        Assert.Contains("3 joueuses de l'equipe suivie", plot.Description, StringComparison.Ordinal);

        // And the cards list them, so every marked point is named somewhere.
        IReadOnlyList<RecruitmentClusterCardModel> cards =
            RecruitmentProfilesView.BuildCards(model, HighlightTeamId, anonymous);

        int[] listed = cards
            .SelectMany(card => card.HighlightTeamMembers)
            .Select(member => member.PlayerId)
            .Order()
            .ToArray();

        Assert.Equal(followed, listed);
        Assert.All(
            cards.SelectMany(card => card.HighlightTeamMembers),
            member =>
            {
                Assert.True(member.IsHighlightTeam);
                Assert.Null(member.TeamName);
                Assert.Equal(anonymous[member.PlayerId].FullName, member.Name);
            });

        // No team followed: nothing is marked and the description says nothing about one.
        RecruitmentPlotModel? none = RecruitmentProfilesView.BuildPlot(model, null, anonymous);
        Assert.NotNull(none);
        Assert.DoesNotContain(none!.Series.SelectMany(series => series.Points), point => point.IsHighlightTeam);
        Assert.DoesNotContain("equipe suivie", none.Description, StringComparison.Ordinal);
        Assert.Empty(RecruitmentProfilesView.BuildCards(model, null, anonymous)
            .SelectMany(card => card.HighlightTeamMembers));

        // A team followed with no player in this cohort: still nothing marked, so the
        // sentence stays out — it is gated on the markers, not on the id being set.
        RecruitmentPlotModel? elsewhere = RecruitmentProfilesView.BuildPlot(model, 999, anonymous);
        Assert.NotNull(elsewhere);
        Assert.DoesNotContain(elsewhere!.Series.SelectMany(series => series.Points), point => point.IsHighlightTeam);
        Assert.DoesNotContain("equipe suivie", elsewhere.Description, StringComparison.Ordinal);
    }

    // ── Fixtures ─────────────────────────────────────────────────────────────

    [GeneratedRegex(@"\b(cluster|profil|groupe|classe|segment)s?\s*(n[°o]\s*)?\d+", RegexOptions.IgnoreCase)]
    private static partial Regex BareClusterNumber();

    private static IEnumerable<string> TextsOf(RecruitmentClusterCardModel card)
    {
        yield return card.Name;
        yield return card.XLabel;
        yield return card.YLabel;

        foreach (RecruitmentClusterAxisReading axis in card.Axes)
        {
            yield return axis.Label;
        }

        foreach (RecruitmentClusterMember member in card.Representatives.Concat(card.HighlightTeamMembers))
        {
            yield return member.Name;
            yield return member.TeamName ?? string.Empty;
        }
    }

    private static double[] Vector(IReadOnlyList<string> codes, IReadOnlyDictionary<string, double> values)
    {
        var vector = new double[codes.Count];
        for (int i = 0; i < codes.Count; i++)
        {
            vector[i] = values.TryGetValue(codes[i], out double value) ? value : 0.0;
        }

        return vector;
    }

    private static IEnumerable<(int Row, int PlayerId)> MembersOf(RecruitmentModel model, int clusterId)
    {
        for (int row = 0; row < model.ClusterOfRow.Length; row++)
        {
            if (model.ClusterOfRow[row] == clusterId)
            {
                yield return (row, model.Cohort.Eligible[row].PlayerId);
            }
        }
    }

    private static double SquaredDistance(double[] row, double[] centroid)
    {
        double sum = 0.0;
        for (int i = 0; i < centroid.Length; i++)
        {
            double diff = row[i] - centroid[i];
            sum += diff * diff;
        }

        return sum;
    }

    /// <summary>
    /// Three field clusters of three players, in canonical order: the offensive one first
    /// (highest GOALS_IN_PLAY z), then the median one, then the defensive one.  Cluster 0's
    /// members sit at distances that put them in neither id nor name order, which is what
    /// makes the representative-order test able to fail.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory) FieldFixture()
    {
        (int PlayerId, int Cluster, double Interceptions, double Goals, string Name, int? TeamId)[] rows =
        [
            (101, 0, 1.0, 2.0, "Alice Martin", 12),
            (102, 0, 2.1, 2.0, "Berthe Dubois", HighlightTeamId),
            (103, 0, 1.5, 2.0, "Chloe Lefevre", 12),
            (104, 1, 0.3, 0.0, "Zoe Petit", HighlightTeamId),
            (105, 1, -0.3, 0.0, "Elise Garnier", 12),
            (106, 1, 0.05, 0.0, "Diane Roux", HighlightTeamId),
            (107, 2, 3.0, -1.0, "Gaelle Moreau", 12),
            (108, 2, 3.2, -1.0, "Hanna Simon", 12),
            (109, 2, 3.4, -1.0, "Ines Caron", 12)
        ];

        // Raw stays empty: this view reads the cohort for PlayerId only, and an array of
        // nulls would claim a cohort with no data for any feature.
        var eligible = rows
            .Select(row => new FeatureVector(row.PlayerId, [], 0))
            .ToList()
            .AsReadOnly();

        double[][] values = rows
            .Select(row => Vector(FieldCodes, new Dictionary<string, double>
            {
                ["INTERCEPTIONS"] = row.Interceptions,
                ["GOALS_IN_PLAY"] = row.Goals
            }))
            .ToArray();

        int[] clusterOfRow = rows.Select(row => row.Cluster).ToArray();

        var scaled = new ScaledMatrix(
            values,
            new double[FieldCodes.Count],
            Enumerable.Repeat(1.0, FieldCodes.Count).ToArray(),
            FieldCodes);

        string[] names = ["Scoreuse", "Profil median", "Specialiste defense"];
        int[][] representatives = [[103, 101, 102], [106, 104, 105], [108, 107, 109]];

        var profiles = new List<ClusterProfile>();
        for (int cluster = 0; cluster < names.Length; cluster++)
        {
            int[] memberRows = Enumerable.Range(0, rows.Length)
                .Where(row => clusterOfRow[row] == cluster)
                .ToArray();

            var centroid = new double[FieldCodes.Count];
            foreach (int row in memberRows)
            {
                for (int feature = 0; feature < centroid.Length; feature++)
                {
                    centroid[feature] += values[row][feature] / memberRows.Length;
                }
            }

            profiles.Add(new ClusterProfile(
                cluster,
                names[cluster],
                memberRows.Length,
                centroid,
                ClusterLabeler.ComputeAxes(centroid, FieldCodes, RecruitmentPopulation.Field),
                representatives[cluster]));
        }

        var cohort = new RecruitmentCohort(
            RecruitmentPopulation.Field,
            NormalizationMode.Per60,
            EligibilityPreset.Large,
            eligible,
            [],
            1.0);

        var model = new RecruitmentModel(
            cohort,
            scaled,
            new KSelection(names.Length, 0.42, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        IReadOnlyDictionary<int, PlayerGlobalStatsDto> directory = rows.ToDictionary(
            row => row.PlayerId,
            row => new PlayerGlobalStatsDto
            {
                PlayerId = row.PlayerId,
                FullName = row.Name,
                TeamId = row.TeamId,
                TeamName = row.TeamId == HighlightTeamId ? "Equipe suivie" : "Autre club"
            });

        return (model, directory);
    }
}
