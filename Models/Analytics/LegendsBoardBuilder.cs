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
    IReadOnlyList<LegendsMetricChip> Context,
    string ContextLine);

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
    public const int MinCategorySize = 5;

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
            TheLegend: BuildTheLegend(players),
            Podium: podium,
            Categories: categories,
            Records: BuildRecords(players),
            AthleteCount: players.Count,
            TotalGoals: players.Sum(p => p.TotalGoals),
            TotalMatches: players.Sum(p => p.MatchesPlayed));
    }

    // ── Record Book ──────────────────────────────────────────────────────────

    private static IReadOnlyList<LegendsRecord> BuildRecords(IReadOnlyList<PlayerGlobalStatsDto> players)
    {
        var records = new List<LegendsRecord>(9);

        // ── Four category-aligned records ───────────────────────────────────
        // Delegate pool, sort key, and unit to GetCategorySpec so that scope
        // and unit cannot silently diverge from the category wall definitions.
        // A card is omitted when its record value is zero (or no eligible holder).

        var (_, scorersUnit, scorersPool, scorersSortKey) = GetCategorySpec(LegendsCategory.Scorers, players);
        TryAddRecord(records, "Buteuse record", scorersUnit, scorersPool, scorersSortKey,
            p => $"{p.MatchesPlayed} matchs");

        var (_, assistsUnit, assistsPool, assistsSortKey) = GetCategorySpec(LegendsCategory.Assists, players);
        TryAddRecord(records, "Passeuse record", assistsUnit, assistsPool, assistsSortKey,
            p => $"{p.MatchesPlayed} matchs · {p.TotalGoals} buts");

        var (_, defenseUnit, defensePool, defenseSortKey) = GetCategorySpec(LegendsCategory.Defense, players);
        TryAddRecord(records, "Défenseuse record", defenseUnit, defensePool, defenseSortKey,
            p => $"{p.MatchesPlayed} matchs");

        var (_, gkUnit, gkPool, gkSortKey) = GetCategorySpec(LegendsCategory.Goalkeepers, players);
        TryAddRecord(records, "Gardienne record", gkUnit, gkPool, gkSortKey,
            GkSaveRateContext);

        // ── Two non-category records ────────────────────────────────────────
        TryAddRecord(records, "Plus de matchs", "matchs",
            players, p => p.MatchesPlayed,
            p => $"{p.TotalGoals} buts · {p.AssistCount} passes");

        // Longévité uses singular/plural unit, so it is handled separately.
        AddLongevityRecord(records, players);

        // ── Three new records (requires new API counters) ───────────────────
        // Cards are omitted silently when counters are zero, ensuring backward
        // compatibility with legacy payloads that pre-date these stats.

        TryAddRecord(records, "Record de contres", "contres",
            players.Where(p => !p.IsGoalkeeper), p => p.CounterCount,
            p => $"{p.MatchesPlayed} matchs");

        TryAddRecord(records, "Record de 7m obtenus", "7m obtenus",
            players, p => p.PenaltiesWonCount,
            p => $"{p.MatchesPlayed} matchs · {p.TotalGoals} buts");

        TryAddRecord(records, "Record d'arrêts 7m", "arrêts 7m",
            players.Where(p => p.IsGoalkeeper), p => p.PenaltySaveCount,
            GkSaveRateContext);

        return records;
    }

    /// <summary>
    /// Formats the GK save-rate context for record cards.
    /// Nominal (above MinShotsFacedSample): "X.X % d'arrêts".
    /// Degraded (below threshold): "arrêts : —".
    /// </summary>
    private static string GkSaveRateContext(PlayerGlobalStatsDto p)
    {
        var chip = GkRateChipValue(p); // "X.X %" or "—"
        return chip == "—" ? "arrêts : —" : chip + " d'arrêts";
    }

    /// <summary>
    /// Finds the holder with the highest <paramref name="valueKey"/> in <paramref name="pool"/>,
    /// breaking ties deterministically by ascending PlayerId.
    /// Adds a record to <paramref name="records"/> only when the holder exists and the value > 0.
    /// </summary>
    private static void TryAddRecord(
        List<LegendsRecord> records,
        string label,
        string unit,
        IEnumerable<PlayerGlobalStatsDto> pool,
        Func<PlayerGlobalStatsDto, int> valueKey,
        Func<PlayerGlobalStatsDto, string> contextFactory)
    {
        var holder = pool.OrderByDescending(valueKey).ThenBy(p => p.PlayerId).FirstOrDefault();
        if (holder is null || valueKey(holder) == 0)
            return;

        records.Add(new LegendsRecord(
            Label:   label,
            Value:   valueKey(holder).ToString(),
            Unit:    unit,
            Holder:  holder.FullName,
            Context: contextFactory(holder)));
    }

    private static void AddLongevityRecord(
        List<LegendsRecord> records,
        IReadOnlyList<PlayerGlobalStatsDto> players)
    {
        var holder = players.OrderByDescending(p => p.SeasonsPlayed).ThenBy(p => p.PlayerId).FirstOrDefault();
        if (holder is null || holder.SeasonsPlayed == 0)
            return;

        records.Add(new LegendsRecord(
            Label:   "Longévité record",
            Value:   holder.SeasonsPlayed.ToString(),
            Unit:    holder.SeasonsPlayed > 1 ? "saisons" : "saison",
            Holder:  holder.FullName,
            Context: $"{holder.MatchesPlayed} matchs"));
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
                Context: BuildChips(category, p),
                ContextLine: BuildContextLine(category, p)))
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
                chips.Add(new("réussite", GkRateChipValue(p)));
                if (p.PenaltySaveCount > 0)
                    chips.Add(new("arrêts 7m", p.PenaltySaveCount.ToString()));
                break;
        }

        return chips;
    }

    // ── Context line ─────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the context line displayed to the right of each Wall row.
    /// Formats mirror the original <c>ActiveColumnDef.Sub</c> property removed
    /// in Task 7. For goalkeepers the save rate is gated by quality policy:
    /// below <see cref="MinShotsFacedSample"/> the rate shows "—" rather than
    /// a misleading "0 %".
    /// </summary>
    private static string BuildContextLine(LegendsCategory category, PlayerGlobalStatsDto p) =>
        category switch
        {
            LegendsCategory.Scorers     => $"{p.MatchesPlayed} matchs · {p.AssistCount} passes",
            LegendsCategory.Assists     => $"{p.MatchesPlayed} matchs · {p.TotalGoals} buts",
            LegendsCategory.Defense     => $"{p.MatchesPlayed} matchs",
            LegendsCategory.Goalkeepers => $"{p.MatchesPlayed} matchs · {GkRateChipValue(p)}",
            _                           => string.Empty
        };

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

    // ── The Legend selection ─────────────────────────────────────────────────

    private static LegendsTheLegend? BuildTheLegend(IReadOnlyList<PlayerGlobalStatsDto> players)
    {
        if (players.Count == 0)
            return null;

        var candidates = new List<(double Dominance, int RawValue, int PlayerId,
            LegendsCategory Category, PlayerGlobalStatsDto Leader, string Unit)>();

        foreach (var category in Enum.GetValues<LegendsCategory>())
        {
            var (_, unit, filtered, sortKey) = GetCategorySpec(category, players);
            var qualified = filtered.Where(p => sortKey(p) > 0).ToList();

            if (qualified.Count < MinCategorySize)
                continue;

            var median = Median(qualified.Select(sortKey));
            // Defensive guard: unreachable by construction because qualified contains only
            // values > 0 (see Where filter above), so median is always ≥ 1. Guards future
            // refactoring that might relax the qualified filter.
            if (median == 0.0)
                continue;

            var leader = qualified
                .OrderByDescending(sortKey)
                .ThenBy(p => p.PlayerId)
                .First();

            candidates.Add((
                Dominance:  sortKey(leader) / median,
                RawValue:   sortKey(leader),
                PlayerId:   leader.PlayerId,
                Category:   category,
                Leader:     leader,
                Unit:       unit));
        }

        if (candidates.Count == 0)
        {
            // DominanceRatio = 0.0 is a sentinel meaning "fallback, no dominance computed";
            // a real dominance is always ≥ 1.0 (leaderValue / median, with leaderValue
            // being the maximum of a set whose median is ≤ it). The template uses this to
            // decide whether to display the "× la médiane" annotation.

            // Preferred fallback: best field scorer
            var topFieldPlayer = players
                .Where(p => !p.IsGoalkeeper)
                .OrderByDescending(p => p.TotalGoals)
                .ThenBy(p => p.PlayerId)
                .FirstOrDefault();

            if (topFieldPlayer != null)
                return new LegendsTheLegend(
                    Player:         topFieldPlayer,
                    Category:       LegendsCategory.Scorers,
                    Value:          topFieldPlayer.TotalGoals,
                    Unit:           "buts",
                    DominanceRatio: 0.0,
                    Context:        BuildTheLegendChips(topFieldPlayer, LegendsCategory.Scorers));

            // All-GK roster: fall back to top goalkeeper by save count
            var topGk = players
                .OrderByDescending(p => p.SaveCount)
                .ThenBy(p => p.PlayerId)
                .First(); // players.Count > 0 guaranteed at top of method

            return new LegendsTheLegend(
                Player:         topGk,
                Category:       LegendsCategory.Goalkeepers,
                Value:          topGk.SaveCount,
                Unit:           "arrêts",
                DominanceRatio: 0.0,
                Context:        BuildTheLegendChips(topGk, LegendsCategory.Goalkeepers));
        }

        var best = candidates
            .OrderByDescending(c => c.Dominance)
            .ThenByDescending(c => c.RawValue)
            .ThenBy(c => c.PlayerId)
            .First();

        return new LegendsTheLegend(
            Player:         best.Leader,
            Category:       best.Category,
            Value:          best.RawValue,
            Unit:           best.Unit,
            DominanceRatio: best.Dominance,
            Context:        BuildTheLegendChips(best.Leader, best.Category));
    }

    private static double Median(IEnumerable<int> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        if (n == 0) return 0.0;
        return n % 2 == 1
            ? sorted[n / 2]
            : (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;
    }

    private static IReadOnlyList<LegendsMetricChip> BuildTheLegendChips(
        PlayerGlobalStatsDto p, LegendsCategory category)
    {
        var chips = new List<LegendsMetricChip>();

        if (p.MatchesPlayed > 0)
            chips.Add(new("matchs",  p.MatchesPlayed.ToString()));
        if (p.SeasonsPlayed > 0)
            chips.Add(new(p.SeasonsPlayed > 1 ? "saisons" : "saison", p.SeasonsPlayed.ToString()));

        if (p.IsGoalkeeper)
        {
            // "réussite" (save-rate chip) is omitted for a GK legend in Goalkeepers
            // category: the headline already tells the saves story via SaveCount.
            // The rate is included when the GK leads a different category (e.g. Assists).
            if (category != LegendsCategory.Goalkeepers)
                chips.Add(new("réussite", GkRateChipValue(p)));
            if (p.PenaltySaveCount > 0)
                chips.Add(new("arrêts 7m", p.PenaltySaveCount.ToString()));
        }
        else
        {
            // "passes" is omitted for an Assists legend: the headline already shows AssistCount.
            if (p.AssistCount > 0 && category != LegendsCategory.Assists)
                chips.Add(new("passes", p.AssistCount.ToString()));
            if (p.PenaltyGoalCount > 0)
                chips.Add(new("buts 7m", p.PenaltyGoalCount.ToString()));
            if (p.PenaltiesWonCount > 0)
                chips.Add(new("7m obtenus", p.PenaltiesWonCount.ToString()));
        }

        return chips.Take(5).ToList(); // invariant: at most 5 slots naturally (matchs+saisons+3)
    }
}
