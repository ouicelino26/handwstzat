using System.Diagnostics;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Services;
using HandWStat.Services.Api;
using HandWStat.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace HandWStat.Components.Pages;

public class HomeBase : ComponentBase, IDisposable
{
    [Inject]
    protected StatsDashboardService DashboardService { get; set; } = default!;

    [Inject]
    protected ReferenceDataService ReferenceDataService { get; set; } = default!;

    [Inject]
    protected IApiAuthService AuthService { get; set; } = default!;

    [Inject]
    protected MatchesApiClient MatchesApiClient { get; set; } = default!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [Inject]
    protected AnalysisScopeService ScopeService { get; set; } = default!;

    [Inject]
    protected ILogger<HomeBase> Logger { get; set; } = default!;

    [Inject]
    protected CommandBarService CommandBarService { get; set; } = default!;

    private bool _publishingScope;
    private bool _explicitAllSeasons;
    private readonly SemaphoreSlim _dashboardLoadGate = new(1, 1);
    private readonly SemaphoreSlim _teamOfTheDayLoadGate = new(1, 1);
    private CancellationTokenSource? _dashboardLoadCts;
    private CancellationTokenSource? _rankingLoadCts;
    private CancellationTokenSource? _teamOfTheDayLoadCts;
    private CancellationTokenSource? _playersLoadCts;
    private readonly ScopeDebouncer _scopeDebouncer = new();

    protected DashboardSnapshot? Snapshot { get; set; }

    protected AnalyticsReferenceData ReferenceData { get; set; } = AnalyticsReferenceData.Empty;

    protected IReadOnlyList<MatchListItemDto> CompetitionOptionMatches { get; set; } = [];

    protected IReadOnlyList<MatchListItemDto> TeamOptionMatches { get; set; } = [];

    protected IReadOnlyList<MatchListItemDto> FilterScopeMatches { get; set; } = [];

    protected DashboardFilterState Filters { get; set; } = new();

    protected bool IsBusy { get; set; }

    protected string? ErrorMessage { get; set; }

    protected string? SelectedZoneKey { get; set; }

    protected DateTimeOffset? DashboardGeneratedAt { get; set; }

    protected bool IsTeamOfTheDayLoaded { get; set; }

    protected bool IsTeamOfTheDayLoading { get; set; }

    protected bool IsSpotlightLoading { get; private set; }

    protected IReadOnlyList<RankingMetricOption> RankingMetrics => RankingMetricCatalog.Default;

    protected IReadOnlyList<string> SeasonOptions => MatchFilterCatalog.GetSeasons(FilterScopeMatches);

    protected IReadOnlyList<string> DayOptions => MatchFilterCatalog.GetDays(FilterScopeMatches, Filters.Seasons);

    protected IReadOnlyList<CompetitionDto> AvailableCompetitions => SmartFilterCatalog.GetCompetitions(
        ReferenceData,
        MatchFilterCatalog.ApplyScope(CompetitionOptionMatches, Filters.Seasons, Filters.Days, []).Matches,
        Filters.TeamIds.Count > 0 || Filters.Seasons.Count > 0 || Filters.Days.Count > 0);

    protected IReadOnlyList<TeamDto> AvailableTeams => SmartFilterCatalog.GetTeams(
        ReferenceData,
        MatchFilterCatalog.ApplyScope(TeamOptionMatches, Filters.Seasons, Filters.Days, []).Matches,
        Filters.CompetitionIds.Count > 0 || Filters.Seasons.Count > 0 || Filters.Days.Count > 0);

    // ── Chip options and scope labels ────────────────────────────────────────

    protected IReadOnlyList<ChipOption<int>> CompetitionChips => ScopeChipOptions.FromCompetitions(AvailableCompetitions);

    protected IReadOnlyList<ChipOption<int>> TeamChips => ScopeChipOptions.FromTeams(AvailableTeams);

    protected IReadOnlyList<ChipOption<string>> SeasonChips => ScopeChipOptions.FromStrings(SeasonOptions);

    protected IReadOnlyList<ChipOption<string>> DayChips => ScopeChipOptions.FromStrings(DayOptions);

    private string CompetitionScopeLabel => ScopeChipOptions.Summarize(
        ScopeChipOptions.NamesOf(Filters.CompetitionIds, CompetitionChips), "competitions");

