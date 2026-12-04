using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Shared fixture factory for Tasks 1–15 of the Recruitment engine.
//
// Design rules:
//  - Every int default is a distinct non-zero value within its DTO so that a
//    field-swap bug in a mapping (e.g. reading Contres instead of Neutralisations)
//    produces a detectable mismatch rather than a silent pass.
//  - double defaults are similarly distinct and non-zero.
//  - Internal arithmetic consistency (e.g. TotalButs = Buts + Buts7m) is
//    maintained where it is a property of the DTO, but is not required otherwise.
// ──────────────────────────────────────────────────────────────────────────────

internal static class RecruitmentTestData
{
    // ── PlayerGlobalStatsDto ─────────────────────────────────────────────────
    // Integer defaults chosen to be mutually distinct: 10,9,5,2,7,3,4,12,6,1,8,11,3,20
    public static PlayerGlobalStatsDto Global(
        int playerId = 1,
        int matchesPlayed = 10,
        double playingTimeMinutes = 420.0,
        int goalCount = 5,
        int penaltyGoalCount = 2,
        int totalGoals = 7,
        int assistCount = 3,
        int interceptionCount = 4,
        int saveCount = 12,
        int turnoverCount = 6,
        int sanctionCount = 1,
        int openShotAttempts = 8,
        int shotAttempts = 11,
        int penaltyAttempts = 9,
        int shotsFaced = 20)
        => new PlayerGlobalStatsDto
        {
            PlayerId = playerId,
            MatchesPlayed = matchesPlayed,
            PlayingTimeMinutes = playingTimeMinutes,
            GoalCount = goalCount,
            PenaltyGoalCount = penaltyGoalCount,
            TotalGoals = totalGoals,
            AssistCount = assistCount,
            InterceptionCount = interceptionCount,
            SaveCount = saveCount,
            TurnoverCount = turnoverCount,
            SanctionCount = sanctionCount,
            OpenShotAttempts = openShotAttempts,
            ShotAttempts = shotAttempts,
            PenaltyAttempts = penaltyAttempts,
            ShotsFaced = shotsFaced,
        };

    // ── PlayerOffenseStatsDto ────────────────────────────────────────────────
    // Distinct int defaults: 5, 2, 7, 11, 3, 4 — TotalButs = Buts + Buts7m.
    public static PlayerOffenseStatsDto Offense(
        int playerId = 1,
        int buts = 5,
        int buts7m = 2,
        int totalButs = 7,
        int tirsRates = 11,
        int penaltyRate = 3,
        int tirContre = 4,
        double tauxReussiteTir = 0.45,
        double tauxReussitePenalty = 0.67)
        => new PlayerOffenseStatsDto
        {
            PlayerId = playerId,
            Buts = buts,
            Buts7m = buts7m,
            TotalButs = totalButs,
            TirsRates = tirsRates,
            PenaltyRate = penaltyRate,
            TirContre = tirContre,
            TauxReussiteTir = tauxReussiteTir,
            TauxReussitePenalty = tauxReussitePenalty,
        };

    // ── PlayerDefenseStatsDto ────────────────────────────────────────────────
    // Distinct int defaults: 4, 3, 6, 2 — all differ so Contres ≠ Neutralisations, etc.
    public static PlayerDefenseStatsDto Defense(
        int playerId = 1,
        int interceptions = 4,
        int contres = 3,
        int neutralisations = 6,
        int passageForce = 2)
        => new PlayerDefenseStatsDto
        {
            PlayerId = playerId,
            Interceptions = interceptions,
            Contres = contres,
            Neutralisations = neutralisations,
            PassageForce = passageForce,
        };

    // ── PlayerSanctionStatsDto ───────────────────────────────────────────────
    // Distinct int defaults: 1, 2, 5, 3
    public static PlayerSanctionStatsDto Sanctions(
        int playerId = 1,
        int exclusions = 1,
        int avertissements = 2,
        int deuxMinutes = 5,
        int penaltyConcede = 3)
        => new PlayerSanctionStatsDto
        {
            PlayerId = playerId,
            Exclusions = exclusions,
            Avertissements = avertissements,
            DeuxMinutes = deuxMinutes,
            PenaltyConcede = penaltyConcede,
        };

    // ── PlayerGoalkeeperStatsDto ─────────────────────────────────────────────
    // Distinct int defaults cover all 13 int fields: 12,2,15,3,4,5,6,7,8,9,1,10,27
    public static PlayerGoalkeeperStatsDto Goalkeeper(
        int playerId = 1,
        int arrets = 12,
        int arretsPenalty = 2,
        int butsPris = 15,
        int butsPenalty = 3,
        int buts = 4,
        int tirContre = 5,
        int perteDeBalle = 6,
        int tirsRates = 7,
        int tirs = 8,
        int tirsLoupes = 9,
        int passeDecisives = 1,
        int mauvaisePasse = 10,
        int tirsSubis = 27,
        double tauxReussiteTir = 0.44,
        double tauxArret = 0.56)
        => new PlayerGoalkeeperStatsDto
        {
            PlayerId = playerId,
            Arrets = arrets,
            ArretsPenalty = arretsPenalty,
            ButsPris = butsPris,
            ButsPenalty = butsPenalty,
            Buts = buts,
            TirContre = tirContre,
            PerteDeBalle = perteDeBalle,
            TirsRates = tirsRates,
            Tirs = tirs,
            TirsLoupes = tirsLoupes,
            PasseDecisives = passeDecisives,
            MauvaisePasse = mauvaisePasse,
            TirsSubis = tirsSubis,
            TauxReussiteTir = tauxReussiteTir,
            TauxArret = tauxArret,
        };

    // ── RecruitmentSourceRow factory ─────────────────────────────────────────
    public static RecruitmentSourceRow Row(
        PlayerGlobalStatsDto? global = null,
        PlayerOffenseStatsDto? offense = null,
        PlayerDefenseStatsDto? defense = null,
        PlayerSanctionStatsDto? sanctions = null,
        PlayerGoalkeeperStatsDto? goalkeeper = null)
        => new RecruitmentSourceRow(
            global ?? Global(),
            offense,
            defense,
            sanctions,
            goalkeeper);

    // ── RecruitmentModel without valid clustering ─────────────────────────────
    // K is null, Profiles is empty, Scaled.Values has rowCount rows.
    // Used by: RecruitmentModelsTests (Task 1) and downstream KNN similarity tests.
    public static RecruitmentModel ModelWithoutClustering(int rowCount = 10)
    {
        string[] featureCodes = ["F1", "F2", "F3"];
        var vectors = Enumerable.Range(1, rowCount)
            .Select(i => new FeatureVector(i, new double?[] { 1.0, 2.0, 3.0 }, 0))
            .ToList<FeatureVector>();
        var values = Enumerable.Range(0, rowCount)
            .Select(_ => new double[] { 0.1, 0.2, 0.3 })
            .ToArray();
        var scaled = new ScaledMatrix(values, [0.0, 0.0, 0.0], [1.0, 1.0, 1.0], featureCodes);
        var kSelection = new KSelection(null, 0.0, []);
        var cohort = new RecruitmentCohort(
            RecruitmentPopulation.Field,
            NormalizationMode.Per60,
            EligibilityPreset.Large,
            vectors,
            [],
            1.0);
        return new RecruitmentModel(cohort, scaled, kSelection, [], new int[rowCount]);
    }
}
