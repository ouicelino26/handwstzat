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
// states and the sub-tab selection.  The bodies of Profils, Similarite and
// Recherche are Tasks 11, 12 and 13, which inherit this class, so the members
// exposed here are a contract.
//
// Cost model, inherited from RecruitmentModelService's three cache levels:
//   - population / mode / preset → one GetModelAsync call which, once the scope
//     has been loaded, is served from the raw rows already cached for it and so
//     issues no HTTP request;
//   - team → neither a request nor a retrain, because the service keys its
//     caches on competition + season + day only.  HandleScopeChanged compares
//     those three fields itself and skips the reload when only the team moved.
// A load starts in OnInitializedAsync, in the three setters, in RetryAsync and
// on a cohort-key scope change — never on render, so a re-render costs nothing.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>The three views of §7.7. Their bodies are Tasks 11, 12 and 13.</summary>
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

            string? competition = scope.CompetitionName;
            if (string.IsNullOrWhiteSpace(competition) && scope.CompetitionId.HasValue)
            {
                // The publisher could not resolve the name; showing the id beats showing
                // "Toutes les competitions" while a filter is active.
                competition = $"Competition {scope.CompetitionId.Value}";
            }

            string[] parts = new[] { competition, scope.Season, scope.Day }
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Select(part => part!)
                .ToArray();

            return parts.Length == 0 ? "Toutes les donnees" : string.Join(" / ", parts);
        }
    }

    protected string? HighlightTeamName => ScopeService.Current.TeamName;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    private CancellationTokenSource? _loadCts;
    private (int? CompetitionId, string? Season, string? Day) _cohortScopeKey;

    protected override async Task OnInitializedAsync()
    {
        AnalysisScopeSnapshot scope = ScopeService.Current;
        HighlightTeamId = scope.TeamId;
        _cohortScopeKey = CohortScopeKeyOf(scope);
        ScopeService.Changed += HandleScopeChanged;

        await LoadModelAsync(RecruitmentLoadReason.FirstLoad);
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

    /// <summary>Retry after an API failure. Same path as the first load.</summary>
    protected Task RetryAsync() => LoadModelAsync(LoadReason);

    // ── Loading ───────────────────────────────────────────────────────────────

    private async Task LoadModelAsync(RecruitmentLoadReason reason)
    {
        if (!AuthService.Session.IsAuthenticated)
        {
            ClearCohort();
            return;
        }

        var cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        Interlocked.Exchange(ref _loadCts, cts)?.Cancel();

        bool IsCurrent() => ReferenceEquals(Volatile.Read(ref _loadCts), cts);

        LoadReason = reason;
        IsBusy = true;
        ErrorMessage = null;
        ErrorTechnicalCode = null;
        await InvokeAsync(StateHasChanged);

        try
        {
            RecruitmentModel model =
                await RecruitmentService.GetModelAsync(Population, Mode, Preset, token);
            int? alternate = await ResolveAlternateEligibleCountAsync(model, token);

            if (!IsCurrent())
            {
                return;
            }

            Model = model;
            AlternateModeEligibleCount = alternate;
            ExclusionBreakdown = SummariseExclusions(model.Cohort.Excluded);
        }
        catch (OperationCanceledException)
        {
            // Superseded or disposed: the load that cancelled this one owns the state.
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
            // Only the load that is still the current one clears the busy flag; a
            // superseded one would otherwise hide the loader of its successor.
            if (Interlocked.CompareExchange(ref _loadCts, null, cts) == cts)
            {
                IsBusy = false;
                await InvokeAsync(StateHasChanged);
            }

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
    }

    // ── Scope ─────────────────────────────────────────────────────────────────

    private void HandleScopeChanged()
    {
        _ = InvokeAsync(async () =>
        {
            AnalysisScopeSnapshot scope = ScopeService.Current;
            HighlightTeamId = scope.TeamId;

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
    /// </summary>
    private static (int? CompetitionId, string? Season, string? Day) CohortScopeKeyOf(
        AnalysisScopeSnapshot scope) =>
        (scope.CompetitionId, NormalizeSelection(scope.Season), NormalizeSelection(scope.Day));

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