    private string TeamScopeLabel => ScopeChipOptions.Summarize(
        ScopeChipOptions.NamesOf(Filters.TeamIds, TeamChips), "equipes");

    private string SeasonScopeLabel => ScopeChipOptions.Summarize(Filters.Seasons, "saisons");

    private string DayScopeLabel => ScopeChipOptions.Summarize(Filters.Days, "journees");

    protected IReadOnlyList<ScopeSummaryItem> DashboardScopeItems =>
    [
        new("Competition", CompetitionScopeLabel),
        new("Equipe", TeamScopeLabel),
        new("Saison", SeasonScopeLabel),
        new("Journee", DayScopeLabel),
        new("Matchs", Snapshot?.Overview.MatchCount.ToString() ?? FilterScopeMatches.Count.ToString())
    ];

    protected AnalysisScopeDisplayModel DashboardScopeSummary => new(
        ScopeChipOptions.Summarize(
            ScopeChipOptions.NamesOf(Filters.CompetitionIds, CompetitionChips),
            "competitions",
            emptyLabel: "Toutes les competitions"),
        ScopeChipOptions.Summarize(
            ScopeChipOptions.NamesOf(Filters.TeamIds, TeamChips),
            "equipes",
            emptyLabel: "Toutes les equipes"),
        SeasonScopeLabel,
        DayScopeLabel,
        FormatPeriod(Filters.From, Filters.To),
        Snapshot?.Overview.MatchCount ?? FilterScopeMatches.Count,
        DashboardGeneratedAt);

    protected IReadOnlyList<RateDisplayModel> DashboardHeadlineMetrics => Snapshot is null
        ? []
        :
        [
            RateDisplayModel.FromV1(
                "GOALS_PER_MATCH",
                "Cadence offensive",
                HandballKpiHelper.Ratio(Snapshot.Overview.GoalCount, Snapshot.Overview.MatchCount),
                "buts/match",
                "Buts totaux rapportes au nombre de matchs du scope.",
                Snapshot.Overview.GoalCount,
                Snapshot.Overview.MatchCount,
                minimumSample: 1,
                tone: "positive"),
            RateDisplayModel.FromV1(
                "ASSISTED_GOAL_SHARE",
                "Jeu prepare",
                HandballKpiHelper.Percentage(Snapshot.Overview.AssistCount, Snapshot.Overview.GoalCount),
                "%",
                "Part des buts accompagnes d'une passe decisive. Ce n'est pas un taux de possession.",
                Snapshot.Overview.AssistCount,
                Snapshot.Overview.GoalCount,
                minimumSample: 1,
                tone: "good")
        ];

    protected IReadOnlyList<KpiTile> LeagueKpis => Snapshot is null
        ? []
        : BuildLeagueKpis(Snapshot);

    protected IReadOnlyList<KpiTile> SpotlightKpis => Snapshot is null || Snapshot.Spotlight.PlayerId <= 0
        ? []
        : BuildSpotlightKpis(Snapshot.Spotlight);

    protected ZoneStat? CurrentZone =>
        Snapshot?.Spotlight.GoalZones.Concat(Snapshot.Spotlight.TriggerZones)
            .FirstOrDefault(zone => zone.Key == SelectedZoneKey)
        ?? Snapshot?.Spotlight.GoalZones.FirstOrDefault(zone => zone.Attempts > 0)
        ?? Snapshot?.Spotlight.TriggerZones.FirstOrDefault(zone => zone.Attempts > 0)
        ?? Snapshot?.Spotlight.GoalZones.FirstOrDefault()
        ?? Snapshot?.Spotlight.TriggerZones.FirstOrDefault();

    protected override async Task OnInitializedAsync()
    {
        if (!AuthService.Session.IsAuthenticated)
        {
            Navigation.NavigateTo("/");
            return;
        }

        ApplyGlobalScope();
        ScopeService.Changed += HandleGlobalScopeChanged;
        await LoadSnapshotAsync(forceRefresh: true);
    }

    protected async Task RefreshAsync()
    {
        await LoadSnapshotAsync(forceRefresh: true);
    }

    protected async Task ApplyFiltersAsync()
    {
        await LoadSnapshotAsync(forceRefresh: false);
    }

