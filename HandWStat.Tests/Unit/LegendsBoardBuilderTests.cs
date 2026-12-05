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
        // shotsFaced below MinShotsFacedSample → chip label "% d'arrêts" shows "—"
        var gk = MakePlayer(1, "GK", isGoalkeeper: true, saves: 10,
            shotsFaced: LegendsBoardBuilder.MinShotsFacedSample - 1);
        gk.GoalkeeperSaveRate = 55.0;

        var board = LegendsBoardBuilder.Build(new[] { gk });
        var chips = board.Categories[LegendsCategory.Goalkeepers].Rows[0].Context;

        var rateChip = chips.Single(c => c.Label == "% d'arrêts");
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
}
