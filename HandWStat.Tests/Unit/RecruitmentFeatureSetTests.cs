using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// Task 2 — Feature extraction and eligibility unit tests.
//
// Design rules for these tests:
//  - Mapping tests (one per feature in §7.3/§7.4) use RecruitmentTestData.Row() with
//    globally-unique default ints so a cross-DTO read produces a detectably wrong value.
//  - PerMatch mode is used for count features (uses raw counts directly) so the
//    expected value is simply count / 10 (MatchesPlayed = 10 in the fixture).
//  - Rate features (IsRate = true) are mode-independent; their mapping tests verify
//    the correct source field is read.
//  - Global's PenaltySuccessRate and ShotSuccessRate default to 0.0 (not set by
//    fixture). To distinguish them from each other and from non-Global sources, the
//    mapping tests for C8 and D2 set a non-zero value on the specific field under test.
//    All other DTOs' rate fields are non-zero in the fixture (Offense: 0.45/0.67,
//    Goalkeeper: 0.44/0.56), so a cross-DTO read would produce a different value.
//  - Eligibility tests construct PlayerGlobalStatsDto directly (bypassing the fixture)
//    because they need specific PlayingTimeMinutes/MatchesWithPlayingTime/MatchesPlayed
//    values that the fixture does not expose as parameters.
//  - Assert.Equal<double?>(expected, actual) is used for double? return values so that
//    xUnit's generic overload resolves to T=double? rather than attempting to match the
//    non-nullable overload.

public class RecruitmentFeatureSetTests
{
    // ══════════════════════════════════════════════════════════════════════════
    // Structure tests
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    public void FieldClustered_HasExactly15Features()
    {
        Assert.Equal(15, RecruitmentFeatureSet.FieldClustered.Count);
    }

    [Fact]
    public void FieldClustered_ExcludesTotalGoalsAndShotRate() // §6.5
    {
        var codes = RecruitmentFeatureSet.FieldClustered.Select(f => f.Code).ToHashSet();
        Assert.DoesNotContain("TOTAL_GOALS", codes);
        Assert.DoesNotContain("SHOT_RATE", codes);
    }

    [Fact]
    public void All_Field_HasExactly17Features()
    {
        Assert.Equal(17, RecruitmentFeatureSet.All(RecruitmentPopulation.Field).Count);
    }

    [Fact]
    public void All_Field_OrdersClusteredBeforeDisplayOnly()
    {
        var all = RecruitmentFeatureSet.All(RecruitmentPopulation.Field);
        var clusteredCodes = RecruitmentFeatureSet.FieldClustered.Select(f => f.Code).ToHashSet();
        var displayOnlyCodes = new HashSet<string> { "TOTAL_GOALS", "SHOT_RATE" };

        // First 15 must all be clustered
        for (int i = 0; i < 15; i++)
            Assert.Contains(all[i].Code, clusteredCodes);

        // Last 2 must be display-only
        Assert.Contains(all[15].Code, displayOnlyCodes);
        Assert.Contains(all[16].Code, displayOnlyCodes);
    }

    [Fact]
    public void GoalkeeperClustered_HasExactly9Features()
    {
        Assert.Equal(9, RecruitmentFeatureSet.GoalkeeperClustered.Count);
    }

