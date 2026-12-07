using HandWStat.Models.Contracts;

namespace HandWStat.Models.Analytics;

public sealed class DashboardFilterState
{
    // ── Plural dimensions (multi-select) ──────────────────────────────────────
    public List<int> CompetitionIds { get; set; } = [];
    public List<int> TeamIds { get; set; } = [];
    // Not a bug: nothing writes PositionIds or Months. The dashboard has no position or
    // month chip group, and adding one is a UI addition rather than part of the
    // multi-select migration, so it is left to a product decision. They are forwarded to
    // the API if ever populated; until then the dashboard publishes neither dimension and
    // forwards the shared selection untouched (see Home.razor.cs PublishGlobalScope).
    public List<int> PositionIds { get; set; } = [];
    public List<string> Seasons { get; set; } = [];
    public List<string> Days { get; set; } = [];
    public List<string> Months { get; set; } = [];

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

    /// <summary>
    /// The filter state as an API query. The plural fields carry the whole selection;
    /// WithScalarShorthand fills the scalar form as a safety net for any surface that
    /// might still be reached by an older API path — the API has been fully converted to
    /// plural fields, so the scalar is now redundant but harmless.
    /// </summary>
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
        }.WithScalarShorthand();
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
