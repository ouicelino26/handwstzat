using System.Diagnostics.CodeAnalysis;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Api;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentModelService — orchestration, caching and API access for the
// recruitment engine.  All mathematics stays in the pure static classes of this
// folder; this type only decides what to fetch, when to recompute, and what to
// keep.
//
// Two HTTP calls per scope, never more:
//   ① GET  api/Stats/players          → PlayerGlobalStatsDto for the whole scope
//   ② POST api/Stats/compare/players  → Offense / Defense / Sanctions / Goalkeeper
//                                       for every id returned by ①
// The calls are sequential because ② needs the ids from ①.  The pattern follows
// TeamOfTheDayService.cs:104-130 with one deliberate deviation, documented at
// the call site: TeamId is never sent.
//
// Three cache levels, so that a UI toggle costs no network:
//   1. raw rows        key: CompetitionId + Season + Day
//   2. feature vectors key: raw + Population + Mode + Preset   (materialised as
//                           RecruitmentModel.Cohort, so levels 2 and 3 share one
//                           entry, one key and one lifetime)
//   3. trained model   key: identical to level 2
// TeamId is in no key: switching team costs neither a request nor a retrain.
//
// House rules honoured here:
//  - double? with null meaning NotApplicable; 0 is never a stand-in for "no
//    data" (Services/Analytics/AnalyticsCalculationService.cs lines 3-15).  A
//    thematic block missing from ② becomes a null DTO on the row, and every
//    feature reading it returns null rather than 0.
//  - Determinism: rows are ordered by PlayerId before any arithmetic, because
//    StandardScaler accumulates in row order and floating-point addition is not
//    associative.  No dictionary enumeration reaches a result value.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Counts behind the field / goalkeeper split, reported so the UI (and Task 14)
/// can surface a data problem instead of presenting it as a modelling one.
/// </summary>
/// <param name="TotalRows">
/// Rows kept for the current scope, which is what every other count here is measured
/// over.  Rows the API returned and this service discarded are not included: they are
/// counted in <c>DroppedRows</c>, so loaded = <c>TotalRows</c> + <c>DroppedRows</c>.
/// </param>
/// <param name="DroppedRows">
/// Rows ① returned that never reached the analysis: a non-positive <c>PlayerId</c>, or
/// a duplicate of a <c>PlayerId</c> already kept.  One counter for both causes.  They
/// are counted rather than discarded silently, like the disagreements below; a non-zero
/// value means the cohort is smaller than the API's own row count and says why.
/// </param>
/// <param name="GoalkeeperRows">Rows routed to the goalkeeper population.</param>
/// <param name="FieldRows">Rows routed to the field population.</param>
/// <param name="FlaggedWithoutShotsFaced">
/// <c>IsGoalkeeper</c> is set but <c>ShotsFaced</c> is 0 — ordinary for a keeper
/// who faced no shot inside the scope, so not by itself a defect.
/// </param>
/// <param name="ShotsFacedWithoutFlag">
/// <c>ShotsFaced &gt; 0</c> while <c>IsGoalkeeper</c> is false.  The API derives
/// both from the same four goalkeeper event classes, so on
/// <c>api/Stats/players</c> this count is expected to be 0; a non-zero value
/// means the flag is not populated as this service assumes.
/// </param>
/// <param name="GoalkeeperPositionWithoutFlag">
/// Position code or name says goalkeeper while <c>IsGoalkeeper</c> is false —
/// the same warning as above, seen from the position side.
/// </param>
/// <param name="RoutedToGoalkeeperWithoutPosition">
/// Routed to the goalkeeper population although her position says field: a field
/// player credited with one mis-keyed goalkeeper event. The API's own
/// <c>IsGoalkeeper</c> carries the same over-inclusion, so this is not introduced
/// here, but it is the direction in which the split is most likely to be wrong in
/// practice and it is invisible from the other three counts.
/// </param>
public sealed record GoalkeeperSplitDiagnostics(
    int TotalRows,
    int DroppedRows,
    int GoalkeeperRows,
    int FieldRows,
    int FlaggedWithoutShotsFaced,
    int ShotsFacedWithoutFlag,
    int GoalkeeperPositionWithoutFlag,
    int RoutedToGoalkeeperWithoutPosition);

