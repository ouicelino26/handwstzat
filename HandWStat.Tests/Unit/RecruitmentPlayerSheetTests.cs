using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for the pinned player sheet of the Profils sub-tab.
//
// What each test is built to catch — the mutation it must not survive:
//  - ReadsRawByCodeAndNotByColumn: the sheet indexing FeatureVector.Raw with the
//    Scaled.FeatureCodes column instead of resolving the code against
//    RecruitmentFeatureSet.All. Both agree under the shipped feature order, so
//    the fixture fits the scaler on a REORDERED code list — which StandardScaler
//    documents as a supported input — and there the naive index reads a
//    neighbour's value.
//  - UnmeasuredFeatureIsNotAReadingAtTheMean: the sheet deriving absence from
//    "z == 0". Neutral imputation puts an absent value's z at exactly 0.0, and so
//    does a genuine performance at the cohort mean. The fixture contains both, and
//    a sheet that conflates them fails on one of the two.
//  - LowerIsBetterInvertsTheVerdict: IsFavourable computed from the sign alone.
//    The fixture puts a player one standard deviation ABOVE the cohort on
//    TURNOVERS, which the feature set marks LowerIsBetter, so a sign-only verdict
//    calls a weakness a strength.
//  - DegenerateColumnIsNotAReadingEither: HasSpread dropped. A column the whole
//    cohort shares gives everyone z = 0.0, which says nothing about the player.
//  - NoSheetForAnUnplacedPlayer: the guards dropped, which would otherwise throw
//    or invent a profile for a player this model does not place.
//  - DistanceToCentroid: the distance measured against the wrong vector, or
//    against the plotted axes rather than the clustered features.
// ──────────────────────────────────────────────────────────────────────────────

public class RecruitmentPlayerSheetTests
{
    private const int HighlightTeamId = SheetFixture.HighlightTeamId;

    [Fact]
    public void BuildSheet_ReadsRawByCodeAndNotByColumn()
    {
        // The scaler takes the code list as an argument and selects columns by code, so a
        // reordered list is a supported model. Under it, the column a feature occupies in
        // Scaled is no longer the column it occupies in Raw.
        var (model, directory) = SheetFixture.Build(reverseCodeOrder: true);

        // 102 and not 101: the fixture deliberately leaves one of 101's features
        // unmeasured, and this test is about which column a measured value comes from.
        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 102, HighlightTeamId, directory);

        Assert.NotNull(sheet);

