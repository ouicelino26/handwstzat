using System.Collections.Specialized;
using System.Net;
using System.Text;
using System.Web;
using HandWStat.Configuration;
using HandWStat.Models.Contracts;
using HandWStat.Services.Api;

namespace HandWStat.Tests;

/// <summary>
/// <see cref="PlayersApiClient.GetPlayersInScopeAsync"/> against a stand-in for
/// api/Players that behaves like the real controller: it applies every filter it is
/// given and only then paginates. A client that filters after the page cut returns a
/// truncated roster here, which is exactly the regression these tests pin.
/// </summary>
public sealed class PlayersApiClientScopeTests
{
    // ── a stand-in for api/Players ────────────────────────────────────────────

    /// <summary>
    /// Mirrors <c>PlayersController.GetPlayers</c>: filter on the plural CSV parameters,
    /// order by surname, then <c>Skip</c>/<c>Take</c> — in that order, and with
    /// <c>pageSize</c> clamped to [1, 500] the way the controller clamps it.
    /// </summary>
    private sealed class PlayersEndpointStub : HttpMessageHandler
    {
        private readonly IReadOnlyList<PlayerListItemDto> _table;

        /// <summary>One parsed query string per request received, in arrival order.</summary>
        public List<NameValueCollection> Queries { get; } = [];

        public PlayersEndpointStub(IReadOnlyList<PlayerListItemDto> table) => _table = table;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = HttpUtility.ParseQueryString(request.RequestUri!.Query);
            Queries.Add(query);

            var teamIds = Ids(query, "teamIds");
            var positionIds = Ids(query, "positionIds");

            var rows = _table.AsEnumerable();

            if (teamIds.Count > 0)
                rows = rows.Where(player => player.TeamId.HasValue && teamIds.Contains(player.TeamId.Value));

            if (positionIds.Count > 0)
                rows = rows.Where(player => player.PositionId.HasValue && positionIds.Contains(player.PositionId.Value));

            var page = int.TryParse(query["page"], out var requestedPage) ? Math.Max(1, requestedPage) : 1;
            var pageSize = int.TryParse(query["pageSize"], out var requestedSize) ? Math.Clamp(requestedSize, 1, 500) : 250;

            var payload = rows
                .OrderBy(player => player.FullName, StringComparer.Ordinal)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ApiTestHelpers.Serialize(payload), Encoding.UTF8, "application/json")
            });
        }

        private static HashSet<int> Ids(NameValueCollection query, string key) =>
            [.. (query[key] ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(int.Parse)];
    }

    /// <summary>
    /// 600 players whose names sort in id order, so "sorts after the page cut" is simply
    /// "has a high id". Every third player belongs to team 7, which puts most of that
    /// roster past the first 250 rows of the unfiltered table.
    /// </summary>
    private static List<PlayerListItemDto> BuildTable() =>
        [.. Enumerable.Range(1, 600).Select(id => new PlayerListItemDto
        {
            PlayerId = id,
            FullName = $"P{id:D4}",
            TeamId = id % 3 == 0 ? 7 : 2,
            PositionId = id % 5 == 0 ? 4 : 1
        })];

    private static (PlayersApiClient client, PlayersEndpointStub stub) Create()
    {
        var stub = new PlayersEndpointStub(BuildTable());
        var http = new HttpClient(stub) { BaseAddress = new Uri("http://test/") };
        return (new PlayersApiClient(http, new ApiSettings { BaseUrl = "http://test/" }, new StubAuthService()), stub);
    }

    // ── the truncation regression ─────────────────────────────────────────────

    [Fact]
    public async Task GetPlayersInScope_OneTeamAndNothingElse_ReturnsTheWholeRoster()
    {
        // The Role-benchmark scenario: pick one team, leave competition, season, day and
        // position empty. Filtering the team client-side over page one of the unfiltered
        // table would return only the team-7 players among the first 250 rows — 83 of 200.
        var (client, stub) = Create();

        var roster = await client.GetPlayersInScopeAsync(
            competitionIds: [],
            teamIds: [7],
            positionIds: [],
            seasons: [],
            days: []);

        var query = Assert.Single(stub.Queries);
        Assert.Equal("7", query["teamIds"]);

        // The count the endpoint itself reports for api/Players?teamIds=7, not page 1 of 250.
        var direct = await client.GetPlayersAsync(teamIds: [7], pageSize: PlayersApiClient.MaxPageSize);

        Assert.Equal(200, direct.Count);
        Assert.Equal(direct.Count, roster.Count);
        Assert.Contains(600, roster.Select(player => player.PlayerId));
        Assert.All(roster, player => Assert.Equal(7, player.TeamId));
    }

    [Fact]
    public async Task GetPlayersInScope_TeamAndPosition_FiltersBothOnTheServer()
    {
        var (client, stub) = Create();

        var roster = await client.GetPlayersInScopeAsync(
            competitionIds: [],
            teamIds: [7],
            positionIds: [4],
            seasons: [],
            days: []);

        // Multiples of 3 (team 7) that are also multiples of 5 (position 4): 15, 30 … 600.
        Assert.Equal(40, roster.Count);
        Assert.All(roster, player => Assert.Equal(0, player.PlayerId % 15));

        var query = Assert.Single(stub.Queries);
        Assert.Equal("7", query["teamIds"]);
        Assert.Equal("4", query["positionIds"]);
    }

    // ── the fan-out regression ────────────────────────────────────────────────

    [Fact]
    public async Task GetPlayersInScope_ManyValuesPerDimension_SendsOneRequest()
    {
        // Three competitions × three seasons × two days used to be 18 concurrent requests
        // from a single chip click, each running a correlated EXISTS over matchevents.
        var (client, stub) = Create();

        await client.GetPlayersInScopeAsync(
            competitionIds: [1, 2, 3],
            teamIds: [2, 7],
            positionIds: [],
            seasons: ["2023-2024", "2024-2025", "2025-2026"],
            days: ["J1", "J2"]);

        var query = Assert.Single(stub.Queries);
        Assert.Equal("1,2,3", query["competitionIds"]);
        Assert.Equal("2,7", query["teamIds"]);
        Assert.Equal("2023-2024,2024-2025,2025-2026", query["seasons"]);
        Assert.Equal("J1,J2", query["days"]);
    }

    [Fact]
    public async Task GetPlayersInScope_EmptyScope_SendsOneUnconstrainedRequest()
    {
        var (client, stub) = Create();

        var roster = await client.GetPlayersInScopeAsync(
            competitionIds: [],
            teamIds: [],
            positionIds: [],
            seasons: [],
            days: []);

        // Empty means no constraint, never an empty result: a full page comes back.
        Assert.Equal(PlayersApiClient.MaxPageSize, roster.Count);

        var query = Assert.Single(stub.Queries);
        Assert.DoesNotContain("teamIds", query.AllKeys);
        Assert.DoesNotContain("positionIds", query.AllKeys);
        Assert.DoesNotContain("competitionIds", query.AllKeys);
        Assert.DoesNotContain("seasons", query.AllKeys);
        Assert.DoesNotContain("days", query.AllKeys);
    }

    [Fact]
    public async Task GetPlayersInScope_NeverSendsAMonthParameter()
    {
        // api/Players has no month dimension; emitting one would be silently ignored and
        // would suggest to the next reader that the directory honours a month selection.
        var (client, stub) = Create();

        await client.GetPlayersInScopeAsync(
            competitionIds: [1],
            teamIds: [],
            positionIds: [],
            seasons: ["2025-2026"],
            days: []);

        Assert.DoesNotContain("months", Assert.Single(stub.Queries).AllKeys);
    }
}
