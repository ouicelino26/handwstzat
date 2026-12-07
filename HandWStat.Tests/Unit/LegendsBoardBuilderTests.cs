using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Services.Analytics;

namespace HandWStat.Tests.Unit;

public class LegendsBoardBuilderTests
{
    // ── Helper ──────────────────────────────────────────────────────────────────

    private static PlayerGlobalStatsDto MakePlayer(
        int id,
        string name,
        bool isGoalkeeper = false,
        int goals = 0,
        int assists = 0,
        int interceptions = 0,
        int saves = 0,
        int counters = 0,
        int forcedPassages = 0,
        int penaltiesWon = 0,
        int penaltySaves = 0,
        int penaltyGoals = 0,
        int shotAttempts = 0,
        int shotsFaced = 0,
        int matches = 0,
        int seasons = 0) => new()
    {
        PlayerId = id,
        FullName = name,
        IsGoalkeeper = isGoalkeeper,
        TotalGoals = goals,
        AssistCount = assists,
        InterceptionCount = interceptions,
        SaveCount = saves,
        CounterCount = counters,
        ForcedPassageCount = forcedPassages,
        PenaltiesWonCount = penaltiesWon,
        PenaltySaveCount = penaltySaves,
        PenaltyGoalCount = penaltyGoals,
        ShotAttempts = shotAttempts,
        ShotsFaced = shotsFaced,
        MatchesPlayed = matches,
        SeasonsPlayed = seasons,
    };

    // ── Tests ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Build_EmptyList_ReturnsEmptyBoard_WithoutThrowing()
    {
        var board = LegendsBoardBuilder.Build([]);

        Assert.Equal(0, board.AthleteCount);
        Assert.Equal(0, board.TotalGoals);
        Assert.Equal(0, board.TotalMatches);
        Assert.Null(board.TheLegend);
        Assert.Empty(board.Records);
        Assert.Empty(board.Podium);
        // MINEUR 3: guard against vacuous Assert.All on an empty collection
        Assert.Equal(4, board.Categories.Count);
        Assert.All(board.Categories.Values, c => Assert.Null(c.Champion));
    }

    [Fact]
    public void Build_Scorers_OrderedByTotalGoals_Descending()
    {
        var players = new[]
        {
            MakePlayer(1, "A", goals: 10),
            MakePlayer(2, "B", goals: 50),
            MakePlayer(3, "C", goals: 25),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Scorers].Rows;

        Assert.Equal(50, rows[0].Value);
        Assert.Equal(25, rows[1].Value);
        Assert.Equal(10, rows[2].Value);
        // MINEUR 4: Rank is a contract consumed by Tasks 5-11
        Assert.Equal(1, rows[0].Rank);
        Assert.Equal(2, rows[1].Rank);
        Assert.Equal(3, rows[2].Rank);
    }

    [Fact]
    public void Build_Scorers_ExcludesGoalkeepers()
    {
        var players = new[]
        {
            MakePlayer(1, "GK", isGoalkeeper: true, goals: 100),
            MakePlayer(2, "Player", goals: 5),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Scorers].Rows;

        Assert.Single(rows);
        Assert.Equal(2, rows[0].Player.PlayerId);
    }