public sealed class RecruitmentModelService : IDisposable
{
    /// <summary>
    /// Minimum eligible cohort size for clustering (§7.5 of the design spec:
    /// "sous 30 éligibles, pas de clustering").  Below it, <c>KSelection.K</c> is
    /// null and <c>Profiles</c> is empty — a legitimate state, not an error.
    /// </summary>
    public const int MinCohortForClustering = 30;

    /// <summary><c>ClusterOfRow</c> value for a row that belongs to no cluster.</summary>
    public const int NoCluster = -1;

    private const int RepresentativesPerProfile = 3;

    /// <summary>
    /// Attempts allowed when the scope keeps changing mid-load.  Each attempt that
    /// finds its result superseded discards it and starts over on the new scope.
    /// </summary>
    private const int MaxAttempts = 3;

    private readonly StatsApiClient _statsApiClient;
    private readonly AnalysisScopeService _scopeService;

    // One gate for raw loading, one per (population, mode, preset) for training.
    // The two levels are never held at the same time: GetRawEntryAsync acquires and
    // releases _rawGate before GetModelAsync takes a model gate, and takes it again on
    // a retry only after that model gate has been released.  Neither gate nests inside
    // the other in either direction, so no lock-ordering cycle can exist.  The
    // model-gate key space is fixed at 8 entries, allocated once, so no gate dictionary
    // grows over a session.
    private readonly SemaphoreSlim _rawGate = new(1, 1);
    private readonly Dictionary<FeatureKey, SemaphoreSlim> _modelGates = [];

    private readonly object _sync = new();
    private readonly Dictionary<ModelKey, RecruitmentModel> _models = [];

    private RawEntry? _raw;
    private RawKey? _knownKey;
    private long _generation;
    private bool _disposed;

    public RecruitmentModelService(StatsApiClient statsApiClient, AnalysisScopeService scopeService)
    {
        _statsApiClient = statsApiClient;
        _scopeService = scopeService;

        foreach (var population in Enum.GetValues<RecruitmentPopulation>())
        {
            foreach (var mode in Enum.GetValues<NormalizationMode>())
            {
                foreach (var preset in Enum.GetValues<EligibilityPreset>())
                {
                    _modelGates[new FeatureKey(population, mode, preset)] = new SemaphoreSlim(1, 1);
                }
            }
        }

        _scopeService.Changed += OnScopeChanged;
    }

    /// <summary>
    /// Split counts for the rows currently cached, or null when nothing is loaded.
    /// </summary>
    public GoalkeeperSplitDiagnostics? GoalkeeperSplit
    {
        get { lock (_sync) { return _raw?.Split; } }
    }

    /// <summary>
    /// Monotone token bumped whenever <c>CompetitionId</c>, <c>Season</c> or
    /// <c>Day</c> changes.  A load that finds the token moved while it was in
    /// flight discards its result instead of caching data for a scope the user
    /// has left.  Internal so tests can observe invalidation directly; the
    /// pattern follows <c>SilhouetteSelector.ChooseBestK</c>.
    /// </summary>
    internal long ScopeGeneration
    {
        get { lock (_sync) { return _generation; } }
    }

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the trained model for one population, serving every cache level it
    /// can.  Changing <paramref name="mode"/> or <paramref name="preset"/>
    /// recomputes features from the cached raw rows without any request;
    /// changing team does neither.
    /// <para>
    /// <c>Profiles</c> is empty and every <c>ClusterOfRow</c> entry is
    /// <see cref="NoCluster"/> when <c>KSelection.K</c> is null, which happens
    /// when the eligible cohort is below <see cref="MinCohortForClustering"/> or
    /// when no k in 3..8 survives the silhouette guard.  <c>Scaled</c> is always
    /// produced, so KNN similarity keeps working.
    /// </para>
    /// </summary>
    /// <exception cref="ApiRequestException">
    /// Propagated from the API client, or raised with code
    /// <c>RECRUITMENT_SCOPE_UNSTABLE</c> when the scope changed during every
    /// attempt.
    /// </exception>
    public async Task<RecruitmentModel> GetModelAsync(
        RecruitmentPopulation population,
        NormalizationMode mode,
        EligibilityPreset preset,
        CancellationToken cancellationToken)
    {
        var featureKey = new FeatureKey(population, mode, preset);
        var gate = _modelGates[featureKey];

        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            RawEntry raw = await GetRawEntryAsync(cancellationToken);
            var key = new ModelKey(raw.Key, featureKey);

            if (TryGetModel(key, out var cached))
            {
                return cached;
            }

            await gate.WaitAsync(cancellationToken);
            try
            {
                // A caller that was queued behind this gate may have published it.
                if (TryGetModel(key, out cached))
                {
                    return cached;
                }

                // Training is CPU-bound — standardisation, one k-means fit per k in
                // 3..8 with 10 restarts each, then the final fit — and measured at
                // 175-206 ms (Release) to 546 ms (Debug) for 800 players, so it must
                // not run on the UI thread (docs/recruitment/BENCHMARKS.md).  No
                // ConfigureAwait here: the continuation is meant to resume on the
                // caller's context, which is what a Blazor component needs.  Build is
                // pure, so the off-thread hop cannot change its result.
                RecruitmentModel model = await Task.Run(
                    () => Build(raw.Rows, population, mode, preset), cancellationToken);

                if (TryPublishModel(key, model, raw.Generation))
                {
                    return model;
                }
            }
            finally
            {
                gate.Release();
            }
        }

