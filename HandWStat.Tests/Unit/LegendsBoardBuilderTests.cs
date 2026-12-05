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
        var players = new[]
        {
            MakePlayer(1, "Defender", interceptions: 10, counters: 5, forcedPassages: 3),
        };

        var board = LegendsBoardBuilder.Build(players);
        var chips = board.Categories[LegendsCategory.Defense].Rows[0].Context;

        Assert.Contains(chips, c => c.Label == "contres");
        Assert.Contains(chips, c => c.Label == "PF provoqués");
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
}