        // Raw was filled from the canonical All() order, so each feature's value is its
        // own marker value regardless of where the reordered list placed its column.
        foreach (RecruitmentSheetFeature feature in sheet!.Features)
        {
            double expected = SheetFixture.MarkerValue(feature.Code);
            Assert.Equal(expected, Assert.NotNull(feature.Value), 9);
        }
    }

    [Fact]
    public void BuildSheet_UnmeasuredFeatureIsNotAReadingAtTheMean()
    {
        var (model, directory) = SheetFixture.Build();

        // 101 has INTERCEPTIONS absent and GOALS_IN_PLAY measured exactly at the cohort
        // mean. Both land z at 0.0; only the first is an absence.
        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 101, HighlightTeamId, directory);
        Assert.NotNull(sheet);

        RecruitmentSheetFeature absent = SheetFixture.Feature(sheet!, "INTERCEPTIONS");
        Assert.Null(absent.Value);
        Assert.Null(absent.Z);
        Assert.Null(absent.IsFavourable);

        RecruitmentSheetFeature atMean = SheetFixture.Feature(sheet!, "GOALS_IN_PLAY");
        Assert.NotNull(atMean.Value);
        Assert.Equal(0.0, Assert.NotNull(atMean.Z), 9);
        Assert.True(atMean.HasSpread);

        // And the count says so, rather than the sheet claiming 15 readings it does not
        // have.
        Assert.Equal(sheet.Features.Count - 1, sheet.MeasuredCount);
    }

    [Fact]
    public void BuildSheet_LowerIsBetterInvertsTheVerdict()
    {
        var (model, directory) = SheetFixture.Build();

        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 102, HighlightTeamId, directory);
        Assert.NotNull(sheet);

        RecruitmentSheetFeature turnovers = SheetFixture.Feature(sheet!, "TURNOVERS");
        Assert.True(Assert.NotNull(turnovers.Z) > RecruitmentProfilesView.SheetNeutralBand);
        Assert.True(turnovers.LowerIsBetter);

        // Above the cohort on a feature where less is better is a weakness, not a strength.
        Assert.False(turnovers.IsFavourable);

        RecruitmentSheetFeature goals = SheetFixture.Feature(sheet!, "GOALS_IN_PLAY");
        Assert.True(Assert.NotNull(goals.Z) > RecruitmentProfilesView.SheetNeutralBand);
        Assert.False(goals.LowerIsBetter);
        Assert.True(goals.IsFavourable);
    }

    [Fact]
    public void BuildSheet_DegenerateColumnIsNotAReadingEither()
    {
        var (model, directory) = SheetFixture.Build();

        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 102, HighlightTeamId, directory);
        Assert.NotNull(sheet);

        // BLOCKS is identical across the cohort, so the scaler reports no spread for it.
        RecruitmentSheetFeature flat = SheetFixture.Feature(sheet!, "BLOCKS");
        Assert.False(flat.HasSpread);
        Assert.Null(flat.IsFavourable);

        // The value is still a real measurement: only the comparison is meaningless.
        Assert.NotNull(flat.Value);
    }

    [Fact]
    public void BuildSheet_NeutralBandLeavesSmallDeviationsUnjudged()
    {
        var (model, directory) = SheetFixture.Build();

        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 103, HighlightTeamId, directory);
        Assert.NotNull(sheet);

        RecruitmentSheetFeature slight = SheetFixture.Feature(sheet!, "ASSISTS");
        double z = Assert.NotNull(slight.Z);
        Assert.True(Math.Abs(z) > 0.0);
        Assert.True(Math.Abs(z) < RecruitmentProfilesView.SheetNeutralBand);
        Assert.Null(slight.IsFavourable);
    }

    [Fact]
    public void BuildSheet_CarriesIdentityAndProfile()
    {
        var (model, directory) = SheetFixture.Build();

        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 102, HighlightTeamId, directory);

        Assert.NotNull(sheet);
        Assert.Equal("Berthe Dubois", sheet!.Name);
        Assert.Equal("Besancon", sheet.TeamName);
        Assert.Equal("Arriere droite", sheet.PositionName);
        Assert.Equal(24, sheet.Age);
        Assert.True(sheet.IsHighlightTeam);
        Assert.Equal("Scoreuse", sheet.ProfileName);
        Assert.Equal(NormalizationMode.Per60, sheet.Mode);

        // The axes are the plot's, so the sheet and the marker agree on where she sits.
        var (xLabel, yLabel) = RecruitmentPlotAxes.AxisLabels(RecruitmentPopulation.Field);
        Assert.Equal(xLabel, sheet.XLabel);
        Assert.Equal(yLabel, sheet.YLabel);
    }

    [Fact]
    public void BuildSheet_NamesAPlayerTheDirectoryDoesNotHold()
    {
        var (model, _) = SheetFixture.Build();

        // An empty directory is the degenerate scope, not an error: the model places her,
        // so she has a marker, and the sheet has to name it something a reader can act on.
        RecruitmentPlayerSheetModel? sheet =
            RecruitmentProfilesView.BuildSheet(model, 102, null, null);

        Assert.NotNull(sheet);
        Assert.Equal("Joueuse #102", sheet!.Name);
        Assert.Null(sheet.TeamName);
        Assert.False(sheet.IsHighlightTeam);
    }

    [Fact]
    public void BuildSheet_DistanceToCentroidIsZeroAtTheCentre()
    {
        var (model, directory) = SheetFixture.Build();

        // 104 is the sole member of its cluster, so it IS the centroid.
        RecruitmentPlayerSheetModel? alone =
            RecruitmentProfilesView.BuildSheet(model, 104, HighlightTeamId, directory);
        Assert.NotNull(alone);
        Assert.Equal(0.0, alone!.DistanceToCentroid, 9);

        // And a member away from its centre is not.
        RecruitmentPlayerSheetModel? offCentre =
            RecruitmentProfilesView.BuildSheet(model, 101, HighlightTeamId, directory);
        Assert.NotNull(offCentre);
        Assert.True(offCentre!.DistanceToCentroid > 0.0);
    }

    [Theory]
    [InlineData(999)]
    [InlineData(0)]
    public void BuildSheet_NoSheetForAPlayerTheModelDoesNotHold(int playerId)
    {
        var (model, directory) = SheetFixture.Build();

        Assert.Null(RecruitmentProfilesView.BuildSheet(model, playerId, HighlightTeamId, directory));
    }

    [Fact]
    public void BuildSheet_NoSheetWithoutAModel()
    {
        var (_, directory) = SheetFixture.Build();

        Assert.Null(RecruitmentProfilesView.BuildSheet(null, 101, HighlightTeamId, directory));
    }

    [Fact]
    public void BuildPlot_LabelsEveryPlottedPointAndNothingElse()
    {
        var (model, directory) = SheetFixture.Build();

        RecruitmentPlotModel? plot =
            RecruitmentProfilesView.BuildPlot(model, HighlightTeamId, directory);

        Assert.NotNull(plot);

        int[] plotted = plot!.Series.SelectMany(series => series.Points)
            .Select(point => point.PlayerId)
            .OrderBy(id => id)
            .ToArray();

        // One label per marker, so a readout can never be asked about a point that has
        // none, and no label exists for a player with no marker.
        Assert.Equal(plotted, plot.Labels.Keys.OrderBy(id => id).ToArray());

        RecruitmentPointLabel label = plot.Labels[102];
        Assert.Equal("Berthe Dubois", label.Name);
        Assert.Equal("Scoreuse", label.ProfileName);
        Assert.True(label.IsHighlightTeam);

        // The label carries the axis z-scores, not the SVG coordinates: a marker drawn at
        // x = 744 is not a player one standard deviation out.
        var (axisX, axisY) = RecruitmentPlotAxes.Project(
            model.Scaled.Values[SheetFixture.RowOf(model, 102)],
            model.Scaled.FeatureCodes,
            RecruitmentPopulation.Field);
        Assert.Equal(axisX, label.AxisX, 9);
        Assert.Equal(axisY, label.AxisY, 9);
    }
}
