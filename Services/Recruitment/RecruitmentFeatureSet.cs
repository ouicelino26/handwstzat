using HandWStat.Models.Recruitment;
using HandWStat.Services.Analytics;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// Recruitment Engine — Feature extraction and eligibility
//
// Rules (extends AnalyticsCalculationService contract):
//  - double? where null means NotApplicable. Never return 0 as a proxy for N/A.
//  - All DTO accesses are null-guarded; a missing thematic block → null.
//  - Some features are mode-independent: their numerator and denominator are both
//    counts from the same period, so dividing by time or matches cancels out.
//    IsRate = true means "display as percentage (0-100)". A mode-independent feature
//    may have IsRate = false (e.g. C9 ASSIST_TURNOVER_RATIO is a ratio, not a %).
//    Do NOT use IsRate to gate mode-independent logic; use the feature's lambda instead.
//  - NormalizeCount handles both Per60 and PerMatch from a single call site.
//  - Reuses AnalyticsCalculationService helpers for all rate computations;
//    no formula is reimplemented here (§6.5 of the design spec).
//  - Field C14 (FOULS_PROVOKED) uses Defense.PassageForce exclusively.
//    Defense.PassageForce and v2-API OffensiveFoulsDrawn cover the same event;
//    they must never be summed (AnalyticsV3Catalog.cs:174-176).
// ──────────────────────────────────────────────────────────────────────────────

public static class RecruitmentFeatureSet
{
    // ── Field players — clustered (15) ───────────────────────────────────────
    // Order matches §7.3: C1-C15. These features enter K-Means distances.

