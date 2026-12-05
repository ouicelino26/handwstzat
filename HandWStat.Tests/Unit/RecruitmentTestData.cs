using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// Shared fixture factory for Tasks 1–15 of the Recruitment engine.
//
// Design rules:
//  - Every int default is GLOBALLY distinct across all five DTOs. Because
//    every feature extractor receives a single RecruitmentSourceRow bundling all
//    DTOs, a cross-DTO collision (e.g. Global.InterceptionCount == Defense.Interceptions)
//    would let a bug that reads from the wrong DTO pass silently. Distinct ints also
//    detect within-DTO swaps (e.g. TurnoverCount vs AssistCount) since banding gives
//    each field a unique value.
//  - Integer values are assigned by band so the source DTO is immediately
//    recognisable at a glance:
//      Global simple counts : 51–60
//      Offense simple counts : 71–75
//      Defense              : 81–84
//      Sanctions            : 91–94
//      Goalkeeper simple    : 110–121
//  - Coherent computed fields are EXEMPT from the band and noted individually:
//      Global.totalGoals    = goalCount + penaltyGoalCount  (51+52 = 103)
//      Global.shotAttempts  = ≥ totalGoals                  (104)
//      Offense.totalButs    = buts + buts7m                 (71+72 = 143)
//      Goalkeeper.tirsSubis ≥ arrets+arretsPenalty+butsPris+butsPenalty  (110+111+112+113+1 = 447)
//  - Global rate defaults are on the 0-100 scale (NormalizeRate is a pass-through;
//    see Services/DemoDataFactory.cs and Components/Pages/Teams.razor:1267):
//      penaltySuccessRate = 73.0, shotSuccessRate = 68.0, goalkeeperSaveRate = 65.0
//    These are distinct from each other and from Offense/Goalkeeper DTO rate fields
//    (which live on separate DTOs and remain on [0,1] scale).
//  - playerId, matchesPlayed, and playingTimeMinutes are exempt: they are
//    structural/realistic values (handball season ~10 matches, ~420 min) rather
//    than feature-source discriminators.
// ──────────────────────────────────────────────────────────────────────────────

internal static class RecruitmentTestData
{
    // ── PlayerGlobalStatsDto ─────────────────────────────────────────────────
    // Simple counts: 51–60 band.
    // totalGoals = 51+52 = 103 (coherent; exempt from band).
    // shotAttempts = 104 (≥ totalGoals=103 and ≥ penaltyAttempts=59; exempt from band).
    // Rate fields are on the 0-100 scale (see header comment above).
    public static PlayerGlobalStatsDto Global(
        int playerId = 1,
        int matchesPlayed = 10,                // exempt — realistic handball season value
        double playingTimeMinutes = 420.0,     // exempt — 10 matches × ~42 min avg
        int goalCount = 51,
        int penaltyGoalCount = 52,
        int totalGoals = 103,                  // = goalCount + penaltyGoalCount (coherent; exempt)
        int assistCount = 53,
        int interceptionCount = 54,
        int saveCount = 55,
        int turnoverCount = 56,
        int sanctionCount = 57,
        int openShotAttempts = 58,
        int shotAttempts = 104,                // ≥ totalGoals=103 (coherent; exempt)
        int penaltyAttempts = 59,
        int shotsFaced = 60,
        double penaltySuccessRate = 73.0,      // 0-100 scale, distinct from shotSuccessRate/goalkeeperSaveRate
        double shotSuccessRate = 68.0,         // 0-100 scale
        double goalkeeperSaveRate = 65.0)      // 0-100 scale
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
            PenaltySuccessRate = penaltySuccessRate,
            ShotSuccessRate = shotSuccessRate,
            GoalkeeperSaveRate = goalkeeperSaveRate,
        };

    // ── PlayerOffenseStatsDto ────────────────────────────────────────────────
    // Simple counts: 71–75 band.
    // totalButs = 71+72 = 143 (coherent; exempt from band).
    public static PlayerOffenseStatsDto Offense(
        int playerId = 1,
        int buts = 71,
        int buts7m = 72,
        int totalButs = 143,                   // = buts + buts7m (coherent; exempt)
        int tirsRates = 73,
        int penaltyRate = 74,
        int tirContre = 75,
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
    // All fields in 81–84 band.
    public static PlayerDefenseStatsDto Defense(
        int playerId = 1,
        int interceptions = 81,
        int contres = 82,
        int neutralisations = 83,
        int passageForce = 84)
        => new PlayerDefenseStatsDto
        {
            PlayerId = playerId,
            Interceptions = interceptions,
            Contres = contres,
            Neutralisations = neutralisations,
            PassageForce = passageForce,
        };

    // ── PlayerSanctionStatsDto ───────────────────────────────────────────────
    // All fields in 91–94 band.
    public static PlayerSanctionStatsDto Sanctions(
        int playerId = 1,
        int exclusions = 91,
        int avertissements = 92,
        int deuxMinutes = 93,
        int penaltyConcede = 94)
        => new PlayerSanctionStatsDto
        {
            PlayerId = playerId,
            Exclusions = exclusions,
            Avertissements = avertissements,
            DeuxMinutes = deuxMinutes,
            PenaltyConcede = penaltyConcede,
        };

    // ── PlayerGoalkeeperStatsDto ─────────────────────────────────────────────
    // Simple counts: 110–121 band.
    // tirsSubis = arrets+arretsPenalty+butsPris+butsPenalty+1 = 110+111+112+113+1 = 447
    //   (coherent; exempt from band). Includes all four terms per AnalyticsCalculationService:118.
    // ArretsPenalty=111 and ButsPenalty=113 are both > 0 → penalty-save-rate denominator
    // (ArretsPenalty + ButsPenalty = 224) is non-zero.
    public static PlayerGoalkeeperStatsDto Goalkeeper(
        int playerId = 1,
        int arrets = 110,
        int arretsPenalty = 111,
        int butsPris = 112,
        int butsPenalty = 113,
        int buts = 114,
        int tirContre = 115,
        int perteDeBalle = 116,
        int tirsRates = 117,
        int tirs = 118,
        int tirsLoupes = 119,
        int passeDecisives = 120,
        int mauvaisePasse = 121,
        int tirsSubis = 447,                   // ≥ arrets+arretsPenalty+butsPris+butsPenalty=446 (coherent; exempt)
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
        // -1, not the default 0: production fills ClusterOfRow with its NoCluster
        // sentinel when there is no clustering, and 0 is a valid cluster id. Literal
        // rather than RecruitmentModelService.NoCluster so this data file keeps no
        // dependency on a service constant.
        var clusterOfRow = new int[rowCount];
        Array.Fill(clusterOfRow, -1);

        return new RecruitmentModel(cohort, scaled, kSelection, [], clusterOfRow);
    }
}
