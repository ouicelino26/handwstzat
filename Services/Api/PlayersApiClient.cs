using HandWStat.Configuration;
using HandWStat.Models.Contracts;

namespace HandWStat.Services.Api;

public sealed class PlayersApiClient : ApiClientBase
{
    /// <summary>
    /// The largest page api/Players will serve: <c>PlayersController.GetPlayers</c> clamps
    /// <c>pageSize</c> to [1, 500]. Asking for more is not an error, it is simply capped,
    /// so a caller that wants a whole filtered directory asks for this.
    /// </summary>
    public const int MaxPageSize = 500;

    public PlayersApiClient(HttpClient httpClient, ApiSettings settings, IApiAuthService authService)
        : base(httpClient, settings, authService)
    {
    }

    public Task<IReadOnlyList<PlayerListItemDto>> GetPlayersAsync(
        int? teamId = null,
        int? positionId = null,
        int? competitionId = null,
        int? year = null,
        string? season = null,
        string? day = null,
        string? search = null,
        int page = 1,
        int pageSize = 250,
        // --- Plural (multi-select) parameters, matching PlayersController.GetPlayers ---
        IEnumerable<int>? competitionIds = null,
        IEnumerable<int>? teamIds = null,
        IEnumerable<int>? positionIds = null,
        IEnumerable<string>? seasons = null,
        IEnumerable<string>? days = null,
        CancellationToken cancellationToken = default)
    {
        var query = new ApiQueryBuilder()
            .Add("teamId", teamId)
            .Add("positionId", positionId)
            .Add("competitionId", competitionId)
            .Add("year", year)
            .Add("season", season)
            .Add("day", day)
            .Add("search", search)
            .Add("page", page)
            .Add("pageSize", pageSize)
            .AddCsv("competitionIds", competitionIds)
            .AddCsv("teamIds", teamIds)
            .AddCsv("positionIds", positionIds)
            .AddCsv("seasons", seasons)
            .AddCsv("days", days);

        return GetListAsync<PlayerListItemDto>("api/Players", query, cancellationToken);
    }

    /// <summary>
    /// The player directory for a cumulated multi-value scope: one request, every
    /// dimension filtered by the server before it paginates.
    ///
    /// api/Players accepts all five dimensions in their plural CSV form and applies them
    /// inside <c>BuildPlayersQuery</c>, ahead of the <c>Skip</c>/<c>Take</c>. Filtering
    /// <paramref name="teamIds"/> or <paramref name="positionIds"/> client-side instead
    /// would silently truncate the roster: the server would return the first page of the
    /// unfiltered table and the filter would only ever see those rows, so a player of the
    /// selected team sorting after the page cut would simply not exist for the caller.
    ///
    /// Empty means no constraint on that dimension, so a scope with nothing selected is
    /// one unconstrained call.
    ///
    /// <c>months</c> is deliberately absent: the player directory has no month dimension
    /// on the server (api/Players filters the match context on competition, season and
    /// day only), so a month selection cannot narrow this list.
    /// </summary>
    public Task<IReadOnlyList<PlayerListItemDto>> GetPlayersInScopeAsync(
        IReadOnlyList<int> competitionIds,
        IReadOnlyList<int> teamIds,
        IReadOnlyList<int> positionIds,
        IReadOnlyList<string> seasons,
        IReadOnlyList<string> days,
        int? year = null,
        string? search = null,
        int pageSize = MaxPageSize,
        CancellationToken cancellationToken = default)
    {
        // Not re-sorted: the server orders by surname then first name, and the DTO only
        // carries "Name Surname" joined, so any client sort would reorder by first name.
        return GetPlayersAsync(
            year: year,
            search: search,
            pageSize: pageSize,
            competitionIds: competitionIds,
            teamIds: teamIds,
            positionIds: positionIds,
            seasons: seasons,
            days: days,
            cancellationToken: cancellationToken);
    }

    public Task<PlayerListItemDto?> GetPlayerAsync(int playerId, CancellationToken cancellationToken = default)
    {
        return GetAsync<PlayerListItemDto>($"api/Players/{playerId}", cancellationToken: cancellationToken);
    }

    public Task<PlayerProfileDto?> GetPlayerProfileAsync(int playerId, StatsQueryOptionsDto? options = null, CancellationToken cancellationToken = default)
    {
        return GetAsync<PlayerProfileDto>($"api/Players/{playerId}/profile", ApiQueryBuilder.FromStatsOptions(options), cancellationToken);
    }

    public Task<IReadOnlyList<PlayerMatchItemDto>> GetPlayerMatchesAsync(int playerId, StatsQueryOptionsDto? options = null, CancellationToken cancellationToken = default)
    {
        return GetListAsync<PlayerMatchItemDto>($"api/Players/{playerId}/matches", ApiQueryBuilder.FromStatsOptions(options), cancellationToken);
    }

    public Task<PositionProfileResponseDto?> GetPlayerPositionProfileAsync(int playerId, StatsQueryOptionsDto? options = null, CancellationToken cancellationToken = default)
    {
        return GetAsync<PositionProfileResponseDto>($"api/Players/{playerId}/position-profile", ApiQueryBuilder.FromStatsOptions(options), cancellationToken);
    }

    public Task<PositionProfileResponseDto?> ComparePositionProfilesAsync(PositionProfileCompareRequestDto request, CancellationToken cancellationToken = default)
    {
        return PostAsync<PositionProfileCompareRequestDto, PositionProfileResponseDto>("api/Players/position-profile/compare", request, cancellationToken);
    }
}
