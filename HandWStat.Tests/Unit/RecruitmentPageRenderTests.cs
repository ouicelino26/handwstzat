using System.Net;
using AngleSharp.Dom;
using Bunit;
using HandWStat.Components.Pages;
using HandWStat.Components.Shared;
using HandWStat.Configuration;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services;
using HandWStat.Services.Api;
using HandWStat.Services.Recruitment;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Task 11b — render tests for the shell of the recruitment page.
//
// The eight states of §8.5 plus Ready were implemented in Task 10 and reviewed
// by reading the markup; nothing rendered them.  These tests drive the real page
// through the real RecruitmentModelService over a scripted HttpMessageHandler —
// the service is sealed, so the cohort is shaped by the rows the API returns,
// which is also how the states arise in production.
//
// Every state test calls AssertReading, which asserts the expected state's
// marker is present AND that no other state's marker is: "never two at once or
// none" is checked on each of them rather than in a test of its own.
//
// What each test is built to catch — the mutation it must not survive:
//  - Unauthenticated: a page that loads before it has a session, or a gate that
//    renders alongside the cohort bar.
//  - InitialLoad: the first-load copy swapped with a reload's, and the cohort
//    bar reporting the previous cohort's numbers during a load.  It also pins
//    the house rule from the other side: no current reading renders "n/a", and
//    "—", never "0" or "0 %".
//  - ReloadingAfterScopeChange: a scope change that re-renders without
//    reloading, or that shows the first-load copy.
//  - ApiError: an API failure shown as an empty cohort instead of an error, and
//    a retry that does not reload.
//  - NoData / CohortTooSmall / InsufficientPlayingTime: the three readings of a
//    cohort that cannot be segmented collapsing into one, and the /match
//    proposal appearing when /match would not clear the floor either.  The
//    InsufficientPlayingTime cohort has a MEASURED coverage of zero, so it also
//    pins "0 %" against the "n/a" that a null must produce.
//  - NoValidClustering: a null K with ≥ 30 eligible rendered as an error card
//    instead of the k trace.
//  - Ready_TabBar: aria-selected on more than one tab, an aria-controls that
//    names a panel not in the DOM, and a panel whose aria-labelledby does not
//    name its tab.
//  - Ready_CardButtonHighlights: the cards and the plot losing their link, which
//    is what makes the 5 px markers usable without being controls.
//  - NoValidClustering_SimilarityTab: the Similarite view routed behind the k
//    trace, which would make a cohort that does not segment unsearchable — the
//    ordinary reading of the current season, not an edge case.
//  - Ready_SimilarityButtonSeedsTheReference: the Profils tab's hand-off lost,
//    i.e. a jump that selects the tab but arrives with no reference player.
//  - Ready_SearchTabRanksTheCohortAndRescoresOnlyOnAWeightChange: the §7.6
//    invariance where the page owns it — the cohort scores memoised on the model
//    and the weight table, so a criterion change cannot move a score while a
//    weight change must.
//  - NoKSurvivesTheGuard_SearchTabStillRanksAndDisablesTheProfileCriterion: the
//    Recherche view routed behind the k trace, which would make a cohort that does
//    not segment unrankable even though the score needs no segmentation; and the
//    profile criterion silently ignored in that state instead of disabled and
//    explained.
//  - CohortTooSmallToSegment_RanksFromTheScoringFloorUpAndNotBelowIt: both sides of
//    RecruitmentSearch.MinCohortForSearch — a gate one player lower ranks a cohort
//    whose min-max says more about its size than about its players, and a gate one
//    player higher keeps the tab shut on a cohort that is perfectly scorable. Both
//    off-by-ones were run against this test and each fails exactly one of its cases.
//
// What bUnit cannot settle, and what therefore still needs a browser (Task 14):
//  - computed styles, real focus order and contrast, responsive breakpoints,
//    and what a screen reader actually announces.
//
// Two harness facts, both measured here rather than assumed, and both the reason
// the interactions below look the way they do:
//  - an element found before a render carries an event handler id the render tree
//    no longer knows, and clicking it raises UnknownEventHandlerIdException, so
//    ClickAsync finds and clicks inside one InvokeAsync;
//  - Click() returns when the handler's task completes, which is not always after
//    the render it triggered reached the markup snapshot — the same click was
//    observed to take the render count from 3 to 4 on one run and from 2 to 2 on
//    the next — so assertions that follow an interaction go through
//    WaitForAssertion.  A click that changes nothing then times out, so this
//    costs the tests no sensitivity.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentPageRenderTests : BunitContext
{
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(10);

    private static readonly AnalysisScopeSnapshot ScopeA =
        new([4], ["D2F"], [], [], [], ["2025-2026"], ["J1"], []);

    private static readonly AnalysisScopeSnapshot ScopeB =
        ScopeA with { CompetitionIds = [9], CompetitionNames = ["LBE"] };

    /// <summary>The nine readings the shell can render, with a marker unique to each.</summary>
    private enum Reading
    {
        Unauthenticated,
        InitialLoad,
        ReloadingAfterScopeChange,
        ReloadingAfterCohortSwitch,
        ApiError,
        NoData,
        InsufficientPlayingTime,
        CohortTooSmall,
        NoValidClustering,
        Ready
    }

    // ── Unauthenticated ──────────────────────────────────────────────────────

    [Fact]
    public void Page_WithoutASession_GatesAccessAndLoadsNothing()
    {
        ScriptedHandler handler = Arrange(authenticated: false);

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();

        AssertReading(cut, Reading.Unauthenticated);
        Assert.Equal(0, handler.Calls);

        // The gate replaces the whole scene, cohort bar included: there is no cohort to
        // describe and no scope switch to offer.
        Assert.Empty(All(cut, "section.recruitment-cohort-bar"));
        Assert.Empty(All(cut, "[role=tablist]"));
        Assert.Contains("Connectez-vous pour ouvrir le module scouting", cut.Find("section.access-gate").TextContent, StringComparison.Ordinal);
    }

    // ── Initial load ─────────────────────────────────────────────────────────

    [Fact]
    public void Page_FirstLoadInFlight_ShowsTheFirstLoadCopyAndNoCohortNumbers()
    {
        ScriptedHandler handler = Arrange(holdFromCall: 1, responses: Load(Eligible(60)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();

        cut.WaitForAssertion(() => AssertReading(cut, Reading.InitialLoad), Settle);

        // The pinned strip stays on screen through the load, marked busy, because the
        // scope and the three switches it carries are still the ones the coach set.
        Assert.Equal("true", cut.Find("section.recruitment-cohort-bar").GetAttribute("aria-busy"));

        // The counters are NOT on screen at all. They used to render em dashes here: the
        // bar carried them, Model still held the previous cohort, and showing its numbers
        // would have described another scope than the heading above them. Now everything
        // that reports ON the cohort lives in RecruitmentCohortReadout, below the tab bar,
        // which the loader branch replaces outright — so there is no number to misread
        // rather than a dash standing in for one. Asserted as absence, which is the
        // stronger claim.
        Assert.Empty(All(cut, "section.recruitment-cohort-readout"));
        Assert.Empty(All(cut, "div.kpi-tile"));

        handler.Release();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);
    }

    // ── Reload after a scope change ──────────────────────────────────────────

    [Fact]
    public void Page_ScopeChange_ReloadsWithTheScopeChangeCopy()
    {
        ScriptedHandler handler = Arrange(holdFromCall: 3, responses: Load(Eligible(60)).Concat(Load(Eligible(60, firstId: 500))));
        AnalysisScopeService scope = Services.GetRequiredService<AnalysisScopeService>();

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);
        Assert.Equal(2, handler.Calls);

        scope.Update(ScopeB);

        cut.WaitForAssertion(() => AssertReading(cut, Reading.ReloadingAfterScopeChange), Settle);

        // It is a real reload, not just a re-render: the raw rows were refetched.
        cut.WaitForAssertion(() => Assert.Equal(3, handler.Calls), Settle);

        // And the heading above the loader already names the scope being loaded.
        Assert.Equal("LBE / 2025-2026 / J1", cut.Find("section.recruitment-cohort-bar h2").TextContent);

        handler.Release();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);
    }

    // ── API error ────────────────────────────────────────────────────────────

    [Fact]
    public void Page_HttpTimeout_ShowsAnErrorInsteadOfHangingOnTheLoader()
    {
        // Why this matters: measured against the production API, the league-wide cohort
        // load needs ~43 s (10.8 s for the players list + 31.8 s for the compare of 1521
        // ids), so on an unfiltered scope the client's timeout is reached routinely, not
        // exceptionally. An HttpClient timeout surfaces as OperationCanceledException,
        // the same type a superseded load raises, and nothing covered what the page does
        // with it. The failure mode being excluded is a silent one: Model left null with
        // no error set, which PageState would render as InitialLoad — a loader that never
        // resolves and reports nothing anywhere.
        ScriptedHandler handler = Arrange(timeoutOnCall: 1);

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();

        // Must land on the error reading, NOT InitialLoad.
        cut.WaitForAssertion(() => AssertReading(cut, Reading.ApiError), Settle);

        // ApiClientBase:86 discriminates the client's own timeout from caller
        // cancellation and rethrows it as ApiRequestException/API_TIMEOUT, so the page's
        // existing error path owns it and the user gets a card with a retry.
        IElement card = cut.Find("section.studio-state[data-state=error]");
        Assert.Contains("Impossible de charger la cohorte", card.TextContent, StringComparison.Ordinal);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Page_ApiFailure_ShowsAnErrorCardWithAWorkingRetry()
    {
        ScriptedHandler handler = Arrange(responses:
            new[] { ApiTestHelpers.ServiceUnavailable("corr-1") }.Concat(Load(Eligible(60))));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.ApiError), Settle);

        IElement card = cut.Find("section.studio-state[data-state=error]");
        Assert.Contains("Impossible de charger la cohorte de recrutement", card.TextContent, StringComparison.Ordinal);

        // The scope-unstable wording belongs to one technical code only.
        Assert.DoesNotContain("trois tentatives ont ete annulees", card.TextContent, StringComparison.Ordinal);

        // No tab bar: there is no cohort for any of the three views to show.
        Assert.Empty(All(cut, "[role=tablist]"));

        Assert.Equal(
            "Relancer le chargement",
            Assert.Single(All(cut, "section.studio-state[data-state=error] button")).TextContent.Trim());

        await ClickAsync(cut, "section.studio-state[data-state=error] button");

        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);
        Assert.Equal(3, handler.Calls);
    }

    // ── The four degenerate cohorts ──────────────────────────────────────────

    [Fact]
    public void Page_ScopeWithNoFieldPlayer_ShowsTheNoDataStateInsideThePanel()
    {
        ScriptedHandler handler = Arrange(responses: [ApiTestHelpers.JsonOkList(Array.Empty<PlayerGlobalStatsDto>())]);

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.NoData), Settle);

        // An empty player list costs one call: there is nobody to ask the compare
        // endpoint about.
        Assert.Equal(1, handler.Calls);

        // The state lives inside the tab panel, because no view can show anything
        // without a cohort.
        Assert.Contains(
            "Aucune joueuse de champ dans ce perimetre",
            cut.Find("div.recruitment-workspace__panel").TextContent,
            StringComparison.Ordinal);
        Assert.Contains(
            "Le filtre equipe ne joue aucun role ici",
            cut.Find("div.recruitment-workspace__panel").TextContent,
            StringComparison.Ordinal);

        // Nothing is measured, so coverage is NotApplicable and not a zero.
        Assert.Contains("couverture temps n/a", CohortLine(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("couverture temps 0 %", CohortLine(cut), StringComparison.Ordinal);
        Assert.Contains("0 eligibles sur 0 joueuses", CohortLine(cut), StringComparison.Ordinal);
    }

    [Fact]
    public void Page_Per60LeavesTooFewButPerMatchWouldNot_ProposesTheSwitchAndReportsAMeasuredZero()
    {
        ScriptedHandler handler = Arrange(responses: Load(UntimedButPlayed(35)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.InsufficientPlayingTime), Settle);
        Assert.Equal(2, handler.Calls);

        IElement panel = cut.Find("div.recruitment-workspace__panel");
        Assert.Contains("Le mode /60 ne retient que 0 joueuses sur 35", panel.TextContent, StringComparison.Ordinal);
        Assert.Contains("35 joueuses seraient eligibles", panel.TextContent, StringComparison.Ordinal);

        // Coverage here is MEASURED at zero — 0 timed matches out of 350 played — so it
        // must read "0 %".  "n/a" is reserved for the absence of a reading, and the two
        // must stay distinguishable in the one place the number is now shown.
        Assert.Contains("couverture temps 0 %", CohortLine(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("n/a", CohortLine(cut), StringComparison.Ordinal);
        Assert.Contains("0 eligibles sur 35 joueuses", CohortLine(cut), StringComparison.Ordinal);
        Assert.Contains("35 ecartees", CohortLine(cut), StringComparison.Ordinal);

        // The breakdown names the rule that rejected them, with the count.
        IElement reason = Assert.Single(All(cut, "ul.recruitment-reason-list > li"));
        Assert.Equal("Minutes de jeu sous le seuil", reason.QuerySelector("span")!.TextContent);
        Assert.Equal("35", reason.QuerySelector("strong")!.TextContent);

        // The switch is proposed, not performed: /60 is still the selected mode.
        Assert.Equal(
            "true",
            Assert.Single(
                All(cut, "button.recruitment-switch__option"),
                button => button.TextContent.Trim() == "/60")
                .GetAttribute("aria-pressed"));
    }

    [Fact]
    public void Page_TooFewEligibleInEitherMode_ShowsCohortTooSmallWithNoSwitchProposal()
    {
        Arrange(responses: Load(Eligible(10)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.CohortTooSmall), Settle);

        Assert.Contains(
            "10 joueuses eligibles sur 10, il en faut 30",
            cut.Find("div.recruitment-workspace__panel").TextContent,
            StringComparison.Ordinal);

        // /match would not clear the floor either, so no switch is offered anywhere.
        Assert.DoesNotContain("Basculer en /match", cut.Find("div.recruitment-workspace").TextContent, StringComparison.Ordinal);
        Assert.Empty(All(cut, "div.recruitment-cohort-bar__suggestion"));
    }

    [Fact]
    public void Page_NoKSurvivesTheGuard_ShowsTheKTraceAndNotAnError()
    {
        Arrange(responses: Load(Identical(35)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.NoValidClustering), Settle);

        // ≥ 30 eligible with a null K is a legitimate reading, not a failure.
        Assert.Empty(All(cut, "section.studio-state[data-state=error]"));
        Assert.Contains("35 eligibles sur 35 joueuses", CohortLine(cut), StringComparison.Ordinal);

        IElement trace = cut.Find("table.recruitment-k-trace");
        var rows = trace.QuerySelectorAll("tbody > tr").ToList();
        Assert.Equal(SilhouetteSelector.MaxK - SilhouetteSelector.MinK + 1, rows.Count);

        // Every k of the sweep, with the reason it was rejected — the trace is the whole
        // point of this state, so no row may be blank.
        for (int index = 0; index < rows.Count; index++)
        {
            Assert.Equal(
                (SilhouetteSelector.MinK + index).ToString(),
                rows[index].QuerySelector("th")!.TextContent);
            Assert.NotEqual("Retenu", rows[index].QuerySelectorAll("td").Last().TextContent);
            Assert.NotEmpty(rows[index].QuerySelectorAll("td").Last().TextContent.Trim());
        }
    }

    // ── Ready: the tab bar and the plot/card link ────────────────────────────

    [Fact]
    public async Task Page_Ready_TabBarAnnouncesExactlyOneSelectedTabAndOnePanel()
    {
        Arrange(responses: Load(Eligible(60)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);

        Assert.Single(All(cut, "nav[role=tablist]"));
        var tabs = All(cut, "nav[role=tablist] [role=tab]").ToList();
        Assert.Equal(3, tabs.Count);
        Assert.Equal(
            new[] { "Profils", "Similarite", "Recherche" },
            tabs.Select(tab => tab.TextContent.Trim()).ToList());

        AssertTabWiring(cut, selected: 0);

        // Moving the selection moves the panel with it.
        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 1);
        cut.WaitForAssertion(() => AssertTabWiring(cut, selected: 1), Settle);
        Assert.Single(All(cut, "section.recruitment-similarity"));
        Assert.Contains(
            "Choisissez une joueuse de reference",
            cut.Find("div.recruitment-workspace__panel").TextContent,
            StringComparison.Ordinal);
        Assert.Empty(All(cut, "svg.recruitment-map__plot"));
    }

    // ── Similarite: the hand-off, and the cohort that does not segment ───────

    [Fact]
    public async Task Page_Ready_SimilarityButtonOnACardSeedsTheReferencePlayer()
    {
        Arrange(responses: Load(Eligible(60)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);

        const string selector =
            "article.recruitment-card button[aria-label^=\"Lancer la recherche de similarite pour \"]";
        const string prefix = "Lancer la recherche de similarite pour ";
        string asked = All(cut, selector)[0].GetAttribute("aria-label")![prefix.Length..];
        Assert.StartsWith("Player ", asked, StringComparison.Ordinal);

        await ClickAsync(cut, selector);

        // The jump selects the tab AND carries the player: a hand-off that only moved the
        // selection would land on the "choose a reference" copy.
        cut.WaitForAssertion(() => AssertTabWiring(cut, selected: 1), Settle);
        Assert.Equal(
            $"Joueuses proches de {asked}",
            cut.Find("section.recruitment-similarity h3").TextContent.Trim());
        Assert.Equal(
            RecruitmentSimilarity.HighlightCount,
            All(cut, "article.recruitment-similarity__card").Count);
    }

    [Fact]
    public async Task Page_NoKSurvivesTheGuard_SimilarityTabStillSearchesWithoutTheProfileFilter()
    {
        Arrange(responses: Load(IdenticalWithOneOutlier(35)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.NoValidClustering), Settle);

        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 1);

        // The k trace gives way to the search: ranking distances needs no segmentation,
        // and playing-time coverage makes this the ordinary reading of the current season.
        cut.WaitForAssertion(() => Assert.Single(All(cut, "section.recruitment-similarity")), Settle);
        Assert.Empty(All(cut, "table.recruitment-k-trace"));

        // One filter is gone, and the page says which and why.
        IElement profileFilter = All(cut, "section.recruitment-similarity input[type=checkbox]")[0];
        Assert.True(profileFilter.HasAttribute("disabled"));
        Assert.Contains(
            "Meme profil type",
            cut.Find("p.recruitment-similarity__notice").TextContent,
            StringComparison.Ordinal);

        // The 35 eligible players are all pickable, and picking one searches.
        Assert.Equal(36, All(cut, "select.recruitment-similarity__select option").Count);
        await cut.InvokeAsync(() => cut.Find("select.recruitment-similarity__select").Change("1"));
        cut.WaitForAssertion(
            () => Assert.Equal(
                RecruitmentSimilarity.HighlightCount,
                All(cut, "article.recruitment-similarity__card").Count),
            Settle);

        // The k trace is still the Profils reading: the search did not replace it.
        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 0);
        cut.WaitForAssertion(() => AssertReading(cut, Reading.NoValidClustering), Settle);
    }

    // ── Recherche: the criteria, the weights and the §7.6 invariance ─────────

    [Fact]
    public async Task Page_Ready_SearchTabRanksTheCohortAndRescoresOnlyOnAWeightChange()
    {
        Arrange(responses: Load(Eligible(60)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);

        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 2);
        cut.WaitForAssertion(() => Assert.Single(All(cut, "section.recruitment-search")), Settle);
        AssertTabWiring(cut, selected: 2);

        // The Task 13 placeholder is gone, and the real ranking is on screen: the sixty
        // eligible players pass with no criterion set, and the panel shows its top twelve.
        Assert.DoesNotContain("tache 13", cut.Markup, StringComparison.Ordinal);
        Assert.Equal(
            RecruitmentSearch.DefaultTopN,
            All(cut, "article.recruitment-search__card").Count);
        Assert.Contains(
            "60 joueuses passent les criteres",
            cut.Find("p.recruitment-search__count").TextContent,
            StringComparison.Ordinal);

        string topScore = TopScore(cut);
        var allScores = ScoreTexts(cut);

        // §7.6 through the page: a criterion that cuts the cohort must not move a score.
        // TOTAL_GOALS is a /60 count of roughly 2 to 13 here, so 6 removes a real share of
        // the cohort — and the best candidate, who stays, keeps her exact score.
        await OpenCriteriaAsync(cut);
        await cut.InvokeAsync(
            () => cut.Find("input#recruitment-threshold-total_goals").Change("6"));
        cut.WaitForAssertion(
            () => Assert.DoesNotContain(
                "60 joueuses passent les criteres",
                cut.Find("p.recruitment-search__count").TextContent,
                StringComparison.Ordinal),
            Settle);

        Assert.NotEmpty(All(cut, "article.recruitment-search__card"));
        Assert.Equal(topScore, TopScore(cut));

        // A weight change is the one thing that does rescore: the share next to the slider
        // moves, and so do the scores.
        await cut.InvokeAsync(
            () => cut.Find("input#recruitment-weight-total_goals").Change("0.5"));
        cut.WaitForAssertion(() => Assert.NotEqual(allScores, ScoreTexts(cut)), Settle);
        Assert.Equal(
            RecruitmentSearch.ShareText(0.5 / (0.90 + 0.25)),
            All(cut, "li.recruitment-weights__row span.recruitment-weights__share")[^2]
                .TextContent.Trim());
    }

    [Fact]
    public async Task Page_NoKSurvivesTheGuard_SearchTabStillRanksAndDisablesTheProfileCriterion()
    {
        Arrange(responses: Load(IdenticalWithOneOutlier(35)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();

        // The k trace is this page's own proof that KSelection.K came back null over a
        // cohort of 35: PageState reads NoValidClustering for nothing else.
        cut.WaitForAssertion(() => AssertReading(cut, Reading.NoValidClustering), Settle);
        Assert.Contains("35 eligibles sur 35 joueuses", CohortLine(cut), StringComparison.Ordinal);

        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 2);

        // The k trace gives way to the ranking: the compatibility score is a weighted
        // min-max over the cohort and needs no segmentation whatsoever, so trapping this
        // panel behind a valid clustering left two of the three tabs dead on the cohorts
        // the current season actually produces.
        cut.WaitForAssertion(() => Assert.Single(All(cut, "section.recruitment-search")), Settle);
        Assert.Empty(All(cut, "table.recruitment-k-trace"));
        AssertTabWiring(cut, selected: 2);
        Assert.Contains(
            "35 joueuses passent les criteres",
            cut.Find("p.recruitment-search__count").TextContent,
            StringComparison.Ordinal);
        Assert.Equal(
            RecruitmentSearch.DefaultTopN,
            All(cut, "article.recruitment-search__card").Count);

        // The one criterion that needs the clustering is DISABLED and explained, never
        // silently ignored: the select is disabled, it offers no profile to choose, and it
        // points at the paragraph that says why.
        await OpenCriteriaAsync(cut);
        IElement profile = cut.Find("select#recruitment-search-cluster");
        Assert.True(profile.HasAttribute("disabled"));
        Assert.Equal("recruitment-search-cluster-off", profile.GetAttribute("aria-describedby"));
        Assert.Equal(
            new[] { "Tous les profils" },
            profile.QuerySelectorAll("option").Select(option => option.TextContent.Trim()));
        Assert.Contains(
            "critere est desactive",
            cut.Find("p#recruitment-search-cluster-off").TextContent,
            StringComparison.Ordinal);

        // The other criteria keep working here, and so does §7.6: the outlier is the only
        // player over 6 goals /60, and cutting the other 34 away leaves her score where it
        // was — a score recomputed over the filtered subset would move it.
        string outlier = ScoreOf(cut, "Player 35");
        await OpenCriteriaAsync(cut);
        await cut.InvokeAsync(
            () => cut.Find("input#recruitment-threshold-total_goals").Change("6"));
        cut.WaitForAssertion(
            () => Assert.Contains(
                "1 joueuses passent les criteres",
                cut.Find("p.recruitment-search__count").TextContent,
                StringComparison.Ordinal),
            Settle);
        Assert.Equal(outlier, ScoreOf(cut, "Player 35"));

        // And the k trace is still the Profils reading: the ranking did not replace it.
        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 0);
        cut.WaitForAssertion(() => AssertReading(cut, Reading.NoValidClustering), Settle);
    }

    [Theory]
    [InlineData(RecruitmentSearch.MinCohortForSearch - 1, false)]
    [InlineData(RecruitmentSearch.MinCohortForSearch, true)]
    public async Task Page_CohortTooSmallToSegment_RanksFromTheScoringFloorUpAndNotBelowIt(
        int eligible, bool ranks)
    {
        Arrange(responses: Load(Eligible(eligible)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();

        // Both cohorts are far under the clustering floor, so both read CohortTooSmall and
        // the only difference between the two cases is the scoring floor.
        cut.WaitForAssertion(() => AssertReading(cut, Reading.CohortTooSmall), Settle);

        await ClickAsync(cut, "nav[role=tablist] [role=tab]", index: 2);
        cut.WaitForAssertion(() => AssertTabWiring(cut, selected: 2), Settle);

        if (ranks)
        {
            cut.WaitForAssertion(() => Assert.Single(All(cut, "section.recruitment-search")), Settle);
            Assert.Contains(
                $"{eligible} joueuses passent les criteres",
                cut.Find("p.recruitment-search__count").TextContent,
                StringComparison.Ordinal);

            // The cohort card gave the panel up to the ranking.
            Assert.DoesNotContain(
                ", il en faut ",
                cut.Find("div.recruitment-workspace__panel").TextContent,
                StringComparison.Ordinal);
        }
        else
        {
            // One player short of the floor: a min-max over that handful of rows would
            // rank the size of the cohort rather than the players, so the state card keeps
            // the panel.
            Assert.Empty(All(cut, "section.recruitment-search"));
            Assert.Contains(
                $"{eligible} joueuses eligibles sur {eligible}, il en faut ",
                cut.Find("div.recruitment-workspace__panel").TextContent,
                StringComparison.Ordinal);
        }
    }

    /// <summary>Score of the first candidate of the Recherche ranking, as written.</summary>
    private static string TopScore(IRenderedComponent<Recruitment> cut) =>
        All(cut, "article.recruitment-search__card p.recruitment-search__score strong")[0]
            .TextContent.Trim();

    /// <summary>
    /// Score of the Recherche candidate named <paramref name="playerName"/>, as written.
    /// Read by name rather than by rank so that it still names the same player after a
    /// criterion has changed the ranking around her.
    /// </summary>
    private static string ScoreOf(IRenderedComponent<Recruitment> cut, string playerName) =>
        Assert.Single(
            All(cut, "article.recruitment-search__card"),
            card => card.QuerySelector("h4")!.TextContent.Trim() == playerName)
            .QuerySelector("p.recruitment-search__score strong")!
            .TextContent.Trim();

    private static List<string> ScoreTexts(IRenderedComponent<Recruitment> cut) =>
        All(cut, "article.recruitment-search__card p.recruitment-search__score strong")
            .Select(score => score.TextContent.Trim())
            .ToList();

    [Fact]
    public async Task Page_Ready_AMarkerAndAPlayerNameBothOpenAndCloseTheSameSheet()
    {
        Arrange(responses: Load(Eligible(60)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);

        // Nothing pinned to begin with: the sheet answers a gesture, it is not a default.
        Assert.Empty(All(cut, "section.recruitment-sheet"));

        // A marker opens it. Markers are 5 px wide and are deliberately not controls, so
        // this is the pointer path.
        await ClickAsync(cut, "use.recruitment-map__point");
        cut.WaitForAssertion(
            () => Assert.Single(All(cut, "section.recruitment-sheet")),
            Settle);

        // And the plot marks her, so the sheet is never anonymous on the cloud.
        Assert.Single(All(cut, "use.recruitment-map__point.is-pinned"));

        // Clicking the same marker again closes it: a marker is a toggle, so it never
        // leaves a coach hunting for a way out.
        await ClickAsync(cut, "use.recruitment-map__point");
        cut.WaitForAssertion(() => Assert.Empty(All(cut, "section.recruitment-sheet")), Settle);
        Assert.Empty(All(cut, "use.recruitment-map__point.is-pinned"));

        // The keyboard path reaches the same sheet, for the players the cards list. Note
        // the scope: the cards list a cluster's representatives and the followed team, NOT
        // all 127 plotted players, so a marker can open a sheet that no button on the page
        // can. That gap is real and is recorded in KNOWN_LIMITATIONS.md; what this asserts
        // is that where a button does exist, it and the marker agree.
        IElement nameButton = All(cut, "button.recruitment-card__player-name")[0];
        string named = nameButton.TextContent.Trim();
        await cut.InvokeAsync(() => nameButton.Click());

        cut.WaitForAssertion(
            () => Assert.Equal(named, cut.Find("#recruitment-sheet-heading").TextContent.Trim()),
            Settle);

        // Pressed, so a screen-reader user knows which sheet is open, and her marker is the
        // one the plot singles out.
        Assert.Equal(
            "true",
            All(cut, "button.recruitment-card__player-name")
                .Single(button => button.TextContent.Trim() == named)
                .GetAttribute("aria-pressed"));
        Assert.Single(All(cut, "use.recruitment-map__point.is-pinned"));

        // The name is a toggle too.
        await cut.InvokeAsync(
            () => All(cut, "button.recruitment-card__player-name")
                .Single(button => button.TextContent.Trim() == named)
                .Click());
        cut.WaitForAssertion(() => Assert.Empty(All(cut, "section.recruitment-sheet")), Settle);
    }

    [Fact]
    public async Task Page_Ready_HighlightingAProfileFromItsCardFiltersThePlot()
    {
        Arrange(responses: Load(Eligible(60)));

        IRenderedComponent<Recruitment> cut = Render<Recruitment>();
        cut.WaitForAssertion(() => AssertReading(cut, Reading.Ready), Settle);

        var cards = All(cut, "article.recruitment-card");
        int profiles = All(cut, "g.recruitment-map__series").Count;
        Assert.Equal(profiles, cards.Count);
        Assert.NotEmpty(cards);
        Assert.Empty(All(cut, "g.recruitment-map__series.is-muted"));

        // One highlight button per card, selected by its own class.  It was once the card's
        // only aria-pressed control, and that is no longer what identifies it: each player
        // name is a toggle too, opening and closing her sheet, so it carries aria-pressed
        // for the same reason this button does.
        var highlights = All(cut, "article.recruitment-card button.recruitment-card__action[aria-pressed]");
        Assert.Equal(profiles, highlights.Count);
        Assert.All(
            highlights,
            button => Assert.Equal("Mettre ce profil en avant", button.TextContent.Trim()));

        await ClickAsync(cut, "article.recruitment-card button.recruitment-card__action[aria-pressed]");

        // The card's button is the affordance the 5 px markers deliberately are not, so
        // pressing it has to reach the plot.
        cut.WaitForAssertion(
            () => Assert.Equal(profiles - 1, All(cut, "g.recruitment-map__series.is-muted").Count),
            Settle);
        Assert.Single(All(cut, "article.recruitment-card button[aria-pressed=true]"));
        Assert.Contains(
            "Profil mis en avant",
            cut.Find("div.recruitment-map__filter").TextContent,
            StringComparison.Ordinal);

        // And the map's own control clears it again.
        await ClickAsync(cut, "button.recruitment-map__action");
        cut.WaitForAssertion(() => Assert.Empty(All(cut, "g.recruitment-map__series.is-muted")), Settle);
        Assert.Empty(All(cut, "article.recruitment-card button[aria-pressed=true]"));
        Assert.Empty(All(cut, "div.recruitment-map__filter"));
    }

    // ── Reading the page ─────────────────────────────────────────────────────

    /// <summary>
    /// Asserts the page renders <paramref name="expected"/> and nothing else: each
    /// reading has a marker no other reading produces, so the whole §8.5 switch is
    /// checked for "exactly one" on every call.
    /// </summary>
    private static void AssertReading(IRenderedComponent<Recruitment> cut, Reading expected)
    {
        string text = cut.Find("div.recruitment-workspace").TextContent;

        var present = Enum.GetValues<Reading>()
            .Where(reading => reading switch
            {
                Reading.Unauthenticated => All(cut, "section.access-gate").Count > 0,
                Reading.InitialLoad =>
                    text.Contains("Construction de la cohorte de recrutement", StringComparison.Ordinal),
                Reading.ReloadingAfterScopeChange =>
                    text.Contains("Rechargement apres changement de perimetre", StringComparison.Ordinal),
                Reading.ReloadingAfterCohortSwitch =>
                    text.Contains("Recalcul de la cohorte", StringComparison.Ordinal),
                Reading.ApiError => All(cut, "section.studio-state[data-state=error]").Count > 0,
                Reading.NoData =>
                    text.Contains("Aucune joueuse de champ dans ce perimetre", StringComparison.Ordinal)
                    || text.Contains("Aucune gardienne dans ce perimetre", StringComparison.Ordinal),
                Reading.InsufficientPlayingTime =>
                    text.Contains("Basculer en /match", StringComparison.Ordinal),
                Reading.CohortTooSmall => text.Contains(", il en faut ", StringComparison.Ordinal),
                Reading.NoValidClustering => All(cut, "table.recruitment-k-trace").Count > 0,

                // Ready is read off the Profils body, which is the tab the page opens on.
                // A test that has moved the selection asserts on the selected sub-tab
                // itself rather than through this marker.
                _ => All(cut, "div.recruitment-profiles__cards").Count > 0
            })
            .ToList();

        Assert.Equal([expected], present);
    }

    /// <summary>
    /// Asserts the tab bar's ARIA wiring: one selected tab, one panel, and the two
    /// pointing at each other by id.  Only the selected tab may claim an aria-controls,
    /// because the panels of the other two are not in the DOM.
    /// </summary>
    private static void AssertTabWiring(IRenderedComponent<Recruitment> cut, int selected)
    {
        var tabs = All(cut, "nav[role=tablist] [role=tab]").ToList();
        Assert.Equal(
            Enumerable.Range(0, tabs.Count).Select(index => index == selected ? "true" : "false").ToList(),
            tabs.Select(tab => tab.GetAttribute("aria-selected") ?? string.Empty).ToList());

        IElement panel = Assert.Single(All(cut, "[role=tabpanel]"));
        Assert.Equal(tabs[selected].GetAttribute("id"), panel.GetAttribute("aria-labelledby"));
        Assert.Equal(panel.GetAttribute("id"), tabs[selected].GetAttribute("aria-controls"));
        Assert.NotNull(panel.GetAttribute("id"));

        for (int index = 0; index < tabs.Count; index++)
        {
            if (index != selected)
            {
                Assert.Null(tabs[index].GetAttribute("aria-controls"));
            }
        }
    }

    /// <summary>
    /// Every element matching <paramref name="selector"/>, re-queried on each call.
    /// bUnit caches the collection <c>FindAll</c> returns per selector and refreshes it
    /// only when asked, so a selector used before and after a click would otherwise
    /// answer twice with the first query's matches — and a test asserting on a class
    /// that appears on click would pass without the click doing anything.
    /// </summary>
    private static List<IElement> All(IRenderedComponent<Recruitment> cut, string selector) =>
        cut.FindAll(selector).ToList();

    /// <summary>
    /// Clicks the element at <paramref name="index"/> among the selector's matches,
    /// finding it inside the renderer's own dispatch.  bUnit throws
    /// <c>UnknownEventHandlerIdException</c> when a render lands between the find and the
    /// click, because the element then carries an event handler id the render tree no
    /// longer knows; <c>InvokeAsync</c> is bUnit's documented way to make the pair atomic.
    /// </summary>
    private static Task ClickAsync(IRenderedComponent<Recruitment> cut, string selector, int index = 0) =>
        cut.InvokeAsync(() => All(cut, selector)[index].Click());

    /// <summary>
    /// Opens the criteria drawer by clicking the chip row's trigger, which is how a coach
    /// reaches the search controls now that they live in the house filter drawer instead
    /// of in the results column. Clicking it rather than forcing the parameter also keeps
    /// the trigger itself covered. Opening an already-open drawer is a no-op, so a test
    /// may call this before each interaction without tracking the state.
    /// </summary>
    private static Task OpenCriteriaAsync(IRenderedComponent<Recruitment> cut) =>
        ClickAsync(cut, "button.recruitment-search__criteria-trigger");

    /// <summary>
    /// The one-line cohort readout above the results. The four counts used to be a local
    /// &lt;dl&gt; of tiles inside the cohort bar; measured on a populated cohort that grid
    /// cost ~190 px above the results while saying exactly what this sentence says, so the
    /// sentence replaced it.
    /// </summary>
    private static string CohortLine(IRenderedComponent<Recruitment> cut) =>
        cut.Find("p.recruitment-cohort-readout__line").TextContent;

    // ── Harness ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Registers the services the page injects, with the API behind a scripted handler.
    /// <paramref name="holdFromCall"/> is the 1-based call that blocks until
    /// <see cref="ScriptedHandler.Release"/>, which is how a load is observed in flight.
    /// </summary>
    private ScriptedHandler Arrange(
        bool authenticated = true,
        int holdFromCall = int.MaxValue,
        IEnumerable<HttpResponseMessage>? responses = null,
        int timeoutOnCall = int.MaxValue)
    {
        var handler = new ScriptedHandler(responses ?? [], holdFromCall, timeoutOnCall);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var auth = new SessionStub(authenticated);
        var scope = new AnalysisScopeService();
        scope.Update(ScopeA);

        Services.AddLogging();
        Services.AddSingleton<IApiAuthService>(auth);
        // The page registers its criteria drawer with the command bar, which is how every
        // other filtered page in the studio exposes its filters. Without the service the
        // page cannot be constructed at all.
        Services.AddSingleton<CommandBarService>();
        Services.AddSingleton(http);
        Services.AddSingleton(new StatsApiClient(http, new ApiSettings { BaseUrl = "http://test/" }, auth));
        // The scope editor in the filter drawer builds its chip lists from the match
        // catalogue, which the page fetches lazily on the first drawer open. Registered
        // here so the page can be constructed; a test that never opens the drawer never
        // calls it, and the mock handler is what answers if one does.
        Services.AddSingleton(new MatchesApiClient(http, new ApiSettings { BaseUrl = "http://test/" }, auth));
        Services.AddSingleton(scope);
        Services.AddSingleton(provider => new RecruitmentModelService(
            provider.GetRequiredService<StatsApiClient>(),
            provider.GetRequiredService<AnalysisScopeService>()));

        return handler;
    }

    /// <summary>One raw load: ① the players list, ② the compare payload for those ids.</summary>
    private static IEnumerable<HttpResponseMessage> Load(IReadOnlyList<PlayerGlobalStatsDto> players) =>
    [
        ApiTestHelpers.JsonOkList(players),
        ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(players.Select(player => player.PlayerId).ToArray()))
    ];

    /// <summary>
    /// Field players that clear every Per60/Large gate — 420 min over 10 timed matches of
    /// 10 played — spread over three groups so a cohort of 60 segments cleanly.
    /// </summary>
    private static List<PlayerGlobalStatsDto> Eligible(int count, int firstId = 1) =>
        Enumerable.Range(firstId, count).Select(id => Field(id, group: id % 3)).ToList();

    /// <summary>
    /// Field players who played but were never timed: /60 rejects every one of them on
    /// minutes, /match accepts every one of them on matches played, and the scope's
    /// coverage is a measured 0 (0 timed matches over <c>10 × count</c> played).
    /// </summary>
    private static List<PlayerGlobalStatsDto> UntimedButPlayed(int count) =>
        Enumerable.Range(1, count)
            .Select(id =>
            {
                PlayerGlobalStatsDto player = Field(id, group: id % 3);
                player.MatchesWithPlayingTime = 0;
                player.PlayingTimeMinutes = 0.0;
                return player;
            })
            .ToList();

    /// <summary>
    /// Eligible field players with one and the same feature vector, so K-Means collapses
    /// to a single cluster and every k of the sweep is rejected.
    /// </summary>
    private static List<PlayerGlobalStatsDto> Identical(int count) =>
        Enumerable.Range(1, count)
            .Select(id =>
            {
                PlayerGlobalStatsDto player = Field(id, group: 0);
                player.GoalCount = 10;
                player.PenaltyGoalCount = 4;
                player.TotalGoals = 14;
                player.AssistCount = 20;
                player.InterceptionCount = 10;
                player.TurnoverCount = 12;
                player.SanctionCount = 3;
                return player;
            })
            .ToList();

    /// <summary>
    /// <see cref="Identical"/> with the last player made an outlier on every feature, so
    /// the cohort holds exactly two distinct points: no k of 3..8 can fill its clusters,
    /// and every one of them is rejected.  Unlike <see cref="Identical"/>, the standardised
    /// vectors are NOT all zero — the outlier moves the mean and gives each feature a
    /// spread — so cosine distances are defined and the similarity search has something to
    /// rank.  That is the difference this fixture exists for.
    /// </summary>
    private static List<PlayerGlobalStatsDto> IdenticalWithOneOutlier(int count)
    {
        List<PlayerGlobalStatsDto> players = Identical(count);

        PlayerGlobalStatsDto outlier = players[^1];
        outlier.GoalCount = 120;
        outlier.PenaltyGoalCount = 40;
        outlier.TotalGoals = 160;
        outlier.AssistCount = 1;
        outlier.InterceptionCount = 90;
        outlier.TurnoverCount = 1;
        outlier.SanctionCount = 0;
        outlier.OpenShotAttempts = 200;
        outlier.ShotAttempts = 240;

        return players;
    }

    private static PlayerGlobalStatsDto Field(int id, int group) => new()
    {
        PlayerId = id,
        FullName = $"Player {id}",
        PositionCode = "ARG",
        PositionName = "Arriere gauche",
        IsGoalkeeper = false,
        MatchesPlayed = 10,
        MatchesWithPlayingTime = 10,
        PlayingTimeMinutes = 420.0,
        GoalCount = 10 + group * 40 + id % 3,
        PenaltyGoalCount = 4 + id % 2,
        TotalGoals = 14 + group * 40 + id % 3 + id % 2,
        AssistCount = 30 - group * 12 + id % 3,
        InterceptionCount = 5 + (2 - group) * 20 + id % 4,
        TurnoverCount = 12 + id % 5,
        SanctionCount = 3 + id % 2,
        OpenShotAttempts = 30 + group * 40,
        ShotAttempts = 40 + group * 40,
        PenaltyAttempts = 8,
        ShotsFaced = 0,
        ShotSuccessRate = 50.0 + group * 5,
        PenaltySuccessRate = 70.0 + group * 3,
        GoalkeeperSaveRate = 0.0
    };

    private sealed class SessionStub : IApiAuthService
    {
        public SessionStub(bool authenticated) =>
            Session = authenticated
                ? new ApiSession(true, "Test", "Analyst", "test-token", null)
                : ApiSession.Anonymous;

        public ApiSession Session { get; }

        public event Action? SessionChanged;

        public Task<ApiSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default) =>
            Task.FromResult(Session);

        public void Logout() => SessionChanged?.Invoke();

        public void ApplyAuthorization(HttpRequestMessage request)
        {
        }
    }

    /// <summary>
    /// Replays queued responses in order and, from <c>holdFromCall</c> on, blocks until
    /// released — which is what leaves a load in flight for the loader states.  A call
    /// past the end of the queue is a 404, so an unexpected request fails the state it
    /// is asserted in instead of hanging.
    /// </summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly int _holdFromCall;
        private readonly int _timeoutOnCall;
        private readonly object _sync = new();
        private int _calls;

        public ScriptedHandler(
            IEnumerable<HttpResponseMessage> responses,
            int holdFromCall,
            int timeoutOnCall = int.MaxValue)
        {
            _responses = new Queue<HttpResponseMessage>(responses);
            _holdFromCall = holdFromCall;
            _timeoutOnCall = timeoutOnCall;
        }

        public int Calls => Volatile.Read(ref _calls);

        public void Release() => _released.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int call = Interlocked.Increment(ref _calls);

            if (call >= _timeoutOnCall)
            {
                // What HttpClient itself throws when its Timeout elapses: a
                // TaskCanceledException wrapping a TimeoutException, raised WITHOUT the
                // caller's token being cancelled. That distinction is the whole point —
                // a load cancelled by its own token is a supersession and must stay
                // silent, while this one is a failure the user has to be told about.
                await Task.Yield();
                throw new TaskCanceledException(
                    "The request was canceled due to the configured HttpClient.Timeout",
                    new TimeoutException());
            }

            if (call >= _holdFromCall)
            {
                await _released.Task.WaitAsync(cancellationToken);
            }

            lock (_sync)
            {
                return _responses.Count > 0
                    ? _responses.Dequeue()
                    : ApiTestHelpers.NotFound();
            }
        }

        protected override void Dispose(bool disposing)
        {
            Release();
            base.Dispose(disposing);
        }
    }
}
