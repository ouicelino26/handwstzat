using System.Collections.ObjectModel;
using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services;
using HandWStat.Services.Api;
using HandWStat.Services.Recruitment;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace HandWStat.Components.Pages;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentBase — shared state for the three recruitment sub-tabs.
//
// This is the shell only: it owns the cohort switches, the loading/empty/error
// states and the sub-tab selection.  The bodies of Profils and Similarite are
// RecruitmentClusterMap/RecruitmentClusterCard and RecruitmentSimilarityPanel;
// Recherche is Task 13.  All of them are components under Components/Shared that
// inherit nothing from here and inject no service, and that the page feeds from
// the protected members below.  Those members are therefore a contract — one
// load, owned by this page, read by every sub-tab through its parameters.
//
// Cost model, inherited from RecruitmentModelService's three cache levels:
//   - population / mode / preset → one GetModelAsync call which, once the scope
//     has been loaded, is served from the raw rows already cached for it and so
//     issues no HTTP request;
//   - team → neither a request nor a retrain, because the service keys its
//     caches on competition + season + day only.  HandleScopeChanged compares
//     those three fields itself and skips the reload when only the team moved.
// A load starts in OnInitializedAsync, in the three setters, in RetryAsync, on a
// cohort-key scope change, and in OnParametersSetAsync in the single case where a
// load that was skipped for the lack of a session can finally run.  No other
// render path starts one, so a re-render costs nothing.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>The three views of §7.7. The body of <see cref="Search"/> is Task 13.</summary>
public enum RecruitmentTab
{
    Profiles,
    Similarity,
    Search
}

/// <summary>
/// Why the current load started.  It selects the wording of the loader: the brief
/// asks for a distinct reading for the first load and for a reload that follows a
/// change, and a cohort-switch recompute is neither of the two.
/// </summary>
public enum RecruitmentLoadReason
{
    FirstLoad,
    ScopeChange,
    CohortSwitch
}

/// <summary>
/// The state the page shell renders.  The eight members other than
/// <see cref="Ready"/> are the eight states the brief requires, one each.
/// </summary>
public enum RecruitmentPageState
{
    /// <summary>No session: the page shows <c>AccessRequiredCard</c> and loads nothing.</summary>
    Unauthenticated,

    /// <summary>First load of the page, with no cohort to show yet.</summary>
    InitialLoad,

    /// <summary>
    /// A load triggered by a scope change or a cohort switch, as opposed to the first
    /// load of the page. <see cref="RecruitmentBase.LoadReason"/> says which.
    /// </summary>
    Reloading,

    /// <summary>The API refused or the scope kept moving (<c>RECRUITMENT_SCOPE_UNSTABLE</c>).</summary>
    ApiError,

    /// <summary>The scope returned no player at all for this population.</summary>
    NoData,

    /// <summary>
    /// Mode /60 leaves fewer eligible players than the clustering floor while /match
    /// would clear it, so the shortfall comes from the playing-time gates and not from
    /// the scope.  Coverage measured on the production data is 99.5 % for 2024-2025 but
    /// 4.1 % for 2025-2026, which makes this the ordinary reading of the current season
    /// rather than an edge case.
    /// </summary>
    InsufficientPlayingTime,

    /// <summary>
    /// Fewer eligible players than the clustering floor, with no /match switch to
    /// propose: either /match is already selected, or it would not clear the floor either.
    /// </summary>
    CohortTooSmall,

    /// <summary>
    /// Enough eligible players, but no k in 3..8 survived the silhouette guard.
    /// <c>KSelection.Trace</c> carries the rejection reason for each k.
    /// </summary>
    NoValidClustering,

    /// <summary>A trained model with profiles: the sub-tabs can render.</summary>
    Ready
}

public class RecruitmentBase : ComponentBase, IDisposable
{
    [Inject]
    protected IApiAuthService AuthService { get; set; } = default!;

    [Inject]
    protected RecruitmentModelService RecruitmentService { get; set; } = default!;

    [Inject]
    protected AnalysisScopeService ScopeService { get; set; } = default!;