    protected async Task ResetFiltersAsync()
    {
        var spotlightPlayerId = Snapshot?.Spotlight.PlayerId;
        Filters = new DashboardFilterState
        {
            SpotlightPlayerId = spotlightPlayerId
        };
        // Reset means "back to the opening position", including the latest-season default.
        _explicitAllSeasons = false;

        PublishGlobalScope();
        await LoadSnapshotAsync(forceRefresh: true);
    }

    protected async Task OnPlayerChangedAsync(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out var playerId))
        {
            Filters.SpotlightPlayerId = playerId;
            await LoadSnapshotAsync(forceRefresh: false);
        }
    }

    // ── Chip handlers ─────────────────────────────────────────────────────────
    // An empty list means "no constraint", never "no result".

    protected Task OnCompetitionsChangedAsync(IReadOnlyList<int> values)
    {
        Filters.CompetitionIds = [.. values];
        return OnScopeSelectionChangedAsync();
    }

    protected Task OnTeamsChangedAsync(IReadOnlyList<int> values)
    {
        Filters.TeamIds = [.. values];
        return OnScopeSelectionChangedAsync();
    }

    protected Task OnSeasonsChangedAsync(IReadOnlyList<string> values)
    {
        Filters.Seasons = [.. values];
        // Clearing the season chips is a deliberate "all seasons"; remember it so the
        // opening default does not put the latest season back on the next load.
        _explicitAllSeasons = values.Count == 0;
        PruneTimeScope();
        return OnScopeSelectionChangedAsync();
    }

    protected Task OnDaysChangedAsync(IReadOnlyList<string> values)
    {
        Filters.Days = [.. values];
        return OnScopeSelectionChangedAsync();
    }

    /// <summary>
    /// Drops day selections the new season scope no longer offers. Silent on purpose:
    /// keeping a day outside the chosen seasons would return nothing the reader asked for.
    ///
    /// Month is not pruned here. The dashboard has no month group, so it neither reads nor
    /// owns that dimension — it passes the shared selection through untouched, and pruning
    /// someone else's dimension against this page's options would quietly drop it.
    /// </summary>
    private void PruneTimeScope()
    {
        Filters.Days = [.. MatchFilterCatalog.PruneToAvailable(Filters.Days, DayOptions)];
    }

    protected Task OnScopeSelectionChangedAsync() =>
        _scopeDebouncer.RunAsync(async token =>
        {
            PublishGlobalScope();
            await LoadSnapshotAsync(forceRefresh: false, token);
        });

    public void Dispose()
    {
        ScopeService.Changed -= HandleGlobalScopeChanged;
        CancelAndDispose(ref _dashboardLoadCts);
        CancelAndDispose(ref _rankingLoadCts);
        CancelAndDispose(ref _teamOfTheDayLoadCts);
        CancelAndDispose(ref _playersLoadCts);
        _scopeDebouncer.Dispose();
        CommandBarService.Clear();
    }

    /// <summary>Called at the beginning of each dashboard reload, before clearing TeamOfTheDay state.</summary>
    protected virtual void OnDashboardRefreshing() { }

    /// <summary>Called once after each successful dashboard load.</summary>
    protected virtual void OnDashboardLoaded() { }

    protected string DashboardScopeLabel
    {
        get
        {
            var summary = DashboardScopeSummary;
            var parts = new System.Collections.Generic.List<string>();
            if (!string.Equals(summary.Competition, "Toutes les competitions", StringComparison.OrdinalIgnoreCase))
                parts.Add(summary.Competition);
            if (!string.Equals(summary.Team, "Toutes les equipes", StringComparison.OrdinalIgnoreCase))
                parts.Add(summary.Team);
            if (!string.Equals(summary.Season, "Toutes", StringComparison.OrdinalIgnoreCase))
                parts.Add(summary.Season);
            if (!string.Equals(summary.Day, "Toutes", StringComparison.OrdinalIgnoreCase))
                parts.Add($"J{summary.Day}");
            return parts.Count > 0 ? string.Join(" · ", parts) : "Toutes les données";
        }
    }

    protected CancellationToken BeginRankingLoad()
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _rankingLoadCts, next);
        previous?.Cancel();
        previous?.Dispose();
        return next.Token;
    }

    protected async Task EnsureTeamOfTheDayLoadedAsync()
    {
        if (Snapshot is null || IsTeamOfTheDayLoaded)
        {
            return;
        }

        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _teamOfTheDayLoadCts, next);
        previous?.Cancel();
        previous?.Dispose();
        var acquired = false;

        try
        {
            await _teamOfTheDayLoadGate.WaitAsync(next.Token);
            acquired = true;
            IsTeamOfTheDayLoading = true;
            await InvokeAsync(StateHasChanged);

            var teamOfTheDay = await DashboardService.LoadTeamOfTheDayAsync(Filters, next.Token);
            next.Token.ThrowIfCancellationRequested();
            Snapshot = Snapshot with { TeamOfTheDay = teamOfTheDay };
            IsTeamOfTheDayLoaded = true;
        }
        catch (OperationCanceledException) when (next.IsCancellationRequested)
        {
            // A newer scope or navigation superseded this secondary load.
        }
        finally
        {
            if (acquired)
            {
                _teamOfTheDayLoadGate.Release();
            }

            if (ReferenceEquals(Interlocked.CompareExchange(ref _teamOfTheDayLoadCts, null, next), next))
            {
                IsTeamOfTheDayLoading = false;
                await InvokeAsync(StateHasChanged);
            }

            next.Dispose();
        }
    }

    private void HandleGlobalScopeChanged()
    {
        if (_publishingScope)
        {
            return;
        }

        _ = InvokeAsync(async () =>
        {
            ApplyGlobalScope();
            await LoadSnapshotAsync(forceRefresh: false);
        });
    }

    private void ApplyGlobalScope()
    {
        Filters.CompetitionIds = [..ScopeService.Current.CompetitionIds];
        Filters.TeamIds        = [..ScopeService.Current.TeamIds];
        Filters.Seasons        = [..ScopeService.Current.Seasons];
        Filters.Days           = [..ScopeService.Current.Days];
    }

    private void PublishGlobalScope()
    {
        _publishingScope = true;
        try
        {
            // Position and month are omitted on purpose: the dashboard has neither group,
            // so PublishOwned forwards whatever a page that has them selected.
            // Filters.Months is not a source here — nothing on this page populates it, so
            // owning it would publish empty and wipe the real selection.
            ScopeService.PublishOwned(
                competitions: (
                    Filters.CompetitionIds,
                    [..Filters.CompetitionIds.Select(id =>
                        AvailableCompetitions.FirstOrDefault(c => c.CompetitionId == id)?.CompetitionName ?? "")]),
                teams: (
                    Filters.TeamIds,
                    [..Filters.TeamIds.Select(id =>
                        AvailableTeams.FirstOrDefault(t => t.TeamId == id)?.TeamName ?? "")]),
                seasons: Filters.Seasons,
                days:    Filters.Days);
        }
        finally
        {
            _publishingScope = false;
        }
    }

    protected Task HandleZoneSelectionAsync(string zoneKey)
    {
        SelectedZoneKey = zoneKey;
        return InvokeAsync(StateHasChanged);
    }

    protected string FormatRate(double value)
    {
        return value.ToString("0.#");
    }

    private static IReadOnlyList<KpiTile> BuildLeagueKpis(DashboardSnapshot snapshot)
    {
        var matches = snapshot.Overview.MatchCount;
        var goals = snapshot.Overview.GoalCount;

        return
        [
            new KpiTile(
                "Buts / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(goals, matches)),
                "Moyenne global de but par rencontre.",
                "positive",
                HandballKpiHelper.FormatPerMatchContext(goals, matches, "buts")),
            new KpiTile(
                "Buts prepares",
                HandballKpiHelper.FormatPercent(HandballKpiHelper.Share(snapshot.Overview.AssistCount, Math.Max(goals, 1))),
                "Pourcentage de but suivie d'une passe decisive.",
                HandballKpiHelper.FieldSuccessRateTone(HandballKpiHelper.Share(snapshot.Overview.AssistCount, Math.Max(goals, 1))),
                HandballKpiHelper.FormatBase(snapshot.Overview.AssistCount, Math.Max(goals, 1), "buts")),
            new KpiTile(
                "Interceptions / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(snapshot.Overview.InterceptionCount, matches)),
                "Nombre d'interceptions moyenne par rencontre.",
                "neutral",
                HandballKpiHelper.FormatPerMatchContext(snapshot.Overview.InterceptionCount, matches, "interceptions")),
            new KpiTile(
                "Arrets / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(snapshot.Overview.SaveCount, matches)),
                "Nombre d'arrêt moyen par match.",
                HandballKpiHelper.GoalkeeperStopsPerMatchTone(HandballKpiHelper.PerMatch(snapshot.Overview.SaveCount, matches)),
                HandballKpiHelper.FormatPerMatchContext(snapshot.Overview.SaveCount, matches, "arrets")),
            new KpiTile(
                "Pertes / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(snapshot.Overview.TurnoverCount, matches)),
                "Moyenne de pertes de balle par rencontre.",
                "warning",
                HandballKpiHelper.FormatPerMatchContext(snapshot.Overview.TurnoverCount, matches, "pertes")),
            new KpiTile(
                "Sanctions / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(snapshot.Overview.SanctionCount, matches)),
                "Nombre moyen de sanctions par rencontre.",
                "warning",
                HandballKpiHelper.FormatPerMatchContext(snapshot.Overview.SanctionCount, matches, "sanctions"))
        ];
    }

    private static IReadOnlyList<KpiTile> BuildSpotlightKpis(PlayerSpotlight spotlight)
    {
        var matches = spotlight.MatchesPlayed;
        var directContributions = spotlight.TotalGoals + spotlight.Assists;
        var sanctions = HandballKpiHelper.TotalSanctions(spotlight.Sanctions);
        var defensiveValue = spotlight.IsGoalkeeper
            ? HandballKpiHelper.GoalkeeperStops(spotlight.Goalkeeper)
            : HandballKpiHelper.DefensiveImpact(spotlight.Defense);
        var shotAttempts = spotlight.ShotAttempts;
        var shotWaste = spotlight.ShotWaste;
        var technicalLosses = spotlight.TechnicalLosses;
        var overallShotRate = spotlight.OverallShotSuccessRate;
        var penaltyStopRate = spotlight.PenaltyStopRate;
        var goalkeeperConcededGoals = spotlight.GoalkeeperConcededGoals;

        return
        [
            new KpiTile(
                "Actions directes / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(directContributions, matches)),
                "Buts et passes decisives rapportes au volume de matchs.",
                HandballKpiHelper.DirectActionsTone(HandballKpiHelper.PerMatch(directContributions, matches), spotlight.IsGoalkeeper),
                HandballKpiHelper.FormatPerMatchContext(directContributions, matches, "actions")),
            new KpiTile(
                "Ballons valorises",
                HandballKpiHelper.FormatPercent(HandballKpiHelper.SuccessVsWasteShare(spotlight.Assists, spotlight.Turnovers)),
                "Part des actions de balle qui finissent positivement.",
                HandballKpiHelper.BallRetentionTone(HandballKpiHelper.SuccessVsWasteShare(spotlight.Assists, spotlight.Turnovers), spotlight.IsGoalkeeper),
                $"{spotlight.Assists} passes pour {spotlight.Turnovers} pertes"),
            new KpiTile(
                spotlight.IsGoalkeeper ? "Arrets / match" : "Impact def. / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(defensiveValue, matches)),
                spotlight.IsGoalkeeper
                    ? "Arrets classiques et penalties arretes."
                    : "Interceptions, contres, neutralisations et passages forces.",
                HandballKpiHelper.DefensiveImpactTone(HandballKpiHelper.PerMatch(defensiveValue, matches), spotlight.IsGoalkeeper),
                HandballKpiHelper.FormatPerMatchContext(defensiveValue, matches, spotlight.IsGoalkeeper ? "arrets" : "actions def.")),
            new KpiTile(
                spotlight.IsGoalkeeper ? "Taux d'arret" : "Taux de tir ouvert",
                HandballKpiHelper.FormatPercent(spotlight.IsGoalkeeper ? spotlight.Goalkeeper.TauxArret : spotlight.ShootingRate),
                spotlight.IsGoalkeeper ? "Efficacite gardienne sur les tirs subis." : "Qualite de finition sur les tirs ouverts, hors 7m.",
                spotlight.IsGoalkeeper
                    ? HandballKpiHelper.GoalkeeperSaveRateTone(spotlight.Goalkeeper.TauxArret)
                    : HandballKpiHelper.FieldSuccessRateTone(spotlight.ShootingRate),
                spotlight.IsGoalkeeper
                    ? HandballKpiHelper.FormatBase(
                        HandballKpiHelper.GoalkeeperStops(spotlight.Goalkeeper),
                        Math.Max(spotlight.Goalkeeper.TirsSubis, 1),
                        "tirs arretes")
                    : HandballKpiHelper.FormatBase(
                        spotlight.Offense.Buts,
                        Math.Max(spotlight.Offense.Buts + spotlight.Offense.TirsRates, 1),
                        "tirs ouverts")),
            new KpiTile(
                spotlight.IsGoalkeeper ? "Stop 7m %" : "Conversion globale",
                HandballKpiHelper.FormatPercent(spotlight.IsGoalkeeper ? penaltyStopRate : overallShotRate),
                spotlight.IsGoalkeeper ? "Arrets sur penalties." : "Buts rapportes a tous les tirs engages.",
                spotlight.IsGoalkeeper
                    ? HandballKpiHelper.GoalkeeperPenaltyStopRateTone(penaltyStopRate)
                    : HandballKpiHelper.FieldSuccessRateTone(overallShotRate),
                spotlight.IsGoalkeeper
                    ? HandballKpiHelper.FormatBase(
                        spotlight.Goalkeeper.ArretsPenalty,
                        Math.Max(spotlight.Goalkeeper.ArretsPenalty + spotlight.Goalkeeper.ButsPenalty, 1),
                        "penalties arretes")
                    : HandballKpiHelper.FormatBase(
                        spotlight.TotalGoals,
                        Math.Max(shotAttempts, 1),
                        "tirs engages")),
            new KpiTile(
                spotlight.IsGoalkeeper ? "Tirs subis / match" : "Tirs engages / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(
                    spotlight.IsGoalkeeper ? spotlight.Goalkeeper.TirsSubis : shotAttempts,
                    matches)),
                spotlight.IsGoalkeeper ? "Volume de tirs affrontes rapporte aux matchs." : "Buts, tirs rates, tirs contres et penalties engages.",
                "warning",
                HandballKpiHelper.FormatPerMatchContext(
                    spotlight.IsGoalkeeper ? spotlight.Goalkeeper.TirsSubis : shotAttempts,
                    matches,
                    spotlight.IsGoalkeeper ? "tirs subis" : "tirs engages")),
            new KpiTile(
                spotlight.IsGoalkeeper ? "Buts pris / match" : "Dechet tir / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(
                    spotlight.IsGoalkeeper ? goalkeeperConcededGoals : shotWaste,
                    matches)),
                spotlight.IsGoalkeeper ? "Volume de buts encaisses rapporte aux matchs." : "Tirs rates, tirs contres et penalties manques.",
                spotlight.IsGoalkeeper
                    ? HandballKpiHelper.GoalkeeperConcededGoalsTone(HandballKpiHelper.PerMatch(goalkeeperConcededGoals, matches))
                    : HandballKpiHelper.FieldWasteTone(HandballKpiHelper.PerMatch(shotWaste, matches)),
                HandballKpiHelper.FormatPerMatchContext(
                    spotlight.IsGoalkeeper ? goalkeeperConcededGoals : shotWaste,
                    matches,
                    spotlight.IsGoalkeeper ? "buts encaisses" : "dechets tir")),
            new KpiTile(
                "Pertes techniques / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(technicalLosses, matches)),
                "Mauvaises passes, pertes de balle, fautes techniques et passages en force.",
                spotlight.IsGoalkeeper
                    ? HandballKpiHelper.KeeperWasteTone(HandballKpiHelper.PerMatch(technicalLosses, matches))
                    : HandballKpiHelper.FieldWasteTone(HandballKpiHelper.PerMatch(technicalLosses, matches)),
                HandballKpiHelper.FormatPerMatchContext(technicalLosses, matches, "pertes techniques")),
            new KpiTile(
                "Sanctions / match",
                HandballKpiHelper.FormatNumber(HandballKpiHelper.PerMatch(sanctions, matches)),
                "Charge disciplinaire individuelle.",
                HandballKpiHelper.SanctionsTone(HandballKpiHelper.PerMatch(sanctions, matches), spotlight.IsGoalkeeper),
                HandballKpiHelper.FormatPerMatchContext(sanctions, matches, "sanctions"))
        ];
    }

    private async Task LoadSnapshotAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        if (!AuthService.Session.IsAuthenticated)
        {
            Navigation.NavigateTo("/");
            return;
        }

        // Linked so a debounced scope wave that gets superseded cancels this load too,
        // not only the delay that was still pending in front of it.
        var next = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = Interlocked.Exchange(ref _dashboardLoadCts, next);
        previous?.Cancel();
        previous?.Dispose();
        CancelAndDispose(ref _teamOfTheDayLoadCts);
        CancelAndDispose(ref _playersLoadCts);
        IsTeamOfTheDayLoaded = false;
        IsSpotlightLoading = false;
        OnDashboardRefreshing();
        var loadStartedAt = DateTimeOffset.UtcNow;
        var timestamp = Stopwatch.GetTimestamp();
        var acquired = false;
        var loadCancelled = false;
        DashboardSnapshot? coreSnapshotForBg = null;

        try
        {
            await _dashboardLoadGate.WaitAsync(next.Token);
            acquired = true;
            await BusyUiHelper.EnterAsync(() => IsBusy = true, () => InvokeAsync(StateHasChanged));
            ErrorMessage = null;

            ReferenceData = await ReferenceDataService.GetReferenceDataAsync(forceRefresh, next.Token);
            await LoadFilterScopesAsync(next.Token);

            var competitionsPruned = Filters.CompetitionIds
                .Where(id => AvailableCompetitions.Any(item => item.CompetitionId == id))
                .ToList();
            var teamsPruned = Filters.TeamIds
                .Where(id => AvailableTeams.Any(item => item.TeamId == id))
                .ToList();

            if (competitionsPruned.Count != Filters.CompetitionIds.Count
                || teamsPruned.Count != Filters.TeamIds.Count)
            {
                Filters.CompetitionIds = competitionsPruned;
                Filters.TeamIds = teamsPruned;
                await LoadFilterScopesAsync(next.Token);
            }

            Filters.Seasons = [.. MatchFilterCatalog.PruneToAvailable(Filters.Seasons, SeasonOptions)];

            // The dashboard opens on the most recent season rather than on everything:
            // its headline rates only read as "current form" against one season. But once
            // the reader clears the season chips, empty means the full scope and stays
            // empty — the default is an opening position, not a floor.
            if (Filters.Seasons.Count == 0 && !_explicitAllSeasons && SeasonOptions.Count > 0)
            {
                Filters.Seasons = [SeasonOptions[0]];
            }

            PruneTimeScope();

            Snapshot = await DashboardService.LoadCoreAsync(Filters, next.Token);
            next.Token.ThrowIfCancellationRequested();
            DashboardGeneratedAt = DateTimeOffset.UtcNow;
            IsSpotlightLoading = true;
            coreSnapshotForBg = Snapshot;
            OnDashboardLoaded();

#if DEBUG
            Logger.LogInformation(
                "Dashboard (core) charge en {ElapsedMilliseconds} ms pour {MatchCount} matchs.",
                Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds,
                Snapshot.Overview.MatchCount);
#endif
        }
        catch (OperationCanceledException) when (next.IsCancellationRequested)
        {
            loadCancelled = true;
        }
        catch (ApiRequestException ex)
        {
            if (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                AuthService.Logout();
                Navigation.NavigateTo("/");
                return;
            }
            ErrorMessage = string.IsNullOrWhiteSpace(ex.CorrelationId)
                ? ex.UserMessage
                : $"{ex.UserMessage} Reference : {ex.CorrelationId}.";
            Snapshot = null;
            Logger.LogWarning(
                "Dashboard API error {TechnicalCode}, status {StatusCode}, correlation {CorrelationId}.",
                ex.TechnicalCode,
                ex.StatusCode,
                ex.CorrelationId);
        }
        catch (Exception ex)
        {
            ErrorMessage = "Le tableau de bord ne peut pas etre charge pour le moment.";
            Snapshot = null;
            Logger.LogError(ex, "Unexpected dashboard loading failure.");
        }
        finally
        {
            if (acquired)
            {
                _dashboardLoadGate.Release();
            }

            if (ReferenceEquals(Interlocked.CompareExchange(ref _dashboardLoadCts, null, next), next))
            {
                await BusyUiHelper.ExitAsync(() => IsBusy = false, () => InvokeAsync(StateHasChanged), loadStartedAt);
            }

            next.Dispose();
        }

        if (coreSnapshotForBg is not null && !loadCancelled)
        {
            var playersCts = new CancellationTokenSource();
            _playersLoadCts = playersCts;
            _ = LoadPlayersAndSpotlightInBackgroundAsync(Filters, coreSnapshotForBg, playersCts);
        }
    }

    private async Task LoadPlayersAndSpotlightInBackgroundAsync(
        DashboardFilterState filters,
        DashboardSnapshot coreSnapshot,
        CancellationTokenSource cts)
    {
        DashboardSnapshot? full = null;
        try
        {
            full = await DashboardService.LoadPlayersAndSpotlightAsync(filters, coreSnapshot, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (ApiRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            await InvokeAsync(() => { AuthService.Logout(); Navigation.NavigateTo("/"); });
            return;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Background players/spotlight load failed.");
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _playersLoadCts, null, cts), cts))
            {
                await InvokeAsync(() =>
                {
                    IsSpotlightLoading = false;
                    if (full is not null)
                    {
                        Snapshot = full;
                        Filters.SpotlightPlayerId = full.Spotlight.PlayerId > 0 ? full.Spotlight.PlayerId : null;
                        SelectedZoneKey = ResolveActiveZoneKey();
                    }
                    StateHasChanged();
                });
            }

            cts.Dispose();
        }
    }

    private async Task LoadFilterScopesAsync(CancellationToken cancellationToken)
    {
        // The whole match set is fetched once and narrowed here on purpose, not because
        // the endpoint cannot do it: api/Matches accepts competitionIds, teamIds, seasons
        // and days as CSV. The competition and team cascades have to offer values outside
        // the current selection, which a server-narrowed list could not contain.
        var allMatches = await MatchesApiClient.GetAllMatchesAsync(
            from: Filters.From,
            to: Filters.To,
            year: Filters.Year,
            cancellationToken: cancellationToken);

        CompetitionOptionMatches = MatchFilterCatalog.FilterByTeams(allMatches, Filters.TeamIds);
        TeamOptionMatches = MatchFilterCatalog.FilterByCompetitions(allMatches, Filters.CompetitionIds);
        FilterScopeMatches = MatchFilterCatalog.FilterByTeams(TeamOptionMatches, Filters.TeamIds);
    }

    private static string FormatPeriod(DateTime? from, DateTime? to)
    {
        return (from, to) switch
        {
            ({ } start, { } end) => $"Du {start:dd/MM/yyyy} au {end:dd/MM/yyyy}",
            ({ } start, null) => $"Depuis le {start:dd/MM/yyyy}",
            (null, { } end) => $"Jusqu'au {end:dd/MM/yyyy}",
            _ => "Toutes les dates"
        };
    }

    private static void CancelAndDispose(ref CancellationTokenSource? source)
    {
        var current = Interlocked.Exchange(ref source, null);
        current?.Cancel();
        current?.Dispose();
    }

    private string? ResolveActiveZoneKey()
    {
        if (Snapshot is null)
        {
            return null;
        }

        if (Snapshot.Spotlight.PlayerId <= 0)
        {
            return null;
        }

        var allZones = Snapshot.Spotlight.GoalZones
            .Concat(Snapshot.Spotlight.TriggerZones)
            .Select(zone => zone.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(SelectedZoneKey) && allZones.Contains(SelectedZoneKey))
        {
            return SelectedZoneKey;
        }

        return Snapshot.Spotlight.GoalZones.FirstOrDefault(zone => zone.Attempts > 0)?.Key
            ?? Snapshot.Spotlight.TriggerZones.FirstOrDefault(zone => zone.Attempts > 0)?.Key
            ?? Snapshot.Spotlight.GoalZones.FirstOrDefault()?.Key
            ?? Snapshot.Spotlight.TriggerZones.FirstOrDefault()?.Key;
    }
}
