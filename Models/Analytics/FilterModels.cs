using HandWStat.Models.Contracts;

namespace HandWStat.Models.Analytics;

public sealed class DashboardFilterState
{
    // ── Plural dimensions (multi-select) ──────────────────────────────────────
    public List<int> CompetitionIds { get; set; } = [];
    public List<int> TeamIds { get; set; } = [];
    public List<int> PositionIds { get; set; } = [];
    public List<string> Seasons { get; set; } = [];
    public List<string> Days { get; set; } = [];
    public List<string> Months { get; set; } = [];

    // ── Task 13: single-select adapters — remove once Dashboard.razor uses multi-select pickers ──
    public int? CompetitionId
    {
        get => CompetitionIds.Count == 1 ? CompetitionIds[0] : null;
        set { CompetitionIds.Clear(); if (value.HasValue) CompetitionIds.Add(value.Value); }
    }

    public int? TeamId
    {
        get => TeamIds.Count == 1 ? TeamIds[0] : null;
        set { TeamIds.Clear(); if (value.HasValue) TeamIds.Add(value.Value); }
    }

    public string? Season
    {
        get => Seasons.Count == 1 ? Seasons[0] : null;
        set { Seasons.Clear(); if (!string.IsNullOrWhiteSpace(value)) Seasons.Add(value); }
    }

    public string? Day
    {
        get => Days.Count == 1 ? Days[0] : null;
        set { Days.Clear(); if (!string.IsNullOrWhiteSpace(value)) Days.Add(value); }
    }

    // ── Unchanged scalar fields ───────────────────────────────────────────────
    public int? MatchId { get; set; }
    public int? Year { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int? AttackId { get; set; }
    public int? DefenseId { get; set; }
    public string? Trigger { get; set; }
    public string? ShootShade { get; set; }
    public string RankingMetric { get; set; } = "goals";
    public int Top { get; set; } = 8;
    public int? SpotlightPlayerId { get; set; }

    public StatsQueryOptionsDto ToStatsQueryOptions()
    {
        return new StatsQueryOptionsDto
        {
            CompetitionIds = CompetitionIds,
            TeamIds        = TeamIds,
            PositionIds    = PositionIds,
            Seasons        = Seasons,
            Days           = Days,
            Months         = Months,
            MatchId        = MatchId,
            Year           = Year,
            From           = From,
            To             = To,
            AttackId       = AttackId,
            DefenseId      = DefenseId,
            Trigger        = Trigger,
            ShootShade     = ShootShade,
        };
    }
}

public sealed record AnalyticsReferenceData(
    IReadOnlyList<CompetitionDto> Competitions,
    IReadOnlyList<TeamDto> Teams,
    IReadOnlyList<LookupItemDto> Positions,
    IReadOnlyList<LookupItemDto> Events,
    IReadOnlyList<LookupItemDto> Attacks,
    IReadOnlyList<LookupItemDto> Defenses,
    IReadOnlyList<LookupItemDto> Nationalities)
{
    public static AnalyticsReferenceData Empty { get; } = new(
        [],
        [],
        [],
        [],
        [],
        [],
        []);
}

public sealed record RankingMetricOption(string Value, string Label);

public static class RankingMetricCatalog
{
    public static IReadOnlyList<RankingMetricOption> Default { get; } =
    [
        new("goals", "Buts"),
        new("saves", "Arrets"),
        new("shotsuccess", "Taux reussite tir"),
        new("assists", "Passes decisives"),
        new("interceptions", "Interceptions"),
        new("saverate", "Taux d'arret"),
        new("turnovers", "Pertes de balle"),
        new("sanctions", "Sanctions"),
        new("penaltysuccess", "Taux penalty")
    ];
}
