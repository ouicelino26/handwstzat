using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// Task 2 — Feature extraction and eligibility unit tests.
//
// Design rules for these tests:
//  - Mapping tests (one per feature in §7.3/§7.4) use RecruitmentTestData.Row() with
//    globally-unique default ints so a cross-DTO read produces a detectably wrong value.
//    Within-DTO swaps are also detected because banding gives each field a unique int.
//  - PerMatch mode is used for most count mapping tests (expected = count / 10).
//    Representative features also carry a Per60 assertion to pin the /60 arithmetic.
//  - Rate features are mode-independent; mapping tests run both Per60 and PerMatch and
//    assert equal results.
//  - Global rate fields (PenaltySuccessRate = 73.0, ShotSuccessRate = 68.0) are now
//    banded into the fixture on the 0-100 scale (NormalizeRate is a pass-through).
//    C8 and D2 mapping tests use the fixture directly — no local overrides needed.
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
        // FeatureVector.Raw column order is load-bearing for every task that indexes
        // into ScaledMatrix. Assert exact sequence, not just set membership.
        var all = RecruitmentFeatureSet.All(RecruitmentPopulation.Field);
        var expectedCodes = RecruitmentFeatureSet.FieldClustered.Select(f => f.Code)
            .Concat(RecruitmentFeatureSet.FieldDisplayOnly.Select(f => f.Code))
            .ToList();
        Assert.Equal(expectedCodes, all.Select(f => f.Code).ToList());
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
    [InlineData(0.75, 0.75)]   // small value: passed through, NOT multiplied by 100
    [InlineData(56.1, 56.1)]   // typical handball rate on 0-100 scale: unchanged
    [InlineData(1.0, 1.0)]     // exactly 1.0: passed through (not inflated to 100)
    [InlineData(73.0, 73.0)]   // realistic 7m rate on 0-100 scale (fixture default)
    [InlineData(0.0, 0.0)]     // zero: passed through
    public void NormalizeRate_IsPassThrough_ForNonNegativeInput(double api, double expected)
    {
        // NormalizeRate is a pass-through. The API already delivers rates on 0-100.
        // Evidence: DemoDataFactory.cs:117,125,137,149,160; Teams.razor:1267.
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
    public void NormalizeCount_Per60_ReturnsCountDividedByTimeScaledTo60()
    {
        // 42 / 180 * 60 = 14.0 — if the multiplier were 90 or if it divided by MatchesPlayed
        // instead of PlayingTimeMinutes, this assertion catches it immediately.
        var row = new RecruitmentSourceRow(
            new PlayerGlobalStatsDto { PlayingTimeMinutes = 180, MatchesPlayed = 10 },
            null, null, null, null);
        double? result = RecruitmentFeatureSet.NormalizeCount(42, row, NormalizationMode.Per60);
        Assert.NotNull(result);
        Assert.Equal(14.0, result.Value, precision: 10);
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
        // PTM = 420, MatchesPlayed = 10.
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "GOALS_IN_PLAY");
        Assert.Equal<double?>(51.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
        // Per60: 51 / 420 * 60 = 7.285714... — pins the /60 multiplier and divisor
        double? per60 = feature.Extract(row, NormalizationMode.Per60);
        Assert.NotNull(per60);
        Assert.Equal(51.0 / 420.0 * 60.0, per60.Value, precision: 10);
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
        // Per60: 53 / 420 * 60
        double? per60 = feature.Extract(row, NormalizationMode.Per60);
        Assert.NotNull(per60);
        Assert.Equal(53.0 / 420.0 * 60.0, per60.Value, precision: 10);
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
        // Global.PenaltySuccessRate = 73.0 (fixture default, 0-100 scale).
        // Global.PenaltyAttempts = 59 (non-zero → result is non-null).
        // NormalizeRate is a pass-through: 73.0 → 73.0.
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "PENALTY_RATE");
        Assert.Equal<double?>(73.0, feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Equal<double?>(73.0, feature.Extract(row, NormalizationMode.Per60));
    }

    [Fact]
    public void PenaltyRate_ZeroPenaltyAttempts_ReturnsNull() // C8 — no data ≠ bad penalty taker
    {
        // A player who never took a 7m must not appear as "0% penalty taker" in K-Means.
        var global = RecruitmentTestData.Global(penaltyAttempts: 0);
        var row = RecruitmentTestData.Row(global: global);
        var feature = RecruitmentFeatureSet.FieldClustered.Single(f => f.Code == "PENALTY_RATE");
        Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Null(feature.Extract(row, NormalizationMode.Per60));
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
        // Per60: 82 / 420 * 60 — exercises a Defense-sourced count in Per60 mode
        double? per60 = feature.Extract(row, NormalizationMode.Per60);
        Assert.NotNull(per60);
        Assert.Equal(82.0 / 420.0 * 60.0, per60.Value, precision: 10);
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
        // Global.ShotSuccessRate = 68.0 (fixture default, 0-100 scale).
        // Global.ShotAttempts = 104 (non-zero → result is non-null).
        // NormalizeRate is a pass-through: 68.0 → 68.0.
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global());
        var feature = RecruitmentFeatureSet.FieldDisplayOnly.Single(f => f.Code == "SHOT_RATE");
        Assert.Equal<double?>(68.0, feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Equal<double?>(68.0, feature.Extract(row, NormalizationMode.Per60));
    }

    [Fact]
    public void ShotRate_ZeroShotAttempts_ReturnsNull() // D2 — no attempts is not "0% shooter"
    {
        var global = RecruitmentTestData.Global(shotAttempts: 0);
        var row = RecruitmentTestData.Row(global: global);
        var feature = RecruitmentFeatureSet.FieldDisplayOnly.Single(f => f.Code == "SHOT_RATE");
        Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Null(feature.Extract(row, NormalizationMode.Per60));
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
        // Goalkeeper.TirsSubis = 447 (coherent: Arrets+ArretsPenalty+ButsPris+ButsPenalty+1 = 110+111+112+113+1)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_SHOTS_FACED");
        Assert.Equal<double?>(447.0 / 10.0, feature.Extract(row, NormalizationMode.PerMatch));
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
        // = (110 + 111) / 447 * 100 = 221/447 * 100 ≈ 49.4% (realistic)
        var row = RecruitmentTestData.Row(
            global: RecruitmentTestData.Global(),
            goalkeeper: RecruitmentTestData.Goalkeeper());
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_SAVE_RATE");
        double expected = 221.0 / 447.0 * 100.0;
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
    public void GkSaveRate_ZeroTirsSubis_ReturnsNull() // G6 — undefined when no shots faced
    {
        var gk = RecruitmentTestData.Goalkeeper(tirsSubis: 0);
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global(), goalkeeper: gk);
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_SAVE_RATE");
        Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Null(feature.Extract(row, NormalizationMode.Per60));
    }

    [Fact]
    public void GkPenaltySaveRate_ZeroPenaltyShotsFaced_ReturnsNull() // G7 — undefined when no penalties faced
    {
        // ArretsPenalty=0 AND ButsPenalty=0 → denominator = 0 → null
        var gk = RecruitmentTestData.Goalkeeper(arretsPenalty: 0, butsPenalty: 0);
        var row = RecruitmentTestData.Row(global: RecruitmentTestData.Global(), goalkeeper: gk);
        var feature = RecruitmentFeatureSet.GoalkeeperClustered.Single(f => f.Code == "GK_PENALTY_SAVE_RATE");
        Assert.Null(feature.Extract(row, NormalizationMode.PerMatch));
        Assert.Null(feature.Extract(row, NormalizationMode.Per60));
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
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Large,  119, 5,  5,  false)] // PTM below Large threshold
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Large,  120, 5,  5,  true)]  // PTM at exact Large threshold
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Strict, 299, 10, 10, false)] // PTM below Strict threshold
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Strict, 300, 10, 10, true)]  // PTM at exact Strict threshold
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Strict, 300, 9,  10, false)] // PTM passes but MWPT < 10
    [InlineData(NormalizationMode.PerMatch, EligibilityPreset.Large,  0,   0,  5,  true)]  // PerMatch/Large: MP=5 ≥ 5
    [InlineData(NormalizationMode.PerMatch, EligibilityPreset.Strict, 0,   0,  9,  false)] // PerMatch/Strict: MP=9 < 10
    [InlineData(NormalizationMode.PerMatch, EligibilityPreset.Strict, 0,   0,  10, true)]  // PerMatch/Strict: MP=10 ≥ 10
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
        var result = RecruitmentFeatureSet.Evaluate(row, mode, preset, RecruitmentPopulation.Field);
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
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.Per60, EligibilityPreset.Large, RecruitmentPopulation.Field);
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
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.PerMatch, EligibilityPreset.Large, RecruitmentPopulation.Field);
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
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.Per60, EligibilityPreset.Large, RecruitmentPopulation.Field);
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
        var result = RecruitmentFeatureSet.Evaluate(row, NormalizationMode.PerMatch, EligibilityPreset.Large, RecruitmentPopulation.Field);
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
        var result = RecruitmentFeatureSet.Evaluate(
            row, NormalizationMode.Per60, EligibilityPreset.Large, RecruitmentPopulation.Field);
        Assert.False(result.IsEligible);
        Assert.NotNull(result.Reason);
        Assert.NotEmpty(result.Reason);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Goalkeeper exposure gate
    //
    // The compare endpoint returns a goalkeeper block for EVERY requested player,
    // not only for keepers: in the production payload of 2026-12-06 the
    // `goalkeeper` list carried 1521 entries for 1521 requested ids. So a keeper
    // with no recorded save events does not arrive as a null block — she arrives
    // as a block of zeros, which the /match mode has no gate against.
    //
    // Measured on that payload, PerMatch/Large: 228 keepers eligible, of which
    // 24 had TirsSubis == 0 while having played 39 to 133 matches. Those zeros
    // are missing events, not performance.
    //
    // Why it had to be fixed rather than documented: GK_GOALS_CONCEDED is
    // LowerIsBetter, so RecruitmentScoring negates it. The cohort's conceded
    // goals ran 0.000 to 23.025 per match; an absent-event row inverts to 0,
    // which IS the maximum of the column, so min-max hands it normed = 1.0 —
    // full marks on "buts encaisses" for having no data. That is the house
    // contract's cardinal rule ("0 is never a stand-in for no data") broken on a
    // scored, ranked, displayed value.
    // ══════════════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData(NormalizationMode.PerMatch, EligibilityPreset.Large)]
    [InlineData(NormalizationMode.PerMatch, EligibilityPreset.Strict)]
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Large)]
    [InlineData(NormalizationMode.Per60,    EligibilityPreset.Strict)]
    public void Evaluate_Goalkeeper_WithoutShotsFaced_IsExcluded(
        NormalizationMode mode, EligibilityPreset preset)
    {
        // Player 878 of the production payload: flagged keeper, position GB,
        // 133 matches played, TirsSubis = 0. Passes every time-based gate.
        var global = new PlayerGlobalStatsDto
        {
            PlayerId = 878,
            IsGoalkeeper = true,
            PositionCode = "GB",
            PlayingTimeMinutes = 4000,
            MatchesWithPlayingTime = 133,
            MatchesPlayed = 133,
        };
        var goalkeeper = new PlayerGoalkeeperStatsDto
        {
            PlayerId = 878,
            TirsSubis = 0,
            Arrets = 0,
            ButsPris = 0,
            PerteDeBalle = 16,
            MauvaisePasse = 3,
            PasseDecisives = 9,
        };
        var row = new RecruitmentSourceRow(global, null, null, null, goalkeeper);

        var result = RecruitmentFeatureSet.Evaluate(row, mode, preset, RecruitmentPopulation.Goalkeeper);

        Assert.False(result.IsEligible);
        Assert.NotNull(result.Reason);
        // The reason has to name the exposure, not a time threshold she passes:
        // otherwise the excluded list sends a coach looking for the wrong cause.
        Assert.Contains("TirsSubis", result.Reason);
    }

    [Fact]
    public void Evaluate_Goalkeeper_WithShotsFaced_IsRetained()
    {
        // The same row with a single recorded shot faced is assessable and must
        // stay in, so the gate cannot be satisfied by excluding every keeper.
        var global = new PlayerGlobalStatsDto
        {
            PlayerId = 879,
            IsGoalkeeper = true,
            PositionCode = "GB",
            PlayingTimeMinutes = 4000,
            MatchesWithPlayingTime = 133,
            MatchesPlayed = 133,
        };
        var goalkeeper = new PlayerGoalkeeperStatsDto { PlayerId = 879, TirsSubis = 1 };
        var row = new RecruitmentSourceRow(global, null, null, null, goalkeeper);

        var result = RecruitmentFeatureSet.Evaluate(
            row, NormalizationMode.PerMatch, EligibilityPreset.Large,
            RecruitmentPopulation.Goalkeeper);

        Assert.True(result.IsEligible);
    }

    [Fact]
    public void Evaluate_Goalkeeper_WithNoGoalkeeperBlock_IsExcluded()
    {
        // A missing block makes all 9 goalkeeper features null, which standardises
        // to an all-zero vector: a zero-norm row that KnnIndex cannot compare to
        // anything and that plots exactly on the cohort mean. Unassessable for the
        // same reason as a zero-exposure row.
        var global = new PlayerGlobalStatsDto
        {
            PlayerId = 880,
            IsGoalkeeper = true,
            PositionCode = "GB",
            MatchesPlayed = 20,
        };
        var row = new RecruitmentSourceRow(global, null, null, null, null);

        var result = RecruitmentFeatureSet.Evaluate(
            row, NormalizationMode.PerMatch, EligibilityPreset.Large,
            RecruitmentPopulation.Goalkeeper);

        Assert.False(result.IsEligible);
        Assert.NotNull(result.Reason);
    }

    [Fact]
    public void Evaluate_Field_IgnoresTheGoalkeeperBlockEntirely()
    {
        // The gate is scoped to the goalkeeper population. A field player carries
        // a zeroed goalkeeper block in every production payload, and gating her on
        // it would empty the field cohort — the opposite failure.
        var global = new PlayerGlobalStatsDto
        {
            PlayerId = 881,
            MatchesPlayed = 20,
        };
        var goalkeeper = new PlayerGoalkeeperStatsDto { PlayerId = 881, TirsSubis = 0 };
        var row = new RecruitmentSourceRow(global, null, null, null, goalkeeper);

        var result = RecruitmentFeatureSet.Evaluate(
            row, NormalizationMode.PerMatch, EligibilityPreset.Large,
            RecruitmentPopulation.Field);

        Assert.True(result.IsEligible);
    }
}