    [Inject]
    protected ILogger<RecruitmentBase> Logger { get; set; } = default!;

    // ── Shared state (the contract Tasks 11-13 inherit) ───────────────────────

    protected RecruitmentPopulation Population { get; private set; } = RecruitmentPopulation.Field;

    protected NormalizationMode Mode { get; private set; } = NormalizationMode.Per60;

    protected EligibilityPreset Preset { get; private set; } = EligibilityPreset.Large;

    protected RecruitmentTab ActiveTab { get; private set; } = RecruitmentTab.Profiles;

    protected RecruitmentModel? Model { get; private set; }

    protected bool IsBusy { get; private set; }

    protected string? ErrorMessage { get; private set; }

    /// <summary>
    /// Team selected in the global scope.  It never reduces the cohort (§7.1); the
    /// sub-tabs use it only to mark their own players.
    /// </summary>
    protected int? HighlightTeamId { get; private set; }

    /// <summary>
    /// Identity — name, team, position — of every row the cohort was built from, keyed by
    /// <c>PlayerId</c>.  The cohort itself carries ids only, so this is what lets a
    /// sub-tab name a player instead of numbering her.  Empty while nothing is loaded.
    /// </summary>
    protected IReadOnlyDictionary<int, PlayerGlobalStatsDto> PlayerDirectory { get; private set; } =
        ReadOnlyDictionary<int, PlayerGlobalStatsDto>.Empty;

    /// <summary>
    /// Player the Profils tab asked a similarity search for, set by
    /// <see cref="RequestSimilarity"/> together with the jump to the Similarite tab.  It
    /// is the hand-off point for that tab's reference player: the page reads it in
    /// <c>SimilarityReferencePlayerId</c> (Recruitment.razor), which prefers it over the
    /// Similarite tab's own picker until that picker is used again.
    /// </summary>
    protected int? SimilaritySeedPlayerId { get; private set; }

    // ── Shell state ───────────────────────────────────────────────────────────

    protected RecruitmentLoadReason LoadReason { get; private set; } = RecruitmentLoadReason.FirstLoad;

    /// <summary><c>ApiRequestException.TechnicalCode</c> of the failure in <see cref="ErrorMessage"/>.</summary>
    protected string? ErrorTechnicalCode { get; private set; }

    /// <summary>
    /// Eligible count the /match mode would produce, or null when it was not evaluated —
    /// which is the case whenever the current mode is already /match or its own cohort
    /// clears the floor.  Null is "not measured", never "zero eligible".
    /// </summary>
    protected int? AlternateModeEligibleCount { get; private set; }

    /// <summary>Excluded players grouped by the rule that rejected them, most frequent first.</summary>
    protected IReadOnlyList<(string Label, int Count)> ExclusionBreakdown { get; private set; } = [];

    protected static int MinCohortForClustering => RecruitmentModelService.MinCohortForClustering;

    /// <summary>Players of this population inside the scope, or null while nothing is loaded.</summary>
    protected int? PopulationCount =>
        Model is null ? null : Model.Cohort.Eligible.Count + Model.Cohort.Excluded.Count;

    protected int? EligibleCount => Model?.Cohort.Eligible.Count;

    protected int? ExcludedCount => Model?.Cohort.Excluded.Count;

    /// <summary>
    /// Match-weighted playing-time coverage of the scope.  Null means NotApplicable and
    /// must render as "n/a": the contract makes it nullable precisely so that an empty
    /// population cannot be displayed as a measured 0 %.
    /// </summary>
    protected double? TimeCoverage => Model?.Cohort.TimeCoverage;

    protected GoalkeeperSplitDiagnostics? GoalkeeperSplit => RecruitmentService.GoalkeeperSplit;

    /// <summary>
    /// §7.5: when /60 yields fewer eligible players than the clustering floor while /match
    /// would clear it, the UI proposes the switch.  It never performs it — the mode toggle
    /// stays on /60 until the user presses the button.
    /// </summary>
    protected bool IsPerMatchSwitchSuggested =>
        Mode == NormalizationMode.Per60
        && EligibleCount < MinCohortForClustering
        && AlternateModeEligibleCount >= MinCohortForClustering;