    public static IReadOnlyList<FeatureDefinition> FieldClustered { get; } =
        new List<FeatureDefinition>
        {
            // C1 — Buts jeu ouvert /60 or /match
            // Source: PlayerGlobalStatsDto.GoalCount (open-play goals only; see AnalyticsCalculationService:21)
            new("GOALS_IN_PLAY", "Buts jeu ouvert", false, false,
                (row, mode) => NormalizeCount(row.Global.GoalCount, row, mode)),

            // C2 — Buts 7m /60 or /match
            // Source: PlayerGlobalStatsDto.PenaltyGoalCount
            new("GOALS_7M", "Buts 7m", false, false,
                (row, mode) => NormalizeCount(row.Global.PenaltyGoalCount, row, mode)),

            // C3 — Passes décisives /60 or /match
            // Source: PlayerGlobalStatsDto.AssistCount
            new("ASSISTS", "Passes decisives", false, false,
                (row, mode) => NormalizeCount(row.Global.AssistCount, row, mode)),

            // C4 — Pertes de balle /60 or /match (LowerIsBetter)
            // Source: PlayerGlobalStatsDto.TurnoverCount
            new("TURNOVERS", "Pertes de balle", false, true,
                (row, mode) => NormalizeCount(row.Global.TurnoverCount, row, mode)),

            // C5 — Interceptions /60 or /match
            // Source: PlayerGlobalStatsDto.InterceptionCount
            new("INTERCEPTIONS", "Interceptions", false, false,
                (row, mode) => NormalizeCount(row.Global.InterceptionCount, row, mode)),

            // C6 — Sanctions /60 or /match (LowerIsBetter)
            // Source: PlayerGlobalStatsDto.SanctionCount
            new("SANCTIONS_CONCEDED", "Sanctions", false, true,
                (row, mode) => NormalizeCount(row.Global.SanctionCount, row, mode)),

            // C7 — % tirs jeu ouvert (rate, mode-independent)
            // Source: ComputeOpenPlaySuccessRate(GoalCount, OpenShotAttempts) — CAT-04
            // GoalCount = open-play goals only (NOT TotalGoals).
            new("OPEN_PLAY_RATE", "% tirs jeu ouvert", true, false,
                (row, _) => AnalyticsCalculationService.ComputeOpenPlaySuccessRate(
                    row.Global.GoalCount, row.Global.OpenShotAttempts)),

            // C8 — % tirs 7m (rate, mode-independent)
            // Source: PlayerGlobalStatsDto.PenaltySuccessRate (API-provided, 0-100 scale)
            // Guard: null when PenaltyAttempts = 0 → never-took-a-7m is not "0% penalty taker".
            // Same logic as GK_SAVE_RATE on TirsSubis = 0 (see §6.5 / house contract).
            new("PENALTY_RATE", "% tirs 7m", true, false,
                (row, _) => row.Global.PenaltyAttempts <= 0 ? null
                    : NormalizeRate(row.Global.PenaltySuccessRate)),

            // C9 — Ratio PD/PDB (ratio, mode-independent, null when no turnovers)
            // Source: ComputeAssistTurnoverRatio(AssistCount, TurnoverCount) — CAT-05
            new("ASSIST_TURNOVER_RATIO", "Ratio PD/PDB", false, false,
                (row, _) => AnalyticsCalculationService.ComputeAssistTurnoverRatio(
                    row.Global.AssistCount, row.Global.TurnoverCount)),

            // C10 — Tirs ratés /60 or /match (LowerIsBetter)
            // Source: PlayerOffenseStatsDto.TirsRates
            // ⚠ TirsRates is a COUNT of missed field shots ("Tirs ratés"), not a rate.
            new("MISSED_SHOTS", "Tirs rates", false, true,
                (row, mode) => row.Offense == null ? null
                    : NormalizeCount(row.Offense.TirsRates, row, mode)),

            // C11 — 7m ratés /60 or /match (LowerIsBetter)
            // Source: PlayerOffenseStatsDto.PenaltyRate
            // ⚠ FIELD NAME TRAP: Offense.PenaltyRate is a COUNT of missed 7m shots
            // ("7m ratés"), NOT a percentage rate. The name anglicises the French "ratés".
            new("MISSED_7M", "7m rates", false, true,
                (row, mode) => row.Offense == null ? null
                    : NormalizeCount(row.Offense.PenaltyRate, row, mode)),

            // C12 — Contres /60 or /match
            // Source: PlayerDefenseStatsDto.Contres
            new("BLOCKS", "Contres", false, false,
                (row, mode) => row.Defense == null ? null
                    : NormalizeCount(row.Defense.Contres, row, mode)),

            // C13 — Neutralisations /60 or /match
            // Source: PlayerDefenseStatsDto.Neutralisations
            new("NEUTRALISATIONS", "Neutralisations", false, false,
                (row, mode) => row.Defense == null ? null
                    : NormalizeCount(row.Defense.Neutralisations, row, mode)),

            // C14 — Fautes provoquées /60 or /match
            // Source: PlayerDefenseStatsDto.PassageForce (NEVER v2 OffensiveFoulsDrawn).
            // These two sources cover the same event; summing them would double-count.
            new("FOULS_PROVOKED", "Fautes provoquees", false, false,
                (row, mode) => row.Defense == null ? null
                    : NormalizeCount(row.Defense.PassageForce, row, mode)),

            // C15 — 7m concédés /60 or /match (LowerIsBetter)
            // Source: PlayerSanctionStatsDto.PenaltyConcede
            new("PENALTIES_CONCEDED", "7m concedes", false, true,
                (row, mode) => row.Sanctions == null ? null
                    : NormalizeCount(row.Sanctions.PenaltyConcede, row, mode)),
        }.AsReadOnly();

    // ── Field players — display-only (2) ─────────────────────────────────────
    // These features appear in FeatureVector.Raw but are excluded from K-Means
    // distances (§6.5): TotalGoals = GoalCount + PenaltyGoalCount (colinear with C1+C2),
    // ShotRate is a composite of OPEN_PLAY_RATE and PENALTY_RATE.

    public static IReadOnlyList<FeatureDefinition> FieldDisplayOnly { get; } =
        new List<FeatureDefinition>
        {
            // D1 — Buts totaux /60 or /match (display only, colinear with C1+C2)
            // Source: PlayerGlobalStatsDto.TotalGoals (= GoalCount + PenaltyGoalCount)
            new("TOTAL_GOALS", "Buts totaux", false, false,
                (row, mode) => NormalizeCount(row.Global.TotalGoals, row, mode)),

            // D2 — % tirs global (rate, mode-independent, display only)
            // Source: PlayerGlobalStatsDto.ShotSuccessRate (API-provided, 0-100 scale)
            // Guard: null when ShotAttempts = 0 → no attempts is not "0% shooter".
            new("SHOT_RATE", "% tirs global", true, false,
                (row, _) => row.Global.ShotAttempts <= 0 ? null
                    : NormalizeRate(row.Global.ShotSuccessRate)),
        }.AsReadOnly();