        throw ScopeUnstable();
    }

    /// <summary>
    /// Returns the raw rows for the current scope, ordered by <c>PlayerId</c>
    /// ascending, loading them once per scope.  Each row carries the Global block
    /// from ① and the thematic blocks from ②; a block absent from ② is null, which
    /// every feature reads as NotApplicable.
    /// </summary>
    /// <exception cref="ApiRequestException">As <see cref="GetModelAsync"/>.</exception>
    public async Task<IReadOnlyList<RecruitmentSourceRow>> GetRawAsync(CancellationToken cancellationToken)
    {
        RawEntry entry = await GetRawEntryAsync(cancellationToken);
        return entry.Rows;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }

        // The gates are deliberately not disposed, and "completing" this IDisposable
        // later would reintroduce a race.  SemaphoreSlim.Dispose is documented as not
        // thread-safe and not usable concurrently with the instance's other members,
        // while a load in flight holds a gate and releases it in a finally: disposing
        // the gate underneath it turns that Release — or a caller parked in WaitAsync —
        // into ObjectDisposedException, replacing whatever the caller would have
        // returned or thrown.  The only resource Dispose frees is the WaitHandle that
        // AvailableWaitHandle creates on demand, and nothing here reads that property.
        _scopeService.Changed -= OnScopeChanged;
    }

    // ── Scope tracking ────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Changed</c> carries no payload, so the previous key is kept here and
    /// compared against <c>Current</c>.  Only a change to one of the three key
    /// fields invalidates: a team switch or a renamed competition must leave all
    /// three cache levels standing, which is the whole point of the key choice.
    /// </summary>
    private void OnScopeChanged()
    {
        RawKey next = BuildRawKey(_scopeService.Current);

        lock (_sync)
        {
            if (_knownKey is not null && _knownKey == next)
            {
                return;
            }

            _knownKey = next;
            _raw = null;
            _models.Clear();
            _generation++;
        }
    }

    /// <summary>
    /// Reads the scope key and the generation token together under the lock, so an
    /// in-flight change cannot be seen half-applied (new key with the old token,
    /// which would let stale rows be published as current).
    /// </summary>
    private (RawKey Key, long Generation) Observe()
    {
        lock (_sync)
        {
            RawKey key = BuildRawKey(_scopeService.Current);
            _knownKey = key;
            return (key, _generation);
        }
    }

    // CompetitionName and TeamName are deliberately absent: a display name changing
    // while the id does not must invalidate nothing.
    // The lists are sorted before building the key so that two scopes whose values
    // arrive in different insertion order (from two separate publish calls) compare
    // equal: the normaliser on the API side orders them, so the UI publishes in a
    // consistent order, but the key must not silently depend on that.
    private static RawKey BuildRawKey(AnalysisScopeSnapshot scope) =>
        new([.. scope.CompetitionIds.OrderBy(id => id)],
            [.. scope.Seasons.Select(NormalizeSelection).OfType<string>().OrderBy(s => s, StringComparer.OrdinalIgnoreCase)],
            [.. scope.Days.Select(NormalizeSelection).OfType<string>().OrderBy(d => d, StringComparer.OrdinalIgnoreCase)],
            [.. scope.Months.Select(NormalizeSelection).OfType<string>().OrderBy(m => m, StringComparer.OrdinalIgnoreCase)]);

    // null, "" and "   " all mean "no filter", so they must produce one key and not
    // three: a UI reset that writes an empty string would otherwise drop the cache.
    private static string? NormalizeSelection(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ── Raw rows ──────────────────────────────────────────────────────────────

    private async Task<RawEntry> GetRawEntryAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var (key, generation) = Observe();

            if (TryGetRaw(key, out var cached))
            {
                return cached;
            }

            await _rawGate.WaitAsync(cancellationToken);
            try
            {
                // Double-check: a concurrent caller may have completed the same load
                // while this one waited, which is what keeps a double trigger to one load.
                if (TryGetRaw(key, out cached))
                {
                    return cached;
                }

                var (rows, split) = await LoadRawAsync(key, cancellationToken);
                var entry = new RawEntry(key, generation, rows, split);

                if (TryPublishRaw(entry))
                {
                    return entry;
                }
            }
            finally
            {
                _rawGate.Release();
            }
        }

        throw ScopeUnstable();
    }

    private async Task<(IReadOnlyList<RecruitmentSourceRow> Rows, GoalkeeperSplitDiagnostics Split)> LoadRawAsync(
        RawKey key,
        CancellationToken cancellationToken)
    {
        // ① The cohort is league-wide, so TeamId is not sent here either: filtering by
        // team would shrink it to ~15 players at the source.
        var options = new StatsQueryOptionsDto
        {
            CompetitionIds = [.. key.CompetitionIds],
            Seasons = [.. key.Seasons],
            Days = [.. key.Days],
            // Months was the one scope dimension this service dropped: the snapshot
            // carried it and ApiQueryBuilder serialises it (ApiQueryBuilder.cs:150), but
            // it never reached the request, so a month chosen on another page reduced
            // every other page's reading and silently not this one's. It also never
            // entered the cache key, so changing it did not even invalidate the cohort.
            Months = [.. key.Months],
        };

        IReadOnlyList<PlayerGlobalStatsDto> players =
            await _statsApiClient.GetPlayersAsync(options, cancellationToken);

        // Deduplicate on PlayerId keeping the first occurrence in the API's own order,
        // then order by PlayerId: that order is the determinism anchor for everything
        // downstream, because StandardScaler sums column values in row order.
        List<PlayerGlobalStatsDto> ordered = players
            .Where(player => player.PlayerId > 0)
            .GroupBy(player => player.PlayerId)
            .Select(group => group.First())
            .OrderBy(player => player.PlayerId)
            .ToList();

        // What the two steps above threw away.  A silently shorter cohort is a data
        // problem this service is expected to report, not to absorb.
        int dropped = players.Count - ordered.Count;

        if (ordered.Count == 0)
        {
            // ② exists only to enrich the ids from ①; with no ids there is nothing to ask.
            return (Array.Empty<RecruitmentSourceRow>(), Describe(Array.Empty<RecruitmentSourceRow>(), dropped));
        }

        // ② TeamId stays null on purpose.  TeamOfTheDayService.cs:120 passes
        // queryOptions.TeamId here; copying that would silently reduce the cohort from
        // the league to one team's ~15 players — under MinCohortForClustering, so no
        // profiles at all — and nothing anywhere would report that the cohort itself
        // was wrong, only that it was small.  The test
        // RecruitmentModelService_CompareRequest_HasNullTeamIdEvenWhenScopeSelectsTeam
        // exists to stop a future refactor from "fixing" this back.
        var request = new ComparePlayersRequestDto
        {
            PlayerIds = ordered.Select(player => player.PlayerId).ToList(),
            CompetitionIds = [.. key.CompetitionIds],
            TeamId = null,
            Seasons = [.. key.Seasons],
            Days = [.. key.Days],
            // Sent here as well as on ①, and that pairing is the point: ① would return
            // players filtered by month while ② enriched them with thematic data covering
            // every month, so a row's Global block and its offense block would describe
            // two different scopes. Sending Months on one call only is worse than
            // sending it on neither.
            Months = [.. key.Months],
        };

        // A null body means "no thematic data for this scope", not "error": ① already
        // proved the scope has players, and the house contract has a first-class
        // representation for an absent value.  Every row keeps its Global block and
        // reports its thematic features as NotApplicable.  A genuine outage is not
        // swallowed by this choice — 4xx/5xx still throws ApiRequestException from the
        // API client before this line runs.
        ComparePlayersResponseDto compare =
            await _statsApiClient.ComparePlayersAsync(request, cancellationToken)
            ?? new ComparePlayersResponseDto();

        // Join by PlayerId, never by list position: the seven parallel lists are
        // neither guaranteed aligned nor complete, and a missing entry is a legitimate
        // null on the row.
        var offense = IndexById(compare.Offense, dto => dto.PlayerId);
        var defense = IndexById(compare.Defense, dto => dto.PlayerId);
        var sanctions = IndexById(compare.Sanctions, dto => dto.PlayerId);
        var goalkeeper = IndexById(compare.Goalkeeper, dto => dto.PlayerId);

        var rows = new List<RecruitmentSourceRow>(ordered.Count);
        foreach (PlayerGlobalStatsDto global in ordered)
        {
            // compare.Players is ignored: ① is the authoritative Global source, and ②
            // was requested only for the thematic blocks.
            rows.Add(new RecruitmentSourceRow(
                global,
                offense.GetValueOrDefault(global.PlayerId),
                defense.GetValueOrDefault(global.PlayerId),
                sanctions.GetValueOrDefault(global.PlayerId),
                goalkeeper.GetValueOrDefault(global.PlayerId)));
        }

        return (rows.AsReadOnly(), Describe(rows, dropped));
    }

    private static Dictionary<int, T> IndexById<T>(IReadOnlyList<T>? items, Func<T, int> idOf)
    {
        var map = new Dictionary<int, T>(items?.Count ?? 0);
        if (items is null)
        {
            return map;
        }

        foreach (T item in items)
        {
            // First occurrence wins; a duplicate id in the payload must not throw.
            map.TryAdd(idOf(item), item);
        }

        return map;
    }

    private bool TryGetRaw(RawKey key, [NotNullWhen(true)] out RawEntry? entry)
    {
        lock (_sync)
        {
            if (_raw is { } cached && cached.Key == key)
            {
                entry = cached;
                return true;
            }
        }

        entry = null;
        return false;
    }

    // The token is one of two things that keep a superseded response out of the
    // caches; the other is that every entry is keyed by the raw key it was fetched
    // with, so a lookup under a new scope misses regardless. Measured: removing
    // either one alone still leaves GetModelAsync_StaleResponse_IsDiscarded green,
    // and removing both turns it red. The token is therefore the conservative half
    // — it also discards a response for a scope the user left and came back to,
    // which the key check would accept.
    private bool TryPublishRaw(RawEntry entry)
    {
        lock (_sync)
        {
            if (_generation != entry.Generation)
            {
                return false;
            }

            _raw = entry;
            return true;
        }
    }

    private bool TryGetModel(ModelKey key, [NotNullWhen(true)] out RecruitmentModel? model)
    {
        lock (_sync)
        {
            return _models.TryGetValue(key, out model);
        }
    }

    private bool TryPublishModel(ModelKey key, RecruitmentModel model, long generation)
    {
        lock (_sync)
        {
            if (_generation != generation)
            {
                return false;
            }

            _models[key] = model;
            return true;
        }
    }

    private static ApiRequestException ScopeUnstable() => new(
        "Le perimetre d'analyse a change pendant le chargement. Reessayez.",
        "RECRUITMENT_SCOPE_UNSTABLE",
        correlationId: null,
        retryable: true,
        statusCode: null);

    // ── Field / goalkeeper split ──────────────────────────────────────────────

    /// <summary>
    /// True when the row belongs to the goalkeeper population.
    /// <para>
    /// Verified rather than assumed: <c>api/Stats/players</c> does populate
    /// <c>IsGoalkeeper</c> — <c>PlayerStatsService.ToGlobalDto</c> ends with
    /// <c>accumulator.ApplyTo(dto)</c>, which assigns it, and
    /// <c>Services/DemoDataFactory.cs:506</c> sets it too.  On that endpoint the
    /// flag is itself a union: position says goalkeeper, OR at least one of the
    /// four goalkeeper event classes was credited to the player — the same four
    /// that make up <c>ShotsFaced</c>.
    /// </para>
    /// <para>
    /// The union is nevertheless re-derived here from all three signals.  It costs
    /// nothing while the flag behaves, and it is the difference between a graceful
    /// degradation and a silent disaster if some endpoint ever leaves the flag
    /// unpopulated the way <c>SeasonsPlayed</c> is: every keeper would otherwise be
    /// modelled as a field player, where her shooting and defensive counts are near
    /// zero by position rather than by performance, dragging the field cohort's
    /// means with extreme negative z-scores.  That reads as a modelling problem
    /// rather than a data one.  Disagreements between the signals are counted in
    /// <see cref="GoalkeeperSplitDiagnostics"/> instead of being silently resolved.
    /// </para>
    /// </summary>
    private static bool IsGoalkeeperRow(PlayerGlobalStatsDto global) =>
        global.IsGoalkeeper || PositionSaysGoalkeeper(global) || global.ShotsFaced > 0;

    // isGoalkeeper: false isolates the position signal — AnalyticsPositionResolver
    // short-circuits to GK when the flag is true, which would make the two signals
    // impossible to compare.
    private static bool PositionSaysGoalkeeper(PlayerGlobalStatsDto global) =>
        AnalyticsPositionResolver.Resolve(global.PositionCode, global.PositionName, isGoalkeeper: false)
            == AnalyticsPosition.GK;

    private static GoalkeeperSplitDiagnostics Describe(IReadOnlyList<RecruitmentSourceRow> rows, int droppedRows)
    {
        int goalkeepers = 0;
        int flaggedWithoutShots = 0;
        int shotsWithoutFlag = 0;
        int positionWithoutFlag = 0;
        int routedWithoutPosition = 0;

        foreach (RecruitmentSourceRow row in rows)
        {
            PlayerGlobalStatsDto global = row.Global;
            bool positionSaysGk = PositionSaysGoalkeeper(global);

            // The same predicate that routes the row, not a copy of it: a diagnostic
            // that could drift from the routing it describes would be worse than none.
            bool routedToGoalkeeper = IsGoalkeeperRow(global);
            if (routedToGoalkeeper)
            {
                goalkeepers++;
            }

            if (global.IsGoalkeeper && global.ShotsFaced <= 0)
            {
                flaggedWithoutShots++;
            }

            if (!global.IsGoalkeeper && global.ShotsFaced > 0)
            {
                shotsWithoutFlag++;
            }

            if (!global.IsGoalkeeper && positionSaysGk)
            {
                positionWithoutFlag++;
            }

            if (routedToGoalkeeper && !positionSaysGk)
            {
                routedWithoutPosition++;
            }
        }

        return new GoalkeeperSplitDiagnostics(
            rows.Count,
            droppedRows,
            goalkeepers,
            rows.Count - goalkeepers,
            flaggedWithoutShots,
            shotsWithoutFlag,
            positionWithoutFlag,
            routedWithoutPosition);
    }

    // ── Build (pure) ──────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the cohort and the trained model from raw rows.  Pure: the same rows
    /// and the same three switches always produce bit-identical output, which is why
    /// it is safe to run on a thread-pool thread and to cache the result.
    /// </summary>
    private static RecruitmentModel Build(
        IReadOnlyList<RecruitmentSourceRow> rows,
        RecruitmentPopulation population,
        NormalizationMode mode,
        EligibilityPreset preset)
    {
        bool wantGoalkeepers = population == RecruitmentPopulation.Goalkeeper;
        List<RecruitmentSourceRow> populationRows = rows
            .Where(row => IsGoalkeeperRow(row.Global) == wantGoalkeepers)
            .ToList();

        // Coverage is reported for the scope, so it is measured before the eligibility
        // gate.  Measured on survivors it would be ≥ 0.9 by construction in Per60 — the
        // gate guarantees that — and so would never warn anyone about anything.
        double? timeCoverage = TimeCoverageOf(populationRows);

        IReadOnlyList<FeatureDefinition> features = RecruitmentFeatureSet.All(population);
        var eligible = new List<FeatureVector>(populationRows.Count);
        var excluded = new List<(int PlayerId, string Reason)>();

        foreach (RecruitmentSourceRow row in populationRows)
        {
            EligibilityResult verdict = RecruitmentFeatureSet.Evaluate(row, mode, preset, population);
            if (!verdict.IsEligible)
            {
                excluded.Add((row.Global.PlayerId, verdict.Reason ?? "ineligible"));
                continue;
            }

            var raw = new double?[features.Count];
            int imputed = 0;
            for (int i = 0; i < features.Count; i++)
            {
                raw[i] = features[i].Extract(row, mode);
                if (raw[i] is null)
                {
                    imputed++;
                }
            }

            eligible.Add(new FeatureVector(row.Global.PlayerId, raw, imputed));
        }

        var cohort = new RecruitmentCohort(
            population,
            mode,
            preset,
            eligible.AsReadOnly(),
            excluded.AsReadOnly(),
            timeCoverage);

        // Only the clustered codes are scaled; the display-only features stay in
        // FeatureVector.Raw and out of the K-Means distances (§6.5).
        List<string> clusteredCodes = RecruitmentFeatureSet.Clustered(population)
            .Select(feature => feature.Code)
            .ToList();
        ScaledMatrix scaled = StandardScaler.Fit(eligible, clusteredCodes, population);

        if (eligible.Count < MinCohortForClustering)
        {
            return new RecruitmentModel(
                cohort, scaled, FloorSelection(eligible.Count), [], Unassigned(eligible.Count));
        }

        KSelection selection = SilhouetteSelector.SelectK(scaled.Values);
        if (selection.K is null)
        {
            // SelectK's own trace already names why each k was rejected.
            return new RecruitmentModel(cohort, scaled, selection, [], Unassigned(eligible.Count));
        }

        int k = selection.K.Value;
        ClusterAssignment assignment = KMeansClusterer.Fit(scaled.Values, k);

        var sizes = new int[k];
        foreach (int label in assignment.Labels)
        {
            sizes[label]++;
        }

        // Canonical rank, not the raw k-means label, is what the UI shows and colours,
        // so it has to be stable for a given model.
        int[] canonical = ClusterLabeler.CanonicalOrder(assignment.Centroids, sizes, scaled.FeatureCodes, population);
        var rankOf = new int[k];
        for (int rank = 0; rank < k; rank++)
        {
            rankOf[canonical[rank]] = rank;
        }

        var clusterOfRow = new int[eligible.Count];
        for (int i = 0; i < clusterOfRow.Length; i++)
        {
            clusterOfRow[i] = rankOf[assignment.Labels[i]];
        }

        var profiles = new List<ClusterProfile>(k);
        for (int rank = 0; rank < k; rank++)
        {
            int original = canonical[rank];
            double[] centroid = assignment.Centroids[original];
            IReadOnlyDictionary<string, double> axes =
                ClusterLabeler.ComputeAxes(centroid, scaled.FeatureCodes, population);

            profiles.Add(new ClusterProfile(
                rank,
                ClusterLabeler.Label(axes, population),
                sizes[original],
                centroid,
                axes,
                Representatives(eligible, scaled.Values, clusterOfRow, rank, centroid)));
        }

        return new RecruitmentModel(cohort, scaled, selection, profiles.AsReadOnly(), clusterOfRow);
    }

    /// <summary>
    /// Match-weighted coverage for the whole population:
    /// Σ MatchesWithPlayingTime / Σ MatchesPlayed.  Null — NotApplicable — when the
    /// population has no played match to divide by, which an empty population always
    /// has: 0 would be rendered as "0 % de couverture temporelle", i.e. a measured
    /// absence of playing time rather than the absence of a measurement.  The per-row
    /// <c>RecruitmentFeatureSet.TimeCoverage</c> keeps its own contract.
    /// </summary>
    private static double? TimeCoverageOf(IReadOnlyList<RecruitmentSourceRow> rows)
    {
        long timed = 0;
        long played = 0;

        foreach (RecruitmentSourceRow row in rows)
        {
            timed += row.Global.MatchesWithPlayingTime;
            played += row.Global.MatchesPlayed;
        }

        return played > 0 ? (double)timed / played : null;
    }

    /// <summary>
    /// <c>KSelection</c> for a cohort under <see cref="MinCohortForClustering"/>.
    /// No k is attempted, so the trace reports the floor once per k in the sweep
    /// range [MinK, MaxK] — Task 11 shows that trace instead of a blank panel, and
    /// an empty trace would leave it nothing to show.
    /// </summary>
    private static KSelection FloorSelection(int cohortSize)
    {
        var trace = new List<KCandidate>(SilhouetteSelector.MaxK - SilhouetteSelector.MinK + 1);
        for (int k = SilhouetteSelector.MinK; k <= SilhouetteSelector.MaxK; k++)
        {
            trace.Add(new KCandidate(
                k,
                null, // no k was attempted, so none has a score
                $"k={k}: cohort has {cohortSize} eligible player(s) < MinCohortForClustering={MinCohortForClustering}"));
        }

        return new KSelection(null, null, trace.AsReadOnly());
    }

    private static int[] Unassigned(int count)
    {
        var clusters = new int[count];
        Array.Fill(clusters, NoCluster);
        return clusters;
    }

    /// <summary>
    /// The <see cref="RepresentativesPerProfile"/> cohort members closest to the
    /// centroid, by squared Euclidean distance — the metric K-Means itself
    /// minimises — with ascending PlayerId as a total tie-break.  Fewer than that
    /// when the cluster is smaller.
    /// </summary>
    private static IReadOnlyList<int> Representatives(
        IReadOnlyList<FeatureVector> eligible,
        double[][] values,
        int[] clusterOfRow,
        int rank,
        double[] centroid)
    {
        var members = new List<(double Distance, int PlayerId)>();

        for (int i = 0; i < clusterOfRow.Length; i++)
        {
            if (clusterOfRow[i] != rank)
            {
                continue;
            }

            double[] row = values[i];
            double sum = 0.0;
            for (int j = 0; j < centroid.Length; j++)
            {
                double diff = row[j] - centroid[j];
                sum += diff * diff;
            }

            members.Add((sum, eligible[i].PlayerId));
        }

        members.Sort(static (left, right) =>
        {
            int comparison = left.Distance.CompareTo(right.Distance);
            return comparison != 0 ? comparison : left.PlayerId.CompareTo(right.PlayerId);
        });

        int take = Math.Min(RepresentativesPerProfile, members.Count);
        var representatives = new List<int>(take);
        for (int i = 0; i < take; i++)
        {
            representatives.Add(members[i].PlayerId);
        }

        return representatives.AsReadOnly();
    }

    // ── Cache keys ────────────────────────────────────────────────────────────

    // RawKey holds sorted lists so that two scopes whose values happen to arrive in
    // different insertion order compare equal (BuildRawKey sorts before constructing).
    // IReadOnlyList uses reference equality by default, so Equals and GetHashCode are
    // implemented explicitly to compare content.
    private sealed class RawKey : IEquatable<RawKey>
    {
        public IReadOnlyList<int>    CompetitionIds { get; }
        public IReadOnlyList<string> Seasons        { get; }
        public IReadOnlyList<string> Days           { get; }
        public IReadOnlyList<string> Months         { get; }

        public RawKey(
            IReadOnlyList<int> competitionIds,
            IReadOnlyList<string> seasons,
            IReadOnlyList<string> days,
            IReadOnlyList<string> months)
        {
            CompetitionIds = competitionIds;
            Seasons        = seasons;
            Days           = days;
            Months         = months;
        }

        public bool Equals(RawKey? other) =>
            other is not null
            && CompetitionIds.SequenceEqual(other.CompetitionIds)
            && Seasons.SequenceEqual(other.Seasons, StringComparer.OrdinalIgnoreCase)
            && Days.SequenceEqual(other.Days, StringComparer.OrdinalIgnoreCase)
            && Months.SequenceEqual(other.Months, StringComparer.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is RawKey other && Equals(other);

        public static bool operator ==(RawKey? left, RawKey? right) =>
            left is null ? right is null : left.Equals(right);

        public static bool operator !=(RawKey? left, RawKey? right) => !(left == right);

        public override int GetHashCode()
        {
            var h = new HashCode();
            foreach (int id in CompetitionIds) h.Add(id);
            foreach (string s in Seasons)      h.Add(s, StringComparer.OrdinalIgnoreCase);
            foreach (string d in Days)         h.Add(d, StringComparer.OrdinalIgnoreCase);
            foreach (string m in Months)       h.Add(m, StringComparer.OrdinalIgnoreCase);
            return h.ToHashCode();
        }
    }

    private readonly record struct FeatureKey(
        RecruitmentPopulation Population,
        NormalizationMode Mode,
        EligibilityPreset Preset);

    private sealed record ModelKey(RawKey Raw, FeatureKey Features);

    private sealed record RawEntry(
        RawKey Key,
        long Generation,
        IReadOnlyList<RecruitmentSourceRow> Rows,
        GoalkeeperSplitDiagnostics Split);
}