    protected RecruitmentPageState PageState
    {
        get
        {
            if (!AuthService.Session.IsAuthenticated)
            {
                return RecruitmentPageState.Unauthenticated;
            }

            if (!string.IsNullOrWhiteSpace(ErrorMessage))
            {
                return RecruitmentPageState.ApiError;
            }

            if (IsBusy)
            {
                return LoadReason == RecruitmentLoadReason.FirstLoad
                    ? RecruitmentPageState.InitialLoad
                    : RecruitmentPageState.Reloading;
            }

            if (Model is null)
            {
                // Backstop, not a reading any load produces: a load publishes a model,
                // publishes an error, leaves the busy flag to the load that superseded
                // it, or — with no session — is deferred and reported as Unauthenticated
                // above until OnParametersSetAsync runs it.  The branch stays because the
                // cohort branches below dereference Model.
                return RecruitmentPageState.InitialLoad;
            }

            if (PopulationCount == 0)
            {
                return RecruitmentPageState.NoData;
            }

            if (EligibleCount < MinCohortForClustering)
            {
                return IsPerMatchSwitchSuggested
                    ? RecruitmentPageState.InsufficientPlayingTime
                    : RecruitmentPageState.CohortTooSmall;
            }

            if (Model.KSelection.K is null)
            {
                return RecruitmentPageState.NoValidClustering;
            }

            return RecruitmentPageState.Ready;
        }
    }

    /// <summary>
    /// Competition, season and day — the three fields the cohort is actually built from.
    /// The team is reported separately because it does not reduce the cohort.
    /// </summary>
    protected string CohortScopeLabel
    {
        get
        {
            AnalysisScopeSnapshot scope = ScopeService.Current;

            string? competition = scope.CompetitionNames.Count > 0
                ? string.Join(", ", scope.CompetitionNames)
                : null;
            if (string.IsNullOrWhiteSpace(competition) && scope.CompetitionIds.Count > 0)
            {
                // The publisher could not resolve the name; showing the id beats showing
                // "Toutes les competitions" while a filter is active.
                competition = scope.CompetitionIds.Count == 1
                    ? $"Competition {scope.CompetitionIds[0]}"
                    : $"{scope.CompetitionIds.Count} compétitions";
            }

            string? season = scope.Seasons.Count > 0 ? string.Join(", ", scope.Seasons) : null;
            string? day    = scope.Days.Count > 0    ? string.Join(", ", scope.Days)    : null;

            // Named here because the cohort is now reduced by it. While the service
            // dropped Months this label was right to omit it; sending the filter without
            // naming it would reduce the cohort behind a label that does not say so.
            // The snapshot carries month KEYS and not labels, so a key is what shows:
            // the catalogue that turns "2026-07" into a month name lives with the match
            // list, which this page does not load on its reading path.
            string? month  = scope.Months.Count > 0  ? string.Join(", ", scope.Months)  : null;

            string[] parts = new[] { competition, season, day, month }
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Select(part => part!)
                .ToArray();

            return parts.Length == 0 ? "Toutes les donnees" : string.Join(" / ", parts);
        }
    }

    protected string? HighlightTeamName =>
        ScopeService.Current.TeamNames.Count switch
        {
            0 => null,
            1 => ScopeService.Current.TeamNames[0],
            _ => string.Join(", ", ScopeService.Current.TeamNames),
        };

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    private CancellationTokenSource? _loadCts;
    private (string CompetitionIds, string Seasons, string Days, string Months) _cohortScopeKey;

    /// <summary>
    /// A load that was asked for while there was no session, so it could not run.
    /// <see cref="OnParametersSetAsync"/> runs it once a session exists.
    /// </summary>
    private bool _loadDeferredUntilSession;

