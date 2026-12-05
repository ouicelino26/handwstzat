using HandWStat.Models.Contracts;
using HandWStat.Services.Analytics;

namespace HandWStat.Models.Analytics;

// ──────────────────────────────────────────────────────────────────────────────
// Domain types — consumed by Tasks 5 to 11
// ──────────────────────────────────────────────────────────────────────────────

public enum LegendsCategory { Scorers, Assists, Defense, Goalkeepers }

public sealed record LegendsMetricChip(string Label, string Value);

public sealed record LegendsRankingRow(
    int Rank,
    PlayerGlobalStatsDto Player,
    int Value,
    double GaugeRatio,
    IReadOnlyList<LegendsMetricChip> Context);

public sealed record LegendsCategoryBoard(
    LegendsCategory Category,
    string Label,
    string Unit,
    PlayerGlobalStatsDto? Champion,
    int ChampionValue,
    IReadOnlyList<LegendsRankingRow> Rows);

public sealed record LegendsTheLegend(
    PlayerGlobalStatsDto Player,
    LegendsCategory Category,
    int Value,
    string Unit,
    double DominanceRatio,
    IReadOnlyList<LegendsMetricChip> Context);

public sealed record LegendsRecord(
    string Label,
    string Value,
    string Unit,
    string Holder,
    string Context);

public sealed record LegendsBoard(
    LegendsTheLegend? TheLegend,
    IReadOnlyList<PlayerGlobalStatsDto> Podium,
    IReadOnlyDictionary<LegendsCategory, LegendsCategoryBoard> Categories,
    IReadOnlyList<LegendsRecord> Records,
    int AthleteCount,
    int TotalGoals,
    int TotalMatches);

// ──────────────────────────────────────────────────────────────────────────────
// Builder — pure static, no I/O, fully testable
// ──────────────────────────────────────────────────────────────────────────────

public static class LegendsBoardBuilder
{
    public const int WallSize = 20;
    public const int MinShotSample = 20;
    public const int MinShotsFacedSample = 20;

    public static LegendsBoard Build(IReadOnlyList<PlayerGlobalStatsDto> players)
    {
        var categories = new Dictionary<LegendsCategory, LegendsCategoryBoard>
        {
            [LegendsCategory.Scorers]     = BuildCategory(LegendsCategory.Scorers, players),
            [LegendsCategory.Assists]     = BuildCategory(LegendsCategory.Assists, players),
            [LegendsCategory.Defense]     = BuildCategory(LegendsCategory.Defense, players),
            [LegendsCategory.Goalkeepers] = BuildCategory(LegendsCategory.Goalkeepers, players),
        };

        var podium = players
            .Where(p => !p.IsGoalkeeper)
            .OrderByDescending(p => p.TotalGoals)
            .ThenBy(p => p.PlayerId)
            .Take(3)
            .ToList();

        return new LegendsBoard(
            TheLegend: null,
            Podium: podium,
            Categories: categories,
            Records: [],
            AthleteCount: players.Count,
            TotalGoals: players.Sum(p => p.TotalGoals),
            TotalMatches: players.Sum(p => p.MatchesPlayed));
    }

    // ── Category builder ─────────────────────────────────────────────────────

    private static LegendsCategoryBoard BuildCategory(
        LegendsCategory category,
        IReadOnlyList<PlayerGlobalStatsDto> players)
    {
        var (label, unit, filtered, sortKey) = GetCategorySpec(category, players);

        var sorted = filtered
            .OrderByDescending(sortKey)
            .ThenBy(p => p.PlayerId)
            .Take(WallSize)
            .ToList();

        var leaderValue = sorted.Count > 0 ? sortKey(sorted[0]) : 0;

        var rows = sorted
            .Select((p, idx) => new LegendsRankingRow(
                Rank: idx + 1,
                Player: p,
                Value: sortKey(p),
                GaugeRatio: leaderValue > 0 ? sortKey(p) / (double)leaderValue : 0.0,
                Context: BuildChips(category, p)))
            .ToList();

        return new LegendsCategoryBoard(
            Category: category,
            Label: label,
            Unit: unit,
            Champion: sorted.Count > 0 ? sorted[0] : null,
            ChampionValue: leaderValue,
            Rows: rows);
    }

    private static (string Label, string Unit, IEnumerable<PlayerGlobalStatsDto> Filtered,
        Func<PlayerGlobalStatsDto, int> SortKey)
        GetCategorySpec(LegendsCategory category, IReadOnlyList<PlayerGlobalStatsDto> players) =>
        category switch
        {
            LegendsCategory.Scorers => (
                "Buteuses", "buts",
                players.Where(p => !p.IsGoalkeeper),
                p => p.TotalGoals),
            LegendsCategory.Assists => (
                "Passeuses", "passes",
                players,
                p => p.AssistCount),
            LegendsCategory.Defense => (
                "Défenseuses", "interceptions",
                players.Where(p => !p.IsGoalkeeper),
                p => p.InterceptionCount),
            LegendsCategory.Goalkeepers => (
                "Gardiennes", "arrêts",
                players.Where(p => p.IsGoalkeeper),
                p => p.SaveCount),
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };

    // ── Context chips ────────────────────────────────────────────────────────

    private static IReadOnlyList<LegendsMetricChip> BuildChips(
        LegendsCategory category,
        PlayerGlobalStatsDto p)
    {
        var chips = new List<LegendsMetricChip>();

        switch (category)
        {
            case LegendsCategory.Scorers:
                if (p.PenaltyGoalCount > 0)
                    chips.Add(new("buts 7m", p.PenaltyGoalCount.ToString()));
                if (p.PenaltiesWonCount > 0)
                    chips.Add(new("7m obtenus", p.PenaltiesWonCount.ToString()));
                chips.Add(new("réussite", ShotRateChipValue(p)));
                break;

            case LegendsCategory.Assists:
                if (p.TotalGoals > 0)
                    chips.Add(new("buts", p.TotalGoals.ToString()));
                if (p.PenaltiesWonCount > 0)
                    chips.Add(new("7m obtenus", p.PenaltiesWonCount.ToString()));
                break;

            case LegendsCategory.Defense:
                if (p.CounterCount > 0)
                    chips.Add(new("contres", p.CounterCount.ToString()));
                if (p.ForcedPassageCount > 0)
                    chips.Add(new("PF provoqués", p.ForcedPassageCount.ToString()));
                break;

            case LegendsCategory.Goalkeepers:
                chips.Add(new("% d'arrêts", GkRateChipValue(p)));
                if (p.PenaltySaveCount > 0)
                    chips.Add(new("arrêts 7m", p.PenaltySaveCount.ToString()));
                break;
        }

        return chips;
    }

    private static string ShotRateChipValue(PlayerGlobalStatsDto p)
    {
        var result = AnalyticsQualityPolicy.EvaluateTier(
            quality: null,
            sampleCount: p.ShotAttempts,
            minSample: MinShotSample,
            denominator: p.ShotAttempts);
        return AnalyticsQualityPolicy.ShouldShow(result, AnalyticsDisplayContext.Rankings)
            ? $"{p.ShotSuccessRate:0.#} %"
            : "—";
    }

    private static string GkRateChipValue(PlayerGlobalStatsDto p)
    {
        var result = AnalyticsQualityPolicy.EvaluateTier(
            quality: null,
            sampleCount: p.ShotsFaced,
            minSample: MinShotsFacedSample,
            denominator: p.ShotsFaced);
        return AnalyticsQualityPolicy.ShouldShow(result, AnalyticsDisplayContext.Rankings)
            ? $"{p.GoalkeeperSaveRate:0.#} %"
            : "—";
    }
}