    [Fact]
    public void All_Goalkeeper_EqualsGoalkeeperClustered()
    {
        var allGk = RecruitmentFeatureSet.All(RecruitmentPopulation.Goalkeeper);
        var clusteredGk = RecruitmentFeatureSet.GoalkeeperClustered;
        Assert.Equal(clusteredGk.Count, allGk.Count);
        for (int i = 0; i < clusteredGk.Count; i++)
            Assert.Equal(clusteredGk[i].Code, allGk[i].Code);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // NormalizeRate tests
    // ══════════════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData(0.75, 75.0)]
    [InlineData(56.1, 56.1)]
    [InlineData(1.0, 100.0)]
    [InlineData(0.0, 0.0)]
    public void RateFeatures_AreNormalizedTo0To100(double api, double expected)
    {
        // NormalizeRate returns double? but for non-negative inputs it is never null.
        double? result = RecruitmentFeatureSet.NormalizeRate(api);
        Assert.NotNull(result);
        Assert.Equal(expected, result.Value, precision: 10);
    }

    [Fact]
    public void NormalizeRate_Negative_ReturnsNull()
    {
        Assert.Null(RecruitmentFeatureSet.NormalizeRate(-0.1));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // NormalizeCount tests
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    public void NormalizeCount_Per60_ZeroPlayingTime_ReturnsNull()
    {
        var row = new RecruitmentSourceRow(
            new PlayerGlobalStatsDto { PlayingTimeMinutes = 0, MatchesPlayed = 10 },
            null, null, null, null);
        Assert.Null(RecruitmentFeatureSet.NormalizeCount(10, row, NormalizationMode.Per60));
    }

    [Fact]
    public void NormalizeCount_PerMatch_UsesMatchesPlayed()
    {
        var row = new RecruitmentSourceRow(
            new PlayerGlobalStatsDto { PlayingTimeMinutes = 420, MatchesPlayed = 10 },
            null, null, null, null);
        // 53 / 10 = 5.3
        double? result = RecruitmentFeatureSet.NormalizeCount(53, row, NormalizationMode.PerMatch);
        Assert.NotNull(result);
        Assert.Equal(5.3, result.Value, precision: 10);
    }

    [Fact]
    public void RateFeatures_AreIdenticalInBothModes()
    {
        // Rate features (IsRate=true) are mode-independent: their denominators are
        // other counts (not PlayingTimeMinutes or MatchesPlayed), so Per60 == PerMatch.
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            offense: RecruitmentTestData.Offense(),
            defense: RecruitmentTestData.Defense(),
            goalkeeper: RecruitmentTestData.Goalkeeper());

        var rateFeatures = RecruitmentFeatureSet.All(RecruitmentPopulation.Field)
            .Where(f => f.IsRate)
            .Concat(RecruitmentFeatureSet.All(RecruitmentPopulation.Goalkeeper).Where(f => f.IsRate));

        foreach (var feature in rateFeatures)
        {
            var per60    = feature.Extract(row, NormalizationMode.Per60);
            var perMatch = feature.Extract(row, NormalizationMode.PerMatch);
            Assert.Equal<double?>(per60, perMatch);
        }
    }

    [Fact]
    public void AssistTurnoverRatio_ZeroTurnovers_ReturnsNull() // CAT-05
    {
        var global = new PlayerGlobalStatsDto
        {
            AssistCount = 10,
            TurnoverCount = 0,  // zero turnovers → ratio undefined
            MatchesPlayed = 10,
            PlayingTimeMinutes = 420
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "ASSIST_TURNOVER_RATIO");
        Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Null(feature.Extract(row, NormalizationMode.Per60));
    }

    [Fact]
    public void FoulsProvoked_UsesDefensePassageForceOnly() // jamais cumulé avec v2 (AnalyticsV3Catalog:174-176)
    {
        // Defense.PassageForce = 84 (band 81-84, globally unique).
        // The v2-API OffensiveFoulsDrawn covers the same event but is never available
        // in bulk for recruitment. The only valid source is Defense.PassageForce.
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            defense: RecruitmentTestData.Defense());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "FOULS_PROVOKED");
        double? result = feature.Extract(row, NormalizationMode.PerMatch);
        // Defense.PassageForce=84, MatchesPlayed=10 → 84/10 = 8.4
        Assert.NotNull(result);
        Assert.Equal(84.0 / 10.0, result.Value, precision: 10);
    }

    [Fact]
    public void FeatureVector_ImputedCount_CountsNullFeatures() // §7.3, displayed in Task 13
    {
        // A field row with no Offense/Defense/Sanctions → 6 features will return null:
        //   C10 (MISSED_SHOTS), C11 (MISSED_7M)         ← Offense = null
        //   C12 (BLOCKS), C13 (NEUTRALISATIONS), C14 (FOULS_PROVOKED) ← Defense = null
        //   C15 (PENALTIES_CONCEDED)                     ← Sanctions = null
        // All other 11 features derive from Global → not null.
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var features = RecruitmentFeatureSet.All(RecruitmentPopulation.Field);
        var raws = features.Select(f => f.Extract(row, NormalizationMode.PerMatch)).ToArray();
        int nullCount = raws.Count(v => v == null);
        Assert.Equal(6, nullCount);
        var vector = new FeatureVector(1, raws, nullCount);
        Assert.Equal(nullCount, vector.ImputedCount);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Field clustered — per-feature mapping tests (§7.3, C1-C15)
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    public void GoalsInPlay_UsesGlobalGoalCount() // C1
    {
        // Global.GoalCount = 51 (band 51-60, distinct from Offense.Buts=71 etc.)
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "GOALS_IN_PLAY");
        Assert.Equal<double?>(51.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Goals7m_UsesGlobalPenaltyGoalCount() // C2
    {
        // Global.PenaltyGoalCount = 52 (band 51-60, distinct from Offense.Buts7m=72 etc.)
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "GOALS_7M");
        Assert.Equal<double?>(52.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Assists_UsesGlobalAssistCount() // C3
    {
        // Global.AssistCount = 53 (band 51-60, distinct from Goalkeeper.PasseDecisives=120)
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "ASSISTS");
        Assert.Equal<double?>(53.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Turnovers_UsesGlobalTurnoverCount() // C4
    {
        // Global.TurnoverCount = 56 (band 51-60, distinct from Goalkeeper.PerteDeBalle=116)
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "TURNOVERS");
        Assert.Equal<double?>(56.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Interceptions_UsesGlobalInterceptionCount() // C5
    {
        // Global.InterceptionCount = 54 (band 51-60, distinct from Defense.Interceptions=81)
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "INTERCEPTIONS");
        Assert.Equal<double?>(54.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void SanctionsConceded_UsesGlobalSanctionCount() // C6
    {
        // Global.SanctionCount = 57 (band 51-60, distinct from Sanctions.Exclusions=91 etc.)
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "SANCTIONS_CONCEDED");
        Assert.Equal<double?>(57.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void OpenPlayRate_UsesGlobalGoalCountAndOpenShotAttempts() // C7
    {
        // Global.GoalCount=51 (open-play only), Global.OpenShotAttempts=58.
        // ComputeOpenPlaySuccessRate(51, 58) = 51/58*100.
        // Note: TotalGoals=103 is NOT used here (§7.3: GoalCount = open-play only).
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "OPEN_PLAY_RATE");
        double expected = 51.0 / 58.0 * 100.0;
        double? resultPerMatch = feature.Extract(row, NormalizationMode.PerMatch);
        double? resultPer60   = feature.Extract(row, NormalizationMode.Per60);
        Assert.NotNull(resultPerMatch);
        Assert.NotNull(resultPer60);
        Assert.Equal(expected, resultPerMatch.Value, precision: 10);
        Assert.Equal(expected, resultPer60.Value,   precision: 10);
    }

    [Fact]
    public void PenaltyRate_UsesGlobalPenaltySuccessRate() // C8
    {
        // Global.PenaltySuccessRate is set to 0.73 to distinguish it from
        // Global.ShotSuccessRate (default 0.0) and from Offense.TauxReussitePenalty (0.67).
        // NormalizeRate(0.73) = 73.0 (in [0,1] → × 100)
        var global = RecruitmentTestData.Global();
        global.PenaltySuccessRate = 0.73;
        var row = RecruitmentTestData.Row(global: global);
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "PENALTY_RATE");
        Assert.Equal<double?>(73.0, feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Equal<double?>(73.0, feature.Extract(row, NormalizationMode.Per60));
    }

    [Fact]
    public void AssistTurnoverRatio_UsesGlobalAssistCountAndTurnoverCount() // C9
    {
        // Global.AssistCount=53, Global.TurnoverCount=56.
        // ComputeAssistTurnoverRatio(53, 56) = 53/56
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "ASSIST_TURNOVER_RATIO");
        double? result = feature.Extract(row, NormalizationMode.PerMatch);
        Assert.NotNull(result);
        Assert.Equal(53.0 / 56.0, result.Value, precision: 10);
    }

    [Fact]
    public void MissedShots_UsesOffenseTirsRates() // C10
    {
        // Offense.TirsRates = 73 (band 71-75, distinct from Global.SanctionCount=57 etc.)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            offense: RecruitmentTestData.Offense());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "MISSED_SHOTS");
        Assert.Equal<double?>(73.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void MissedShots_NullWhenOffenseIsNull() // C10 guard
    {
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "MISSED_SHOTS");
        Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Missed7m_UsesOffensePenaltyRate() // C11
    {
        // ⚠ FIELD NAME TRAP: Offense.PenaltyRate is a COUNT of missed 7m shots ("7m ratés"),
        // NOT a success rate. It is 74 in the fixture (distinct from TirsRates=73).
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            offense: RecruitmentTestData.Offense());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "MISSED_7M");
        Assert.Equal<double?>(74.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Blocks_UsesDefenseContres() // C12
    {
        // Defense.Contres = 82 (band 81-84, distinct from Interceptions=81 etc.)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            defense: RecruitmentTestData.Defense());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "BLOCKS");
        Assert.Equal<double?>(82.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void Neutralisations_UsesDefenseNeutralisations() // C13
    {
        // Defense.Neutralisations = 83 (band 81-84)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            defense: RecruitmentTestData.Defense());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "NEUTRALISATIONS");
        Assert.Equal<double?>(83.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void PenaltiesConceded_UsesSanctionsPenaltyConcede() // C15
    {
        // Sanctions.PenaltyConcede = 94 (band 91-94)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            sanctions: RecruitmentTestData.Sanctions());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "PENALTIES_CONCEDED");
        Assert.Equal<double?>(94.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Field display-only — per-feature mapping tests (§7.3, D1-D2)
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    public void TotalGoals_UsesGlobalTotalGoals() // D1
    {
        // Global.TotalGoals = 103 (coherent exempt = GoalCount+PenaltyGoalCount = 51+52)
        // Distinct from GoalCount=51 and PenaltyGoalCount=52.
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldDisplayOnly.Single(f => f.Code == "TOTAL_GOALS");
        Assert.Equal<double?>(103.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void ShotRate_UsesGlobalShotSuccessRate() // D2
    {
        // Global.ShotSuccessRate is set to 0.68 to distinguish it from
        // Global.PenaltySuccessRate (default 0.0) and Offense.TauxReussiteTir (0.45).
        var global = RecruitmentTestData.Global();
        global.ShotSuccessRate = 0.68;
        var row = RecruitmentTestData.Row(global: global);
        var feature = RecruitmentFeatureSet.FieldDisplayOnly.Single(f => f.Code == "SHOT_RATE");
        // NormalizeRate(0.68) = 68.0
        Assert.Equal<double?>(68.0, feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Equal<double?>(68.0, feature.Extract(row, NormalizationMode.Per60));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Goalkeeper — per-feature mapping tests (§7.4, G1-G9)
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    public void GkSaves_UsesGoalkeeperArrets() // G1
    {
        // Goalkeeper.Arrets = 110 (band 110-121, distinct from Global.SaveCount=55)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_SAVES");
        Assert.Equal<double?>(110.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkPenaltySaves_UsesGoalkeeperArretsPenalty() // G2
    {
        // Goalkeeper.ArretsPenalty = 111 (band 110-121)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_PENALTY_SAVES");
        Assert.Equal<double?>(111.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkShotsFaced_UsesGoalkeeperTirsSubis() // G3
    {
        // Goalkeeper.TirsSubis = 223 (coherent exempt = Arrets+ButsPris+1 = 110+112+1)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_SHOTS_FACED");
        Assert.Equal<double?>(223.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkGoalsConceded_UsesGoalkeeperButsPris() // G4 — open-play goals only
    {
        // Goalkeeper.ButsPris = 112 (band 110-121, distinct from ButsPenalty=113)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_GOALS_CONCEDED");
        Assert.Equal<double?>(112.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkPenaltyGoalsConceded_UsesGoalkeeperButsPenalty() // G5
    {
        // Goalkeeper.ButsPenalty = 113 (band 110-121, distinct from ButsPris=112)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_PENALTY_GOALS_CONCEDED");
        Assert.Equal<double?>(113.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkSaveRate_UsesGoalkeeperArretsAndTirsSubis() // G6
    {
        // ComputeTotalSaveRate(Arrets + ArretsPenalty, TirsSubis)
        // = (110 + 111) / 223 * 100 = 221/223 * 100
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_SAVE_RATE");
        double expected = 221.0 / 223.0 * 100.0;
        double? resultPerMatch = feature.Extract(row, NormalizationMode.PerMatch);
        double? resultPer60   = feature.Extract(row, NormalizationMode.Per60);
        Assert.NotNull(resultPerMatch);
        Assert.NotNull(resultPer60);
        Assert.Equal(expected, resultPerMatch.Value, precision: 10);
        Assert.Equal(expected, resultPer60.Value,   precision: 10);
    }

    [Fact]
    public void GkPenaltySaveRate_UsesGoalkeeperArretsPenaltyAndButsPenalty() // G7
    {
        // ComputePenaltySaveRate(ArretsPenalty, ArretsPenalty + ButsPenalty)
        // ⚠ NOTE: ArretsPenalty + ButsPenalty IS the total penalty shots faced.
        // = 111 / (111 + 113) * 100 = 111/224 * 100
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_PENALTY_SAVE_RATE");
        double expected = 111.0 / 224.0 * 100.0;
        double? resultPerMatch = feature.Extract(row, NormalizationMode.PerMatch);
        double? resultPer60   = feature.Extract(row, NormalizationMode.Per60);
        Assert.NotNull(resultPerMatch);
        Assert.NotNull(resultPer60);
        Assert.Equal(expected, resultPerMatch.Value, precision: 10);
        Assert.Equal(expected, resultPer60.Value,   precision: 10);
    }

    [Fact]
    public void GkBallLosses_UsesGoalkeeperPerteDeBalleAndMauvaisePasse() // G8
    {
        // PerteDeBalle=116 + MauvaisePasse=121 = 237 (both in band 110-121)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_BALL_LOSSES");
        Assert.Equal<double?>(237.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkRelaunchAssists_UsesGoalkeeperPasseDecisives() // G9
    {
        // Goalkeeper.PasseDecisives = 120 (band 110-121, distinct from Global.AssistCount=53)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_RELAUNCH_ASSISTS");
        Assert.Equal<double?>(120.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
    }

    [Fact]
    public void GkFeatures_NullWhenGoalkeeperIsNull()
    {
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        foreach (var feature in RecruitmentFeatureSet.GoalkeeperClustered)
            Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // TimeCoverage tests
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    public void TimeCoverage_ReturnsRatio_MatchesWithPlayingTimeOverMatchesPlayed()
    {
        var global = new PlayerGlobalStatsDto { MatchesWithPlayingTime = 8, MatchesPlayed = 10 };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        Assert.Equal(0.8, RecruitmentFeatureSet.TimeCoverage(row));
    }

    [Fact]
    public void TimeCoverage_ZeroMatchesPlayed_ReturnsZero()
    {
        var global = new PlayerGlobalStatsDto { MatchesWithPlayingTime = 0, MatchesPlayed = 0 };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        Assert.Equal(0.0, RecruitmentFeatureSet.TimeCoverage(row));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Eligibility tests
    // ══════════════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData(NormalizationMode.Per60, EligibilityPreset.Large,  119, 5, 5, false)]
    [InlineData(NormalizationMode.Per60, EligibilityPreset.Large,  120, 5, 5, true)]
    [InlineData(NormalizationMode.Per60, EligibilityPreset.Strict, 299, 10, 10, false)]
    [InlineData(NormalizationMode.PerMatch, EligibilityPreset.Large, 0, 0, 5, true)]
    public void Evaluate_AppliesPresetThresholds(
        NormalizationMode mode, EligibilityPreset preset,
        double playingTimeMinutes, int matchesWithPlayingTime, int matchesPlayed, bool expected)
    {
        var global = new PlayerGlobalStatsDto
        {
            PlayingTimeMinutes = playingTimeMinutes,
            MatchesWithPlayingTime = matchesWithPlayingTime,
            MatchesPlayed = matchesPlayed
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var result = RecruitmentFeatureSet.Evaluate(row, mode, preset);
        Assert.Equal(expected, result.IsEligible);
    }

    [Fact]
    public void Evaluate_Per60_CoverageBelow90Percent_IsExcluded()
    {
        // 20 joués / 5 chronométrés → coverage = 5/20 = 0.25 < 0.9.
        // PTM=200 (avg=40 min < 90 sentinel threshold) and MWPT=5 ≥ 5 pass other checks.
        var global = new PlayerGlobalStatsDto
        {
            PlayingTimeMinutes = 200,
            MatchesWithPlayingTime = 5,
            MatchesPlayed = 20
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.Per60, EligibilityPreset.Large);
        Assert.False(result.IsEligible);
    }

    [Fact]
    public void Evaluate_PerMatch_CoverageIsIgnored()
    {
        // Same player as above (20 played / 5 chronometrés) is eligible in PerMatch/Large
        // because coverage gate does not apply to PerMatch mode.
        var global = new PlayerGlobalStatsDto
        {
            PlayingTimeMinutes = 200,
            MatchesWithPlayingTime = 5,
            MatchesPlayed = 20
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.PerMatch, EligibilityPreset.Large);
        Assert.True(result.IsEligible);
    }

    [Fact]
    public void Evaluate_Per60_SentinelMinutes_IsExcluded()
    {
        // PlayingTimeMinutes=780 (13h), MatchesWithPlayingTime=5, MatchesPlayed=5.
        // Average = 780/5 = 156 > 90 → sentinel exclusion.
        // Coverage = 5/5 = 1.0 ≥ 0.9 (passes coverage gate if sentinel weren't checked).
        var global = new PlayerGlobalStatsDto
        {
            PlayingTimeMinutes = 780,
            MatchesWithPlayingTime = 5,
            MatchesPlayed = 5
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.Per60, EligibilityPreset.Large);
        Assert.False(result.IsEligible);
    }

    [Fact]
    public void Evaluate_PerMatch_SentinelMinutes_IsRetained()
    {
        // Same sentinel player (PTM=780) is eligible in PerMatch/Large: MP=5 ≥ 5.
        var global = new PlayerGlobalStatsDto
        {
            PlayingTimeMinutes = 780,
            MatchesWithPlayingTime = 5,
            MatchesPlayed = 5
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.PerMatch, EligibilityPreset.Large);
        Assert.True(result.IsEligible);
    }

    [Fact]
    public void Evaluate_ExcludedResult_CarriesReason()
    {
        var global = new PlayerGlobalStatsDto
        {
            PlayingTimeMinutes = 100, // < 120 → excluded
            MatchesWithPlayingTime = 3,
            MatchesPlayed = 10
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.Per60, EligibilityPreset.Large);
        Assert.False(result.IsEligible);
        Assert.NotNull(result.Reason);
        Assert.NotEmpty(result.Reason);
    }
}
