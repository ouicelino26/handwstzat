using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;
using Microsoft.AspNetCore.Components;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Task 11b — render tests for the two components of the Profils sub-tab.
//
// RecruitmentProfilesViewTests covers the view models; nothing covered the
// markup, because the test project carried no component-test harness.  These
// tests render RecruitmentClusterMap and RecruitmentClusterCard with bUnit and
// assert on the DOM: resolved ids, attribute values, element counts and text.
//
// What each test is built to catch — the mutation it must not survive:
//  - UseHref_ResolvesToAMarkerDefinedInDefs: a <defs> id and a <use href> that
//    stop agreeing, a marker path emitted without its "d", a cluster drawn with
//    another cluster's shape, and a dropped point or centroid loop.  All four
//    render an SVG that parses and shows nothing.
//  - ClusterColour_ArrivesOnTheGroupAndTheLegendSwatch: the inline
//    --cluster-color lost, mangled, or carrying the wrong cluster's colour.
//  - SvgNumbers_AreFiniteAndInvariant: a NaN or an Infinity in a coordinate,
//    which drops the marker with no error, on four cohorts including the
//    degenerate ones; and Svg() losing CultureInfo.InvariantCulture, which turns
//    "0.62" into "0,62" and silently invalidates the attribute.
//  - FollowedTeamIdWithoutAName / NobodyFollowedIsPlotted: the followed-team
//    note gated on the team NAME (the Task 11 B1 defect) or on the mere presence
//    of a team id, instead of on the enlarged markers actually being drawn.
//  - Card_FollowedTeamIdWithoutAName: the card's followed-team block gated on
//    the name, which would hide listed players.
//  - Card_FollowedTeamWithNobodyInThisProfile: the empty state dropped, which
//    makes "no player of this type" — the recruitment gap — indistinguishable
//    from "no team followed".
//  - Cards_NameEveryProfileAndEveryFollowedPlayer: the invariant
//    RecruitmentClusterMap.razor:22-24 asserts about itself, i.e. the plot
//    singling out a group that no text names.
//  - Plot_IsAnImageWithNoControlInsideIt: a marker turned into a control, which
//    puts an interactive element inside a role="img".
//  - Legend_NamesEachProfileAndItsMarkerShape: the shape name dropped from the
//    legend, which leaves colour as the only encoding of cluster identity.
//  - NoUsableClustering_RendersTheStateCardAndNoPlot: the IsPlottable guard
//    dropped from the markup branch.
//
// What bUnit cannot settle, and what therefore still needs a browser (Task 14):
//  - whether the inline --cluster-color custom property and Blazor's scoped-CSS
//    rewrite actually reach the shadow content a <use> clones.  bUnit renders
//    markup; it computes no style and clones no shadow tree.  These tests prove
//    the declaration is on the element and that every href resolves to a path
//    that has geometry — not that the marker ends up filled on screen.
//  - real focus order, contrast, and responsive behaviour.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentProfilesRenderTests : BunitContext
{
    private const int FollowedTeamId = 77;
    private const int OtherTeamId = 12;

    /// <summary>Attributes of the plot that carry SVG numbers.</summary>
    private static readonly string[] NumericAttributes =
        ["x", "y", "x1", "y1", "x2", "y2", "width", "height", "transform", "viewBox", "d"];

    private static readonly IReadOnlyList<string> AllFieldCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field).Select(feature => feature.Code).ToList();

    /// <summary>
    /// The clustered codes with every DEFENSIVE_VOLUME feature removed
    /// (ClusterLabeler.cs:38-39), so <c>ComputeAxes</c> averages over nothing for that
    /// axis and returns its <c>count &gt; 0 ? … : 0.0</c> branch — the X axis of the
    /// field plot with no present feature at all.
    /// </summary>
    private static readonly IReadOnlyList<string> CodesWithoutTheXAxisFeatures = AllFieldCodes
        .Where(code => code is not "INTERCEPTIONS" and not "BLOCKS"
                           and not "NEUTRALISATIONS" and not "FOULS_PROVOKED")
        .ToList();

    // ── The marker fill mechanism ─────────────────────────────────────────────

    [Fact]
    public void ClusterMap_UseHref_ResolvesToAMarkerDefinedInDefs()
    {
        var (model, directory) = Nominal();
        RecruitmentPlotModel plot = Plot(model, directory);
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(model, directory);

        // ① Every shape the view knows about is defined, with the ids the hrefs are
        //    built from and with geometry.  A path without a "d" renders nothing.
        var definitions = All(cut, "svg.recruitment-map__plot > defs > path").ToList();
        Assert.Equal(
            Enumerable.Range(0, RecruitmentProfilesView.MarkerCount)
                .Select(shape => $"recruitment-marker-{shape}")
                .ToList(),
            definitions.Select(path => path.GetAttribute("id") ?? string.Empty).ToList());
        Assert.Equal(
            Enumerable.Range(0, RecruitmentProfilesView.MarkerCount)
                .Select(RecruitmentProfilesView.MarkerPathOfShape)
                .ToList(),
            definitions.Select(path => path.GetAttribute("d") ?? string.Empty).ToList());

        // ② Every <use> resolves to one of those ids.
        var ids = definitions.Select(path => path.GetAttribute("id")!).ToHashSet(StringComparer.Ordinal);
        var uses = All(cut, "svg.recruitment-map__plot use").ToList();
        Assert.NotEmpty(uses);
        foreach (IElement use in uses)
        {
            string? href = use.GetAttribute("href");
            Assert.NotNull(href);
            Assert.StartsWith("#", href, StringComparison.Ordinal);
            Assert.Contains(href[1..], ids);
        }

        // ③ One <use> per plotted point plus one centroid per series, so a dropped loop
        //    is a changed count and not a silently smaller plot.
        Assert.Equal(plot.PlottedCount + plot.Series.Count, uses.Count);

        // ④ Each series resolves to ITS OWN shape, so two profiles cannot share a marker.
        var groups = All(cut, "g.recruitment-map__series").ToList();
        Assert.Equal(plot.Series.Count, groups.Count);
        for (int index = 0; index < plot.Series.Count; index++)
        {
            int clusterId = plot.Series[index].ClusterId;
            string expected = $"#recruitment-marker-{RecruitmentProfilesView.ClusterShape(clusterId)}";
            var groupUses = groups[index].QuerySelectorAll("use").ToList();

            Assert.Equal(plot.Series[index].Points.Count + 1, groupUses.Count);
            Assert.All(groupUses, use => Assert.Equal(expected, use.GetAttribute("href")));
        }
    }

    [Fact]
    public void ClusterMap_ClusterColour_ArrivesOnTheGroupAndTheLegendSwatch()
    {
        var (model, directory) = Nominal();
        RecruitmentPlotModel plot = Plot(model, directory);
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(model, directory);

        var groups = All(cut, "g.recruitment-map__series").ToList();
        var swatches = All(cut, "svg.recruitment-map__legend-marker").ToList();
        Assert.Equal(plot.Series.Count, groups.Count);
        Assert.Equal(plot.Series.Count, swatches.Count);

        for (int index = 0; index < plot.Series.Count; index++)
        {
            string expected =
                $"--cluster-color: {RecruitmentProfilesView.ClusterColor(plot.Series[index].ClusterId)};";
            Assert.Equal(expected, groups[index].GetAttribute("style"));
            Assert.Equal(expected, swatches[index].GetAttribute("style"));
        }

        // The custom property is the markers' ONLY source of colour: neither the <use>
        // elements nor the <defs> paths carry a fill.  That is why this test cannot say
        // the markers end up filled — only a browser computes styles and clones the
        // shadow content of a <use>.  It does fail if the mechanism is replaced.
        Assert.All(
            All(cut, "svg.recruitment-map__plot use")
                .Concat(All(cut, "svg.recruitment-map__plot > defs > path")),
            element => Assert.Null(element.GetAttribute("fill")));
    }

    // ── No NaN, no Infinity, no decimal comma ─────────────────────────────────

    [Theory]
    [InlineData("nominal")]
    [InlineData("identical")]
    [InlineData("single-member")]
    [InlineData("x-axis-has-no-feature")]
    public void ClusterMap_SvgNumbers_AreFiniteAndInvariant(string cohort)
    {
        var (model, directory) = cohort switch
        {
            "identical" => Identical(),
            "single-member" => SingleMemberCluster(),
            "x-axis-has-no-feature" => WithoutTheXAxisFeatures(),
            _ => Nominal()
        };

        RecruitmentPlotModel plot = Plot(model, directory);
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(model, directory);
        IElement svg = cut.Find("svg.recruitment-map__plot");

        // The plot has to be there for the scan to mean anything.
        Assert.Equal(
            plot.PlottedCount + plot.Series.Count,
            svg.QuerySelectorAll("use").Count());

        foreach (IElement element in svg.QuerySelectorAll("*").Prepend(svg))
        {
            foreach (string name in NumericAttributes)
            {
                string? value = element.GetAttribute(name);
                if (value is null)
                {
                    continue;
                }

                string where = $"{cohort}: <{element.LocalName} {name}=\"{value}\">";

                // Split on whitespace and parentheses only, so a comma stays INSIDE the
                // token and fails the invariant parse below.  Nothing this component emits
                // separates coordinates with a comma — Place, ViewBox and the marker paths
                // all use spaces — so a comma can only be the decimal separator a French
                // culture produces when Svg() loses CultureInfo.InvariantCulture, which
                // makes the whole attribute invalid and silently drops it.
                foreach (string token in Regex.Split(value, @"[\s()]+"))
                {
                    if (token.Length == 0 || !char.IsAsciiDigit(token[0]) && token[0] is not '-' and not '+' and not '.')
                    {
                        // An SVG function name (translate, scale, rotate) or a path command.
                        continue;
                    }

                    Assert.True(
                        double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double number),
                        $"{where} has the non-numeric token '{token}'.");
                    Assert.True(double.IsFinite(number), $"{where} has the non-finite token '{token}'.");
                }
            }
        }
    }

    // ── Task 11 B1: a followed team the scope could not name ──────────────────

    [Fact]
    public void ClusterMap_FollowedTeamIdWithoutAName_StillEnlargesAndAnnouncesThoseMarkers()
    {
        var (model, directory) = Nominal();
        RecruitmentPlotModel plot = Plot(model, directory, FollowedTeamId);
        int followed = plot.Series.SelectMany(series => series.Points).Count(point => point.IsHighlightTeam);
        Assert.Equal(3, followed);

        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(
            model, directory, highlightTeamId: FollowedTeamId, highlightTeamName: null);

        // The enlarged markers are drawn from the id alone.
        Assert.Equal(followed, All(cut, "use.recruitment-map__point.is-followed").Count);

        // And the note that explains them is there, naming the team as "l'equipe suivie"
        // because the scope resolved no name.
        IElement note = Assert.Single(
            All(cut, "p.recruitment-map__note"),
            paragraph => paragraph.TextContent.Contains("marqueur plus grand", StringComparison.Ordinal));
        Assert.Equal("l'equipe suivie", note.QuerySelector("strong")!.TextContent);

        // The text alternative reports the same markers, from the same count.
        Assert.Contains(
            $"{followed} joueuses de l'equipe suivie portent un marqueur plus grand",
            cut.Find("svg.recruitment-map__plot > desc").TextContent,
            StringComparison.Ordinal);

        // With a name, only the wording changes.
        cut.Render(parameters =>
            parameters.Add(component => component.HighlightTeamName, "Metz Handball"));

        Assert.Equal(followed, All(cut, "use.recruitment-map__point.is-followed").Count);
        Assert.Equal(
            "Metz Handball",
            All(cut, "p.recruitment-map__note")
                .Single(paragraph => paragraph.TextContent.Contains("marqueur plus grand", StringComparison.Ordinal))
                .QuerySelector("strong")!.TextContent);
    }

    [Fact]
    public void ClusterMap_FollowedTeamWithNoPlottedPlayer_SaysNothingAboutAFollowedTeam()
    {
        var (model, directory) = Nominal();
        const int teamNobodyIsIn = 9_999;

        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(
            model, directory, highlightTeamId: teamNobodyIsIn, highlightTeamName: "Equipe fantome");

        Assert.Empty(All(cut, "use.recruitment-map__point.is-followed"));
        Assert.DoesNotContain("marqueur plus grand", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Equipe fantome", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "equipe suivie",
            cut.Find("svg.recruitment-map__plot > desc").TextContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ClusterCard_FollowedTeamIdWithoutAName_RendersTheBlockWithTheFallbackHeading()
    {
        var (model, directory) = Nominal();
        RecruitmentClusterCardModel card = Cards(model, directory, FollowedTeamId)
            .Single(candidate => candidate.ClusterId == 0);
        Assert.NotEmpty(card.HighlightTeamMembers);

        IRenderedComponent<RecruitmentClusterCard> cut = Render<RecruitmentClusterCard>(parameters => parameters
            .Add(component => component.Card, card)
            .Add(component => component.HighlightTeamId, FollowedTeamId)
            .Add(component => component.HighlightTeamName, null));

        Assert.Equal(
            "Joueuses de l'equipe suivie dans ce profil",
            Assert.Single(
                All(cut, "h4"),
                heading => heading.TextContent.Contains("equipe suivie", StringComparison.Ordinal))
                .TextContent);

        // The members are listed, so a missing name hides nobody.
        var listed = All(cut, "li.recruitment-card__player.is-followed span.recruitment-card__player-name")
            .Select(span => span.TextContent)
            .ToList();
        foreach (RecruitmentClusterMember member in card.HighlightTeamMembers)
        {
            Assert.Contains(member.Name, listed);
        }

        Assert.Empty(All(cut, "p.recruitment-card__empty"));

        cut.Render(parameters =>
            parameters.Add(component => component.HighlightTeamName, "Metz Handball"));

        Assert.Equal(
            "Joueuses de Metz Handball dans ce profil",
            All(cut, "h4").Single(heading => heading.TextContent.StartsWith("Joueuses de", StringComparison.Ordinal))
                .TextContent);
    }

    [Fact]
    public void ClusterCard_FollowedTeamWithNobodyInThisProfile_RendersTheExplicitEmptyState()
    {
        var (model, directory) = Nominal();
        RecruitmentClusterCardModel card = Cards(model, directory, FollowedTeamId)
            .Single(candidate => candidate.ClusterId == 2);
        Assert.Empty(card.HighlightTeamMembers);

        IRenderedComponent<RecruitmentClusterCard> cut = Render<RecruitmentClusterCard>(parameters => parameters
            .Add(component => component.Card, card)
            .Add(component => component.HighlightTeamId, FollowedTeamId)
            .Add(component => component.HighlightTeamName, "Metz Handball"));

        // The recruitment gap is stated, not hidden.
        Assert.Equal(
            "Aucune joueuse de cette equipe dans ce profil.",
            Assert.Single(All(cut, "p.recruitment-card__empty")).TextContent);
        Assert.Contains(
            "Joueuses de Metz Handball dans ce profil",
            All(cut, "h4").Select(heading => heading.TextContent));

        // With no team followed at all, the block is absent — which is what makes the
        // empty state above readable as "this profile holds none of your players".
        cut.Render(parameters =>
            parameters.Add(component => component.HighlightTeamId, (int?)null));

        Assert.Empty(All(cut, "p.recruitment-card__empty"));
        Assert.DoesNotContain(
            "Joueuses de Metz Handball dans ce profil",
            All(cut, "h4").Select(heading => heading.TextContent));
    }

    // ── The cards carry everything the plot shows (RecruitmentClusterMap.razor:22-24) ──

    [Fact]
    public void ProfileCards_NameEveryProfileAndEveryFollowedPlayerThePlotSinglesOut()
    {
        var (model, directory) = Nominal();
        RecruitmentPlotModel plot = Plot(model, directory, FollowedTeamId);
        IReadOnlyList<RecruitmentClusterCardModel> cards = Cards(model, directory, FollowedTeamId);

        // Every card of the sub-tab, rendered as the page renders them: the team is
        // followed by id and the scope resolved no name for it.
        var rendered = cards
            .Select(card => Render<RecruitmentClusterCard>(parameters => parameters
                .Add(component => component.Card, card)
                .Add(component => component.HighlightTeamId, FollowedTeamId)
                .Add(component => component.HighlightTeamName, null)))
            .ToList();

        Assert.Equal(plot.Series.Count, rendered.Count);
        string allCardText = string.Join(" ", rendered.Select(card => card.Find("article").TextContent));

        foreach (RecruitmentPlotSeries series in plot.Series)
        {
            Assert.Contains(series.Name, allCardText, StringComparison.Ordinal);
            Assert.Contains($"{series.Size} joueuses", allCardText, StringComparison.Ordinal);
            Assert.Contains(
                $"marqueur {RecruitmentProfilesView.ClusterShapeName(series.ClusterId)}",
                allCardText,
                StringComparison.Ordinal);
        }

        // The two plotted axes are named on every card, each next to its own reading, and
        // every axis of the centroid gets a row.
        for (int index = 0; index < cards.Count; index++)
        {
            var terms = rendered[index].FindAll("dl.recruitment-card__position dt")
                .Select(term => term.TextContent)
                .ToList();
            Assert.Equal(new[] { cards[index].XLabel, cards[index].YLabel }, terms);
            Assert.Equal(2, rendered[index].FindAll("dl.recruitment-card__position dd").Count);
            Assert.Equal(cards[index].Axes.Count, rendered[index].FindAll("ul.recruitment-card__axes > li").Count);
        }

        // Every player the plot enlarges is named by a card.  This is the invariant the
        // Task 11 B1 defect broke: the markers were drawn from the id, the cards were
        // gated on the name, so an unnamed followed team was singled out by the plot and
        // named nowhere.
        var enlarged = plot.Series
            .SelectMany(series => series.Points)
            .Where(point => point.IsHighlightTeam)
            .Select(point => point.PlayerId)
            .ToList();
        Assert.NotEmpty(enlarged);
        foreach (int playerId in enlarged)
        {
            Assert.Contains(directory[playerId].FullName!, allCardText, StringComparison.Ordinal);
        }
    }

    // ── Accessibility claims bUnit can settle ────────────────────────────────

    [Fact]
    public void ClusterMap_Plot_IsAnImageWithNoControlInsideIt()
    {
        var (model, directory) = Nominal();
        IRenderedComponent<RecruitmentClusterMap> cut = Render<RecruitmentClusterMap>(parameters => parameters
            .Add(component => component.Model, model)
            .Add(component => component.PlayerDirectory, directory)
            .Add(component => component.HighlightTeamId, FollowedTeamId)
            .Add(component => component.HighlightTeamName, "Metz Handball")
            .Add(component => component.SelectedClusterId, 1));

        IElement svg = cut.Find("svg.recruitment-map__plot");
        Assert.Equal("img", svg.GetAttribute("role"));

        // Its accessible name and description are inside it, and both resolve.
        Assert.Equal("recruitment-map-title recruitment-map-desc", svg.GetAttribute("aria-labelledby"));
        foreach (string id in svg.GetAttribute("aria-labelledby")!.Split(' '))
        {
            IElement target = Assert.Single(svg.QuerySelectorAll($"#{id}"));
            Assert.NotEmpty(target.TextContent.Trim());
        }

        // A control inside a role="img" is unreachable, so there must be none.
        Assert.Empty(svg.QuerySelectorAll(
            "a, button, input, select, textarea, [tabindex], [role=button], [role=link], [role=tab]"));

        // The one control the map owns is outside the image, as an ordinary button.
        IElement clear = Assert.Single(All(cut, "button.recruitment-map__action"));
        Assert.Equal("Afficher tous les profils", clear.TextContent.Trim());
        Assert.Null(clear.Closest("svg"));

        // And the highlight it clears is in the markup: the other profiles are muted.
        Assert.Equal(
            RecruitmentProfilesView.BuildCards(model, FollowedTeamId, directory).Count - 1,
            All(cut, "g.recruitment-map__series.is-muted").Count);
    }

    [Fact]
    public void ClusterMap_Legend_NamesEachProfileAndItsMarkerShapeInText()
    {
        var (model, directory) = Nominal();
        RecruitmentPlotModel plot = Plot(model, directory);
        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(model, directory);

        var items = All(cut, "li.recruitment-map__legend-item").ToList();
        Assert.Equal(plot.Series.Count, items.Count);

        string description = cut.Find("svg.recruitment-map__plot > desc").TextContent;

        for (int index = 0; index < plot.Series.Count; index++)
        {
            RecruitmentPlotSeries series = plot.Series[index];
            string shape = RecruitmentProfilesView.ClusterShapeName(series.ClusterId);

            Assert.Equal(series.Name, items[index].QuerySelector(".recruitment-map__legend-name")!.TextContent);

            // Cluster identity in text, so it does not depend on the swatch's colour.
            Assert.Equal(
                $", marqueur {shape}",
                items[index].QuerySelector(".sr-only")!.TextContent);
            Assert.Contains($"marqueur {shape}", description, StringComparison.Ordinal);
        }
    }

    // ── The guard in front of the plot ───────────────────────────────────────

    [Theory]
    [InlineData("null-model")]
    [InlineData("cluster-row-count-mismatch")]
    [InlineData("missing-plotted-axis")]
    public void ClusterMap_NoUsableClustering_RendersTheStateCardAndNoPlot(string flaw)
    {
        RecruitmentModel? model = flaw switch
        {
            "null-model" => null,
            "cluster-row-count-mismatch" => WithOneClusterRowTooFew(),
            _ => WithoutAPlottedAxisScore()
        };

        Assert.False(RecruitmentProfilesView.IsPlottable(model));

        IRenderedComponent<RecruitmentClusterMap> cut = Render<RecruitmentClusterMap>(parameters => parameters
            .Add(component => component.Model, model));

        Assert.Contains(
            "Aucun profil type a tracer pour cette cohorte",
            cut.Find("section.studio-state[data-state=empty]").TextContent,
            StringComparison.Ordinal);
        Assert.Empty(All(cut, "svg.recruitment-map__plot"));
        Assert.Empty(All(cut, "g.recruitment-map__series"));
        Assert.Empty(All(cut, "li.recruitment-map__legend-item"));
    }

    [Fact]
    public void ClusterMap_RowsOutsideEveryProfile_AreCountedAndReported()
    {
        var (model, directory) = WithAnUnassignedRow();
        RecruitmentPlotModel plot = Plot(model, directory);
        Assert.Equal(1, plot.UnplottedCount);

        IRenderedComponent<RecruitmentClusterMap> cut = RenderMap(model, directory);

        IElement note = Assert.Single(
            All(cut, "p.recruitment-map__note"),
            paragraph => paragraph.TextContent.Contains("aucun profil", StringComparison.Ordinal));
        Assert.Equal(
            "1 joueuses eligibles ne sont rattachees a aucun profil et ne sont pas tracees.",
            Collapse(note.TextContent));

        // The unassigned row is not drawn, and the ones that are still add up.
        Assert.Equal(
            plot.PlottedCount + plot.Series.Count,
            All(cut, "svg.recruitment-map__plot use").Count);
    }

    // ── Harness ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Every element matching <paramref name="selector"/>, re-queried on each call.
    /// bUnit caches the collection <c>FindAll</c> returns per selector and refreshes it
    /// only when asked, so a selector used before and after a re-render would otherwise
    /// answer twice with the first query's matches.
    /// </summary>
    private static List<IElement> All<TComponent>(IRenderedComponent<TComponent> cut, string selector)
        where TComponent : IComponent =>
        cut.FindAll(selector).ToList();

    /// <summary>Rendered text with Razor's source indentation folded to single spaces.</summary>
    private static string Collapse(string text) =>
        Regex.Replace(text, @"\s+", " ").Trim();

    private IRenderedComponent<RecruitmentClusterMap> RenderMap(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> directory,
        int? highlightTeamId = null,
        string? highlightTeamName = null) =>
        Render<RecruitmentClusterMap>(parameters => parameters
            .Add(component => component.Model, model)
            .Add(component => component.PlayerDirectory, directory)
            .Add(component => component.HighlightTeamId, highlightTeamId)
            .Add(component => component.HighlightTeamName, highlightTeamName));

    private static RecruitmentPlotModel Plot(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> directory,
        int? highlightTeamId = null)
    {
        RecruitmentPlotModel? plot = RecruitmentProfilesView.BuildPlot(model, highlightTeamId, directory);
        Assert.NotNull(plot);
        return plot;
    }

    private static IReadOnlyList<RecruitmentClusterCardModel> Cards(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> directory,
        int? highlightTeamId) =>
        RecruitmentProfilesView.BuildCards(model, highlightTeamId, directory);

    // ── Fixtures ─────────────────────────────────────────────────────────────

    private sealed record Member(int PlayerId, int Cluster, double Interceptions, double Goals, string Name, int TeamId);

    /// <summary>
    /// Three clusters of three, spread on both plotted axes, with three players of the
    /// followed team in clusters 0 and 1 and none in cluster 2 — so the same fixture
    /// exercises a populated followed-team block and an empty one.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory) Nominal() =>
        Build(
        [
            new Member(101, 0, 1.0, 2.0, "Alice Martin", OtherTeamId),
            new Member(102, 0, 2.1, 2.0, "Berthe Dubois", FollowedTeamId),
            new Member(103, 0, 1.5, 2.0, "Chloe Lefevre", OtherTeamId),
            new Member(104, 1, 0.3, 0.0, "Zoe Petit", FollowedTeamId),
            new Member(105, 1, -0.3, 0.0, "Elise Garnier", OtherTeamId),
            new Member(106, 1, 0.05, 0.0, "Diane Roux", FollowedTeamId),
            new Member(107, 2, 3.0, -1.0, "Gaelle Moreau", OtherTeamId),
            new Member(108, 2, 3.2, -1.0, "Hanna Simon", OtherTeamId),
            new Member(109, 2, 3.4, -1.0, "Ines Caron", OtherTeamId)
        ],
        ["Scoreuse", "Profil median", "Specialiste defense"]);

    /// <summary>
    /// Six players with the same feature vector: every point and every centroid land on
    /// the same spot, so the data range is zero on both axes.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory) Identical() =>
        Build(
            Enumerable.Range(201, 6)
                .Select(id => new Member(id, (id - 201) / 2, 1.25, -0.5, $"Clone {id}", OtherTeamId))
                .ToList(),
            ["Profil A", "Profil B", "Profil C"]);

    /// <summary>Three clusters, one of which has a single member.</summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory)
        SingleMemberCluster() =>
        Build(
        [
            new Member(301, 0, 2.0, 2.0, "Solo Unique", FollowedTeamId),
            new Member(302, 1, 0.0, 0.0, "Paire Une", OtherTeamId),
            new Member(303, 1, 0.1, 0.1, "Paire Deux", OtherTeamId),
            new Member(304, 2, -2.0, -2.0, "Trio Un", OtherTeamId),
            new Member(305, 2, -2.1, -2.1, "Trio Deux", OtherTeamId),
            new Member(306, 2, -2.2, -2.2, "Trio Trois", OtherTeamId)
        ],
        ["Isolee", "Duo", "Trio"]);

    /// <summary>
    /// The nominal cohort with every feature of the plot's X axis absent from
    /// <c>Scaled.FeatureCodes</c>, so <c>ComputeAxes</c> returns 0.0 for that axis and
    /// every point and centroid shares the same X.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory)
        WithoutTheXAxisFeatures()
    {
        var (model, directory) = Build(
        [
            new Member(401, 0, 1.0, 2.0, "Amelie Blanc", OtherTeamId),
            new Member(402, 0, 2.1, 2.0, "Bea Noir", OtherTeamId),
            new Member(403, 1, 0.3, 0.0, "Carole Gris", OtherTeamId),
            new Member(404, 1, -0.3, 0.0, "Dina Vert", OtherTeamId),
            new Member(405, 2, 3.0, -1.0, "Eva Bleu", OtherTeamId),
            new Member(406, 2, 3.4, -1.0, "Fanny Rouge", OtherTeamId)
        ],
        ["Profil X", "Profil Y", "Profil Z"],
        CodesWithoutTheXAxisFeatures);

        // The fixture is only worth anything if the axis really is unmeasured.
        var (xCode, _) = RecruitmentPlotAxes.AxisCodes(RecruitmentPopulation.Field);
        Assert.All(model.Profiles, profile => Assert.Equal(0.0, profile.AxisScores[xCode]));

        return (model, directory);
    }

    /// <summary>The nominal cohort with one row attached to no cluster.</summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory)
        WithAnUnassignedRow()
    {
        var (model, directory) = Nominal();
        int[] clusters = model.ClusterOfRow.ToArray();
        clusters[^1] = RecruitmentModelService.NoCluster;

        // Profiles keep their declared Size; only the row's attachment changes, which is
        // exactly what an unassigned row looks like coming out of the service.
        return (model with { ClusterOfRow = clusters }, directory);
    }

    private static RecruitmentModel WithOneClusterRowTooFew()
    {
        var (model, _) = Nominal();
        return model with { ClusterOfRow = model.ClusterOfRow[..^1] };
    }

    private static RecruitmentModel WithoutAPlottedAxisScore()
    {
        var (model, _) = Nominal();
        var (xCode, _) = RecruitmentPlotAxes.AxisCodes(RecruitmentPopulation.Field);

        var profiles = model.Profiles
            .Select(profile => profile with
            {
                AxisScores = profile.AxisScores
                    .Where(axis => axis.Key != xCode)
                    .ToDictionary(axis => axis.Key, axis => axis.Value)
            })
            .ToList()
            .AsReadOnly();

        return model with { Profiles = profiles };
    }

    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory) Build(
        IReadOnlyList<Member> members,
        IReadOnlyList<string> names,
        IReadOnlyList<string>? featureCodes = null)
    {
        IReadOnlyList<string> codes = featureCodes ?? AllFieldCodes;

        double[][] values = members
            .Select(member => Vector(codes, member.Interceptions, member.Goals))
            .ToArray();
        int[] clusterOfRow = members.Select(member => member.Cluster).ToArray();

        var profiles = new List<ClusterProfile>(names.Count);
        for (int cluster = 0; cluster < names.Count; cluster++)
        {
            int[] rows = Enumerable.Range(0, members.Count)
                .Where(row => clusterOfRow[row] == cluster)
                .ToArray();
            Assert.NotEmpty(rows);

            var centroid = new double[codes.Count];
            foreach (int row in rows)
            {
                for (int feature = 0; feature < centroid.Length; feature++)
                {
                    centroid[feature] += values[row][feature] / rows.Length;
                }
            }

            profiles.Add(new ClusterProfile(
                cluster,
                names[cluster],
                rows.Length,
                centroid,
                ClusterLabeler.ComputeAxes(centroid, codes, RecruitmentPopulation.Field),
                rows.Take(3).Select(row => members[row].PlayerId).ToList()));
        }

        var model = new RecruitmentModel(
            new RecruitmentCohort(
                RecruitmentPopulation.Field,
                NormalizationMode.Per60,
                EligibilityPreset.Large,
                members.Select(member => new FeatureVector(member.PlayerId, [], 0)).ToList().AsReadOnly(),
                [],
                1.0),
            new ScaledMatrix(values, new double[codes.Count], Enumerable.Repeat(1.0, codes.Count).ToArray(), codes),
            new KSelection(names.Count, 0.42, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        IReadOnlyDictionary<int, PlayerGlobalStatsDto> directory = members.ToDictionary(
            member => member.PlayerId,
            member => new PlayerGlobalStatsDto
            {
                PlayerId = member.PlayerId,
                FullName = member.Name,
                TeamId = member.TeamId,
                TeamName = member.TeamId == FollowedTeamId ? "Metz Handball" : "Autre club"
            });

        return (model, directory);
    }

    private static double[] Vector(IReadOnlyList<string> codes, double interceptions, double goals)
    {
        var vector = new double[codes.Count];
        for (int index = 0; index < codes.Count; index++)
        {
            vector[index] = codes[index] switch
            {
                "INTERCEPTIONS" => interceptions,
                "GOALS_IN_PLAY" => goals,
                _ => 0.0
            };
        }

        return vector;
    }
}
