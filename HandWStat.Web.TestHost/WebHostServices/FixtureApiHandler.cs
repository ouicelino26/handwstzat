using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HandWStat.Models.Contracts;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace HandWStat.Web.TestHost.WebHostServices;

/// <summary>
/// Terminal <see cref="HttpMessageHandler"/> that answers the HandWStat API from
/// <see cref="FixtureFilterDataset"/> when HANDWSTAT_VISUAL_FIXTURE=1.
///
/// Why intercept at the handler rather than stub the services: ReferenceDataService is
/// sealed and the eight API clients are sealed too, so there is no seam above them. One
/// handler under the single HttpClient the host registers covers all of them at once and
/// leaves every service, cache and client code path exactly as it runs in production —
/// which is the point of a rendering preview.
///
/// Unknown routes answer 200 with the JSON literal <c>null</c> rather than 404 or an
/// empty array. A GetAsync caller then sees null, which every page already handles, and
/// a GetListAsync caller gets the project's own ApiRequestException("API_NULL_RESPONSE")
/// instead of a JSON deserialisation crash. Either way an unmapped route degrades into a
/// state the page knows how to render, and the path is logged so the gap is visible.
/// </summary>
internal sealed class FixtureApiHandler : HttpMessageHandler
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly ILogger<FixtureApiHandler> _logger;

    public FixtureApiHandler(ILogger<FixtureApiHandler> logger) => _logger = logger;

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var path = NormalizePath(request.RequestUri?.AbsolutePath);
        var query = QueryHelpers.ParseQuery(request.RequestUri?.Query ?? string.Empty);

        _logger.LogInformation("[fixture] {Method} {Path}{Query}", request.Method, path, request.RequestUri?.Query);

        return Task.FromResult(Route(path, query));
    }

    /// <summary>
    /// Reduces a request URI to the single "api/..." route the clients name.
    ///
    /// ApiSettings.DefaultBaseUrl already ends in "/api/" while every client passes a
    /// relative path that starts with "api/" again, so the composed absolute path is
    /// "/api/api/Competitions". Matching on the segment after the last "api/" keeps the
    /// fixture working for both compositions rather than pinning today's duplication.
    /// </summary>
    private static string NormalizePath(string? absolutePath)
    {
        var path = absolutePath?.Trim('/') ?? string.Empty;
        var lastApi = path.LastIndexOf("api/", StringComparison.OrdinalIgnoreCase);
        return lastApi < 0 ? path : "api/" + path[(lastApi + 4)..];
    }

    private HttpResponseMessage Route(string path, Dictionary<string, StringValues> query)
    {
        switch (path.ToLowerInvariant())
        {
            case "api/competitions":
                return Json(FixtureFilterDataset.Competitions);

            case "api/teams":
                return Json(FixtureFilterDataset.Teams);

            case "api/lookups/positions":
                return Json(FixtureFilterDataset.Positions);

            case "api/lookups/events":
                return Json(FixtureFilterDataset.Events);

            case "api/lookups/attacks":
                return Json(FixtureFilterDataset.Attacks);

            case "api/lookups/defenses":
                return Json(FixtureFilterDataset.Defenses);

            case "api/lookups/nationalities":
                return Json(FixtureFilterDataset.Nationalities);

            case "api/matches":
                return Json(FilterMatches(query));

            case "api/players":
                return Json(FilterPlayers(query));

            // The two endpoints the Scouting page builds its cohort from. They used to
            // answer empty / unmapped, which left that page permanently in its "no player
            // in this scope" state — so its three sub-tabs, cluster map and result cards
            // had never been rendered in a browser at all, only in bUnit, which shows
            // neither layout nor density.
            case "api/stats/players":
                return Json(FixtureScoutingDataset.Globals);

            case "api/stats/compare/players":
                return Json(FixtureScoutingDataset.Compare);

            // Rankings stay legitimately empty: the filter bars are built from reference
            // data and the match list, not from statistics.
            case "api/stats/rankings":
                return Json(Array.Empty<object>());

            default:
                _logger.LogWarning("[fixture] unmapped route {Path} — answering JSON null", path);
                return Literal("null");
        }
    }

    /// <summary>
    /// Mirrors the scalar filters api/Matches accepts, so a page that narrows server-side
    /// (Export passes a single teamId and season) sees the same shape it sees in production
    /// instead of an unfiltered list.
    /// </summary>
    private static List<MatchListItemDto> FilterMatches(Dictionary<string, StringValues> query)
    {
        IEnumerable<MatchListItemDto> matches = FixtureFilterDataset.Matches;

        if (TryInt(query, "competitionId", out var competitionId))
            matches = matches.Where(m => m.CompetitionId == competitionId);

        if (TryInt(query, "teamId", out var teamId))
            matches = matches.Where(m => m.Team1Id == teamId || m.Team2Id == teamId);

        if (TryInt(query, "year", out var year))
            matches = matches.Where(m => m.Date.HasValue && m.Date.Value.Year == year);

        if (TryText(query, "season", out var season))
            matches = matches.Where(m => string.Equals(m.Season, season, StringComparison.OrdinalIgnoreCase));

        if (TryText(query, "day", out var day))
            matches = matches.Where(m => string.Equals(m.Day, day, StringComparison.OrdinalIgnoreCase));

        return Paginate(matches, query);
    }

    /// <summary>
    /// api/Players filters season and day through a match-context EXISTS on the server.
    /// Every fixture player is on Villeurbanne, which plays in all three seasons and on
    /// every day, so that EXISTS is satisfied for any of them — the fixture therefore only
    /// has to honour the filters that act on the player's own columns.
    /// </summary>
    private static List<PlayerListItemDto> FilterPlayers(Dictionary<string, StringValues> query)
    {
        IEnumerable<PlayerListItemDto> players = FixtureFilterDataset.Players;

        if (TryInt(query, "teamId", out var teamId))
            players = players.Where(p => p.TeamId == teamId);

        if (TryInt(query, "positionId", out var positionId))
            players = players.Where(p => p.PositionId == positionId);

        if (TryText(query, "search", out var search))
            players = players.Where(p => p.FullName.Contains(search, StringComparison.OrdinalIgnoreCase));

        return Paginate(players, query);
    }

    /// <summary>
    /// Honours page/pageSize. GetAllMatchesAsync stops when a batch is shorter than the
    /// page size, so a handler that ignored paging and returned the full list on every
    /// page would loop forever once the list reached the page size.
    /// </summary>
    private static List<T> Paginate<T>(IEnumerable<T> items, Dictionary<string, StringValues> query)
    {
        var page = TryInt(query, "page", out var p) && p > 0 ? p : 1;
        var pageSize = TryInt(query, "pageSize", out var s) && s > 0 ? s : 250;
        return items.Skip((page - 1) * pageSize).Take(pageSize).ToList();
    }

    private static bool TryInt(Dictionary<string, StringValues> query, string key, out int value)
    {
        value = 0;
        return query.TryGetValue(key, out var raw) && int.TryParse(raw.ToString(), out value);
    }

    private static bool TryText(Dictionary<string, StringValues> query, string key, out string value)
    {
        value = query.TryGetValue(key, out var raw) ? raw.ToString() : string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static HttpResponseMessage Json<T>(T payload) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(payload, options: SerializerOptions) };

    private static HttpResponseMessage Literal(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
}
