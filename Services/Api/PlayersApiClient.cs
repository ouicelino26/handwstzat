using HandWStat.Configuration;
using HandWStat.Models.Contracts;

namespace HandWStat.Services.Api;

public sealed class PlayersApiClient : ApiClientBase
{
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
            .Add("pageSize", pageSize);

        return GetListAsync<PlayerListItemDto>("api/Players", query, cancellationToken);
    }

    /// <summary>
    /// The player directory for a cumulated multi-value scope.
    ///
    /// api/Players takes one competition, one season and one day, and filters those three
    /// through a match-context EXISTS, so they are expanded into the cross-product of the
    /// selected values and the results unioned: a player in the scope is one who has a
    /// match in (a selected competition AND a selected season AND a selected day), which
    /// is exactly the union of the per-combination calls. Empty means no constraint on
    /// that dimension, so a scope with nothing selected is a single unconstrained call.
    ///
    /// <paramref name="teamIds"/> and <paramref name="positionIds"/> are applied here
    /// rather than on the server: api/Players filters them on the very player columns the
    /// DTO carries back, so the outcome is identical without multiplying the call count.
    /// </summary>
    public async Task<IReadOnlyList<PlayerListItemDto>> GetPlayersInScopeAsync(
        IReadOnlyList<int> competitionIds,
        IReadOnlyList<int> teamIds,
        IReadOnlyList<int> positionIds,
        IReadOnlyList<string> seasons,
        IReadOnlyList<string> days,
        int? year = null,
        string? search = null,
        int pageSize = 250,
        CancellationToken cancellationToken = default)
    {
        // A null entry stands for "this dimension puts no constraint on the request".
        var competitionSlots = competitionIds.Count > 0 ? competitionIds.Cast<int?>().ToList() : [null];
        var seasonSlots      = seasons.Count > 0        ? seasons.Cast<string?>().ToList()     : [null];
        var daySlots         = days.Count > 0           ? days.Cast<string?>().ToList()        : [null];

        var requests = from competitionId in competitionSlots
                       from season in seasonSlots
                       from day in daySlots
                       select GetPlayersAsync(
                           competitionId: competitionId,
                           year: year,
                           season: season,
                           day: day,
                           search: search,
                           pageSize: pageSize,
                           cancellationToken: cancellationToken);

        var batches = await Task.WhenAll(requests);

        var teamFilter = new HashSet<int>(teamIds);
        var positionFilter = new HashSet<int>(positionIds);

        // Deliberately not re-sorted. The server orders by surname then first name, and the
        // DTO only carries "Name Surname" joined, so any client sort would silently reorder
        // the list by first name. GroupBy keeps first-appearance order, so a single request
        // — the usual case — comes back in exactly the server's order, and extra batches
        // append only the players they alone contribute.
        return batches
            .SelectMany(batch => batch)
            .Where(player => teamFilter.Count == 0
                || (player.TeamId.HasValue && teamFilter.Contains(player.TeamId.Value)))
            .Where(player => positionFilter.Count == 0
                || (player.PositionId.HasValue && positionFilter.Contains(player.PositionId.Value)))
            .GroupBy(player => player.PlayerId)
            .Select(group => group.First())
            .ToList();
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