    // ── Goalkeeper — all clustered (9) ────────────────────────────────────────
    // All 9 goalkeeper features are clustered (no display-only subset).
    // Source ①: PlayerGlobalStatsDto (via row.Global, for time denominators).
    // Source ②: PlayerGoalkeeperStatsDto (via row.Goalkeeper).

    public static IReadOnlyList<FeatureDefinition> GoalkeeperClustered { get; } =
        new List<FeatureDefinition>
        {
            // G1 — Arrêts /60 or /match
            // Source: PlayerGoalkeeperStatsDto.Arrets (open-play saves)
            new("GK_SAVES", "Arrets", false, false,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(row.Goalkeeper.Arrets, row, mode)),

            // G2 — Arrêts 7m /60 or /match
            // Source: PlayerGoalkeeperStatsDto.ArretsPenalty
            new("GK_PENALTY_SAVES", "Arrets 7m", false, false,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(row.Goalkeeper.ArretsPenalty, row, mode)),

            // G3 — Tirs subis /60 or /match (exposure, neutral direction)
            // Source: PlayerGoalkeeperStatsDto.TirsSubis (total shots faced)
            new("GK_SHOTS_FACED", "Tirs subis", false, false,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(row.Goalkeeper.TirsSubis, row, mode)),

            // G4 — Buts encaissés (open-play) /60 or /match (LowerIsBetter)
            // Source: PlayerGoalkeeperStatsDto.ButsPris (open-play goals conceded only)
            // ButsPenalty (penalty goals) is separated into G5.
            new("GK_GOALS_CONCEDED", "Buts encaisses", false, true,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(row.Goalkeeper.ButsPris, row, mode)),

            // G5 — Buts 7m encaissés /60 or /match (LowerIsBetter)
            // Source: PlayerGoalkeeperStatsDto.ButsPenalty
            new("GK_PENALTY_GOALS_CONCEDED", "Buts 7m encaisses", false, true,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(row.Goalkeeper.ButsPenalty, row, mode)),

            // G6 — Taux d'arrêt global (rate, mode-independent)
            // Source: ComputeTotalSaveRate(Arrets + ArretsPenalty, TirsSubis)
            // Returns null when TirsSubis = 0 (guards the undefined-rate case).
            new("GK_SAVE_RATE", "Taux d'arret", true, false,
                (row, _) => row.Goalkeeper == null ? null
                    : AnalyticsCalculationService.ComputeTotalSaveRate(
                        row.Goalkeeper.Arrets + row.Goalkeeper.ArretsPenalty,
                        row.Goalkeeper.TirsSubis)),

            // G7 — Taux d'arrêt 7m (rate, mode-independent)
            // Source: ComputePenaltySaveRate(ArretsPenalty, ArretsPenalty + ButsPenalty)
            // ⚠ ArretsPenalty + ButsPenalty IS the total penalty shots faced.
            // Returns null when denominator = 0.
            new("GK_PENALTY_SAVE_RATE", "Taux d'arret 7m", true, false,
                (row, _) => row.Goalkeeper == null ? null
                    : AnalyticsCalculationService.ComputePenaltySaveRate(
                        row.Goalkeeper.ArretsPenalty,
                        row.Goalkeeper.ArretsPenalty + row.Goalkeeper.ButsPenalty)),

            // G8 — Pertes de balle GK /60 or /match (LowerIsBetter)
            // Source: PerteDeBalle + MauvaisePasse (both from goalkeeper's own ball work)
            new("GK_BALL_LOSSES", "Pertes de balle GK", false, true,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(
                        row.Goalkeeper.PerteDeBalle + row.Goalkeeper.MauvaisePasse, row, mode)),

            // G9 — Passes décisives relance /60 or /match
            // Source: PlayerGoalkeeperStatsDto.PasseDecisives
            new("GK_RELAUNCH_ASSISTS", "Passes decisives relance", false, false,
                (row, mode) => row.Goalkeeper == null ? null
                    : NormalizeCount(row.Goalkeeper.PasseDecisives, row, mode)),
        }.AsReadOnly();

