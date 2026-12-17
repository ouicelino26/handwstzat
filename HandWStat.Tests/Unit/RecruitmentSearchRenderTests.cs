using AngleSharp.Dom;
using Bunit;
using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;
using Microsoft.AspNetCore.Components;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Task 13b — render tests for RecruitmentSearchPanel and RecruitmentWeightEditor.
//
// RecruitmentSearchViewTests covers the engine and the view model; these render
// the components with bUnit and assert on the DOM.
//
// What each test is built to catch — the mutation it must not survive:
//  - Panel_Ready_LabelsTheScoreAsACompatibilityScoreAndNeverAsTalent: the one
//    wording rule of this sub-tab, checked per card and across the whole markup.
//    A label dropped from a card, or a "mesure du talent" reintroduced anywhere
//    on the panel, fails it.
//  - Panel_Ready_ShowsEveryCandidateItsBreakdownAndItsRawReadings: a card that
//    shows a score with nothing behind it — no contribution, no raw value — or a
//    breakdown that lost a weighted criterion.
//  - Panel_MissingDataAndCoverageAreOnTheCardAndNeverHiddenBehindTheDisclosure:
//    the disclosure moved inside the <details>, which is how a coach stops
//    seeing that part of a score is the cohort median and not the player.
//  - Panel_RawValueWithNoData_RendersNotApplicableAndNeverZero: the house rule,
//    on screen: a missing reading shown as 0 would read as a measured zero.
//  - Panel_CoverageIsNotApplicableOnNullAndZeroOnAMeasuredZero: the other half of
//    that rule — a measured 0 % collapsed into "n/a".
//  - Panel_NoMatch_SaysSoAndKeepsTheControls: an empty result that also takes the
//    controls away, leaving no way to widen the search.
//  - Panel_NothingToScore_RendersTheStateCardAndNoControl: criteria and sliders
//    offered over a cohort there is nothing to rank.
//  - Panel_ClusterCriterionWithoutAClustering_IsDisabledAndSaysWhy and
//    Panel_WithAValidClustering_SaysNothingAboutAMissingOne: the degenerate
//    clustering, which is the ordinary reading of the current season.
//  - Panel_ChangingACriterion_RaisesTheCallbackWithTheWholeSet: one criterion
//    clearing the others, the empty option read as a value, or a threshold typed
//    on one feature landing on another.
//  - Panel_FollowedTeamIdWithoutAName_StillMarksAndAnnouncesThoseRows: the Task
//    11 B1 defect in this sub-tab — the note gated on the team NAME instead of on
//    rows actually being marked.
//  - Panel_ApiStringsAreEncoded_AndNeverMarkup: a name or club name reaching the
//    DOM as markup instead of text.
//  - WeightEditor_*: a reset that emits the edited table, a reset offered while
//    the table already is the default, and an all-zero table showing a share it
//    cannot compute.
//
// What bUnit cannot settle, and what therefore still needs a browser (Task 14):
//  - real focus order, contrast, computed styles and responsive behaviour;
//  - whether a range input per criterion is usable on a phone.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentSearchRenderTests : BunitContext
{
    private const int FollowedTeamId = 77;
    private const int OtherTeamId = 12;

    private const string ScoreLabel = "score de compatibilite aux criteres";

    // ── The wording rule ─────────────────────────────────────────────────────

    [Fact]
    public void Panel_Ready_LabelsTheScoreAsACompatibilityScoreAndNeverAsTalent()
    {
        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel();

        var cards = All(cut, "article.recruitment-search__card");
        Assert.Equal(CohortSize, cards.Count);

        foreach (IElement card in cards)
        {
            IElement score = card.QuerySelector("p.recruitment-search__score")!;
            Assert.Equal(
                ScoreLabel,
                score.QuerySelector("span.recruitment-search__score-label")!.TextContent.Trim());
            Assert.NotEmpty(score.QuerySelector("strong")!.TextContent.Trim());

            // The breakdown names the same quantity the same way.
            Assert.Contains(
                ScoreLabel,
                Text(card.QuerySelector("table.recruitment-search__table caption")!),
                StringComparison.Ordinal);
        }

        // The method note names it too, and nothing anywhere on the panel sells the number
        // as a measurement of the player rather than of her fit to the criteria.
        Assert.Contains(
            ScoreLabel,
            Text(cut.Find("p#recruitment-search-method")),
            StringComparison.Ordinal);
        Assert.DoesNotContain("talent", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("probabilit", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    // ── What each candidate shows ────────────────────────────────────────────

    [Fact]
    public void Panel_Ready_ShowsEveryCandidateItsBreakdownAndItsRawReadings()
    {
        IReadOnlyDictionary<string, double> weights =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field);
        int criteria = RecruitmentSearch.WeightedFeatures(RecruitmentPopulation.Field, weights).Count;
        Assert.Equal(9, criteria);

        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel();

        foreach (IElement card in All(cut, "article.recruitment-search__card"))
        {
            var rows = card.QuerySelectorAll("table.recruitment-search__table tbody tr").ToList();

            // One row per weighted criterion: the breakdown is the whole score, not a
            // selection of it.
            Assert.Equal(criteria, rows.Count);

            foreach (IElement row in rows)
            {
                var cells = row.QuerySelectorAll("td").ToList();
                Assert.Equal(3, cells.Count);
                Assert.NotEmpty(row.QuerySelector("th")!.TextContent.Trim());

                // Raw reading, weight and contribution, each actually written out.
                Assert.All(cells, cell => Assert.NotEmpty(cell.TextContent.Trim()));
            }
        }

        // And the headings say which column is which.
        Assert.Equal(
            new[] { "Critere", "Releve", "Poids", "Apport" },
            All(cut, "article.recruitment-search__card")[0]
                .QuerySelectorAll("table.recruitment-search__table thead th")
                .Select(cell => cell.TextContent.Trim()));
    }

    [Fact]
    public void Panel_MissingDataAndCoverageAreOnTheCardAndNeverHiddenBehindTheDisclosure()
    {
        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel();

        foreach (IElement card in All(cut, "article.recruitment-search__card"))
        {
            // Coverage is on every card, and outside the <details>: a disclosure a coach
            // did not open is a disclosure she did not get.
            IElement coverage = card.QuerySelector("p.recruitment-search__coverage")!;
            Assert.Null(coverage.Closest("details"));
            Assert.Contains("Couverture des indicateurs ponderes", coverage.TextContent, StringComparison.Ordinal);

            // Exactly one of the two readings — something missing, or nothing missing.
            var missing = card.QuerySelectorAll("p.recruitment-search__missing").ToList();
            var complete = card.QuerySelectorAll("p.recruitment-search__complete").ToList();
            Assert.Equal(1, missing.Count + complete.Count);
            Assert.All(missing.Concat(complete), note => Assert.Null(note.Closest("details")));

            // The contribution table, which is nine rows long, is the part that is folded.
            Assert.NotNull(
                card.QuerySelector("details.recruitment-search__breakdown table.recruitment-search__table"));
        }

        // 108 has no assists recorded: her card names the feature and says the score used
        // the cohort median in its place.
        IElement gaps = Card(cut, "Hanna Caron");
        IElement note = gaps.QuerySelector("p.recruitment-search__missing")!;
        Assert.Contains("Passes decisives", note.TextContent, StringComparison.Ordinal);
        Assert.Contains("mediane de la cohorte", note.TextContent, StringComparison.Ordinal);

        // A candidate with nothing missing says so, rather than saying nothing.
        Assert.Contains(
            "Aucune donnee manquante",
            Card(cut, "Alice Martin").QuerySelector("p.recruitment-search__complete")!.TextContent,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_RawValueWithNoData_RendersNotApplicableAndNeverZero()
    {
        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel();

        IElement row = Assert.Single(
            Card(cut, "Hanna Caron")
                .QuerySelectorAll("table.recruitment-search__table tbody tr"),
            candidate => candidate.QuerySelector("th")!.TextContent.Trim() == "Passes decisives");

        // Null is NotApplicable, and 0 is never a stand-in for it: a 0 here would read as
        // a player who recorded no assist, which is a different statement.
        Assert.Equal("n/a", row.QuerySelectorAll("td")[0].TextContent.Trim());
        Assert.Contains("is-imputed", row.ClassName ?? string.Empty, StringComparison.Ordinal);

        // A player who does have the reading shows it, so "n/a" above is the missing value
        // and not the panel's only output.
        IElement recorded = Assert.Single(
            Card(cut, "Alice Martin")
                .QuerySelectorAll("table.recruitment-search__table tbody tr"),
            candidate => candidate.QuerySelector("th")!.TextContent.Trim() == "Passes decisives");
        Assert.NotEqual("n/a", recorded.QuerySelectorAll("td")[0].TextContent.Trim());
        Assert.DoesNotContain("is-imputed", recorded.ClassName ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_CoverageIsNotApplicableOnNullAndZeroOnAMeasuredZero()
    {
        // Null is NotApplicable: no played match to divide by, so there is no reading.
        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel(timeCoverage: null);
        Assert.Contains(
            "Couverture temps de la cohorte : n/a",
            Text(cut.Find("section.recruitment-search")),
            StringComparison.Ordinal);

        // A measured zero is a measurement and still reads "0 %".
        cut = RenderPanel(timeCoverage: 0.0);
        Assert.Contains(
            "Couverture temps de la cohorte : 0 %",
            Text(cut.Find("section.recruitment-search")),
            StringComparison.Ordinal);
    }

    // ── The two readings with no candidate ───────────────────────────────────

    [Fact]
    public void Panel_NoMatch_SaysSoAndKeepsTheControls()
    {
        var criteria = RecruitmentSearchCriteria.None with { PositionCode = "ARD", MaxAge = 18 };
        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel(criteria: criteria);

        Assert.Empty(All(cut, "article.recruitment-search__card"));

        IElement empty = cut.Find("p.recruitment-search__empty");
        Assert.Equal("status", empty.GetAttribute("role"));
        Assert.Contains("Aucune des", empty.TextContent, StringComparison.Ordinal);

        // An empty result is where a coach most needs to see WHY, and this is the exact
        // shape of the defect fixed earlier on this page: a panel reporting that nothing
        // matches while every visible control reads "no criterion". The chip row names
        // both criteria that cut the cohort, and its trigger reopens them.
        string[] chips = [.. All(cut, "button.recruitment-chip").Select(c => c.TextContent)];
        Assert.Contains(chips, c => c.Contains("Poste : Arriere droite", StringComparison.Ordinal));
        Assert.Contains(chips, c => c.Contains("Age maximum : 18 ans", StringComparison.Ordinal));
        Assert.NotNull(cut.Find("button.recruitment-search__criteria-trigger"));

        // And they are still there once the drawer is open, which is what makes the row
        // actionable rather than merely informative.
        IRenderedComponent<RecruitmentSearchCriteriaEditor> opened =
            RenderCriteria(criteria: criteria);
        Assert.NotNull(opened.Find("select#recruitment-search-position"));
        Assert.NotNull(opened.Find("input#recruitment-search-max-age"));
        Assert.NotEmpty(All(opened, "fieldset.recruitment-weights input[type=range]"));
    }

    [Fact]
    public void Panel_NothingToScore_RendersTheStateCardAndNoControl()
    {
        // The state travels in the model now: BuildPanel with no cohort and no scores is
        // what reports NothingToScore, and the panel renders what it is given.
        IRenderedComponent<RecruitmentSearchPanel> cut =
            Render<RecruitmentSearchPanel>(parameters => parameters
                .Add(
                    component => component.Panel,
                    RecruitmentSearch.BuildPanel(
                        null,
                        null,
                        null,
                        RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
                        RecruitmentSearchCriteria.None,
                        null,
                        RecruitmentSearch.DefaultTopN)));

        Assert.Contains(
            "Aucune cohorte a classer",
            cut.Find("section.studio-state[data-state=empty]").TextContent,
            StringComparison.Ordinal);

        // No criterion and no slider over a cohort there is nothing to rank.
        Assert.Empty(All(cut, "section.recruitment-search"));
        Assert.Empty(All(cut, "select"));
        Assert.Empty(All(cut, "input"));
    }

    // ── The degenerate clustering, which is the ordinary reading ──────────────

    [Fact]
    public void Panel_ClusterCriterionWithoutAClustering_IsDisabledAndSaysWhy()
    {
        // The control is in the drawer and the explanation is with the results, so this
        // renders both over one cohort — which is how the page composes them.
        var criteria = RecruitmentSearchCriteria.None with { ClusterId = 0 };
        IRenderedComponent<RecruitmentSearchCriteriaEditor> drawer =
            RenderCriteria(withClustering: false, criteria: criteria);
        IRenderedComponent<RecruitmentSearchPanel> results =
            RenderPanel(withClustering: false, criteria: criteria);

        IElement selector = drawer.Find("select#recruitment-search-cluster");
        Assert.True(selector.HasAttribute("disabled"));

        // Only the "all profiles" option, and it is the selected one: the criterion was
        // not applied, so a chosen profile would claim a restriction the result lacks.
        IElement option = Assert.Single(selector.QuerySelectorAll("option"));
        Assert.Equal(string.Empty, option.GetAttribute("value"));
        Assert.True(option.HasAttribute("selected"));

        // The explanation is on screen, and the control points at it by the same id.
        // Across two components now, which is what makes this assertion worth keeping:
        // the drawer's aria-describedby has to name an element the results actually
        // render, and nothing but a test checks that across a component boundary.
        IElement notice = results.Find("p.recruitment-search__notice");
        Assert.Equal(notice.GetAttribute("id"), selector.GetAttribute("aria-describedby"));
        Assert.Contains("profil type", notice.TextContent, StringComparison.Ordinal);

        // And the ranking went ahead: the score needs no segmentation.
        Assert.Equal(CohortSize, All(results, "article.recruitment-search__card").Count);
        Assert.All(
            All(results, "article.recruitment-search__card p.recruitment-search__meta"),
            meta => Assert.Contains("Aucun profil type", meta.TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Panel_WithAValidClustering_SaysNothingAboutAMissingOneAndHonoursTheCriterion()
    {
        var criteria = RecruitmentSearchCriteria.None with { ClusterId = 0 };
        IRenderedComponent<RecruitmentSearchCriteriaEditor> drawer = RenderCriteria(criteria: criteria);
        IRenderedComponent<RecruitmentSearchPanel> results = RenderPanel(criteria: criteria);

        IElement selector = drawer.Find("select#recruitment-search-cluster");
        Assert.False(selector.HasAttribute("disabled"));
        Assert.Null(selector.GetAttribute("aria-describedby"));
        Assert.Empty(All(results, "p.recruitment-search__notice"));

        // Cluster 0 is a real id and is the selected option, and the ranking is its members.
        IElement selected = Assert.Single(
            selector.QuerySelectorAll("option"),
            option => option.HasAttribute("selected"));
        Assert.Equal("0", selected.GetAttribute("value"));

        Assert.Equal(6, All(results, "article.recruitment-search__card").Count);
        Assert.All(
            All(results, "article.recruitment-search__card p.recruitment-search__meta"),
            meta => Assert.Contains("Scoreuses", meta.TextContent, StringComparison.Ordinal));
        Assert.Contains(
            "6 joueuses passent les criteres",
            results.Find("p.recruitment-search__count").TextContent,
            StringComparison.Ordinal);
    }

    // ── The callbacks ────────────────────────────────────────────────────────

    [Fact]
    public async Task Panel_ChangingACriterion_RaisesTheCallbackWithTheWholeSet()
    {
        var seen = new List<RecruitmentSearchCriteria>();
        IRenderedComponent<RecruitmentSearchCriteriaEditor> cut = RenderCriteria(
            criteria: RecruitmentSearchCriteria.None with { PositionCode = "ARG" },
            onCriteria: criteria => seen.Add(criteria));

        await cut.InvokeAsync(() => cut.Find("input#recruitment-search-max-age").Change("24"));

        // The criterion already set is carried over untouched.
        Assert.Equal("ARG", Assert.Single(seen).PositionCode);
        Assert.Equal(24, seen[0].MaxAge);

        // A threshold lands on the feature whose box was typed in, on the feature's own
        // scale, and keeps the rest of the set.
        await cut.InvokeAsync(
            () => cut.Find("input#recruitment-threshold-shot_rate").Change("55"));
        Assert.Equal(2, seen.Count);
        Assert.Equal(55.0, seen[1].MinThresholds!["SHOT_RATE"]);
        Assert.Equal("ARG", seen[1].PositionCode);

        // The empty option of the position selector is "no position", not an empty code.
        await cut.InvokeAsync(
            () => cut.Find("select#recruitment-search-position").Change(string.Empty));
        Assert.Null(seen[2].PositionCode);

        // And a club chip reaches the same callback with the whole set.
        await cut.InvokeAsync(() => All(cut, "div.chip-filter button.filter-chip")[1].Click());
        Assert.Single(seen[3].TeamIds!);
    }

    // ── A followed team the scope could not name ─────────────────────────────

    [Fact]
    public void Panel_FollowedTeamIdWithoutAName_StillMarksAndAnnouncesThoseRows()
    {
        IRenderedComponent<RecruitmentSearchPanel> cut =
            RenderPanel(highlightTeamId: FollowedTeamId, highlightTeamName: null);

        int marked = All(cut, "article.recruitment-search__card.is-followed").Count;
        Assert.Equal(3, marked);

        IElement note = Assert.Single(
            All(cut, "p.recruitment-search__note"),
            paragraph => paragraph.TextContent.Contains("portent un lisere", StringComparison.Ordinal));
        Assert.Equal("l'equipe suivie", note.QuerySelector("strong")!.TextContent);
        Assert.Contains($"{marked} joueuses de", note.TextContent, StringComparison.Ordinal);

        // A followed team nobody in the ranking plays for is not announced at all.
        cut = RenderPanel(highlightTeamId: 9_999, highlightTeamName: "Equipe fantome");
        Assert.Empty(All(cut, "article.recruitment-search__card.is-followed"));
        Assert.DoesNotContain("portent un lisere", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Equipe fantome", cut.Markup, StringComparison.Ordinal);
    }

    // ── API strings are text, never markup ───────────────────────────────────

    [Fact]
    public void Panel_ApiStringsAreEncoded_AndNeverMarkup()
    {
        const string hostile = "<script>alert('x')</script>Nadia";
        var (model, players, scores) = Cohort();
        var directory = new Dictionary<int, PlayerGlobalStatsDto>(players)
        {
            [101] = Clone(players[101], fullName: hostile, teamName: "<b>Club</b>")
        };

        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel(model, directory, scores);

        // 101 holds the best score, so she is on the first card.
        IElement card = All(cut, "article.recruitment-search__card")[0];
        Assert.Equal(hostile, card.QuerySelector("h4")!.TextContent);
        Assert.Contains(
            "<b>Club</b>",
            card.QuerySelector("p.recruitment-search__meta")!.TextContent,
            StringComparison.Ordinal);

        // Text, not markup: no element came from the name, and the raw markup shows the
        // encoded form.
        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(card.QuerySelectorAll("b"));
        Assert.Contains("&lt;script&gt;", cut.Markup, StringComparison.Ordinal);
    }

    // ── The weight editor ────────────────────────────────────────────────────

    [Fact]
    public async Task WeightEditor_Reset_RaisesTheCallbackWithTheNotebookDefaults()
    {
        IReadOnlyDictionary<string, double> defaults =
            RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field);
        IReadOnlyDictionary<string, double> edited =
            RecruitmentSearch.WithWeight(defaults, "TOTAL_GOALS", 0.5);

        var seen = new List<IReadOnlyDictionary<string, double>>();
        IRenderedComponent<RecruitmentWeightEditor> cut = Render<RecruitmentWeightEditor>(
            parameters => parameters
                .Add(component => component.Population, RecruitmentPopulation.Field)
                .Add(component => component.Weights, edited)
                .Add(component => component.WeightsChanged,
                    (IReadOnlyDictionary<string, double> weights) => seen.Add(weights)));

        // The table is not the default, so the reset is offered and the state says so.
        IElement reset = cut.Find("div.recruitment-weights__actions button");
        Assert.False(reset.HasAttribute("disabled"));
        Assert.Equal(
            "Ponderation modifiee",
            cut.Find("span.recruitment-weights__state").TextContent.Trim());

        await cut.InvokeAsync(() => cut.Find("div.recruitment-weights__actions button").Click());

        // The notebook table comes back — not the edit, which is what a reset that handed
        // its own input back would produce.
        IReadOnlyDictionary<string, double> restored = Assert.Single(seen);
        Assert.True(RecruitmentSearch.IsDefaultWeights(RecruitmentPopulation.Field, restored));
        Assert.Equal(0.25, restored["TOTAL_GOALS"]);

        // Shown the default table, the reset is no longer offered: it would change nothing.
        cut.Render(parameters => parameters
            .Add(component => component.Population, RecruitmentPopulation.Field)
            .Add(component => component.Weights, defaults));
        Assert.True(cut.Find("div.recruitment-weights__actions button").HasAttribute("disabled"));
        Assert.Equal(
            "Ponderation par defaut",
            cut.Find("span.recruitment-weights__state").TextContent.Trim());
    }

    [Fact]
    public async Task WeightEditor_MovingASlider_RaisesTheCallbackWithTheWholeTable()
    {
        var seen = new List<IReadOnlyDictionary<string, double>>();
        IRenderedComponent<RecruitmentWeightEditor> cut = Render<RecruitmentWeightEditor>(
            parameters => parameters
                .Add(component => component.Population, RecruitmentPopulation.Field)
                .Add(component => component.Weights,
                    RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field))
                .Add(component => component.WeightsChanged,
                    (IReadOnlyDictionary<string, double> weights) => seen.Add(weights)));

        // One labelled slider per weighted criterion, each showing the share the score used.
        var sliders = All(cut, "input[type=range]");
        Assert.Equal(9, sliders.Count);
        Assert.All(
            sliders,
            slider => Assert.NotNull(cut.Find($"label[for={slider.GetAttribute("id")}]")));

        await cut.InvokeAsync(() => cut.Find("input#recruitment-weight-assists").Change("0.4"));

        IReadOnlyDictionary<string, double> moved = Assert.Single(seen);
        Assert.Equal(0.4, moved["ASSISTS"]);

        // The eight criteria the coach did not touch keep their values.
        foreach (KeyValuePair<string, double> entry in
                 RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field))
        {
            if (entry.Key != "ASSISTS")
            {
                Assert.Equal(entry.Value, moved[entry.Key]);
            }
        }
    }

    [Fact]
    public void WeightEditor_EveryWeightAtZero_ShowsNoShareAndKeepsEveryCriterion()
    {
        IReadOnlyDictionary<string, double> zeroed = RecruitmentSearch
            .DefaultWeights(RecruitmentPopulation.Field)
            .Keys
            .ToDictionary(code => code, _ => 0.0, StringComparer.Ordinal);

        var (model, players, _) = Cohort();
        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(model, zeroed);

        // The sliders are in the drawer and the breakdown is with the results, so this
        // renders both over one cohort scored at zero.
        IRenderedComponent<RecruitmentSearchCriteriaEditor> drawer =
            RenderCriteria(model, players, scores, weights: zeroed);
        IRenderedComponent<RecruitmentSearchPanel> results =
            RenderPanel(model, players, scores, weights: zeroed);

        // No share to report, so "n/a" and not a 0 % that would read as a weight the coach
        // had chosen.
        Assert.Equal(9, All(drawer, "input[type=range]").Count);
        Assert.All(
            All(drawer, "span.recruitment-weights__share"),
            share => Assert.Equal("n/a", share.TextContent.Trim()));

        // And every candidate still carries a full breakdown: the panel indexes the score's
        // contributions by criterion code, so a missing entry would be an exception here.
        Assert.Equal(CohortSize, All(results, "article.recruitment-search__card").Count);
        Assert.All(
            All(results, "article.recruitment-search__card"),
            card => Assert.Equal(
                9,
                card.QuerySelectorAll("table.recruitment-search__table tbody tr").Count()));

        // No weighted criterion left, so there is no coverage denominator either.
        Assert.All(
            All(results, "p.recruitment-search__coverage"),
            coverage => Assert.Contains("n/a", coverage.TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void WeightEditor_Goalkeepers_SaysItsDefaultIsAPresetAndNotAThesisResult()
    {
        IRenderedComponent<RecruitmentWeightEditor> cut = Render<RecruitmentWeightEditor>(
            parameters => parameters
                .Add(component => component.Population, RecruitmentPopulation.Goalkeeper)
                .Add(component => component.Weights,
                    RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Goalkeeper)));

        // Six goalkeeper criteria, and the note does not pass an author's preset off as a
        // published finding.
        Assert.Equal(6, All(cut, "input[type=range]").Count);
        Assert.Contains(
            "prereglage experimental",
            cut.Find("p.recruitment-weights__note").TextContent,
            StringComparison.Ordinal);

        // The field table is the notebook's, and says so instead.
        cut.Render(parameters => parameters
            .Add(component => component.Population, RecruitmentPopulation.Field)
            .Add(component => component.Weights,
                RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field)));
        Assert.Contains(
            "table du memoire",
            cut.Find("p.recruitment-weights__note").TextContent,
            StringComparison.Ordinal);
    }

    // ── Harness ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Every element matching <paramref name="selector"/>, re-queried on each call.
    /// bUnit caches the collection <c>FindAll</c> returns per selector and refreshes it
    /// only when asked, so a selector used before and after a re-render would otherwise
    /// answer twice with the first query's matches.
    /// </summary>
    private static List<IElement> All<TComponent>(
        IRenderedComponent<TComponent> cut,
        string selector)
        where TComponent : IComponent =>
        cut.FindAll(selector).ToList();

    /// <summary>
    /// An element's text with every run of whitespace collapsed to one space.  Razor keeps
    /// the source's line breaks and indentation inside a paragraph, so a sentence written
    /// over three lines is not a contiguous substring of its own TextContent.
    /// </summary>
    private static string Text(IElement element) =>
        string.Join(" ", element.TextContent.Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The card of the candidate whose name is <paramref name="name"/>.</summary>
    private static IElement Card(IRenderedComponent<RecruitmentSearchPanel> cut, string name) =>
        Assert.Single(
            All(cut, "article.recruitment-search__card"),
            card => card.QuerySelector("h4")!.TextContent.Trim() == name);

    [Fact]
    public void Panel_NoWeightedCriterion_DoesNotCallTheOrderARanking()
    {
        // Drag every slider to zero and RecruitmentScoring gives everyone a score of
        // 0 by documented contract, so the sort collapses to its tie-break — ascending
        // PlayerId. The panel used to announce "les N meilleures sont affichees",
        // which is a false claim about the N lowest player ids.
        var (model, players, _) = Cohort();

        var zero = RecruitmentSearch
            .DefaultWeights(RecruitmentPopulation.Field)
            .ToDictionary(entry => entry.Key, _ => 0.0, StringComparer.Ordinal);

        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(model, zero);

        // The premise: every score really is 0, so the wording is the only thing
        // standing between the coach and a meaningless ranking.
        Assert.All(scores, score => Assert.Equal(0.0, score.Score));

        IRenderedComponent<RecruitmentSearchPanel> cut =
            RenderPanel(model, players, scores, weights: zero);

        string markup = cut.Markup;
        Assert.DoesNotContain("meilleures", markup);
        Assert.Contains("Aucun critere n'est pondere", markup);
        Assert.Contains("n'est pas un classement", markup);
    }

    [Fact]
    public void Panel_WithWeightedCriteria_StillCallsTheOrderARanking()
    {
        // The counterpart, so the notice cannot be left showing permanently. This
        // cohort fits inside DefaultTopN, so the count text takes its "toutes
        // affichees" branch rather than the "les N meilleures" one — which is
        // exactly what distinguishes it from the unweighted wording, where the
        // number is repeated instead of claimed as a selection.
        IRenderedComponent<RecruitmentSearchPanel> cut = RenderPanel();

        string markup = cut.Markup;
        Assert.DoesNotContain("Aucun critere n'est pondere", markup);
        Assert.Contains("toutes affichees", markup);
    }

    /// <summary>
    /// <paramref name="criteriaOpen"/> renders with the criteria drawer open. The search
    /// controls moved into the house filter drawer, so a test that exercises a select, a
    /// threshold or a weight slider has to say it opened the drawer — the closed state is
    /// now the default, as it is for a coach.
    /// </summary>
    private IRenderedComponent<RecruitmentSearchPanel> RenderPanel(
        bool withClustering = true,
        double? timeCoverage = 1.0,
        RecruitmentSearchCriteria? criteria = null,
        int? highlightTeamId = null,
        string? highlightTeamName = null,
        Action<RecruitmentSearchCriteria>? onCriteria = null)
    {
        var (model, players, scores) = Cohort(withClustering, timeCoverage);
        return RenderPanel(
            model, players, scores, criteria: criteria, highlightTeamId: highlightTeamId,
            highlightTeamName: highlightTeamName, onCriteria: onCriteria);
    }

    /// <summary>
    /// The panel model the page builds and shares between the results panel and the
    /// criteria editor. Built here from the same inputs so the two renders below describe
    /// one cohort, exactly as the page does.
    /// </summary>
    private static SearchPanelModel BuildPanelModel(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players,
        IReadOnlyList<ScoreBreakdown> scores,
        IReadOnlyDictionary<string, double>? weights,
        RecruitmentSearchCriteria? criteria,
        int? highlightTeamId) =>
        RecruitmentSearch.BuildPanel(
            model,
            players,
            scores,
            weights ?? RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field),
            criteria ?? RecruitmentSearchCriteria.None,
            highlightTeamId,
            RecruitmentSearch.DefaultTopN);

    private IRenderedComponent<RecruitmentSearchPanel> RenderPanel(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players,
        IReadOnlyList<ScoreBreakdown> scores,
        IReadOnlyDictionary<string, double>? weights = null,
        RecruitmentSearchCriteria? criteria = null,
        int? highlightTeamId = null,
        string? highlightTeamName = null,
        Action<RecruitmentSearchCriteria>? onCriteria = null,
        bool criteriaOpen = false) =>
        Render<RecruitmentSearchPanel>(parameters =>
        {
            parameters
                .Add(
                    component => component.Panel,
                    BuildPanelModel(model, players, scores, weights, criteria, highlightTeamId))
                .Add(
                    component => component.Weights,
                    weights ?? RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field))
                .Add(component => component.Criteria, criteria ?? RecruitmentSearchCriteria.None)
                .Add(component => component.HighlightTeamName, highlightTeamName);

            if (onCriteria is not null)
            {
                parameters.Add(component => component.CriteriaChanged, onCriteria);
            }
        });

    /// <summary>
    /// Renders the criteria editor, which is where the search controls live now: they
    /// moved into the page's filter drawer, so a test that exercises a select, a threshold
    /// or a weight slider renders this and not the results panel.
    /// </summary>
    private IRenderedComponent<RecruitmentSearchCriteriaEditor> RenderCriteria(
        bool withClustering = true,
        double? timeCoverage = 1.0,
        RecruitmentSearchCriteria? criteria = null,
        IReadOnlyDictionary<string, double>? weights = null,
        int? highlightTeamId = null,
        Action<RecruitmentSearchCriteria>? onCriteria = null)
    {
        var (model, players, scores) = Cohort(withClustering, timeCoverage);
        return RenderCriteria(model, players, scores, weights, criteria, highlightTeamId, onCriteria);
    }

    private IRenderedComponent<RecruitmentSearchCriteriaEditor> RenderCriteria(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players,
        IReadOnlyList<ScoreBreakdown> scores,
        IReadOnlyDictionary<string, double>? weights = null,
        RecruitmentSearchCriteria? criteria = null,
        int? highlightTeamId = null,
        Action<RecruitmentSearchCriteria>? onCriteria = null) =>
        Render<RecruitmentSearchCriteriaEditor>(parameters =>
        {
            parameters
                .Add(
                    component => component.Panel,
                    BuildPanelModel(model, players, scores, weights, criteria, highlightTeamId))
                .Add(
                    component => component.Weights,
                    weights ?? RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field));

            if (onCriteria is not null)
            {
                parameters.Add(component => component.CriteriaChanged, onCriteria);
            }
        });

    // ── Fixture ──────────────────────────────────────────────────────────────

    private const int CohortSize = 11;

    private static readonly IReadOnlyList<FeatureDefinition> FieldFeatures =
        RecruitmentFeatureSet.All(RecruitmentPopulation.Field);

    private static readonly IReadOnlyList<string> ClusteredCodes =
        RecruitmentFeatureSet.Clustered(RecruitmentPopulation.Field)
            .Select(feature => feature.Code)
            .ToList();

    private static int ColumnOf(string code)
    {
        for (int column = 0; column < FieldFeatures.Count; column++)
        {
            if (FieldFeatures[column].Code == code)
            {
                return column;
            }
        }

        Assert.Fail($"Unknown feature code '{code}'.");
        return -1;
    }

    /// <summary>
    /// Eleven field players in two profiles, six in cluster 0 and five in cluster 1.  Every
    /// weighted column is constant except TOTAL_GOALS, so 101 holds the best score and the
    /// ranking follows that column.  108 has no assists recorded, which is what gives the
    /// missing-data disclosure something real to report, and three players are in the
    /// followed club.  All eleven fit in the panel's DefaultTopN of twelve, so every card
    /// is on screen.
    /// </summary>
    private static (
        RecruitmentModel Model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto> Players,
        IReadOnlyList<ScoreBreakdown> Scores) Cohort(
        bool withClustering = true,
        double? timeCoverage = 1.0)
    {
        (int Id, int Cluster, string Name, int Team, string Position, int? Age, double Goals,
            double? Assists)[] rows =
        [
            (101, 0, "Alice Martin",  FollowedTeamId, "ARG", 21, 10.0, 2.0),
            (102, 0, "Berthe Dubois", OtherTeamId,    "ARG", 23,  9.0, 2.0),
            (103, 0, "Chloe Lefevre", FollowedTeamId, "ARD", 25,  8.0, 2.0),
            (104, 0, "Diane Roux",    OtherTeamId,    "ARD", 19,  7.0, 2.0),
            (105, 0, "Elise Garnier", FollowedTeamId, "ARG", 31,  6.0, 2.0),
            (106, 0, "Fanny Moreau",  OtherTeamId,    "ARG", 28,  5.0, 2.0),
            (107, 1, "Gaelle Simon",  OtherTeamId,    "ARG", 22,  4.0, 2.0),
            (108, 1, "Hanna Caron",   OtherTeamId,    "ARD", 24,  3.0, null),
            (109, 1, "Ines Blanc",    OtherTeamId,    "ARG", 20,  2.0, 2.0),
            (110, 1, "Jade Noir",     OtherTeamId,    "ARD", 26,  1.0, 2.0),
            (111, 1, "Kenza Vert",    OtherTeamId,    "ARG", 22,  0.5, 2.0)
        ];
        Assert.Equal(CohortSize, rows.Length);

        var vectors = new List<FeatureVector>(rows.Length);
        foreach (var row in rows)
        {
            var raw = new double?[FieldFeatures.Count];
            Array.Fill(raw, 1.0);
            raw[ColumnOf("TOTAL_GOALS")] = row.Goals;
            raw[ColumnOf("ASSISTS")] = row.Assists;

            vectors.Add(new FeatureVector(row.Id, raw, raw.Count(value => value is null)));
        }

        int[] clusterOfRow = rows
            .Select(row => withClustering ? row.Cluster : RecruitmentModelService.NoCluster)
            .ToArray();

        var profiles = new List<ClusterProfile>();
        if (withClustering)
        {
            foreach ((int cluster, string name) in new[] { (0, "Scoreuses"), (1, "Defenseuses") })
            {
                int[] members = Enumerable.Range(0, rows.Length)
                    .Where(row => clusterOfRow[row] == cluster)
                    .ToArray();

                profiles.Add(new ClusterProfile(
                    cluster,
                    name,
                    members.Length,
                    new double[ClusteredCodes.Count],
                    new Dictionary<string, double>(),
                    members.Take(3).Select(row => rows[row].Id).ToList()));
            }
        }

        var model = new RecruitmentModel(
            new RecruitmentCohort(
                RecruitmentPopulation.Field,
                NormalizationMode.Per60,
                EligibilityPreset.Large,
                vectors.AsReadOnly(),
                [],
                timeCoverage),
            new ScaledMatrix(
                Enumerable.Range(0, rows.Length)
                    .Select(_ => new double[ClusteredCodes.Count])
                    .ToArray(),
                new double[ClusteredCodes.Count],
                Enumerable.Repeat(1.0, ClusteredCodes.Count).ToArray(),
                ClusteredCodes),
            new KSelection(withClustering ? profiles.Count : null, 0.42, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        IReadOnlyDictionary<int, PlayerGlobalStatsDto> players = rows.ToDictionary(
            row => row.Id,
            row => new PlayerGlobalStatsDto
            {
                PlayerId = row.Id,
                FullName = row.Name,
                TeamId = row.Team,
                TeamName = row.Team == FollowedTeamId ? "Metz Handball" : "Autre club",
                PositionCode = row.Position,
                PositionName = row.Position == "ARG" ? "Arriere gauche" : "Arriere droite",
                Age = row.Age
            });

        IReadOnlyList<ScoreBreakdown> scores = RecruitmentSearch.ScoreCohort(
            model, RecruitmentSearch.DefaultWeights(RecruitmentPopulation.Field));

        return (model, players, scores);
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
            PositionName = source.PositionName,
            Age = source.Age
        };
}