    protected override async Task OnInitializedAsync()
    {
        AnalysisScopeSnapshot scope = ScopeService.Current;
        HighlightTeamId = scope.TeamIds.Count == 1 ? scope.TeamIds[0] : null;
        _cohortScopeKey = CohortScopeKeyOf(scope);
        ScopeService.Changed += HandleScopeChanged;

        await LoadModelAsync(RecruitmentLoadReason.FirstLoad);
    }

    protected override async Task OnParametersSetAsync()
    {
        // A session can appear without this page being re-created: MainLayout re-renders
        // the routed page on IApiAuthService.SessionChanged instead of navigating
        // (MainLayout.razor:315-321).  The load skipped for want of a session is resumed
        // here, so the page cannot sit on a state with no cohort and no load in flight.
        // It is a first load either way — the skipped one left no cohort on screen for a
        // reload wording to refer to.
        if (_loadDeferredUntilSession && AuthService.Session.IsAuthenticated)
        {
            await LoadModelAsync(RecruitmentLoadReason.FirstLoad);
        }
    }

    public void Dispose()
    {
        ScopeService.Changed -= HandleScopeChanged;
        Interlocked.Exchange(ref _loadCts, null)?.Cancel();
    }

    // ── User actions ──────────────────────────────────────────────────────────

    protected Task SetPopulationAsync(RecruitmentPopulation population)
    {
        if (population == Population)
        {
            return Task.CompletedTask;
        }

        Population = population;
        return LoadModelAsync(RecruitmentLoadReason.CohortSwitch);
    }

    protected Task SetModeAsync(NormalizationMode mode)
    {
        if (mode == Mode)
        {
            return Task.CompletedTask;
        }

        Mode = mode;
        return LoadModelAsync(RecruitmentLoadReason.CohortSwitch);
    }

    protected Task SetPresetAsync(EligibilityPreset preset)
    {
        if (preset == Preset)
        {
            return Task.CompletedTask;
        }

        Preset = preset;
        return LoadModelAsync(RecruitmentLoadReason.CohortSwitch);
    }

    protected void SetActiveTab(RecruitmentTab tab) => ActiveTab = tab;

    /// <summary>
    /// The cross-tab jump offered by the Profils tab: remember the player and select the
    /// Similarite tab.  The sub-tabs raise an EventCallback for this instead of
    /// navigating, because the active tab belongs to this page.
    /// </summary>
    protected void RequestSimilarity(int playerId)
    {
        SimilaritySeedPlayerId = playerId;
        SetActiveTab(RecruitmentTab.Similarity);
    }

    /// <summary>
    /// Retry after an API failure.  It replays the stored <see cref="LoadReason"/>, so a
    /// failure that happened during a scope-change reload retries as a scope-change reload
    /// and shows that loader's copy, not the first-load one.
    /// </summary>
    protected Task RetryAsync() => LoadModelAsync(LoadReason);

    // ── Loading ───────────────────────────────────────────────────────────────