    // ── Cached full lists ─────────────────────────────────────────────────────

    private static readonly IReadOnlyList<FeatureDefinition> _allField =
        FieldClustered.Concat(FieldDisplayOnly).ToList().AsReadOnly();

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// All features for the population, clustered first then display-only:
    /// 17 for Field (15+2), 9 for Goalkeeper. This is the column order of FeatureVector.Raw.
    /// </summary>
    public static IReadOnlyList<FeatureDefinition> All(RecruitmentPopulation population) =>
        population == RecruitmentPopulation.Field ? _allField : GoalkeeperClustered;

    /// <summary>
    /// Features that enter K-Means distances: 15 for Field, 9 for Goalkeeper.
    /// </summary>
    public static IReadOnlyList<FeatureDefinition> Clustered(RecruitmentPopulation population) =>
        population == RecruitmentPopulation.Field ? FieldClustered : GoalkeeperClustered;

    // ── Normalize helpers ─────────────────────────────────────────────────────

    /// <summary>
    /// Normalizes a raw count to /60 or /match depending on mode.
    /// Per60:    null if PlayingTimeMinutes ≤ 0, else count / PlayingTimeMinutes × 60.
    /// PerMatch: null if MatchesPlayed ≤ 0, else count / MatchesPlayed.
    /// </summary>
    public static double? NormalizeCount(double count, RecruitmentSourceRow row, NormalizationMode mode)
    {
        if (mode == NormalizationMode.Per60)
        {
            if (row.Global.PlayingTimeMinutes <= 0) return null;
            return count / row.Global.PlayingTimeMinutes * 60.0;
        }
        // PerMatch
        if (row.Global.MatchesPlayed <= 0) return null;
        return count / row.Global.MatchesPlayed;
    }

    /// <summary>
    /// Passes an API-provided rate through unchanged (the API already delivers 0-100):
    ///   - Services/DemoDataFactory.cs:117,125,137,149,160 populate ShotSuccessRate and
    ///     PenaltySuccessRate with values such as 40.0, 77.8, 72.7, 75.0, 62.5.
    ///   - Components/Pages/Teams.razor:1267 appends "%" to the raw value without multiplying.
    /// If this assumption ever turns out wrong, players would show ~0.5% instead of 50% —
    /// glaringly wrong and caught in seconds, which is a safer failure mode than silent inflation.
    /// Returns null for negative values (impossible / no data sentinel).
    /// </summary>
    public static double? NormalizeRate(double apiRate)
    {
        if (apiRate < 0) return null;
        return apiRate;
    }

    /// <summary>
    /// Returns MatchesWithPlayingTime / MatchesPlayed, or 0 if MatchesPlayed ≤ 0.
    /// Used to gate /60 eligibility (§7.5 coverage gate ≥ 0.9).
    /// </summary>
    public static double TimeCoverage(RecruitmentSourceRow row) =>
        row.Global.MatchesPlayed <= 0 ? 0.0
        : (double)row.Global.MatchesWithPlayingTime / row.Global.MatchesPlayed;

    // ── Eligibility ───────────────────────────────────────────────────────────

