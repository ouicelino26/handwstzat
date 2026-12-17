using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HandWStat.Configuration;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services;
using HandWStat.Services.Api;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Tests for RecruitmentModelService (Task 9) — orchestration, three-level cache,
// goalkeeper split.
//
// Design notes:
//   - Every cache test proves the absence of network traffic through
//     MockMessageHandler.Requests, never through "a result came back".
//   - The "does not retrain" claims are proved with Assert.Same on the returned
//     RecruitmentModel: a rebuilt model is a different instance even when the
//     numbers match, so reference equality is the only assertion that
//     distinguishes "served from cache" from "recomputed identically".
//   - HookedJsonContent exists because MockMessageHandler cannot run a callback
//     mid-flight, and both the stale-response and the concurrent-callers test
//     need the first HTTP call to still be open when the test acts.
// ──────────────────────────────────────────────────────────────────────────────

public sealed class RecruitmentModelServiceTests
{
    // ── Fixture ───────────────────────────────────────────────────────────────

    private static readonly AnalysisScopeSnapshot ScopeA =
        new([4], ["D2F"], [], [], [], ["2025-2026"], ["J1"], []);

    private static (RecruitmentModelService service, MockMessageHandler handler, AnalysisScopeService scope) Create(
        Queue<HttpResponseMessage> responses,
        AnalysisScopeSnapshot? initialScope = null)
    {
        var handler = new MockMessageHandler(responses);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        var client = new StatsApiClient(http, new ApiSettings { BaseUrl = "http://test/" }, new StubAuthService());
        var scope = new AnalysisScopeService();
        scope.Update(initialScope ?? ScopeA);
        return (new RecruitmentModelService(client, scope), handler, scope);
    }

    private static Queue<HttpResponseMessage> Responses(params HttpResponseMessage[] items) => new(items);

