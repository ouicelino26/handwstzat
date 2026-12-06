using AngleSharp.Dom;
using Bunit;
using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Task 12b — render tests for RecruitmentSimilarityPanel.
//
// RecruitmentSimilarityViewTests covers the engine and the view model; these
// render the component with bUnit and assert on the DOM.
//
// What each test is built to catch — the mutation it must not survive:
//  - Ready_LabelsTheIndexAsAStatisticalIndexAndNeverAsAProbability: the one
//    wording rule of this sub-tab, checked per card and across the whole markup.
//    A label dropped from a card, or a "probabilite de reussite" reintroduced
//    anywhere on the panel, fails it.
//  - Ready_RanksContinueFromTheCardsIntoTheTable: the top three and the rest
//    renumbered independently, or the explorable tail dropped — both of which
//    render a plausible panel that misreports the ranking.
//  - WithoutValidClustering_DisablesTheProfileFilterAndSaysWhy: the degenerate
//    reading.  It fails if the checkbox stays enabled, if it shows as checked
//    while the search ignored it, if the explanation is missing or not wired to
//    the control by aria-describedby, or if the neighbour list disappears.
//  - WithAValidClustering_SaysNothingAboutAMissingOne: the explanation left on
//    screen unconditionally, which would make the degenerate reading invisible.
//  - CohortTooSmall_RendersTheStateCardAndNoControl: a picker and three filters
//    offered over a cohort the search refuses.
//  - NoReference_OffersEveryEligiblePlayerAndNoResult: the picker gated on
//    having a reference already, i.e. a tab reachable only from the Profils one.
//  - ChangingTheReference_RaisesTheCallbackWithThePlayerId: the id lost, or the
//    empty option read as player 0 instead of "no reference".
//  - TogglingAFilter_RaisesTheCallbackWithTheWholeSet: one toggle clearing the
//    other two.
//  - FollowedTeamIdWithoutAName_StillMarksAndAnnouncesThoseRows: the Task 11 B1
//    defect in this sub-tab — the note gated on the team NAME, or on the mere
//    presence of a team id, instead of on rows actually being marked.
//  - ApiStringsAreEncoded_AndNeverMarkup: a name or team name reaching the DOM
//    as markup instead of text.
//
// What bUnit cannot settle, and what therefore still needs a browser:
//  - real focus order, contrast, computed styles and responsive behaviour;
//  - whether a native <select> with this many options is usable on a phone.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentSimilarityRenderTests : BunitContext
{
    private const int ReferenceId = 101;
    private const int FollowedTeamId = 77;
    private const int OtherTeamId = 12;

    // ── The wording rule ─────────────────────────────────────────────────────

    [Fact]
    public void Panel_Ready_LabelsTheIndexAsAStatisticalIndexAndNeverAsAProbability()
    {
        var (model, players) = Cohort();
        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(model, players, ReferenceId);

        var cards = All(cut, "article.recruitment-similarity__card");
        Assert.Equal(RecruitmentSimilarity.HighlightCount, cards.Count);

        foreach (IElement card in cards)
        {
            IElement index = card.QuerySelector("p.recruitment-similarity__index")!;
            Assert.Equal(
                "indice de similarite statistique",
                index.QuerySelector("span.recruitment-similarity__index-label")!.TextContent.Trim());
            Assert.EndsWith(" %", index.QuerySelector("strong")!.TextContent.Trim(), StringComparison.Ordinal);
        }

        // The table of the explorable tail names the same quantity the same way.
        Assert.Contains(
            "indice de similarite statistique",
            cut.Find("table.recruitment-similarity__table caption").TextContent,
            StringComparison.Ordinal);

        // And nothing anywhere on the panel sells it as a chance of succeeding.
        Assert.DoesNotContain("probabilit", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reussite", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Panel_Ready_RanksContinueFromTheCardsIntoTheTable()
    {
        var (model, players) = Cohort();
        SimilarityPanelModel panel = RecruitmentSimilarity.BuildPanel(
            model, players, ReferenceId, SimilarityFilters.None, null, RecruitmentSimilarity.DefaultTopN);
        Assert.Equal(RecruitmentSimilarity.HighlightCount, panel.Highlighted.Count);
        Assert.NotEmpty(panel.Others);

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(model, players, ReferenceId);

        var cardRanks = All(cut, "article.recruitment-similarity__card span.recruitment-similarity__rank")
            .Select(span => span.TextContent.Trim())
            .ToList();
        var tableRanks = All(cut, "table.recruitment-similarity__table tbody th")
            .Select(cell => cell.TextContent.Trim())
            .ToList();

        Assert.Equal(
            Enumerable.Range(1, panel.Highlighted.Count + panel.Others.Count)
                .Select(rank => rank.ToString())
                .ToList(),
            cardRanks.Concat(tableRanks).ToList());

        // The names follow the same single ranking.
        Assert.Equal(
            panel.Highlighted.Select(row => row.Player.Name).ToList(),
            All(cut, "article.recruitment-similarity__card h4").Select(h => h.TextContent.Trim()).ToList());
        Assert.Equal(
            panel.Others.Select(row => row.Player.Name).ToList(),
            All(cut, "table.recruitment-similarity__table tbody tr")
                .Select(row => row.QuerySelectorAll("td").First().TextContent.Trim())
                .ToList());

        Assert.Equal(
            $"Explorer les {panel.Others.Count} joueuses suivantes",
            cut.Find("details.recruitment-similarity__more > summary").TextContent.Trim());
    }

    // ── The degenerate clustering, which is the ordinary reading ──────────────

    [Fact]
    public void Panel_WithoutValidClustering_DisablesTheProfileFilterAndSaysWhy()
    {
        var (model, players) = Cohort(withClustering: false);

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(
            model,
            players,
            ReferenceId,
            new SimilarityFilters(SameProfile: true, SamePosition: false, ExcludeSameTeam: false));

        IElement profileFilter = ProfileCheckbox(cut);
        Assert.True(profileFilter.HasAttribute("disabled"));

        // Not shown as checked either: the search ignored it, so a ticked box would claim
        // a restriction the result does not carry.
        Assert.False(profileFilter.HasAttribute("checked"));

        // The explanation is on screen, and the control points at it.
        IElement notice = cut.Find("p.recruitment-similarity__notice");
        Assert.Equal(notice.GetAttribute("id"), profileFilter.GetAttribute("aria-describedby"));
        Assert.Contains("Meme profil type", notice.TextContent, StringComparison.Ordinal);

        // And the search went ahead: the list is the whole point of this reading.
        Assert.Equal(
            RecruitmentSimilarity.HighlightCount,
            All(cut, "article.recruitment-similarity__card").Count);
        Assert.Empty(All(cut, "section.studio-state"));

        // With no profile to name, each row says so rather than showing a blank cell.
        Assert.All(
            All(cut, "table.recruitment-similarity__table tbody tr"),
            row => Assert.Equal("Aucun profil type", row.QuerySelectorAll("td")[3].TextContent.Trim()));
    }

    [Fact]
    public void Panel_WithAValidClustering_SaysNothingAboutAMissingOneAndHonoursTheFilter()
    {
        var (model, players) = Cohort();

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(
            model,
            players,
            ReferenceId,
            new SimilarityFilters(SameProfile: true, SamePosition: false, ExcludeSameTeam: false));

        IElement profileFilter = ProfileCheckbox(cut);
        Assert.False(profileFilter.HasAttribute("disabled"));
        Assert.True(profileFilter.HasAttribute("checked"));
        Assert.Null(profileFilter.GetAttribute("aria-describedby"));
        Assert.Empty(All(cut, "p.recruitment-similarity__notice"));

        // Cluster 0 holds the reference and five others, so the filter is visibly applied.
        Assert.Contains(
            "5 joueuses classees",
            cut.Find("p.recruitment-similarity__count").TextContent,
            StringComparison.Ordinal);
        Assert.All(
            All(cut, "article.recruitment-similarity__card p.recruitment-similarity__meta"),
            meta => Assert.Contains("Scoreuses", meta.TextContent, StringComparison.Ordinal));
    }

    // ── The two cohort readings with no result ───────────────────────────────

    [Fact]
    public void Panel_CohortTooSmall_RendersTheStateCardAndNoControl()
    {
        var (model, players) = Cohort(size: RecruitmentSimilarity.MinCohortForSimilarity - 1);

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(model, players, ReferenceId);

        Assert.Contains(
            $"il en faut {RecruitmentSimilarity.MinCohortForSimilarity}",
            cut.Find("section.studio-state[data-state=empty]").TextContent,
            StringComparison.Ordinal);

        // No picker and no filter over a cohort the search refuses.
        Assert.Empty(All(cut, "section.recruitment-similarity"));
        Assert.Empty(All(cut, "select"));
        Assert.Empty(All(cut, "input[type=checkbox]"));
    }

    [Fact]
    public void Panel_NoReference_OffersEveryEligiblePlayerAndNoResult()
    {
        var (model, players) = Cohort();

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(model, players, reference: null);

        // Every eligible row is selectable, plus the empty option, which is the one
        // selected — so this tab is usable without coming from the Profils one.
        var options = All(cut, "select.recruitment-similarity__select option");
        Assert.Equal(model.Cohort.Eligible.Count + 1, options.Count);
        Assert.Equal(string.Empty, options[0].GetAttribute("value"));
        Assert.True(options[0].HasAttribute("selected"));
        Assert.All(options.Skip(1), option => Assert.False(option.HasAttribute("selected")));

        Assert.Empty(All(cut, "article.recruitment-similarity__card"));
        Assert.Empty(All(cut, "table.recruitment-similarity__table"));
        Assert.Contains(
            "Choisissez une joueuse de reference",
            cut.Find("p.recruitment-similarity__empty").TextContent,
            StringComparison.Ordinal);
    }

    // ── The two callbacks ────────────────────────────────────────────────────

    [Fact]
    public async Task Panel_ChangingTheReference_RaisesTheCallbackWithThePlayerId()
    {
        var (model, players) = Cohort();
        var seen = new List<int?>();

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(
            model, players, ReferenceId, onReference: playerId => seen.Add(playerId));

        // The current reference is the selected option, so the control shows the state the
        // page holds rather than resetting to the top of the list.
        IElement selected = Assert.Single(
            All(cut, "select.recruitment-similarity__select option"),
            option => option.HasAttribute("selected"));
        Assert.Equal(ReferenceId.ToString(), selected.GetAttribute("value"));

        await cut.InvokeAsync(() => cut.Find("select.recruitment-similarity__select").Change("104"));
        await cut.InvokeAsync(() => cut.Find("select.recruitment-similarity__select").Change(string.Empty));

        // The empty option is "no reference", not player 0.
        Assert.Equal(new int?[] { 104, null }, seen);
    }

    [Fact]
    public async Task Panel_TogglingAFilter_RaisesTheCallbackWithTheWholeSet()
    {
        var (model, players) = Cohort();
        var seen = new List<SimilarityFilters>();

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(
            model,
            players,
            ReferenceId,
            new SimilarityFilters(SameProfile: true, SamePosition: false, ExcludeSameTeam: false),
            onFilters: filters => seen.Add(filters));

        await cut.InvokeAsync(() => All(cut, "input[type=checkbox]")[2].Change(true));

        // The two filters the user did not touch are carried over untouched.
        Assert.Equal(
            new SimilarityFilters(SameProfile: true, SamePosition: false, ExcludeSameTeam: true),
            Assert.Single(seen));
    }

    // ── A followed team the scope could not name ─────────────────────────────

    [Fact]
    public void Panel_FollowedTeamIdWithoutAName_StillMarksAndAnnouncesThoseRows()
    {
        var (model, players) = Cohort();

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(
            model, players, ReferenceId, highlightTeamId: FollowedTeamId, highlightTeamName: null);

        int marked = All(cut, ".is-followed").Count;
        Assert.Equal(2, marked);

        IElement note = Assert.Single(
            All(cut, "p.recruitment-similarity__note"),
            paragraph => paragraph.TextContent.Contains("portent un lisere", StringComparison.Ordinal));
        Assert.Equal("l'equipe suivie", note.QuerySelector("strong")!.TextContent);
        Assert.Contains($"{marked} joueuses de", note.TextContent, StringComparison.Ordinal);

        // With a name, only the wording changes.
        cut.Render(parameters => parameters
            .Add(component => component.Model, model)
            .Add(component => component.PlayerDirectory, players)
            .Add(component => component.ReferencePlayerId, (int?)ReferenceId)
            .Add(component => component.Filters, SimilarityFilters.None)
            .Add(component => component.HighlightTeamId, (int?)FollowedTeamId)
            .Add(component => component.HighlightTeamName, "Metz Handball"));

        Assert.Equal(marked, All(cut, ".is-followed").Count);
        Assert.Equal(
            "Metz Handball",
            All(cut, "p.recruitment-similarity__note")
                .Single(paragraph => paragraph.TextContent.Contains("portent un lisere", StringComparison.Ordinal))
                .QuerySelector("strong")!.TextContent);
    }

    [Fact]
    public void Panel_FollowedTeamWithNobodyInTheRanking_SaysNothingAboutAFollowedTeam()
    {
        var (model, players) = Cohort();
        const int teamNobodyIsIn = 9_999;

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(
            model, players, ReferenceId, highlightTeamId: teamNobodyIsIn, highlightTeamName: "Equipe fantome");

        Assert.Empty(All(cut, ".is-followed"));
        Assert.DoesNotContain("portent un lisere", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Equipe fantome", cut.Markup, StringComparison.Ordinal);
    }

    // ── API strings are text, never markup ───────────────────────────────────

    [Fact]
    public void Panel_ApiStringsAreEncoded_AndNeverMarkup()
    {
        const string hostile = "<script>alert('x')</script>Nadia";
        var (model, players) = Cohort();
        var directory = new Dictionary<int, PlayerGlobalStatsDto>(players);
        directory[102] = Clone(players[102], fullName: hostile, teamName: "<b>Club</b>");

        IRenderedComponent<RecruitmentSimilarityPanel> cut = RenderPanel(model, directory, ReferenceId);

        // 102 is the nearest neighbour, so she is on the first card.
        IElement card = All(cut, "article.recruitment-similarity__card")[0];
        Assert.Equal(hostile, card.QuerySelector("h4")!.TextContent);
        Assert.Contains("<b>Club</b>", card.QuerySelector("p.recruitment-similarity__meta")!.TextContent, StringComparison.Ordinal);

        // Text, not markup: no element came from the name, and the raw markup shows the
        // encoded form.
        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(card.QuerySelectorAll("b"));
        Assert.Contains("&lt;script&gt;", cut.Markup, StringComparison.Ordinal);
    }

    // ── Harness ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Every element matching <paramref name="selector"/>, re-queried on each call.
    /// bUnit caches the collection <c>FindAll</c> returns per selector and refreshes it
    /// only when asked, so a selector used before and after a re-render would otherwise
    /// answer twice with the first query's matches.
    /// </summary>
    private static List<IElement> All(
        IRenderedComponent<RecruitmentSimilarityPanel> cut,
        string selector) =>
        cut.FindAll(selector).ToList();

    /// <summary>The "meme profil type" checkbox, which is the first of the three.</summary>
    private static IElement ProfileCheckbox(IRenderedComponent<RecruitmentSimilarityPanel> cut)
    {
        IElement input = All(cut, "input[type=checkbox]")[0];
        Assert.Equal(
            "Meme profil type",
            input.ParentElement!.QuerySelector("span")!.TextContent.Trim());
        return input;
    }

    private IRenderedComponent<RecruitmentSimilarityPanel> RenderPanel(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players,
        int? reference,
        SimilarityFilters? filters = null,
        int? highlightTeamId = null,
        string? highlightTeamName = null,
        Action<int?>? onReference = null,
        Action<SimilarityFilters>? onFilters = null) =>
        Render<RecruitmentSimilarityPanel>(parameters =>
        {
            parameters
                .Add(component => component.Model, model)
                .Add(component => component.PlayerDirectory, players)
                .Add(component => component.ReferencePlayerId, reference)
                .Add(component => component.Filters, filters ?? SimilarityFilters.None)
                .Add(component => component.HighlightTeamId, highlightTeamId)
                .Add(component => component.HighlightTeamName, highlightTeamName);

            if (onReference is not null)
            {
                parameters.Add(component => component.ReferencePlayerIdChanged, onReference);
            }

            if (onFilters is not null)
            {
                parameters.Add(component => component.FiltersChanged, onFilters);
            }
        });

    // ── Fixture ──────────────────────────────────────────────────────────────

    private static readonly IReadOnlyList<string> FieldCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field)
            .Select(feature => feature.Code)
            .ToList();

    /// <summary>
    /// Twelve field players in two clusters of six, every vector in the plane of the first
    /// two features so the ranking seen from 101 is known: 102 is nearest and 107, exactly
    /// opposite, is last.  101 is in team 77 with 103 and 105, so two rows of the ranking —
    /// and no more — carry the followed-team marker.
    /// </summary>
    private static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players)
        Cohort(bool withClustering = true, int size = 12)
    {
        (int Id, int Cluster, double X, double Y, string Name, int Team)[] rows =
        [
            (101, 0,  1.0,  0.0, "Alice Martin",  FollowedTeamId),
            (102, 0,  0.9,  0.1, "Berthe Dubois", OtherTeamId),
            (103, 0,  0.8,  0.2, "Chloe Lefevre", FollowedTeamId),
            (104, 0,  0.6,  0.4, "Diane Roux",    OtherTeamId),
            (105, 0,  0.4,  0.6, "Elise Garnier", FollowedTeamId),
            (106, 0,  0.2,  0.8, "Fanny Moreau",  OtherTeamId),
            (107, 1, -1.0,  0.0, "Gaelle Simon",  OtherTeamId),
            (108, 1, -0.9, -0.1, "Hanna Caron",   OtherTeamId),
            (109, 1, -0.8, -0.2, "Ines Blanc",    OtherTeamId),
            (110, 1, -0.6, -0.4, "Jade Noir",     OtherTeamId),
            (111, 1, -0.4, -0.6, "Kenza Vert",    OtherTeamId),
            (112, 1, -0.2, -0.8, "Lea Bleu",      OtherTeamId)
        ];

        var kept = rows.Take(size).ToList();

        double[][] values = kept.Select(row => Plane(row.X, row.Y)).ToArray();
        int[] clusterOfRow = kept
            .Select(row => withClustering ? row.Cluster : RecruitmentModelService.NoCluster)
            .ToArray();

        var profiles = new List<ClusterProfile>();
        if (withClustering)
        {
            foreach (int cluster in kept.Select(row => row.Cluster).Distinct().OrderBy(id => id))
            {
                int[] members = Enumerable.Range(0, kept.Count)
                    .Where(row => clusterOfRow[row] == cluster)
                    .ToArray();

                profiles.Add(new ClusterProfile(
                    cluster,
                    cluster == 0 ? "Scoreuses" : "Defenseuses",
                    members.Length,
                    new double[FieldCodes.Count],
                    new Dictionary<string, double>(),
                    members.Take(3).Select(row => kept[row].Id).ToList()));
            }
        }

        var model = new RecruitmentModel(
            new RecruitmentCohort(
                RecruitmentPopulation.Field,
                NormalizationMode.Per60,
                EligibilityPreset.Large,
                kept.Select(row => new FeatureVector(row.Id, [], 0)).ToList().AsReadOnly(),
                [],
                1.0),
            new ScaledMatrix(
                values,
                new double[FieldCodes.Count],
                Enumerable.Repeat(1.0, FieldCodes.Count).ToArray(),
                FieldCodes),
            new KSelection(withClustering ? profiles.Count : null, 0.42, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players = kept.ToDictionary(
            row => row.Id,
            row => new PlayerGlobalStatsDto
            {
                PlayerId = row.Id,
                FullName = row.Name,
                TeamId = row.Team,
                TeamName = row.Team == FollowedTeamId ? "Metz Handball" : "Autre club",
                PositionCode = "ARG",
                PositionName = "Arriere gauche"
            });

        return (model, players);
    }

    private static double[] Plane(double x, double y)
    {
        var vector = new double[FieldCodes.Count];
        vector[0] = x;
        vector[1] = y;
        return vector;
    }

    private static PlayerGlobalStatsDto Clone(
        PlayerGlobalStatsDto source,
        string fullName,
        string teamName) =>
        new()
        {
            PlayerId = source.PlayerId,
            FullName = fullName,
            TeamId = source.TeamId,
            TeamName = teamName,
            PositionCode = source.PositionCode,
            PositionName = source.PositionName
        };
}
