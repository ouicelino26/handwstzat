using AngleSharp.Dom;
using Bunit;
using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Render tests for the pointed-at player: the map's readout band and markers,
// and the pinned sheet.
//
// What each test is built to catch — the mutation it must not survive:
//  - Readout_IdleBandIsRenderedAnyway: the band rendered only once something is
//    hovered, which inserts a block above the plot and slides the plot out from
//    under the cursor that is pointing at it.
//  - Readout_NamesTheHoveredPlayer: the hover wired to the marker's SVG
//    coordinates rather than to the player, which is the defect this whole piece
//    answers — a marker you can point at and not identify.
//  - Markers_CarryANativeTitle: the per-marker <title> dropped, which removes the
//    cursor-adjacent name the browser draws itself.
//  - Markers_StayOutOfTheAccessibilityTree: the series groups made focusable or
//    given a role. 127 markers are not a tab order, and the cards are the
//    keyboard path; a change that makes them controls has to be deliberate.
//  - Sheet_UnmeasuredFeatureSaysSoRatherThanZero: the sheet printing 0,00 for a
//    feature it has no reading for. That is the house contract, and the reason
//    the sheet carries Value separately from Z.
//  - Sheet_InvertedFeatureIsTaggedInText: the "moins est mieux" tag dropped,
//    leaving the row's tint as the only cue that a positive deviation is bad —
//    which fails for anyone who does not see the tint.
//  - Sheet_CloseRaisesClosed: the close button wired to nothing.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentPlayerSheetRenderTests : BunitContext
{
    private const int FollowedTeamId = 77;

    // ── The readout band ─────────────────────────────────────────────────────

    [Fact]
    public void Readout_IdleBandIsRenderedAnyway()
    {
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap();

        IElement readout = cut.Find("p.recruitment-map__readout");
        Assert.Contains("is-idle", readout.ClassList);
        Assert.Equal("status", readout.GetAttribute("role"));

        // The placeholder names both paths to a sheet, including the one that works
        // without a mouse: the markers are not controls, so the band is where that gets
        // said.
        Assert.Contains("Survolez un marqueur", readout.TextContent, StringComparison.Ordinal);
        Assert.Contains("clavier", readout.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Readout_NamesTheHoveredPlayer()
    {
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap();

        IElement marker = Assert.Single(
            cut.FindAll("use.recruitment-map__point"),
            point => point.QuerySelector("title")!.TextContent.Trim() == "Berthe Dubois");

        await cut.InvokeAsync(() => marker.MouseEnter());

        IElement readout = cut.Find("p.recruitment-map__readout");
        Assert.DoesNotContain("is-idle", readout.ClassList);

        // The player, named — not a coordinate.
        Assert.Equal(
            "Berthe Dubois",
            cut.Find("strong.recruitment-map__readout-name").TextContent.Trim());

        string meta = cut.Find("span.recruitment-map__readout-meta").TextContent;
        Assert.Contains("Besancon", meta, StringComparison.Ordinal);
        Assert.Contains("Arriere droite", meta, StringComparison.Ordinal);
        Assert.Contains("Scoreuse", meta, StringComparison.Ordinal);

        // The axes carry her z-scores and never the SVG transform. The expectation is
        // projected from her own vector rather than written out: ComputeAxes averages over
        // every feature of an axis and negates the inverted ones, so a hand-computed
        // number here would test the arithmetic in the test and not the readout.
        var (model, _) = SheetFixture.Build();
        var (expectedX, expectedY) = RecruitmentPlotAxes.Project(
            model.Scaled.Values[SheetFixture.RowOf(model, 102)],
            model.Scaled.FeatureCodes,
            RecruitmentPopulation.Field);

        string axes = cut.Find("span.recruitment-map__readout-axes").TextContent;
        Assert.Contains(Signed(expectedX), axes, StringComparison.Ordinal);
        Assert.Contains(Signed(expectedY), axes, StringComparison.Ordinal);

        // And those are readings, not pixels: the frame spans 76..744 in SVG user units, so
        // anything the plot could have leaked here would be far outside a z-score.
        Assert.True(Math.Abs(expectedX) < 10.0);
        Assert.True(Math.Abs(expectedY) < 10.0);
    }

    [Fact]
    public void Markers_CarryANativeTitle()
    {
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap();

        IReadOnlyList<IElement> points = cut.FindAll("use.recruitment-map__point");
        Assert.NotEmpty(points);
        Assert.All(points, point =>
        {
            IElement? title = point.QuerySelector("title");
            Assert.NotNull(title);
            Assert.False(string.IsNullOrWhiteSpace(title!.TextContent));
        });
    }

    [Fact]
    public void Markers_StayOutOfTheAccessibilityTree()
    {
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap();

        // The series groups remain aria-hidden and the markers remain unfocusable: they
        // are a pointer affordance layered onto an image, not 127 tab stops. The cards'
        // name buttons are the keyboard path, which Readout_IdleBandIsRenderedAnyway
        // checks the band announces.
        Assert.All(
            cut.FindAll("g.recruitment-map__series"),
            group => Assert.Equal("true", group.GetAttribute("aria-hidden")));

        Assert.All(
            cut.FindAll("use.recruitment-map__point"),
            point =>
            {
                Assert.False(point.HasAttribute("tabindex"));
                Assert.False(point.HasAttribute("role"));
            });
    }

    [Fact]
    public async Task Markers_ClickingOneRaisesThePlayerId()
    {
        var pinned = new List<int>();
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(onPinned: id => pinned.Add(id));

        await cut.InvokeAsync(() => cut.FindAll("use.recruitment-map__point")[0].Click());

        int id = Assert.Single(pinned);
        Assert.Contains(id, new[] { 101, 102, 103, 104 });
    }

    [Fact]
    public void Markers_ThePinnedOneIsMarked()
    {
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(pinnedPlayerId: 102);

        IElement marked = Assert.Single(cut.FindAll("use.recruitment-map__point.is-pinned"));

        // Marked by its outline through the class, and still carrying its own name.
        Assert.Equal("Berthe Dubois", marked.QuerySelector("title")!.TextContent.Trim());

        // And the band keeps naming her with nothing hovered, so the sheet below is never
        // anonymous.
        Assert.Equal(
            "Berthe Dubois",
            cut.Find("strong.recruitment-map__readout-name").TextContent.Trim());
    }

    // ── The pinned sheet ─────────────────────────────────────────────────────

    [Fact]
    public void Sheet_UnmeasuredFeatureSaysSoRatherThanZero()
    {
        // 101 has INTERCEPTIONS absent and GOALS_IN_PLAY measured at the cohort mean.
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(101);

        IElement row = RowOf(cut, "Interceptions");
        Assert.Contains("non renseigne", row.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain(Signed(0.0), row.TextContent, StringComparison.Ordinal);
        Assert.Null(row.QuerySelector("strong.recruitment-sheet__score"));

        // While the genuine reading at the mean DOES print its zero, which is the whole
        // distinction: the two are not the same row.
        IElement atMean = RowOf(cut, "Buts jeu ouvert");
        Assert.Equal(
            Signed(0.0),
            atMean.QuerySelector("strong.recruitment-sheet__score")!.TextContent.Trim());

        // And the caption reports the shortfall rather than claiming 15 readings.
        Assert.Contains(
            "14 sur 15 sont renseignes",
            cut.Find("table.recruitment-sheet__features caption").TextContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Sheet_InvertedFeatureIsTaggedInText()
    {
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(102);

        IElement turnovers = RowOf(cut, "Pertes de balle");

        // Above the cohort on a LowerIsBetter feature: the row reads as a weakness, and
        // the direction is spelled out rather than carried by the tint alone.
        Assert.Contains("is-weakness", turnovers.ClassList);
        Assert.Contains("moins est mieux", turnovers.TextContent, StringComparison.Ordinal);
        Assert.Contains(
            "is-unfavourable",
            turnovers.QuerySelector("span.recruitment-sheet__bar-fill")!.ClassList);

        // The same deviation on an ordinary feature is a strength.
        IElement goals = RowOf(cut, "Buts jeu ouvert");
        Assert.Contains("is-strength", goals.ClassList);
        Assert.DoesNotContain("moins est mieux", goals.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Sheet_BarDivergesFromTheMeanIndependentlyOfTheColour()
    {
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(102);

        // Side and colour are separate questions, and on an inverted feature they
        // disagree. A single class driving both left every fill anchored to the left edge
        // of its track, so a negative and a positive deviation grew the same way and the
        // bar stopped reporting which side of the cohort she was on.
        //
        // Above the mean on an ordinary feature: right of centre, favourable.
        IElement goals = Fill(cut, "Buts jeu ouvert");
        Assert.Contains("is-above", goals.ClassList);
        Assert.Contains("is-favourable", goals.ClassList);

        // Above the mean on an inverted one: still right of centre, but unfavourable.
        IElement turnovers = Fill(cut, "Pertes de balle");
        Assert.Contains("is-above", turnovers.ClassList);
        Assert.Contains("is-unfavourable", turnovers.ClassList);

        // And every fill declares exactly one side, so none of them falls back to the
        // track's left edge.
        Assert.All(
            cut.FindAll("span.recruitment-sheet__bar-fill"),
            fill => Assert.True(
                fill.ClassList.Contains("is-above") ^ fill.ClassList.Contains("is-below"),
                $"A bar fill must declare one side and only one: {fill.ClassName}"));
    }

    [Fact]
    public void Sheet_BelowTheMeanOnAnInvertedFeatureIsAStrengthOnTheLeft()
    {
        // 101 is under the cohort on turnovers, which is the case where a left-hand bar
        // has to be green: the side comes from the sign, the colour from LowerIsBetter.
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(101);

        IElement turnovers = Fill(cut, "Pertes de balle");
        Assert.Contains("is-below", turnovers.ClassList);
        Assert.Contains("is-favourable", turnovers.ClassList);
    }

    [Fact]
    public void Sheet_FlatColumnIsNotReadAsAnAverage()
    {
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(102);

        IElement blocks = RowOf(cut, "Contres");
        Assert.Contains("cohorte sans dispersion", blocks.TextContent, StringComparison.Ordinal);
        Assert.Null(blocks.QuerySelector("strong.recruitment-sheet__score"));
    }

    [Fact]
    public void Sheet_StrongestDeviationsComeFirst()
    {
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(102);

        var labels = cut.FindAll("table.recruitment-sheet__features tbody th")
            .Select(cell => cell.TextContent)
            .ToList();

        // A coach opens a sheet to see what stands out; model order buries it. 102's two
        // largest deviations are goals (+1,30) and turnovers (+1,10), and interceptions
        // (+0,60) follows.
        Assert.StartsWith("Buts jeu ouvert", labels[0].Trim(), StringComparison.Ordinal);
        Assert.StartsWith("Pertes de balle", labels[1].Trim(), StringComparison.Ordinal);
        Assert.StartsWith("Interceptions", labels[2].Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void Sheet_NamesHerAndHerProfile()
    {
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(102);

        Assert.Equal("Berthe Dubois", cut.Find("#recruitment-sheet-heading").TextContent.Trim());

        string meta = cut.Find("p.recruitment-sheet__meta").TextContent;
        Assert.Contains("Besancon", meta, StringComparison.Ordinal);
        Assert.Contains("24 ans", meta, StringComparison.Ordinal);
        Assert.Contains("equipe suivie", meta, StringComparison.Ordinal);

        var terms = cut.FindAll("dl.recruitment-sheet__position dt").Select(t => t.TextContent.Trim()).ToList();
        Assert.Contains("Profil type", terms);
        Assert.Contains("Distance au centre du profil", terms);

        // The footnote is what keeps the z column readable, so it has to be there.
        Assert.Contains(
            "Un indicateur non renseigne n'est pas un indicateur",
            cut.Find("p.recruitment-sheet__hint").TextContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sheet_CloseRaisesClosed()
    {
        int closed = 0;
        IRenderedComponent<RecruitmentPlayerSheet> cut = RenderSheet(102, onClosed: () => closed++);

        await cut.InvokeAsync(() => cut.Find("button.recruitment-sheet__close").Click());

        Assert.Equal(1, closed);
    }

    // ── Harness ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A z-score as the components write it. Computed rather than spelled out: the decimal
    /// separator follows the running culture, which is invariant under bUnit and a comma in
    /// the app, so a literal separator would pin the test host and not the behaviour.
    /// </summary>
    private static string Signed(double score) => score.ToString("+0.00;-0.00;0.00");

    private static IElement Fill(IRenderedComponent<RecruitmentPlayerSheet> cut, string label) =>
        RowOf(cut, label).QuerySelector("span.recruitment-sheet__bar-fill")
            ?? throw new InvalidOperationException($"No bar fill on the '{label}' row.");

    private static IElement RowOf(IRenderedComponent<RecruitmentPlayerSheet> cut, string label) =>
        Assert.Single(
            cut.FindAll("table.recruitment-sheet__features tbody tr"),
            row => row.QuerySelector("th")!.TextContent.Contains(label, StringComparison.Ordinal));

    private IRenderedComponent<RecruitmentClusterMap> RenderMap(
        int? pinnedPlayerId = null,
        Action<int>? onPinned = null)
    {
        var (model, directory) = SheetFixture.Build();

        return Render<RecruitmentClusterMap>(parameters =>
        {
            parameters
                .Add(component => component.Model, model)
                .Add(component => component.PlayerDirectory, directory)
                .Add(component => component.HighlightTeamId, FollowedTeamId)
                .Add(component => component.PinnedPlayerId, pinnedPlayerId);

            if (onPinned is not null)
            {
                parameters.Add(component => component.PlayerPinned, onPinned);
            }
        });
    }

    private IRenderedComponent<RecruitmentPlayerSheet> RenderSheet(
        int playerId,
        Action? onClosed = null)
    {
        var (model, directory) = SheetFixture.Build();
        RecruitmentPlayerSheetModel? built =
            RecruitmentProfilesView.BuildSheet(model, playerId, FollowedTeamId, directory);
        Assert.NotNull(built);
        RecruitmentPlayerSheetModel sheet = built!;

        return Render<RecruitmentPlayerSheet>(parameters =>
        {
            parameters.Add(component => component.Sheet, sheet);

            if (onClosed is not null)
            {
                parameters.Add(component => component.Closed, onClosed);
            }
        });
    }
}