    /// <summary>
    /// Evaluates whether a player is eligible for inclusion in the recruitment cohort.
    /// Rules differ by mode (§7.5):
    ///   Per60/Large:  PlayingTimeMinutes ≥ 120, MatchesWithPlayingTime ≥ 5
    ///   Per60/Strict: PlayingTimeMinutes ≥ 300, MatchesWithPlayingTime ≥ 10
    ///   Per60 (both): sentinel guard (avg > 90 min/match), coverage gate (≥ 0.9)
    ///   PerMatch/Large:  MatchesPlayed ≥ 5
    ///   PerMatch/Strict: MatchesPlayed ≥ 10
    /// <para>
    /// The goalkeeper population carries one extra gate, on exposure rather than on
    /// time.  <c>POST api/Stats/compare/players</c> returns a goalkeeper block for
    /// EVERY requested player, not only for keepers, so a keeper with no recorded
    /// save events arrives as a block of zeros rather than as an absent block.
    /// Those zeros are missing events, not performance: measured on the production
    /// payload of 2026-12-06, 24 of the 228 keepers eligible in PerMatch/Large had
    /// <c>TirsSubis = 0</c> while having played 39 to 133 matches.
    /// </para>
    /// <para>
    /// Letting them through breaks the house contract on a scored value, not merely
    /// on a displayed one.  GK_GOALS_CONCEDED is <c>LowerIsBetter</c>, so
    /// <see cref="RecruitmentScoring"/> negates it before min-max scaling; the
    /// cohort's conceded goals ran 0.000 to 23.025 per match, so an absent-event row
    /// inverts to 0, which IS the column maximum, and scores a perfect 1.0.  A keeper
    /// would be rewarded for the gap in her own data.  Excluding her with a stated
    /// reason is the honest reading: she is unassessable as a keeper, not excellent.
    /// </para>
    /// <para>
    /// The gate is scoped to <see cref="RecruitmentPopulation.Goalkeeper"/>.  Field
    /// players carry a zeroed goalkeeper block in every production payload, so
    /// applying it to them would empty the field cohort instead.
    /// </para>
    /// </summary>
    public static EligibilityResult Evaluate(
        RecruitmentSourceRow row,
        NormalizationMode mode,
        EligibilityPreset preset,
        RecruitmentPopulation population)
    {
        var g = row.Global;

        if (population == RecruitmentPopulation.Goalkeeper)
        {
            // An absent block makes all 9 goalkeeper features null, which
            // standardises to an all-zero row: a zero-norm vector KnnIndex cannot
            // compare to anything, plotted exactly on the cohort mean.
            if (row.Goalkeeper is null)
                return new EligibilityResult(false,
                    "No goalkeeper block: TirsSubis unknown, goalkeeper features not assessable");

            if (row.Goalkeeper.TirsSubis <= 0)
                return new EligibilityResult(false,
                    $"TirsSubis {row.Goalkeeper.TirsSubis:0.#} ≤ 0 " +
                    "(no recorded shots faced: goalkeeper features would be zeros from absent events)");
        }

        if (mode == NormalizationMode.Per60)
        {
            double minTime = preset == EligibilityPreset.Strict ? 300.0 : 120.0;
            int minMwpt  = preset == EligibilityPreset.Strict ? 10 : 5;

            if (g.PlayingTimeMinutes < minTime)
                return new EligibilityResult(false,
                    $"PlayingTimeMinutes {g.PlayingTimeMinutes:0.#} < {minTime}");

            if (g.MatchesWithPlayingTime < minMwpt)
                return new EligibilityResult(false,
                    $"MatchesWithPlayingTime {g.MatchesWithPlayingTime} < {minMwpt}");

            // Sentinel guard: average > 90 min/match signals a corrupted row (13h value).
            if (g.MatchesWithPlayingTime > 0 &&
                g.PlayingTimeMinutes / g.MatchesWithPlayingTime > 90.0)
                return new EligibilityResult(false,
                    $"AverageMinutesPerMatch {g.PlayingTimeMinutes / g.MatchesWithPlayingTime:0.#} > 90 (sentinel)");

            // Coverage gate: at least 90% of matches must have timing data.
            double coverage = TimeCoverage(row);
            if (coverage < 0.9)
                return new EligibilityResult(false,
                    $"TimeCoverage {coverage:0.##} < 0.9 ({g.MatchesWithPlayingTime}/{g.MatchesPlayed} matches timed)");
        }
        else // PerMatch — no sentinel or coverage checks
        {
            int minMatches = preset == EligibilityPreset.Strict ? 10 : 5;
            if (g.MatchesPlayed < minMatches)
                return new EligibilityResult(false,
                    $"MatchesPlayed {g.MatchesPlayed} < {minMatches}");
        }

        return new EligibilityResult(true, null);
    }
}