    private async Task LoadModelAsync(RecruitmentLoadReason reason)
    {
        if (!AuthService.Session.IsAuthenticated)
        {
            // Nothing to load without a session, and PageState renders AccessRequiredCard
            // for as long as there is none.  The load is remembered so that it runs when a
            // session appears, instead of leaving this page with no cohort and no load in
            // flight — a loader with no way out.
            _loadDeferredUntilSession = true;
            ClearCohort();
            return;
        }

        _loadDeferredUntilSession = false;

        var cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        Interlocked.Exchange(ref _loadCts, cts)?.Cancel();

        bool IsCurrent() => ReferenceEquals(Volatile.Read(ref _loadCts), cts);

        DateTimeOffset loadStartedAt = DateTimeOffset.UtcNow;
        LoadReason = reason;
        ErrorMessage = null;
        ErrorTechnicalCode = null;
        await BusyUiHelper.EnterAsync(() => IsBusy = true, () => InvokeAsync(StateHasChanged));

        try
        {
            RecruitmentModel model =
                await RecruitmentService.GetModelAsync(Population, Mode, Preset, token);
            int? alternate = await ResolveAlternateEligibleCountAsync(model, token);

            // The rows the model was just built from, for the names and teams the cohort
            // does not carry.  GetModelAsync has already published them in the service's
            // raw-rows cache for this scope, so this reads that cache and issues no
            // request; only a scope change landing between the two calls could make it
            // fetch, and the result of such a load is discarded by the check below.
            // Keep it here, right behind GetModelAsync, and keep it the module's only
            // caller: that adjacency is the whole reason it is cache-served, and the same
            // line moved to a UI toggle would make a no-network interaction fetch again
            // and silently undo Task 9's one-load-per-scope guarantee.
            IReadOnlyList<RecruitmentSourceRow> rows = await RecruitmentService.GetRawAsync(token);

            if (!IsCurrent())
            {
                return;
            }

            Model = model;
            AlternateModeEligibleCount = alternate;
            ExclusionBreakdown = SummariseExclusions(model.Cohort.Excluded);
            PlayerDirectory = BuildPlayerDirectory(rows);
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed: the load that cancelled this one owns the state.
            // An HTTP timeout does NOT arrive here — ApiClientBase:86 already separates
            // "my token fired" from "the client's own timeout elapsed" and rethrows the
            // latter as ApiRequestException/API_TIMEOUT, which the next catch renders as
            // an error card. Page_HttpTimeout_ShowsAnErrorInsteadOfHangingOnTheLoader
            // pins that, so this really is supersession only.
        }
        catch (ApiRequestException ex)
        {
            if (IsCurrent())
            {
                ClearCohort();
                ErrorMessage = ex.UserMessage;
                ErrorTechnicalCode = ex.TechnicalCode;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(
                ex,
                "Recruitment model load failed for {Population}/{Mode}/{Preset}.",
                Population,
                Mode,
                Preset);

            if (IsCurrent())
            {
                ClearCohort();
                ErrorMessage = ex.Message;
            }
        }
        finally
        {
            // BusyUiHelper holds the busy state for its minimum duration first, so a
            // switch served from RecruitmentModelService's cache — well under a frame —
            // does not flash the loader in and out.  The claim on the busy flag is made
            // after that wait and only by the load that is still the current one: a
            // superseded load, or one that a click started during the wait, keeps its own
            // loader on screen.  Neither the wait nor this helper issues a request.
            await BusyUiHelper.ExitAsync(
                () =>
                {
                    if (Interlocked.CompareExchange(ref _loadCts, null, cts) == cts)
                    {
                        IsBusy = false;
                    }
                },
                () => InvokeAsync(StateHasChanged),
                loadStartedAt);

            cts.Dispose();
        }
    }

    /// <summary>
    /// Eligible count of the /match mode, needed to decide whether the §7.5 suggestion
    /// applies while /60 is displayed.  Asked for only when it can change the answer.
    /// It costs no HTTP request for an unchanged scope: the raw rows are already cached
    /// and both modes are cache keys over those same rows.  It does train the /match
    /// model once per scope, population and preset.
    /// </summary>
    private async Task<int?> ResolveAlternateEligibleCountAsync(
        RecruitmentModel model,
        CancellationToken cancellationToken)
    {
        if (Mode != NormalizationMode.Per60
            || model.Cohort.Eligible.Count >= MinCohortForClustering)
        {
            return null;
        }

        RecruitmentModel alternate = await RecruitmentService.GetModelAsync(
            Population, NormalizationMode.PerMatch, Preset, cancellationToken);

        return alternate.Cohort.Eligible.Count;
    }

    private void ClearCohort()
    {
        Model = null;
        AlternateModeEligibleCount = null;
        ExclusionBreakdown = [];
        PlayerDirectory = ReadOnlyDictionary<int, PlayerGlobalStatsDto>.Empty;
    }

    /// <summary>
    /// Indexes the raw rows by <c>PlayerId</c>.  The service already dropped non-positive
    /// ids and deduplicated, so one entry per row; the last write wins rather than
    /// throwing if that ever stops holding.
    /// </summary>
    private static IReadOnlyDictionary<int, PlayerGlobalStatsDto> BuildPlayerDirectory(
        IReadOnlyList<RecruitmentSourceRow> rows)
    {
        var directory = new Dictionary<int, PlayerGlobalStatsDto>(rows.Count);
        foreach (RecruitmentSourceRow row in rows)
        {
            directory[row.Global.PlayerId] = row.Global;
        }

        return new ReadOnlyDictionary<int, PlayerGlobalStatsDto>(directory);
    }

    // ── Scope ─────────────────────────────────────────────────────────────────

    private void HandleScopeChanged()
    {
        _ = InvokeAsync(async () =>
        {
            AnalysisScopeSnapshot scope = ScopeService.Current;
            HighlightTeamId = scope.TeamIds.Count == 1 ? scope.TeamIds[0] : null;

            var nextKey = CohortScopeKeyOf(scope);
            if (nextKey == _cohortScopeKey)
            {
                // Only the team, or a display name, moved.  RecruitmentModelService keys
                // its three cache levels on competition + season + day, so the cohort and
                // the trained model both still hold: re-render and reload nothing.
                StateHasChanged();
                return;
            }

            _cohortScopeKey = nextKey;
            await LoadModelAsync(RecruitmentLoadReason.ScopeChange);
        });
    }

    /// <summary>
    /// The scope fields the service's cache key is built from, normalised the same way
    /// (<c>RecruitmentModelService.BuildRawKey</c> and <c>NormalizeSelection</c>), so this
    /// page reloads exactly when the service invalidates.
    /// Lists are sorted before joining so that two scopes whose values happen to arrive
    /// in different insertion order compare equal, mirroring BuildRawKey's sort.
    /// </summary>
    private static (string CompetitionIds, string Seasons, string Days, string Months) CohortScopeKeyOf(
        AnalysisScopeSnapshot scope) =>
        (string.Join(",", scope.CompetitionIds.OrderBy(id => id)),
         string.Join(",", scope.Seasons.Select(NormalizeSelection).OfType<string>().OrderBy(s => s, StringComparer.OrdinalIgnoreCase)),
         string.Join(",", scope.Days.Select(NormalizeSelection).OfType<string>().OrderBy(d => d, StringComparer.OrdinalIgnoreCase)),
         // Months joined the key when the service started sending it. Without this line
         // a month change reaches the API but not the page's reload detection, so the
         // cohort silently keeps the previous month's reading.
         string.Join(",", scope.Months.Select(NormalizeSelection).OfType<string>().OrderBy(m => m, StringComparer.OrdinalIgnoreCase)));

    private static string? NormalizeSelection(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ── Exclusion breakdown ───────────────────────────────────────────────────

    private static IReadOnlyList<(string Label, int Count)> SummariseExclusions(
        IReadOnlyList<(int PlayerId, string Reason)> excluded)
    {
        if (excluded.Count == 0)
        {
            return [];
        }

        return excluded
            .GroupBy(entry => RuleOf(entry.Reason), StringComparer.Ordinal)
            .Select(group => (Label: DescribeRule(group.Key), Count: group.Count()))
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Label, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// First token of an <c>EligibilityResult.Reason</c>.  Every reason
    /// <c>RecruitmentFeatureSet.Evaluate</c> produces starts with the name of the rule
    /// that rejected the player, followed by the measured value and the threshold.
    /// </summary>
    private static string RuleOf(string reason)
    {
        int separator = reason.IndexOf(' ');
        return separator <= 0 ? reason : reason[..separator];
    }

    /// <summary>
    /// French label for a rule token.  An unknown token is shown unchanged rather than
    /// dropped: a rule added to the evaluator later must still appear in the breakdown.
    /// </summary>
    private static string DescribeRule(string rule) => rule switch
    {
        "PlayingTimeMinutes" => "Minutes de jeu sous le seuil",
        "MatchesWithPlayingTime" => "Matchs chronometres sous le seuil",
        "AverageMinutesPerMatch" => "Minutes aberrantes, ligne sentinelle",
        "TimeCoverage" => "Couverture temps sous 0,9",
        "MatchesPlayed" => "Matchs joues sous le seuil",
        _ => rule
    };
}