    [Fact]
    public void Build_Assists_IncludesGoalkeepers()
    {
        // IMPORTANT 1: Assists scope is ALL players; a goalkeeper with assists must appear.
        var players = new[]
        {
            MakePlayer(1, "GK", isGoalkeeper: true, assists: 15),
            MakePlayer(2, "Field", assists: 10),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Assists].Rows;

        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].Player.PlayerId); // GK ranks first (15 assists)
        Assert.True(rows[0].Player.IsGoalkeeper);
    }

    [Fact]
    public void Build_Goalkeepers_OnlyGoalkeepers_OrderedBySaveCount()
    {
        var players = new[]
        {
            MakePlayer(1, "Field", isGoalkeeper: false, saves: 100),
            MakePlayer(2, "GK1", isGoalkeeper: true, saves: 30),
            MakePlayer(3, "GK2", isGoalkeeper: true, saves: 50),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Goalkeepers].Rows;

        Assert.Equal(2, rows.Count);
        Assert.Equal(50, rows[0].Value);
        Assert.Equal(30, rows[1].Value);
    }

    [Fact]
    public void Build_Defense_SortedByInterceptions_NotByDefensiveComposite()
    {
        // A has high counters but low interceptions; B has high interceptions
        var players = new[]
        {
            MakePlayer(1, "A", interceptions: 5, counters: 100),
            MakePlayer(2, "B", interceptions: 15, counters: 1),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Defense].Rows;

        Assert.Equal(15, rows[0].Value);
        Assert.Equal(5, rows[1].Value);
    }

    [Fact]
    public void Build_Wall_CappedAt_WallSize()
    {
        var players = Enumerable.Range(1, 30)
            .Select(i => MakePlayer(i, $"P{i}", goals: 30 - i))
            .ToArray();

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Scorers].Rows;

        Assert.Equal(LegendsBoardBuilder.WallSize, rows.Count);
    }

    [Fact]
    public void Build_GaugeRatio_IsOne_ForLeader_AndProportional_ForOthers()
    {
        var players = new[]
        {
            MakePlayer(1, "Leader", goals: 143),
            MakePlayer(2, "Second", goals: 61),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Scorers].Rows;

        Assert.Equal(1.0, rows[0].GaugeRatio);
        // 61 / 143 = 0.4265734... → rounds to 0.4266
        Assert.Equal(0.4266, rows[1].GaugeRatio, 4);
    }

    [Fact]
    public void Build_GaugeRatio_IsZero_WhenLeaderValueIsZero()
    {
        var players = new[]
        {
            MakePlayer(1, "A", goals: 0),
            MakePlayer(2, "B", goals: 0),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Scorers].Rows;

        // MINEUR 3: guard against vacuous Assert.All on an empty collection
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(0.0, r.GaugeRatio));
    }

    [Fact]
    public void Build_EqualValues_OrderedDeterministically_ByPlayerId()
    {
        var players = new[]
        {
            MakePlayer(10, "High ID", goals: 20),
            MakePlayer(3, "Low ID", goals: 20),
        };

        var board = LegendsBoardBuilder.Build(players);
        var rows = board.Categories[LegendsCategory.Scorers].Rows;

        Assert.Equal(3, rows[0].Player.PlayerId);
        Assert.Equal(10, rows[1].Player.PlayerId);
    }

    [Fact]
    public void Build_ContextChips_OmitZeroValuedMetrics()
    {
        // penaltyGoals = 0 and penaltiesWon = 0 → those chips must be absent
        var p = MakePlayer(1, "A", goals: 10, penaltyGoals: 0, penaltiesWon: 0,
            shotAttempts: LegendsBoardBuilder.MinShotSample + 5);
        p.ShotSuccessRate = 40.0;
        var players = new[] { p };

        var board = LegendsBoardBuilder.Build(players);
        var chips = board.Categories[LegendsCategory.Scorers].Rows[0].Context;

        Assert.DoesNotContain(chips, c => c.Label == "buts 7m");
        Assert.DoesNotContain(chips, c => c.Label == "7m obtenus");
        // The rate chip is always present (shows value or "—")
        Assert.Contains(chips, c => c.Label == "réussite");
    }

    [Fact]
    public void Build_ContextChips_IncludeCountersAndForcedPassages_OnDefense()
    {
        // IMPORTANT 2: assert values too — an inversion of CounterCount/ForcedPassageCount
        // in the chip builder would otherwise go undetected.
        var players = new[]
        {
            MakePlayer(1, "Defender", interceptions: 10, counters: 5, forcedPassages: 3),
        };

        var board = LegendsBoardBuilder.Build(players);
        var chips = board.Categories[LegendsCategory.Defense].Rows[0].Context;

        Assert.Equal("5", chips.Single(c => c.Label == "contres").Value);
        Assert.Equal("3", chips.Single(c => c.Label == "PF provoqués").Value);
    }

    [Fact]
    public void Build_ShotSuccessRateChip_ShowsDash_BelowMinShotSample()
    {
        // shotAttempts is below MinShotSample → quality Low → chip shows "—"
        var p = MakePlayer(1, "Player", goals: 10,
            shotAttempts: LegendsBoardBuilder.MinShotSample - 1);
        p.ShotSuccessRate = 50.0;
        var players = new[] { p };

        var board = LegendsBoardBuilder.Build(players);
        var chips = board.Categories[LegendsCategory.Scorers].Rows[0].Context;

        var rateChip = chips.Single(c => c.Label == "réussite");
        Assert.Equal("—", rateChip.Value);
    }

    [Fact]
    public void Build_Champion_IsNull_WhenCategoryHasNoPlayers()
    {
        // Only a goalkeeper — Scorers and Defense categories will be empty
        var players = new[]
        {
            MakePlayer(1, "GK", isGoalkeeper: true, saves: 50),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Null(board.Categories[LegendsCategory.Scorers].Champion);
        Assert.Null(board.Categories[LegendsCategory.Defense].Champion);
    }

    [Fact]
    public void Build_HeroTotals_SumGoalsAndMatches_AcrossAllPlayers()
    {
        var players = new[]
        {
            MakePlayer(1, "A", goals: 30, matches: 100),
            MakePlayer(2, "GK", isGoalkeeper: true, goals: 2, matches: 80),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(2, board.AthleteCount);
        Assert.Equal(32, board.TotalGoals);
        Assert.Equal(180, board.TotalMatches);
    }

    [Fact]
    public void Build_Podium_Top3_ExcludesGoalkeepers_TieBreakByPlayerId()
    {
        // MINEUR 5: Podium is new logic (not in the original Legends.razor.cs with stable
        // insertion order). Verify top-3, GK exclusion, and PlayerId tie-break.
        var players = new[]
        {
            MakePlayer(10, "GK",    isGoalkeeper: true, goals: 200), // excluded
            MakePlayer(5,  "Alpha", goals: 50),
            MakePlayer(3,  "Beta",  goals: 50), // tie with Alpha → lower id wins
            MakePlayer(1,  "Gamma", goals: 30),
            MakePlayer(2,  "Delta", goals: 20), // 4th — outside podium
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(3, board.Podium.Count);
        Assert.Equal(3, board.Podium[0].PlayerId);  // tie-break: 3 < 5
        Assert.Equal(5, board.Podium[1].PlayerId);
        Assert.Equal(1, board.Podium[2].PlayerId);
        Assert.DoesNotContain(board.Podium, p => p.IsGoalkeeper);
    }

    [Fact]
    public void Build_GoalkeeperSaveRateChip_ShowsDash_BelowMinShotsFacedSample()
    {
        // MINEUR 6: MinShotsFacedSample must be anchored by a test, as MinShotSample is.
        // shotsFaced below MinShotsFacedSample → quality Low → chip "réussite" shows "—"
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 10,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample - 1);
        gk.GoalkeeperSaveRate = 55.0;

        var board = LegendsBoardBuilder.Build(new[] { gk });
        var chips = board.Categories[LegendsCategory.Goalkeepers].Rows[0].Context;

        var rateChip = chips.Single(c => c.Label == "réussite");
        Assert.Equal("—", rateChip.Value);
    }

    [Fact]
    public void Build_GoalkeeperPenaltySaveChip_IncludedWhenNonZero_OmittedWhenZero()
    {
        // MINEUR 6: "arrêts 7m" chip follows the same zero-omission rule as other int chips.
        var gkWith = MakePlayer(1, "GK1", isGoalkeeper: true, saves: 20, penaltySaves: 4,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10);
        gkWith.GoalkeeperSaveRate = 62.5;
        var gkWithout = MakePlayer(2, "GK2", isGoalkeeper: true, saves: 15, penaltySaves: 0,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10);
        gkWithout.GoalkeeperSaveRate = 50.0;

        var board = LegendsBoardBuilder.Build(new[] { gkWith, gkWithout });
        var rows = board.Categories[LegendsCategory.Goalkeepers].Rows;

        // gkWith ranks first (saves: 20 > 15)
        Assert.Equal("4", rows[0].Context.Single(c => c.Label == "arrêts 7m").Value);
        Assert.DoesNotContain(rows[1].Context, c => c.Label == "arrêts 7m");
    }

    // ── TheLegend tests (Task 5) ─────────────────────────────────────────────────

    [Fact]
    public void TheLegend_IsNull_WhenNoPlayers()
    {
        var board = LegendsBoardBuilder.Build([]);
        Assert.Null(board.TheLegend);
    }

    [Fact]
    public void TheLegend_PicksHighestDominance_AcrossCategories()
    {
        // Scorers: 5 qualified, leader=50, median=8, dominance=6.25
        // Assists: 5 qualified, leader=100, median=8, dominance=12.5
        // → Assists wins (12.5 > 6.25)
        var players = new[]
        {
            MakePlayer(1,  "S1", goals: 50, assists: 0),
            MakePlayer(2,  "S2", goals: 10, assists: 0),
            MakePlayer(3,  "S3", goals:  8, assists: 0),
            MakePlayer(4,  "S4", goals:  7, assists: 0),
            MakePlayer(5,  "S5", goals:  6, assists: 0),
            MakePlayer(6,  "A1", goals:  0, assists: 100),
            MakePlayer(7,  "A2", goals:  0, assists:  10),
            MakePlayer(8,  "A3", goals:  0, assists:   8),
            MakePlayer(9,  "A4", goals:  0, assists:   7),
            MakePlayer(10, "A5", goals:  0, assists:   6),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        Assert.Equal(6, board.TheLegend.Player.PlayerId);
        Assert.Equal(LegendsCategory.Assists, board.TheLegend.Category);
        Assert.Equal(100, board.TheLegend.Value);
        Assert.Equal(12.5, board.TheLegend.DominanceRatio, 3);
    }

    [Fact]
    public void TheLegend_CanBeAGoalkeeper()
    {
        // Scorers: leader=100 goals, median=15, dominance≈6.67
        // GK:     leader=50 saves, median=2,  dominance=25.0
        // GK wins by dominance (25 > 6.67) but NOT by raw value (50 < 100)
        var players = new[]
        {
            MakePlayer(1,  "S1",  goals: 100),
            MakePlayer(2,  "S2",  goals:  20),
            MakePlayer(3,  "S3",  goals:  15),
            MakePlayer(4,  "S4",  goals:  12),
            MakePlayer(5,  "S5",  goals:  10),
            MakePlayer(6,  "GK1", isGoalkeeper: true, saves: 50),
            MakePlayer(7,  "GK2", isGoalkeeper: true, saves:  3),
            MakePlayer(8,  "GK3", isGoalkeeper: true, saves:  2),
            MakePlayer(9,  "GK4", isGoalkeeper: true, saves:  2),
            MakePlayer(10, "GK5", isGoalkeeper: true, saves:  1),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        Assert.True(board.TheLegend.Player.IsGoalkeeper);
        Assert.Equal(LegendsCategory.Goalkeepers, board.TheLegend.Category);
        Assert.Equal(50, board.TheLegend.Value);
        Assert.Equal(25.0, board.TheLegend.DominanceRatio, 3);
        // Key assertion: GK wins despite having fewer raw value than the top scorer
        Assert.True(board.TheLegend.Value < 100,
            "GK wins by dominance (25×), not by raw value: 50 saves < 100 goals");
    }

    [Fact]
    public void TheLegend_GoalkeeperContext_UsesSavesAndPenaltySaves()
    {
        // 5 GKs: leader dominates the category, no field players → TheLegend is the GK
        var gkLeader = MakePlayer(1, "GK Leader", isGoalkeeper: true, saves: 60,
            penaltySaves: 7, shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10,
            matches: 42, seasons: 5);
        gkLeader.GoalkeeperSaveRate = 70.0;

        var players = new[]
        {
            gkLeader,
            MakePlayer(2, "GK2", isGoalkeeper: true, saves: 3),
            MakePlayer(3, "GK3", isGoalkeeper: true, saves: 2),
            MakePlayer(4, "GK4", isGoalkeeper: true, saves: 2),
            MakePlayer(5, "GK5", isGoalkeeper: true, saves: 1),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        Assert.True(board.TheLegend.Player.IsGoalkeeper);

        var chips = board.TheLegend.Context;
        // "% d'arrêts" is omitted: headline already tells the GK saves story
        Assert.Equal(3, chips.Count); // matchs + saisons + arrêts 7m
        Assert.Equal("42", chips.Single(c => c.Label == "matchs").Value);
        Assert.Equal("5",  chips.Single(c => c.Label == "saisons").Value);
        Assert.Equal("7",  chips.Single(c => c.Label == "arrêts 7m").Value);
        Assert.DoesNotContain(chips, c => c.Label == "réussite");
        Assert.DoesNotContain(chips, c => c.Label == "passes");
        Assert.DoesNotContain(chips, c => c.Label == "buts 7m");
    }

    [Fact]
    public void TheLegend_FieldPlayerContext_ShowsPassesGoalsAndPenalties()
    {
        // A scorer as The Legend exposes all five context chips (none zero).
        var leader = MakePlayer(1, "Leader",
            goals: 100, assists: 15, penaltyGoals: 3, penaltiesWon: 7,
            matches: 50, seasons: 4);

        var players = new[]
        {
            leader,
            MakePlayer(2, "P2", goals: 10),
            MakePlayer(3, "P3", goals:  8),
            MakePlayer(4, "P4", goals:  7),
            MakePlayer(5, "P5", goals:  6),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        Assert.Equal(1, board.TheLegend.Player.PlayerId);
        Assert.Equal(LegendsCategory.Scorers, board.TheLegend.Category);

        var chips = board.TheLegend.Context;
        Assert.Equal(5, chips.Count); // matchs + saisons + passes + buts 7m + 7m obtenus
        Assert.Equal("50", chips.Single(c => c.Label == "matchs").Value);
        Assert.Equal("4",  chips.Single(c => c.Label == "saisons").Value);
        Assert.Equal("15", chips.Single(c => c.Label == "passes").Value);
        Assert.Equal("3",  chips.Single(c => c.Label == "buts 7m").Value);
        Assert.Equal("7",  chips.Single(c => c.Label == "7m obtenus").Value);
        Assert.DoesNotContain(chips, c => c.Label == "réussite");
        Assert.DoesNotContain(chips, c => c.Label == "arrêts 7m");
    }

    [Fact]
    public void TheLegend_SkipsCategory_BelowMinCategorySize()
    {
        // Scorers: LegendsBoardBuilder.MinCategorySize - 1 qualified → excluded even though
        // their dominance (200/2=100) would be highest of all categories.
        // Only with the size guard excluded does Assists (10/5=2.0) win.
        Assert.True(4 < LegendsBoardBuilder.MinCategorySize,
            "Setup invariant: 4 scorer qualifiers must be below MinCategorySize");

        var players = new[]
        {
            // 4 scorers — high dominance (200/2=100) but below MinCategorySize
            MakePlayer(1, "SHigh", goals: 200, assists: 0),
            MakePlayer(2, "S2",   goals:   2, assists: 0),
            MakePlayer(3, "S3",   goals:   2, assists: 0),
            MakePlayer(4, "S4",   goals:   2, assists: 0),
            // 5 assisters — lower dominance (10/5=2.0) but exactly MinCategorySize
            MakePlayer(5, "A1",   goals: 0, assists: 10),
            MakePlayer(6, "A2",   goals: 0, assists:  5),
            MakePlayer(7, "A3",   goals: 0, assists:  5),
            MakePlayer(8, "A4",   goals: 0, assists:  5),
            MakePlayer(9, "A5",   goals: 0, assists:  5),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        // Scorers excluded; Assists wins despite lower dominance
        Assert.Equal(LegendsCategory.Assists, board.TheLegend.Category);
        Assert.Equal(5, board.TheLegend.Player.PlayerId);
        Assert.Equal(10, board.TheLegend.Value);
    }

    [Fact]
    public void TheLegend_FallsBackToTopScorer_WhenNoCategoryQualifies()
    {
        // Only 3 field players (< MinCategorySize) → no category qualifies → fallback
        Assert.True(3 < LegendsBoardBuilder.MinCategorySize,
            "Setup invariant: 3 qualifiers must be below MinCategorySize");

        var players = new[]
        {
            MakePlayer(1, "P1", goals: 100),
            MakePlayer(2, "P2", goals:  50),
            MakePlayer(3, "P3", goals:  30),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        Assert.Equal(LegendsCategory.Scorers, board.TheLegend.Category);
        Assert.Equal(1, board.TheLegend.Player.PlayerId);
        Assert.Equal(100, board.TheLegend.Value);
        Assert.Equal(0.0, board.TheLegend.DominanceRatio);
    }

    [Fact]
    public void TheLegend_FallsBackToTopGoalkeeper_WhenAllPlayersAreGoalkeepers()
    {
        // 3 GKs (< MinCategorySize) and no field players — all categories exclude.
        // The card must NOT disappear: fallback should designate the top GK.
        Assert.True(3 < LegendsBoardBuilder.MinCategorySize,
            "Setup invariant: 3 GK qualifiers must be below MinCategorySize");

        var players = new[]
        {
            MakePlayer(1, "GK1", isGoalkeeper: true, saves: 40),
            MakePlayer(2, "GK2", isGoalkeeper: true, saves: 20),
            MakePlayer(3, "GK3", isGoalkeeper: true, saves: 10),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.NotNull(board.TheLegend);
        Assert.Equal(LegendsCategory.Goalkeepers, board.TheLegend.Category);
        Assert.Equal(1, board.TheLegend.Player.PlayerId);
        Assert.Equal(40, board.TheLegend.Value);
        Assert.Equal(0.0, board.TheLegend.DominanceRatio);
    }

    [Fact]
    public void TheLegend_ContextChip_OmitsLeaderMetricWhenRedundant()
    {
        // Case A: Assister as Legend → "passes" chip absent (headline already shows AssistCount)
        var assistLeader = MakePlayer(1, "AL",
            goals: 0, assists: 100, penaltiesWon: 5, matches: 30, seasons: 3);
        var assists5 = new[]
        {
            assistLeader,
            MakePlayer(2, "A2", goals: 0, assists: 10),
            MakePlayer(3, "A3", goals: 0, assists:  8),
            MakePlayer(4, "A4", goals: 0, assists:  7),
            MakePlayer(5, "A5", goals: 0, assists:  6),
        };
        var boardA = LegendsBoardBuilder.Build(assists5);
        Assert.NotNull(boardA.TheLegend);
        Assert.Equal(LegendsCategory.Assists, boardA.TheLegend.Category);
        Assert.Equal(100, boardA.TheLegend.Value);
        Assert.DoesNotContain(boardA.TheLegend.Context, c => c.Label == "passes");
        // Other chips still present
        Assert.Equal("5", boardA.TheLegend.Context.Single(c => c.Label == "7m obtenus").Value);

        // Case B: GK as Legend → "réussite" chip absent (headline already tells the saves story)
        var gkLeader = MakePlayer(6, "GK",
            isGoalkeeper: true, saves: 60, penaltySaves: 4,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10, matches: 25, seasons: 2);
        gkLeader.GoalkeeperSaveRate = 70.0;
        var gks5 = new[]
        {
            gkLeader,
            MakePlayer(7,  "GK2", isGoalkeeper: true, saves: 3),
            MakePlayer(8,  "GK3", isGoalkeeper: true, saves: 2),
            MakePlayer(9,  "GK4", isGoalkeeper: true, saves: 2),
            MakePlayer(10, "GK5", isGoalkeeper: true, saves: 1),
        };
        var boardB = LegendsBoardBuilder.Build(gks5);
        Assert.NotNull(boardB.TheLegend);
        Assert.Equal(LegendsCategory.Goalkeepers, boardB.TheLegend.Category);
        Assert.DoesNotContain(boardB.TheLegend.Context, c => c.Label == "réussite");
        // "arrêts 7m" is not a duplicate: it is a distinct stat
        Assert.Equal("4", boardB.TheLegend.Context.Single(c => c.Label == "arrêts 7m").Value);
    }

    [Fact]
    public void TheLegend_TieOnDominance_BrokenByRawValueThenPlayerId()
    {
        // Sub-test 1: same dominance (10.0), different raw value → higher raw value wins
        // Scorers: leader=100 goals, median=10, dominance=10.0
        // Assists: leader=200 assists, median=20, dominance=10.0
        var players1 = new[]
        {
            MakePlayer(1,  "S1", goals: 100, assists: 0),
            MakePlayer(2,  "S2", goals:  10, assists: 0),
            MakePlayer(3,  "S3", goals:  10, assists: 0),
            MakePlayer(4,  "S4", goals:  10, assists: 0),
            MakePlayer(5,  "S5", goals:  10, assists: 0),
            MakePlayer(6,  "A1", goals:   0, assists: 200),
            MakePlayer(7,  "A2", goals:   0, assists:  20),
            MakePlayer(8,  "A3", goals:   0, assists:  20),
            MakePlayer(9,  "A4", goals:   0, assists:  20),
            MakePlayer(10, "A5", goals:   0, assists:  20),
        };
        var board1 = LegendsBoardBuilder.Build(players1);
        Assert.NotNull(board1.TheLegend);
        Assert.Equal(LegendsCategory.Assists, board1.TheLegend.Category);
        Assert.Equal(200, board1.TheLegend.Value);

        // Sub-test 2: same dominance (10.0) AND same raw value (50) → lower PlayerId wins
        // Scorers: leader PlayerId=20, goals=50, median=5
        // Assists: leader PlayerId=10, assists=50, median=5
        var players2 = new[]
        {
            MakePlayer(20, "S1", goals: 50, assists: 0),
            MakePlayer(1,  "S2", goals:  5, assists: 0),
            MakePlayer(2,  "S3", goals:  5, assists: 0),
            MakePlayer(3,  "S4", goals:  5, assists: 0),
            MakePlayer(4,  "S5", goals:  5, assists: 0),
            MakePlayer(10, "A1", goals:  0, assists: 50),
            MakePlayer(21, "A2", goals:  0, assists:  5),
            MakePlayer(22, "A3", goals:  0, assists:  5),
            MakePlayer(23, "A4", goals:  0, assists:  5),
            MakePlayer(24, "A5", goals:  0, assists:  5),
        };
        var board2 = LegendsBoardBuilder.Build(players2);
        Assert.NotNull(board2.TheLegend);
        Assert.Equal(10, board2.TheLegend.Player.PlayerId);
        Assert.Equal(LegendsCategory.Assists, board2.TheLegend.Category);
        Assert.Equal(50, board2.TheLegend.Value);
    }

    [Fact]
    public void Build_GoalkeeperRateChip_ConcatenatedValueAndLabel_ContainsSinglePercent()
    {
        // Regression guard: chip Value="65.5 %" and Label="réussite" must join as
        // "65.5 % réussite" (one "%"). The old Label "% d'arrêts" produced "65.5 % % d'arrêts".
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 20,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10);
        gk.GoalkeeperSaveRate = 65.5;

        var board = LegendsBoardBuilder.Build(new[] { gk });
        var rateChip = board.Categories[LegendsCategory.Goalkeepers].Rows[0].Context
            .Single(c => c.Label == "réussite");

        var rendered = $"{rateChip.Value} {rateChip.Label}";
        Assert.Equal(1, rendered.Count(c => c == '%'));
    }

    [Fact]
    public void Build_GoalkeeperSaveRateChip_ShowsRate_AtExactMinShotsFacedSample()
    {
        // Boundary test: sampleCount == MinShotsFacedSample is strictly above threshold
        // (policy uses <, not <=) → chip must show the rate, not "—".
        // A mutation of < to <= in the quality policy would make this fail.
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 20,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample);
        gk.GoalkeeperSaveRate = 72.0;

        var board = LegendsBoardBuilder.Build(new[] { gk });
        var rateChip = board.Categories[LegendsCategory.Goalkeepers].Rows[0].Context
            .Single(c => c.Label == "réussite");

        Assert.Equal("72 %", rateChip.Value);
    }

    // ── Record Book tests (Task 6) ───────────────────────────────────────────────

    [Fact]
    public void Records_IncludeTheThreeNewCategories()
    {
        // Field player holds counters (7) and penaltiesWon (4).
        // GK holds penaltySaves (6). Values are intentionally distinct so any
        // Label↔Value swap or wrong pool produces a failing assertion.
        var field = MakePlayer(1, "Chantal", goals: 10, assists: 5, interceptions: 3,
            counters: 7, penaltiesWon: 4, matches: 20, seasons: 2);
        var gk = MakePlayer(2, "Lucie", isGoalkeeper: true, saves: 15, penaltySaves: 6,
            matches: 25, seasons: 3,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10);
        gk.GoalkeeperSaveRate = 65.0;
        var players = new[] { field, gk };

        var board = LegendsBoardBuilder.Build(players);
        var records = board.Records;

        // Guard cardinality before Singles/indexing
        Assert.Equal(9, records.Count);

        // Order is structurally mandated by the brief — a single sequence assertion
        // catches any insertion-order regression.
        var expectedLabels = new[]
        {
            "Buteuse record", "Passeuse record", "Défenseuse record", "Gardienne record",
            "Plus de matchs", "Longévité record",
            "Record de contres", "Record de 7m obtenus", "Record d'arrêts 7m",
        };
        Assert.Equal(expectedLabels, records.Select(r => r.Label).ToArray());

        var counterRec = records.Single(r => r.Label == "Record de contres");
        Assert.Equal("7", counterRec.Value);
        Assert.Equal("contres", counterRec.Unit);
        Assert.Equal("Chantal", counterRec.Holder);

        var penWonRec = records.Single(r => r.Label == "Record de 7m obtenus");
        Assert.Equal("4", penWonRec.Value);
        Assert.Equal("7m obtenus", penWonRec.Unit);
        Assert.Equal("Chantal", penWonRec.Holder);

        var penSaveRec = records.Single(r => r.Label == "Record d'arrêts 7m");
        Assert.Equal("6", penSaveRec.Value);
        Assert.Equal("arrêts 7m", penSaveRec.Unit);
        Assert.Equal("Lucie", penSaveRec.Holder);
    }

    [Fact]
    public void Records_CounterRecord_ExcludesGoalkeepers()
    {
        // GK has counters=20 (higher), field has counters=12 (lower).
        // Expected: field player wins because GK pool is excluded.
        // If implementation accidentally includes GKs, value would be "20" and holder "GK" — both fail.
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, counters: 20, matches: 30);
        var field = MakePlayer(2, "Field", counters: 12, goals: 1, matches: 25);
        var players = new[] { gk, field };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(1, board.Records.Count(r => r.Label == "Record de contres"));
        var rec = board.Records.Single(r => r.Label == "Record de contres");
        Assert.Equal("12", rec.Value);
        Assert.Equal("Field", rec.Holder);
    }

    [Fact]
    public void Records_PenaltiesWonRecord_IncludesGoalkeepers()
    {
        // GK has penaltiesWon=15 (higher), field has penaltiesWon=8 (lower).
        // Expected: GK wins because scope is "toutes".
        // If implementation accidentally excludes GKs, value would be "8" and holder "Field" — both fail.
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, penaltiesWon: 15, matches: 20);
        var field = MakePlayer(2, "Field", penaltiesWon: 8, goals: 5, matches: 25);
        var players = new[] { gk, field };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(1, board.Records.Count(r => r.Label == "Record de 7m obtenus"));
        var rec = board.Records.Single(r => r.Label == "Record de 7m obtenus");
        Assert.Equal("15", rec.Value);
        Assert.Equal("GK", rec.Holder);
    }

    [Fact]
    public void Records_PenaltySaveRecord_OnlyGoalkeepers()
    {
        // Field player has penaltySaves=25 (higher), GK has penaltySaves=9 (lower).
        // Expected: GK wins because scope is "gardiennes uniquement".
        // If implementation accidentally includes field players, value would be "25" and holder "Field" — both fail.
        var field = MakePlayer(1, "Field", penaltySaves: 25, goals: 5, matches: 20);
        var gk = MakePlayer(2, "GK", isGoalkeeper: true, penaltySaves: 9, saves: 30, matches: 15);
        var players = new[] { field, gk };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(1, board.Records.Count(r => r.Label == "Record d'arrêts 7m"));
        var rec = board.Records.Single(r => r.Label == "Record d'arrêts 7m");
        Assert.Equal("9", rec.Value);
        Assert.Equal("GK", rec.Holder);
    }

    [Fact]
    public void Records_OmitCard_WhenRecordValueIsZero()
    {
        // All players have CounterCount = 0 → "Record de contres" must not appear.
        var players = new[]
        {
            MakePlayer(1, "A", goals: 5, counters: 0, matches: 10),
            MakePlayer(2, "B", goals: 3, counters: 0, matches: 8),
        };

        var board = LegendsBoardBuilder.Build(players);

        Assert.DoesNotContain(board.Records, r => r.Label == "Record de contres");
        // Positive assertion: other cards are present, so this test distinguishes
        // "counter card absent" from "records list is entirely empty".
        Assert.Contains(board.Records, r => r.Label == "Buteuse record");
    }

    [Fact]
    public void Records_LegacyPayload_AllNewCountersZero_YieldsOnlyTheSixOriginalCards()
    {
        // All 3 new counters are zero → new cards omitted → exactly 6 original cards.
        // This models a legacy API payload that pre-dates the new stats.
        var field = MakePlayer(1, "Alice", goals: 10, assists: 7, interceptions: 5,
            counters: 0, penaltiesWon: 0, matches: 30, seasons: 4);
        var gk = MakePlayer(2, "GK", isGoalkeeper: true, saves: 25, penaltySaves: 0,
            matches: 28, seasons: 3,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 1);
        gk.GoalkeeperSaveRate = 55.0;
        var players = new[] { field, gk };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(6, board.Records.Count);
        Assert.DoesNotContain(board.Records, r => r.Label == "Record de contres");
        Assert.DoesNotContain(board.Records, r => r.Label == "Record de 7m obtenus");
        Assert.DoesNotContain(board.Records, r => r.Label == "Record d'arrêts 7m");
    }

    [Fact]
    public void Records_GoalkeeperSaveRate_ShowsDash_BelowMinShotsFacedSample()
    {
        // GK below MinShotsFacedSample → quality policy returns Low →
        // "Gardienne record" context must display "—" (not the raw rate).
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 20,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample - 1);
        gk.GoalkeeperSaveRate = 60.0; // rate exists but below threshold: must be suppressed
        var players = new[] { gk };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(1, board.Records.Count(r => r.Label == "Gardienne record"));
        var rec = board.Records.Single(r => r.Label == "Gardienne record");
        Assert.Equal("arrêts : —", rec.Context);
    }

    // ── ContextLine tests (Task 7 correction) ───────────────────────────────────

    [Fact]
    public void Build_ContextLine_Scorers_ContainsMatchesAndPasses()
    {
        // matches=38, assists=56 — values are distinct so swapping them would fail
        var player = MakePlayer(1, "A", goals: 10, assists: 56, matches: 38);
        var board = LegendsBoardBuilder.Build(new[] { player });

        var line = board.Categories[LegendsCategory.Scorers].Rows[0].ContextLine;
        Assert.Equal("38 matchs · 56 passes", line);
    }

    [Fact]
    public void Build_ContextLine_Assists_ContainsMatchesOnly()
    {
        // The goals chip is already present in Context; ContextLine must not duplicate it.
        // matches=22 — only the match count should appear.
        var player = MakePlayer(1, "A", goals: 14, assists: 10, matches: 22);
        var board = LegendsBoardBuilder.Build(new[] { player });

        var line = board.Categories[LegendsCategory.Assists].Rows[0].ContextLine;
        Assert.Equal("22 matchs", line);
    }

    [Fact]
    public void Build_ContextLine_Defense_ContainsMatchesOnly()
    {
        // matches=17 — the defense line must carry only matches, no secondary stat
        var player = MakePlayer(1, "A", interceptions: 5, matches: 17);
        var board = LegendsBoardBuilder.Build(new[] { player });

        var line = board.Categories[LegendsCategory.Defense].Rows[0].ContextLine;
        Assert.Equal("17 matchs", line);
    }

    [Fact]
    public void Build_ContextLine_Goalkeepers_ContainsMatchesOnly()
    {
        // The save-rate chip is already present in Context; ContextLine must not duplicate it.
        // matches=30 — only the match count should appear, regardless of threshold.
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 20,
            matches: 30, shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 10);
        gk.GoalkeeperSaveRate = 65.5;

        var board = LegendsBoardBuilder.Build(new[] { gk });
        var line = board.Categories[LegendsCategory.Goalkeepers].Rows[0].ContextLine;

        Assert.Equal("30 matchs", line);
    }

    [Fact]
    public void Build_ContextLine_Goalkeepers_ContainsMatchesOnly_BelowThreshold()
    {
        // Below threshold: same expectation — ContextLine shows only matches, not rate.
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 20,
            matches: 30, shotsFaced: LegendsBoardBuilder.MinShotsFacedSample - 1);
        gk.GoalkeeperSaveRate = 65.0;

        var board = LegendsBoardBuilder.Build(new[] { gk });
        var line = board.Categories[LegendsCategory.Goalkeepers].Rows[0].ContextLine;

        Assert.Equal("30 matchs", line);
    }

    // ── Seasons pluralization tests (Task 7 correction — Delta 2) ───────────────

    [Fact]
    public void TheLegend_SeasonsChip_Singular_WhenSeasonsEqualsOne()
    {
        // seasons=1 → label must be "saison" (singular), never "saisons"
        var leader = MakePlayer(1, "P1", goals: 100, matches: 20, seasons: 1);
        var board = LegendsBoardBuilder.Build(new[]
        {
            leader,
            MakePlayer(2, "P2", goals: 10),
            MakePlayer(3, "P3", goals:  8),
            MakePlayer(4, "P4", goals:  7),
            MakePlayer(5, "P5", goals:  6),
        });

        Assert.NotNull(board.TheLegend);
        Assert.Equal(1, board.TheLegend.Player.PlayerId);
        Assert.Contains(board.TheLegend.Context, c => c.Label == "saison" && c.Value == "1");
        Assert.DoesNotContain(board.TheLegend.Context, c => c.Label == "saisons");
    }

    [Fact]
    public void TheLegend_SeasonsChip_Plural_WhenSeasonsAboveOne()
    {
        // seasons=2 → label must be "saisons" (plural)
        var leader = MakePlayer(1, "P1", goals: 100, matches: 20, seasons: 2);
        var board = LegendsBoardBuilder.Build(new[]
        {
            leader,
            MakePlayer(2, "P2", goals: 10),
            MakePlayer(3, "P3", goals:  8),
            MakePlayer(4, "P4", goals:  7),
            MakePlayer(5, "P5", goals:  6),
        });

        Assert.NotNull(board.TheLegend);
        Assert.Equal(1, board.TheLegend.Player.PlayerId);
        Assert.Contains(board.TheLegend.Context, c => c.Label == "saisons" && c.Value == "2");
        Assert.DoesNotContain(board.TheLegend.Context, c => c.Label == "saison");
    }

    [Fact]
    public void Records_GoalkeeperSaveRate_ShowsRate_AboveMinShotsFacedSample()
    {
        // GK above MinShotsFacedSample → "Gardienne record" context shows the actual rate,
        // formatted as "{rate} % d'arrêts". Complements the dash test above.
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 20,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 5);
        gk.GoalkeeperSaveRate = 72.3;
        var players = new[] { gk };

        var board = LegendsBoardBuilder.Build(players);

        Assert.Equal(1, board.Records.Count(r => r.Label == "Gardienne record"));
        var rec = board.Records.Single(r => r.Label == "Gardienne record");
        Assert.Equal("72.3 % d'arrêts", rec.Context);
    }

    [Fact]
    public void Records_OriginalSixCards_HolderValueUnitAndContextAreCorrect()
    {
        // Six distinct players, each holding exactly one of the six original records.
        // Values are intentionally distinct across all fields so any swap fails an assertion.
        // This is the equivalence test for the migration from inline LINQ in Legends.razor.
        var scorer    = MakePlayer(1, "Scorer",    goals: 50, assists: 2, interceptions: 1, matches: 100, seasons: 3);
        var passer    = MakePlayer(2, "Passer",    goals: 5,  assists: 30, interceptions: 0, matches: 80,  seasons: 2);
        var defender  = MakePlayer(3, "Defender",  goals: 1,  assists: 1,  interceptions: 15, matches: 90,  seasons: 4);
        // goals: 60 > scorer (50) and interceptions: 20 > defender (15):
        // if either pool were widened to include GKs, GK would become the holder and
        // the Holder assertion would fail — the same technique used in pool-scope tests 2–4.
        var gk        = MakePlayer(4, "GK",        isGoalkeeper: true, saves: 25,
                            goals: 60, interceptions: 20,
                            matches: 70, seasons: 5,
                            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample + 5);
        gk.GoalkeeperSaveRate = 65.0;
        var veteran   = MakePlayer(5, "Veteran",   goals: 10, assists: 20, interceptions: 3, matches: 120, seasons: 7);
        var longevity = MakePlayer(6, "Longevity", goals: 2,  assists: 1,  interceptions: 0, matches: 95,  seasons: 10);
        var players = new[] { scorer, passer, defender, gk, veteran, longevity };

        var board = LegendsBoardBuilder.Build(players);
        var recs  = board.Records;

        // Guard cardinality: exactly 6 original cards (no new-stat counters set)
        Assert.Equal(6, recs.Count);

        var buteuse = recs.Single(r => r.Label == "Buteuse record");
        Assert.Equal("50",         buteuse.Value);
        Assert.Equal("buts",       buteuse.Unit);
        Assert.Equal("Scorer",     buteuse.Holder);
        Assert.Equal("100 matchs", buteuse.Context);

        var passeuse = recs.Single(r => r.Label == "Passeuse record");
        Assert.Equal("30",                    passeuse.Value);
        Assert.Equal("passes",                passeuse.Unit);
        Assert.Equal("Passer",                passeuse.Holder);
        Assert.Equal("80 matchs · 5 buts",    passeuse.Context);

        var defenseuse = recs.Single(r => r.Label == "Défenseuse record");
        Assert.Equal("15",            defenseuse.Value);
        Assert.Equal("interceptions", defenseuse.Unit);
        Assert.Equal("Defender",      defenseuse.Holder);
        Assert.Equal("90 matchs",     defenseuse.Context);

        var gardienne = recs.Single(r => r.Label == "Gardienne record");
        Assert.Equal("25",             gardienne.Value);
        Assert.Equal("arrêts",         gardienne.Unit);
        Assert.Equal("GK",             gardienne.Holder);
        Assert.Equal("65 % d'arrêts",  gardienne.Context); // above MinShotsFacedSample → rate shown

        var matchesRec = recs.Single(r => r.Label == "Plus de matchs");
        Assert.Equal("120",                   matchesRec.Value);
        Assert.Equal("matchs",                matchesRec.Unit);
        Assert.Equal("Veteran",               matchesRec.Holder);
        Assert.Equal("10 buts · 20 passes",   matchesRec.Context);

        var longevityRec = recs.Single(r => r.Label == "Longévité record");
        Assert.Equal("10",         longevityRec.Value);
        Assert.Equal("saisons",    longevityRec.Unit);
        Assert.Equal("Longevity",  longevityRec.Holder);
        Assert.Equal("95 matchs",  longevityRec.Context);
    }
}