    /// <summary>
    /// Standard two-response pair for one raw load: ① players list, ② compare payload
    /// covering exactly the same ids.
    /// </summary>
    private static Queue<HttpResponseMessage> OneLoad(IReadOnlyList<PlayerGlobalStatsDto> players) =>
        Responses(
            ApiTestHelpers.JsonOkList(players),
            ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(players.Select(p => p.PlayerId).ToArray())));

    /// <summary>
    /// Eligible field player. 420 min over 10 timed matches of 10 played clears every
    /// Per60/Large and Per60/Strict gate (≥120/≥300 min, ≥5/≥10 timed, 42 min avg, coverage 1.0).
    /// <paramref name="group"/> shifts the Global-sourced counts far enough apart that
    /// three groups form three separated blobs after standardisation.
    /// </summary>
    private static PlayerGlobalStatsDto FieldPlayer(int id, int group = 0, bool thin = false) => new()
    {
        PlayerId = id,
        FullName = $"Player {id}",
        PositionCode = "ARG",
        PositionName = "Arriere gauche",
        IsGoalkeeper = false,
        MatchesPlayed = thin ? 6 : 10,
        MatchesWithPlayingTime = thin ? 6 : 10,
        PlayingTimeMinutes = thin ? 200.0 : 420.0,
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

    /// <summary>
    /// Goalkeeper. <paramref name="flagPopulated"/> false reproduces the documented
    /// risk that <c>IsGoalkeeper</c> is not populated by an endpoint, leaving only the
    /// corroborating signals (position + shots faced).
    /// </summary>
    private static PlayerGlobalStatsDto GoalkeeperPlayer(int id, bool flagPopulated = true, int shotsFaced = 80) => new()
    {
        PlayerId = id,
        FullName = $"Keeper {id}",
        PositionCode = "GB",
        PositionName = "Gardienne",
        IsGoalkeeper = flagPopulated,
        MatchesPlayed = 10,
        MatchesWithPlayingTime = 10,
        PlayingTimeMinutes = 500.0,
        SaveCount = 40 + id % 5,
        ShotsFaced = shotsFaced,
        GoalkeeperSaveRate = 55.0 + id % 7
    };

    private static List<PlayerGlobalStatsDto> FieldCohort(int count, int firstId = 1) =>
        Enumerable.Range(firstId, count).Select(id => FieldPlayer(id, group: id % 3)).ToList();

    private static int FeatureIndex(RecruitmentPopulation population, string code)
    {
        var codes = RecruitmentFeatureSet.All(population).Select(f => f.Code).ToList();
        int index = codes.IndexOf(code);
        Assert.True(index >= 0, $"Feature {code} not found for {population}.");
        return index;
    }

    private static IReadOnlyList<int> CohortIds(RecruitmentModel model) =>
        model.Cohort.Eligible.Select(v => v.PlayerId)
            .Concat(model.Cohort.Excluded.Select(e => e.PlayerId))
            .ToList();

    // ── Mid-flight hook ──────────────────────────────────────────────────────

    /// <summary>
    /// JSON response body that runs <c>onFirstRead</c> before writing its payload.
    /// HttpClient buffers the response inside SendAsync, so the hook runs while the
    /// service is still awaiting the HTTP call.
    /// </summary>
    private sealed class HookedJsonContent : HttpContent
    {
        private readonly byte[] _payload;
        private readonly Func<Task> _onFirstRead;
        private int _fired;

        public HookedJsonContent(string json, Func<Task> onFirstRead)
        {
            _payload = Encoding.UTF8.GetBytes(json);
            _onFirstRead = onFirstRead;
            Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            if (Interlocked.Exchange(ref _fired, 1) == 0)
            {
                await _onFirstRead();
            }
            await stream.WriteAsync(_payload);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _payload.Length;
            return true;
        }
    }

    private static HttpResponseMessage HookedJsonOk<T>(T value, Func<Task> onFirstRead) =>
        new(HttpStatusCode.OK) { Content = new HookedJsonContent(ApiTestHelpers.Serialize(value), onFirstRead) };

    // ── Two calls, and only two ───────────────────────────────────────────────

    [Fact]
    public async Task RecruitmentModelService_NominalLoad_IssuesExactlyTwoHttpCalls()
    {
        // A per-player implementation would issue 1 + 5×N calls; a double-trigger would issue 4.
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));

        await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_NominalLoad_CallsPlayersListThenCompare()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));

        await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Contains("Stats/players", handler.Requests[0].RequestUri!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Contains("Stats/compare/players", handler.Requests[1].RequestUri!.ToString(), StringComparison.OrdinalIgnoreCase);
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_NeverCallsPerPlayerEndpoint()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));

        await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        await service.GetModelAsync(RecruitmentPopulation.Goalkeeper, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        // api/Stats/players/{id}/offense and friends would match this pattern.
        foreach (var request in handler.Requests)
        {
            Assert.DoesNotMatch(@"players/\d+", request.RequestUri!.ToString());
        }
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_ComparePlayers_ReceivesEveryPlayerId()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));

        await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        using var body = JsonDocument.Parse(handler.RequestBodies[1]!);
        var sent = body.RootElement.GetProperty("playerIds").EnumerateArray().Select(e => e.GetInt32()).ToList();
        Assert.Equal(players.Select(p => p.PlayerId).OrderBy(id => id), sent.OrderBy(id => id));
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_CompareRequest_HasNullTeamIdEvenWhenScopeSelectsTeam()
    {
        // The recruitment cohort is league-wide by design. Copying TeamId from the scope,
        // as TeamOfTheDayService does, would shrink it to ~15 players: every k would be
        // rejected and the Profils tab would be empty with no error anywhere.
        var players = FieldCohort(40);
        var (service, handler, _) = Create(
            OneLoad(players),
            ScopeA with { TeamIds = [7], TeamNames = ["Nantes"] });

        await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        using var body = JsonDocument.Parse(handler.RequestBodies[1]!);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("teamId").ValueKind);
        // The scope fields that do belong in the request are still carried via list fields.
        var competitionIds = body.RootElement.GetProperty("competitionIds").EnumerateArray().Select(e => e.GetInt32()).ToList();
        Assert.Contains(4, competitionIds);
        var seasons = body.RootElement.GetProperty("seasons").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("2025-2026", seasons);
        var days = body.RootElement.GetProperty("days").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("J1", days);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_MonthScope_ReachesBothCalls()
    {
        // Months was the one scope dimension this service dropped. Sending it on the
        // players call alone would be worse than dropping it: call 1 would return
        // players filtered by month while call 2 enriched them with thematic data
        // covering every month, so a single row would carry two different scopes.
        var players = FieldCohort(40);
        var (service, handler, _) = Create(
            OneLoad(players),
            ScopeA with { Months = ["2026-03", "2026-04"] });

        await service.GetModelAsync(
            RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large,
            CancellationToken.None);

        // The GET carries them as a query parameter.
        string playersUri = handler.Requests[0].RequestUri!.ToString();
        Assert.Contains("months=", playersUri, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2026-03", playersUri, StringComparison.Ordinal);
        Assert.Contains("2026-04", playersUri, StringComparison.Ordinal);

        // The POST body carries the same ones.
        using var body = JsonDocument.Parse(handler.RequestBodies[1]!);
        var months = body.RootElement.GetProperty("months")
            .EnumerateArray().Select(entry => entry.GetString()).ToList();
        Assert.Equal(["2026-03", "2026-04"], months);

        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_MonthChangeAloneInvalidatesTheCohort()
    {
        // The cache key is what makes the filter real. While Months was absent from
        // RawKey, changing only the month left the previous cohort in place: the next
        // request would have been answered from an entry built for another month.
        var (service, _, scope) = Create(
            OneLoad(FieldCohort(40)), ScopeA with { Months = ["2026-03"] });

        // Load once so the service has a remembered key to compare against; without it
        // OnScopeChanged returns before the comparison and any change would pass.
        await service.GetRawAsync(CancellationToken.None);

        scope.Update(ScopeA with { Months = ["2026-04"] });

        Assert.True(
            service.ScopeGeneration > 0,
            "A month-only scope change must bump the generation, which is what drops the cohort.");

        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_PlayersRequest_OmitsTeamIdEvenWhenScopeSelectsTeam()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(
            OneLoad(players),
            ScopeA with { TeamIds = [7], TeamNames = ["Nantes"] });

        await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        var uri = handler.Requests[0].RequestUri!.ToString();
        Assert.DoesNotContain("teamId", uri, StringComparison.OrdinalIgnoreCase);
        // competitionIds is sent as a CSV list parameter (api/Stats/players?competitionIds=4)
        Assert.Contains("competitionIds", uri, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4", uri, StringComparison.OrdinalIgnoreCase);
        service.Dispose();
    }

    // ── Three-level cache ─────────────────────────────────────────────────────

    [Fact]
    public async Task RecruitmentModelService_SecondCallSameScope_IssuesNoHttpCall()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));

        var first = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        var second = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Same(first, second);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_ModeChange_ReusesRawCacheAndIssuesNoHttpCall()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));

        var per60 = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        var perMatch = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.PerMatch, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(NormalizationMode.PerMatch, perMatch.Cohort.Mode);

        // The features really were recomputed, not handed back: GOALS_IN_PLAY is
        // count/420×60 in Per60 and count/10 in PerMatch for the same raw row.
        int goals = FeatureIndex(RecruitmentPopulation.Field, "GOALS_IN_PLAY");
        var a = per60.Cohort.Eligible.First(v => v.PlayerId == 1).Raw[goals];
        var b = perMatch.Cohort.Eligible.First(v => v.PlayerId == 1).Raw[goals];
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a!.Value, b!.Value);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_PresetChange_IssuesNoHttpCall()
    {
        // Every 4th player is "thin" (200 min / 6 timed matches): eligible under Large,
        // rejected under Strict. The preset change therefore has to be observable.
        var players = Enumerable.Range(1, 40)
            .Select(id => FieldPlayer(id, group: id % 3, thin: id % 4 == 0))
            .ToList();
        var (service, handler, _) = Create(OneLoad(players));

        var large = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        var strict = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Strict, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Empty(large.Cohort.Excluded);
        Assert.Equal(10, strict.Cohort.Excluded.Count);
        Assert.Equal(EligibilityPreset.Strict, strict.Cohort.Preset);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_TeamChange_IssuesNoHttpCallAndDoesNotRetrain()
    {
        var players = FieldCohort(40);
        var (service, handler, scope) = Create(OneLoad(players));

        var before = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        long generation = service.ScopeGeneration;

        scope.Update(ScopeA with { TeamIds = [7], TeamNames = ["Nantes"] });
        var after = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Same(before, after);
        Assert.Equal(generation, service.ScopeGeneration);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_DisplayNameChange_DoesNotInvalidate()
    {
        var players = FieldCohort(40);
        var (service, handler, scope) = Create(OneLoad(players));

        var before = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        scope.Update(ScopeA with { CompetitionNames = ["Division 2 Feminine"] });
        var after = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Same(before, after);
        service.Dispose();
    }

    [Fact]
    public async Task RecruitmentModelService_ScopeChange_InvalidatesAllThreeCaches()
    {
        var first = FieldCohort(40);
        var second = FieldCohort(32, firstId: 101);
        var responses = Responses(
            ApiTestHelpers.JsonOkList(first),
            ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(first.Select(p => p.PlayerId).ToArray())),
            ApiTestHelpers.JsonOkList(second),
            ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(second.Select(p => p.PlayerId).ToArray())));
        var (service, handler, scope) = Create(responses);

        var before = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        scope.Update(ScopeA with { Days = ["J2"] });
        var after = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        // Level 1 — raw rows reloaded.
        Assert.Equal(4, handler.Requests.Count);
        // days is sent as a CSV list parameter (days=J2), not the legacy scalar day=J2
        Assert.Contains("days=J2", handler.Requests[2].RequestUri!.ToString(), StringComparison.OrdinalIgnoreCase);
        // Level 2 — feature vectors rebuilt from the new rows.
        Assert.Equal(40, before.Cohort.Eligible.Count);
        Assert.Equal(32, after.Cohort.Eligible.Count);
        // Level 3 — model retrained (a cached model would be the same instance).
        Assert.NotSame(before, after);
        service.Dispose();
    }

    // ── Generation token ──────────────────────────────────────────────────────

    [Fact]
    public async Task GetModelAsync_StaleResponse_IsDiscarded()
    {
        // The scope changes while ① is still in flight. The response that arrives
        // describes the scope the user has just left, so it must not be cached or
        // returned; the service reloads under the new scope instead.
        var stale = FieldCohort(40);
        var fresh = FieldCohort(32, firstId: 101);
        AnalysisScopeService? scopeRef = null;

        var responses = Responses(
            HookedJsonOk(stale, () =>
            {
                scopeRef!.Update(ScopeA with { Days = ["J2"] });
                return Task.CompletedTask;
            }),
            ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(stale.Select(p => p.PlayerId).ToArray())),
            ApiTestHelpers.JsonOkList(fresh),
            ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(fresh.Select(p => p.PlayerId).ToArray())));

        var (service, handler, scope) = Create(responses);
        scopeRef = scope;

        var model = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        // Ignoring the generation token would return the 40-player stale cohort after 2 calls.
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal(32, model.Cohort.Eligible.Count);
        Assert.All(CohortIds(model), id => Assert.True(id >= 101, $"Stale player {id} leaked into the cohort."));

        // The fresh load is cached under the new key: no further traffic.
        await service.GetRawAsync(CancellationToken.None);
        Assert.Equal(4, handler.Requests.Count);
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_ConcurrentCallers_ShareOneLoad()
    {
        var players = FieldCohort(40);
        var arrived = new TaskCompletionSource();
        var release = new TaskCompletionSource();

        var responses = Responses(
            HookedJsonOk(players, async () =>
            {
                arrived.TrySetResult();
                await release.Task;
            }),
            ApiTestHelpers.JsonOk(ApiTestHelpers.MakeCompareResponse(players.Select(p => p.PlayerId).ToArray())));
        var (service, handler, _) = Create(responses);

        var first = Task.Run(() => service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None));
        await arrived.Task;

        var second = Task.Run(() => service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None));
        await Task.Delay(150);
        // What parks the second caller here is the unkeyed raw gate, held by the first
        // caller for as long as ① stays open. Without it the second would start its own
        // load and either reach the empty response queue (faulting) or double the count.
        Assert.False(second.IsCompleted);

        release.SetResult();
        var a = await first;
        var b = await second;

        Assert.Equal(2, handler.Requests.Count);
        // The per-FeatureKey model gate is pinned by this Assert.Same, and only racily:
        // it holds because the second caller's model-cache probe is a dictionary lookup
        // and the first caller is still inside Build, so the second parks on that gate
        // and takes the model the first publishes. Were it to probe after that publish,
        // Assert.Same would be satisfied from the cache alone, model gate uninvolved.
        Assert.Same(a, b);
        service.Dispose();
    }

    // ── Failure modes ─────────────────────────────────────────────────────────

    [Fact]
    public async Task GetModelAsync_ApiError_PropagatesApiRequestException()
    {
        var (service, handler, _) = Create(Responses(ApiTestHelpers.ServiceUnavailable("corr-1")));

        var error = await Assert.ThrowsAsync<ApiRequestException>(() =>
            service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Single(handler.Requests);

        // Nothing was cached, so the next call really tries again.
        await Assert.ThrowsAsync<ApiRequestException>(() =>
            service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None));
        Assert.Equal(2, handler.Requests.Count);
        service.Dispose();
    }

    [Fact]
    public async Task GetRawAsync_ScopeChangesOnEveryAttempt_ThrowsScopeUnstable()
    {
        // Three attempts are allowed, and each one's ① response moves the scope while it
        // is still in flight, so every result is superseded before it can be published.
        // Returning the last attempt's rows instead of throwing would hand the caller a
        // cohort for a scope the user has already left, which is why the documented
        // technical code is asserted here and not merely "something failed".
        //
        // Driven through GetRawAsync on purpose. The same churn through GetModelAsync
        // still throws when the raw-level throw is replaced by a silent return, because
        // the model-level attempt loop then exhausts and throws instead — so only this
        // entry point pins the raw-level one.
        var players = FieldCohort(40);
        AnalysisScopeService? scopeRef = null;
        int day = 1;

        var responses = new Queue<HttpResponseMessage>();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            responses.Enqueue(HookedJsonOk(players, () =>
            {
                scopeRef!.Update(ScopeA with { Days = [$"J{++day}"] });
                return Task.CompletedTask;
            }));
            responses.Enqueue(ApiTestHelpers.JsonOk(
                ApiTestHelpers.MakeCompareResponse(players.Select(p => p.PlayerId).ToArray())));
        }

        var (service, handler, scope) = Create(responses);
        scopeRef = scope;

        var error = await Assert.ThrowsAsync<ApiRequestException>(() =>
            service.GetRawAsync(CancellationToken.None));

        Assert.Equal("RECRUITMENT_SCOPE_UNSTABLE", error.TechnicalCode);
        Assert.True(error.Retryable, "The user can retry a scope that has stopped moving.");
        // Two calls per attempt, three attempts, then it gives up instead of looping.
        Assert.Equal(6, handler.Requests.Count);
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_Cancelled_ThrowsOperationCanceled()
    {
        var players = FieldCohort(40);
        var (service, handler, _) = Create(OneLoad(players));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, cts.Token));

        Assert.Empty(handler.Requests);
        service.Dispose();
    }

    // ── Goalkeeper split ──────────────────────────────────────────────────────

    [Fact]
    public async Task GetModelAsync_GoalkeepersAreSeparatedFromFieldPlayers()
    {
        var players = FieldCohort(32);
        var keepers = new[] { 901, 902, 903, 904, 905 }.Select(id => GoalkeeperPlayer(id)).ToList();
        var all = players.Concat(keepers).ToList();
        var (service, _, _) = Create(OneLoad(all));

        var field = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        var gk = await service.GetModelAsync(RecruitmentPopulation.Goalkeeper, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(32, CohortIds(field).Count);
        Assert.All(CohortIds(field), id => Assert.True(id < 900, $"Keeper {id} landed in the field model."));
        Assert.Equal(5, CohortIds(gk).Count);
        Assert.All(CohortIds(gk), id => Assert.True(id >= 900, $"Field player {id} landed in the goalkeeper model."));
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_GoalkeeperWithoutRecordedShotsFaced_IsExcludedNotScored()
    {
        // The defect this pins: the compare endpoint returns a goalkeeper block for
        // every requested player, so a keeper with no recorded save events arrives
        // as zeros rather than as an absent block. GK_GOALS_CONCEDED is
        // LowerIsBetter, so RecruitmentScoring negates it: a 0 inverts to the
        // MAXIMUM of the column and min-max scales it to a perfect 1.0. She would
        // be rewarded for the gap in her own data and ranked above keepers who
        // actually conceded little.
        //
        // Measured on the production payload of 2026-12-06, PerMatch/Large: 24 of
        // 228 eligible keepers were in this state, having played 39 to 133 matches.
        var keepers = new[] { 901, 902, 903, 904, 905 }
            .Select(id => GoalkeeperPlayer(id))
            .ToList();

        var compare = ApiTestHelpers.MakeCompareResponse(
            keepers.Select(k => k.PlayerId).ToArray());

        // 902 alone loses her exposure; the other four keep the fixture's.
        PlayerGoalkeeperStatsDto blank = compare.Goalkeeper!.Single(g => g.PlayerId == 902);
        blank.TirsSubis = 0;
        blank.Arrets = 0;
        blank.ArretsPenalty = 0;
        blank.ButsPris = 0;
        blank.ButsPenalty = 0;

        var (service, _, _) = Create(Responses(
            ApiTestHelpers.JsonOkList(keepers),
            ApiTestHelpers.JsonOk(compare)));

        var gk = await service.GetModelAsync(
            RecruitmentPopulation.Goalkeeper, NormalizationMode.PerMatch,
            EligibilityPreset.Large, CancellationToken.None);

        // Asserted on Eligible, deliberately NOT on the CohortIds helper: that one
        // unions Eligible with Excluded, so it cannot tell "kept" from "dropped"
        // and would pass even if the gate excluded every keeper.
        IReadOnlyList<int> eligible = [.. gk.Cohort.Eligible.Select(v => v.PlayerId)];

        Assert.DoesNotContain(902, eligible);
        Assert.Equal(new[] { 901, 903, 904, 905 }, eligible.Order());

        (int PlayerId, string Reason) dropped =
            gk.Cohort.Excluded.Single(e => e.PlayerId == 902);
        Assert.Contains("TirsSubis", dropped.Reason);

        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_GoalkeeperWithUnpopulatedFlag_IsRoutedByCorroboratingSignal()
    {
        // The documented risk: IsGoalkeeper not populated by this endpoint. The split
        // must not rely on the flag alone, or every keeper would be modelled as a field
        // player with 17 structurally absent features.
        var players = FieldCohort(32);
        var keeper = GoalkeeperPlayer(901, flagPopulated: false);
        var all = players.Append(keeper).ToList();
        var (service, _, _) = Create(OneLoad(all));

        var field = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        var gk = await service.GetModelAsync(RecruitmentPopulation.Goalkeeper, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.DoesNotContain(901, CohortIds(field));
        Assert.Contains(901, CohortIds(gk));
        service.Dispose();
    }

    [Fact]
    public async Task GetRawAsync_CountsGoalkeeperSignalDisagreements()
    {
        var players = FieldCohort(4);
        var consistent = GoalkeeperPlayer(901);                       // flag + position + shots: no disagreement
        var flagOnly = GoalkeeperPlayer(902, shotsFaced: 0);          // flag + position, faced no shot in scope
        var unflagged = GoalkeeperPlayer(903, flagPopulated: false);  // position + shots, flag not populated

        // Field player credited with one mis-keyed goalkeeper event: the API's own
        // IsGoalkeeper is a union over the same events, so it comes back true and she
        // is routed to the goalkeeper population despite playing left back.
        var misKeyed = FieldPlayer(5);
        misKeyed.IsGoalkeeper = true;
        misKeyed.ShotsFaced = 3;

        var all = players.Concat([consistent, flagOnly, unflagged, misKeyed]).ToList();
        var (service, _, _) = Create(OneLoad(all));

        await service.GetRawAsync(CancellationToken.None);
        var split = service.GoalkeeperSplit;

        Assert.NotNull(split);
        Assert.Equal(8, split!.TotalRows);
        Assert.Equal(4, split.GoalkeeperRows);
        Assert.Equal(4, split.FieldRows);
        Assert.Equal(1, split.FlaggedWithoutShotsFaced);
        Assert.Equal(1, split.ShotsFacedWithoutFlag);
        Assert.Equal(1, split.GoalkeeperPositionWithoutFlag);
        Assert.Equal(1, split.RoutedToGoalkeeperWithoutPosition);
        Assert.Equal(0, split.DroppedRows);
        service.Dispose();
    }

    [Fact]
    public async Task GetRawAsync_CountsRowsDroppedBeforeAnalysis()
    {
        // ① can return a row this service cannot use: a non-positive PlayerId, or a
        // second row for an id already kept. Both are discarded, which makes the cohort
        // smaller than the payload — a data problem to count, not to absorb.
        var players = FieldCohort(4);
        var all = players.Concat([FieldPlayer(2), FieldPlayer(0)]).ToList();
        var (service, handler, _) = Create(OneLoad(all));

        var rows = await service.GetRawAsync(CancellationToken.None);
        var split = service.GoalkeeperSplit;

        Assert.Equal(new[] { 1, 2, 3, 4 }, rows.Select(r => r.Global.PlayerId));
        Assert.NotNull(split);
        Assert.Equal(2, split!.DroppedRows);
        // TotalRows counts the rows kept, so the two parts add back up to the payload.
        Assert.Equal(4, split.TotalRows);
        Assert.Equal(all.Count, split.TotalRows + split.DroppedRows);

        // The dropped rows do not reach ② either.
        using var body = JsonDocument.Parse(handler.RequestBodies[1]!);
        var sent = body.RootElement.GetProperty("playerIds").EnumerateArray().Select(e => e.GetInt32()).ToList();
        Assert.Equal(new[] { 1, 2, 3, 4 }, sent);
        service.Dispose();
    }

    // ── Cohort floor ──────────────────────────────────────────────────────────

    [Fact]
    public async Task GetModelAsync_CohortBelow30_HasNullKAndNoProfiles()
    {
        var players = FieldCohort(20);
        var (service, _, _) = Create(OneLoad(players));

        var model = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Null(model.KSelection.K);
        Assert.Empty(model.Profiles);
        // The trace is what Task 11 shows instead of a blank panel, so it must still
        // carry a reason for every k the sweep would have tried.
        Assert.Equal(SilhouetteSelector.MaxK - SilhouetteSelector.MinK + 1, model.KSelection.Trace.Count);
        Assert.All(model.KSelection.Trace, candidate => Assert.NotNull(candidate.RejectionReason));
        // KNN similarity still works without clustering, so the scaled matrix stays.
        Assert.Equal(20, model.Scaled.Values.Length);
        Assert.All(model.ClusterOfRow, cluster => Assert.Equal(-1, cluster));
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_NoPlayers_SkipsCompareCallAndReturnsEmptyCohort()
    {
        var (service, handler, _) = Create(Responses(ApiTestHelpers.JsonOkList(Array.Empty<PlayerGlobalStatsDto>())));

        var model = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Single(handler.Requests);
        Assert.Empty(model.Cohort.Eligible);
        Assert.Empty(model.Cohort.Excluded);
        Assert.Null(model.KSelection.K);
        Assert.Empty(model.ClusterOfRow);
        // No played match to divide by, so coverage is NotApplicable: 0.0 here would be
        // rendered as "0 % de couverture temporelle" for a scope that has no players.
        Assert.Null(model.Cohort.TimeCoverage);
        service.Dispose();
    }

    // ── Clustering output ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetModelAsync_LargeCohort_ProducesCanonicalProfiles()
    {
        var players = FieldCohort(60);
        var (service, _, _) = Create(OneLoad(players));

        var model = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.NotNull(model.KSelection.K);
        int k = model.KSelection.K!.Value;
        Assert.Equal(k, model.Profiles.Count);

        // ClusterId is the canonical rank, so a profile colour derived from it is stable.
        for (int rank = 0; rank < k; rank++)
        {
            Assert.Equal(rank, model.Profiles[rank].ClusterId);
            Assert.Equal(model.Scaled.FeatureCodes.Count, model.Profiles[rank].CentroidZ.Length);
            Assert.NotEmpty(model.Profiles[rank].Name);
        }

        Assert.Equal(model.Cohort.Eligible.Count, model.Profiles.Sum(p => p.Size));
        Assert.Equal(model.Cohort.Eligible.Count, model.ClusterOfRow.Length);
        Assert.All(model.ClusterOfRow, cluster => Assert.InRange(cluster, 0, k - 1));

        // Sizes agree with the row assignment, and representatives really belong to their cluster.
        for (int rank = 0; rank < k; rank++)
        {
            var members = model.Cohort.Eligible
                .Where((_, i) => model.ClusterOfRow[i] == rank)
                .Select(v => v.PlayerId)
                .ToHashSet();
            Assert.Equal(members.Count, model.Profiles[rank].Size);
            Assert.NotEmpty(model.Profiles[rank].RepresentativePlayerIds);
            Assert.All(model.Profiles[rank].RepresentativePlayerIds, id => Assert.Contains(id, members));
        }
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_IsDeterministic_AcrossServiceInstances()
    {
        var players = FieldCohort(60);
        var (serviceA, _, _) = Create(OneLoad(players));
        var (serviceB, _, _) = Create(OneLoad(players));

        var a = await serviceA.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);
        var b = await serviceB.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Equal(a.KSelection.K, b.KSelection.K);
        Assert.Equal(a.ClusterOfRow, b.ClusterOfRow);
        Assert.Equal(a.Profiles.Select(p => p.Name), b.Profiles.Select(p => p.Name));
        Assert.Equal(a.Profiles.Select(p => p.RepresentativePlayerIds), b.Profiles.Select(p => p.RepresentativePlayerIds));
        // Bit-identical, not merely close: no tolerance is used anywhere here.
        for (int i = 0; i < a.Scaled.Values.Length; i++)
        {
            Assert.Equal(a.Scaled.Values[i], b.Scaled.Values[i]);
        }
        Assert.Equal(a.Profiles.Select(p => p.CentroidZ), b.Profiles.Select(p => p.CentroidZ));
        serviceA.Dispose();
        serviceB.Dispose();
    }

    [Fact]
    public async Task GetRawAsync_RowsAreOrderedByPlayerIdAscending()
    {
        // Fixed accumulation order is a determinism requirement: StandardScaler sums in
        // row order, and floating-point addition is not associative.
        var players = new[] { 40, 7, 23, 1, 31 }.Select(id => FieldPlayer(id)).ToList();
        var (service, _, _) = Create(OneLoad(players));

        var rows = await service.GetRawAsync(CancellationToken.None);

        Assert.Equal(new[] { 1, 7, 23, 31, 40 }, rows.Select(r => r.Global.PlayerId));
        service.Dispose();
    }

    [Fact]
    public async Task GetRawAsync_MissingThematicBlock_YieldsNullNotZero()
    {
        var players = FieldCohort(32);
        var compare = ApiTestHelpers.MakeCompareResponse(players.Select(p => p.PlayerId).ToArray());
        compare.Defense.RemoveAll(d => d.PlayerId == 1);
        var (service, _, _) = Create(Responses(
            ApiTestHelpers.JsonOkList(players),
            ApiTestHelpers.JsonOk(compare)));

        var rows = await service.GetRawAsync(CancellationToken.None);
        var model = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        var orphan = rows.Single(r => r.Global.PlayerId == 1);
        Assert.Null(orphan.Defense);
        Assert.NotNull(orphan.Offense);

        // BLOCKS, NEUTRALISATIONS and FOULS_PROVOKED all read Defense: absent means
        // NotApplicable, never 0, which would drag the cohort mean down.
        int blocks = FeatureIndex(RecruitmentPopulation.Field, "BLOCKS");
        var vector = model.Cohort.Eligible.Single(v => v.PlayerId == 1);
        Assert.Null(vector.Raw[blocks]);
        Assert.Equal(3, vector.ImputedCount);
        service.Dispose();
    }

    [Fact]
    public async Task GetRawAsync_NullCompareBody_KeepsCohortWithNullThematicBlocks()
    {
        var players = FieldCohort(32);
        var (service, handler, _) = Create(Responses(
            ApiTestHelpers.JsonOkList(players),
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }));

        var rows = await service.GetRawAsync(CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(32, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Null(row.Offense);
            Assert.Null(row.Defense);
            Assert.Null(row.Sanctions);
            Assert.Null(row.Goalkeeper);
        });
        service.Dispose();
    }

    [Fact]
    public async Task GetModelAsync_CohortTimeCoverage_IsMeasuredOnTheWholePopulation()
    {
        // Coverage is reported for the scope, so it is computed before the eligibility
        // gate. Computing it on survivors would make it ≥ 0.9 by construction in Per60
        // and useless as a warning.
        var players = FieldCohort(30);
        var partial = FieldPlayer(31);
        partial.MatchesPlayed = 10;
        partial.MatchesWithPlayingTime = 2;   // excluded by the Per60 coverage gate
        var all = players.Append(partial).ToList();
        var (service, _, _) = Create(OneLoad(all));

        var model = await service.GetModelAsync(RecruitmentPopulation.Field, NormalizationMode.Per60, EligibilityPreset.Large, CancellationToken.None);

        Assert.Single(model.Cohort.Excluded);
        // 30 × 10 timed of 300 played, plus 2 of 10 → 302 / 310.
        Assert.NotNull(model.Cohort.TimeCoverage);
        Assert.Equal(302.0 / 310.0, model.Cohort.TimeCoverage!.Value, 12);
        service.Dispose();
    }

    // ── Dispose ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Dispose_UnsubscribesFromScopeChanged()
    {
        var (service, _, scope) = Create(OneLoad(FieldCohort(40)));

        // Load once first so the handler has a remembered key to compare Current
        // against. Without it the key is still null, OnScopeChanged returns before the
        // comparison, and the assertion below would be satisfied by any Changed fire
        // rather than by a key-field change.
        await service.GetRawAsync(CancellationToken.None);

        scope.Update(ScopeA with { Days = ["J2"] });
        long afterChange = service.ScopeGeneration;
        Assert.True(afterChange > 0, "A key-field scope change must bump the generation.");

        service.Dispose();
        scope.Update(ScopeA with { Days = ["J3"] });

        Assert.Equal(afterChange, service.ScopeGeneration);
    }

    // ── Multi-value cache key correctness (Task 13b) ─────────────────────────

    /// <summary>
    /// Two scopes that differ only in one competition id — {1,2} vs {1,3} — must
    /// produce different cache keys and therefore invalidate the cache.  The old
    /// scalar RawKey took only the first element of each list, so CompetitionIds=[1,2]
    /// and CompetitionIds=[1,3] both became CompetitionId=null and collided.
    /// RED until RawKey holds full lists with content equality.
    /// </summary>
    [Fact]
    public async Task BuildRawKey_DifferentMultiValueCompetitions_InvalidateCache()
    {
        var scopeA = new AnalysisScopeSnapshot([1, 2], [], [], [], [], ["2025-2026"], [], []);
        var scopeB = new AnalysisScopeSnapshot([1, 3], [], [], [], [], ["2025-2026"], [], []);

        var players = FieldCohort(40);
        var (service, _, scope) = Create(OneLoad(players), scopeA);

        // Establish the initial key by loading once.
        await service.GetRawAsync(CancellationToken.None);
        long genAfterLoad = service.ScopeGeneration;

        // Switch to a scope that differs only in the second competition id.
        scope.Update(scopeB);
        long genAfterSwitch = service.ScopeGeneration;

        Assert.True(genAfterSwitch > genAfterLoad,
            "Switching CompetitionIds from {1,2} to {1,3} must invalidate the cache. " +
            "The old RawKey(int? CompetitionId, ...) mapped both to null and allowed a stale result.");

        service.Dispose();
    }

    /// <summary>
    /// An empty scope and a two-competition scope must produce different keys.
    /// The old RawKey produced CompetitionId=null for both, letting the two collide.
    /// </summary>
    [Fact]
    public async Task BuildRawKey_EmptyVersusMultiValueCompetitions_InvalidateCache()
    {
        var scopeEmpty = new AnalysisScopeSnapshot([], [], [], [], [], ["2025-2026"], [], []);
        var scopeTwo   = new AnalysisScopeSnapshot([1, 2], [], [], [], [], ["2025-2026"], [], []);

        var players = FieldCohort(40);
        var (service, _, scope) = Create(OneLoad(players), scopeEmpty);

        await service.GetRawAsync(CancellationToken.None);
        long genAfterLoad = service.ScopeGeneration;

        scope.Update(scopeTwo);
        long genAfterSwitch = service.ScopeGeneration;

        Assert.True(genAfterSwitch > genAfterLoad,
            "Switching from no-competition to CompetitionIds={1,2} must invalidate the cache.");

        service.Dispose();
    }
}
