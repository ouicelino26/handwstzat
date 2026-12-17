using HandWStat.Models.Contracts;
using HandWStat.Services.Analytics;

namespace HandWStat.Web.TestHost.WebHostServices;

/// <summary>
/// Fixture implementation of <see cref="IAnalyticsGateway"/> used when
/// HANDWSTAT_VISUAL_FIXTURE=1.
///
/// Only <see cref="GetLegendsAsync"/> returns data; every other method returns
/// null or an empty collection. The fixture data is designed to exercise all
/// edge cases visible in the Hall of Legends page:
///
/// • 20 field players → Scorers wall is full (WallSize=20).
/// • 5 goalkeepers — leader has 200 saves, peers ≈15–25 → dominance ≈11.1 ×
///   median vs scorer dominance ≈3.4 → GK wins "The Legend".
/// • A goalkeeper with ShotsFaced &lt;20 (MinShotsFacedSample) → save-rate chip
///   shows "—" instead of a percentage.
/// • Players with no photo mixed with players whose Photo filename resolves
///   to an asset under wwwroot/images/player-photos/lbe/.
/// • A very long name (prénom composé + nom composé) to test layout.
/// • A player with SeasonsPlayed=1 (The Legend player) → "1 saison" singular.
/// • Two players tied on AssistCount=40 and two tied on TotalGoals=28 → tie-
///   break by ascending PlayerId is exercised.
/// • Several players with zero CounterCount / ForcedPassageCount / AssistCount
///   → null-value suppression in context chips.
/// • All 9 Record Book counters populated:
///   Buteuse, Passeuse, Défenseuse, Gardienne, Plus de matchs, Longévité,
///   Record de contres, Record de 7m obtenus, Record d'arrêts 7m.
///
/// Dominance maths (key assertion):
///   GK  sorted saves  : 8, 12, 18, 25, 200 → median=18 → dom=200/18≈11.1
///   Field sorted goals : 5,7,8,10,12,14,16,18,20,22,25,28,28,30,35,40,45,50,60,80
///                        n=20 → median=(22+25)/2=23.5 → dom=80/23.5≈3.4
///   Assists qualified  : 1,2,3,4,5,6,8,10,12,15,15,18,20,22,25,30,40,40
///                        n=18 → median=(12+15)/2=13.5 → dom=40/13.5≈3.0
///   Defense qualified  : 1,2,3,4,5,6,7,7,8,9,10,11,12,15
///                        n=14 → median=(7+7)/2=7 → dom=15/7≈2.1
///   → GK dominance wins → Isabelle GRAND-PIERROT is "The Legend".
/// </summary>
internal sealed class FixtureAnalyticsGateway : IAnalyticsGateway
{
    private static readonly IReadOnlyList<PlayerGlobalStatsDto> Players = BuildPlayers();

    public Task<IReadOnlyList<PlayerGlobalStatsDto>> GetLegendsAsync(CancellationToken cancellationToken)
        => Task.FromResult(Players);

    // ── All other methods return null/empty ──────────────────────────────────

    public Task<StatsOverviewDto?> GetOverviewAsync(StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<StatsOverviewDto?>(null);

    /// <summary>
    /// The cohort FixtureScoutingDataset already builds for the Scouting page, reused
    /// here so the analytics player table can be seen with rows in a browser. It answered
    /// an empty list before, which is why the Today page's "Classements globaux" tab and
    /// the same table on the Hall of Legends both rendered only their empty state — the
    /// table's chrome could be checked, its columns could not.
    /// <para>
    /// The filters are ignored on purpose: this is a fixture whose job is to put data on
    /// screen, and a filter-aware fixture would be a second implementation of the API's
    /// own semantics with none of its data.
    /// </para>
    /// </summary>
    public Task<IReadOnlyList<PlayerGlobalStatsDto>> GetPlayersAsync(StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<PlayerGlobalStatsDto>>(FixtureScoutingDataset.Globals);

    public Task<IReadOnlyList<RankingItemDto>> GetRankingsAsync(string metric, StatsQueryOptionsDto options, int top, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<RankingItemDto>>([]);

    public Task<PlayerGlobalStatsDto?> GetPlayerGlobalAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerGlobalStatsDto?>(null);

    public Task<PlayerOffenseStatsDto?> GetPlayerOffenseAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerOffenseStatsDto?>(null);

    public Task<PlayerTechnicalStatsDto?> GetPlayerTechnicalAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerTechnicalStatsDto?>(null);

    public Task<PlayerDefenseStatsDto?> GetPlayerDefenseAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerDefenseStatsDto?>(null);

    public Task<PlayerPassingStatsDto?> GetPlayerPassingAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerPassingStatsDto?>(null);

    public Task<PlayerSanctionStatsDto?> GetPlayerSanctionsAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerSanctionStatsDto?>(null);

    public Task<PlayerGoalkeeperStatsDto?> GetPlayerGoalkeeperAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerGoalkeeperStatsDto?>(null);

    public Task<PlayerSpatialStatsDto?> GetPlayerSpatialAsync(int playerId, StatsQueryOptionsDto options, CancellationToken cancellationToken)
        => Task.FromResult<PlayerSpatialStatsDto?>(null);

    /// <summary>
    /// Paired with <see cref="GetPlayersAsync"/>: the table is built from this response
    /// joined to those players, so answering one and not the other would produce a table
    /// of names with every column unavailable.
    /// </summary>
    public Task<ComparePlayersResponseDto?> ComparePlayersAsync(ComparePlayersRequestDto request, CancellationToken cancellationToken)
        => Task.FromResult<ComparePlayersResponseDto?>(FixtureScoutingDataset.Compare);

    // ── Fixture data ─────────────────────────────────────────────────────────

    private static List<PlayerGlobalStatsDto> BuildPlayers()
    {
        var players = new List<PlayerGlobalStatsDto>();

        // ── 20 field players ─────────────────────────────────────────────────
        // IDs start at 90001 to avoid collisions with the PlayerPhotoCatalog.
        // Photo filenames resolve to /images/player-photos/lbe/<filename>.
        // Players with photo=null fall back to initials.

        // #1 — Scorer leader & most matches & most seasons (5 saisons)
        players.Add(Field(90001, "Sophie Martin",
            photo: "abdellahi-sabrina-14446.png",
            teamName: "Équipe Azur", positionCode: "PIV", positionName: "Pivot",
            totalGoals: 80, goalCount: 70, penaltyGoalCount: 10,
            assistCount: 25, interceptionCount: 3,
            matchesPlayed: 120, seasonsPlayed: 5,
            shotAttempts: 120, shotSuccessRate: 66.7,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 8, penaltySaveCount: 0));

        // #2 — VERY LONG NAME, no photo — tests layout overflow
        players.Add(Field(90002, "Marie-Anne Dupont-Bernard-Lecomte",
            photo: null,
            teamName: "Équipe Boreal", positionCode: "AC", positionName: "Arrière centre",
            totalGoals: 60, goalCount: 50, penaltyGoalCount: 10,
            assistCount: 30, interceptionCount: 5,
            matchesPlayed: 110, seasonsPlayed: 4,
            shotAttempts: 85, shotSuccessRate: 70.6,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 5, penaltySaveCount: 0));

        // #3 — with photo
        players.Add(Field(90003, "Clara Fontaine",
            photo: "andre-floriane-871.png",
            teamName: "Équipe Coral", positionCode: "AD", positionName: "Ailière droite",
            totalGoals: 50, goalCount: 42, penaltyGoalCount: 8,
            assistCount: 15, interceptionCount: 2,
            matchesPlayed: 100, seasonsPlayed: 4,
            shotAttempts: 68, shotSuccessRate: 73.5,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 3, penaltySaveCount: 0));

        // #4 — no photo
        players.Add(Field(90004, "Laura Petit",
            photo: null,
            teamName: "Équipe Azur", positionCode: "PIV", positionName: "Pivot",
            totalGoals: 45, goalCount: 38, penaltyGoalCount: 7,
            assistCount: 20, interceptionCount: 4,
            matchesPlayed: 95, seasonsPlayed: 4,
            shotAttempts: 60, shotSuccessRate: 75.0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 4, penaltySaveCount: 0));

        // #5 — with photo
        players.Add(Field(90005, "Ambre Girard",
            photo: "antonissen-nele-1124.png",
            teamName: "Équipe Delta", positionCode: "AG", positionName: "Arrière gauche",
            totalGoals: 40, goalCount: 33, penaltyGoalCount: 7,
            assistCount: 18, interceptionCount: 6,
            matchesPlayed: 90, seasonsPlayed: 3,
            shotAttempts: 55, shotSuccessRate: 72.7,
            counterCount: 1, forcedPassageCount: 0, penaltiesWonCount: 3, penaltySaveCount: 0));

        // #6 — no photo, ShotAttempts < MinShotSample (20) → "—" rate chip
        players.Add(Field(90006, "Emma Lecomte",
            photo: null,
            teamName: "Équipe Boreal", positionCode: "AL", positionName: "Ailière gauche",
            totalGoals: 35, goalCount: 30, penaltyGoalCount: 5,
            assistCount: 12, interceptionCount: 8,
            matchesPlayed: 85, seasonsPlayed: 3,
            shotAttempts: 10, shotSuccessRate: 0,
            counterCount: 1, forcedPassageCount: 1, penaltiesWonCount: 2, penaltySaveCount: 0));

        // #7 — with photo; Assists co-leader (tied at 40 with #8)
        players.Add(Field(90007, "Julie Bourgeois",
            photo: "abdou-dawiya-23206.png",
            teamName: "Équipe Coral", positionCode: "DC", positionName: "Demi-centre",
            totalGoals: 30, goalCount: 28, penaltyGoalCount: 2,
            assistCount: 40, interceptionCount: 10,
            matchesPlayed: 80, seasonsPlayed: 3,
            shotAttempts: 10, shotSuccessRate: 0,
            counterCount: 2, forcedPassageCount: 2, penaltiesWonCount: 1, penaltySaveCount: 0));

        // #8 — no photo; TG tied with #9 at 28, Assists tied with #7 at 40
        players.Add(Field(90008, "Sophie Roux",
            photo: null,
            teamName: "Équipe Echo", positionCode: "DC", positionName: "Demi-centre",
            totalGoals: 28, goalCount: 25, penaltyGoalCount: 3,
            assistCount: 40, interceptionCount: 7,
            matchesPlayed: 75, seasonsPlayed: 3,
            shotAttempts: 5, shotSuccessRate: 0,
            counterCount: 2, forcedPassageCount: 1, penaltiesWonCount: 1, penaltySaveCount: 0));

        // #9 — no photo; TG tied with #8 at 28 (ID=90009 > 90008 → ranked after #8)
        players.Add(Field(90009, "Céline Lambert",
            photo: null,
            teamName: "Équipe Azur", positionCode: "AC", positionName: "Arrière centre",
            totalGoals: 28, goalCount: 24, penaltyGoalCount: 4,
            assistCount: 22, interceptionCount: 12,
            matchesPlayed: 70, seasonsPlayed: 2,
            shotAttempts: 5, shotSuccessRate: 0,
            counterCount: 3, forcedPassageCount: 2, penaltiesWonCount: 1, penaltySaveCount: 0));

        // #10 — with photo; Defense leader (IC=15) + Counter leader (CC=5)
        players.Add(Field(90010, "Lucie Simon",
            photo: "adon-syriane-23227.png",
            teamName: "Équipe Delta", positionCode: "AG", positionName: "Arrière gauche",
            totalGoals: 25, goalCount: 22, penaltyGoalCount: 3,
            assistCount: 15, interceptionCount: 15,
            matchesPlayed: 65, seasonsPlayed: 2,
            shotAttempts: 5, shotSuccessRate: 0,
            counterCount: 5, forcedPassageCount: 4, penaltiesWonCount: 1, penaltySaveCount: 0));

        // #11 — no photo; zero ShotAttempts
        players.Add(Field(90011, "Alice Michel",
            photo: null,
            teamName: "Équipe Boreal", positionCode: "PIV", positionName: "Pivot",
            totalGoals: 22, goalCount: 20, penaltyGoalCount: 2,
            assistCount: 10, interceptionCount: 11,
            matchesPlayed: 60, seasonsPlayed: 2,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 1, forcedPassageCount: 1, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #12 — with photo
        players.Add(Field(90012, "Pauline Thomas",
            photo: "ahlen-hanna-1178.png",
            teamName: "Équipe Coral", positionCode: "AD", positionName: "Ailière droite",
            totalGoals: 20, goalCount: 18, penaltyGoalCount: 2,
            assistCount: 8, interceptionCount: 9,
            matchesPlayed: 58, seasonsPlayed: 2,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 1, forcedPassageCount: 1, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #13 — no photo
        players.Add(Field(90013, "Isabelle Martinez",
            photo: null,
            teamName: "Équipe Echo", positionCode: "DC", positionName: "Demi-centre",
            totalGoals: 18, goalCount: 16, penaltyGoalCount: 2,
            assistCount: 6, interceptionCount: 7,
            matchesPlayed: 55, seasonsPlayed: 2,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #14 — no photo
        players.Add(Field(90014, "Margot Dupuis",
            photo: null,
            teamName: "Équipe Azur", positionCode: "AL", positionName: "Ailière gauche",
            totalGoals: 16, goalCount: 14, penaltyGoalCount: 2,
            assistCount: 5, interceptionCount: 5,
            matchesPlayed: 52, seasonsPlayed: 2,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #15 — with photo
        players.Add(Field(90015, "Nathalie Blanc",
            photo: "ailincai-andreea-29609.png",
            teamName: "Équipe Delta", positionCode: "PIV", positionName: "Pivot",
            totalGoals: 14, goalCount: 12, penaltyGoalCount: 2,
            assistCount: 4, interceptionCount: 4,
            matchesPlayed: 50, seasonsPlayed: 2,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #16 — no photo; SP=1 (singular "saison" tests via longevity context)
        players.Add(Field(90016, "Hélène Renard",
            photo: null,
            teamName: "Équipe Boreal", positionCode: "AD", positionName: "Ailière droite",
            totalGoals: 12, goalCount: 10, penaltyGoalCount: 2,
            assistCount: 3, interceptionCount: 3,
            matchesPlayed: 45, seasonsPlayed: 1,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #17 — no photo; zero CounterCount
        players.Add(Field(90017, "Roxane Chevalier",
            photo: null,
            teamName: "Équipe Coral", positionCode: "DC", positionName: "Demi-centre",
            totalGoals: 10, goalCount: 9, penaltyGoalCount: 1,
            assistCount: 2, interceptionCount: 2,
            matchesPlayed: 40, seasonsPlayed: 1,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #18 — no photo; zero CounterCount
        players.Add(Field(90018, "Coralie Vincent",
            photo: null,
            teamName: "Équipe Echo", positionCode: "AC", positionName: "Arrière centre",
            totalGoals: 8, goalCount: 7, penaltyGoalCount: 1,
            assistCount: 1, interceptionCount: 1,
            matchesPlayed: 35, seasonsPlayed: 1,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #19 — no photo; zero assists and interceptions
        players.Add(Field(90019, "Fanny Bernard",
            photo: null,
            teamName: "Équipe Azur", positionCode: "PIV", positionName: "Pivot",
            totalGoals: 7, goalCount: 7, penaltyGoalCount: 0,
            assistCount: 0, interceptionCount: 0,
            matchesPlayed: 30, seasonsPlayed: 1,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // #20 — no photo; zero assists and interceptions (20th slot fills Scorers wall)
        players.Add(Field(90020, "Noémie Lefebvre",
            photo: null,
            teamName: "Équipe Delta", positionCode: "DC", positionName: "Demi-centre",
            totalGoals: 5, goalCount: 5, penaltyGoalCount: 0,
            assistCount: 0, interceptionCount: 0,
            matchesPlayed: 25, seasonsPlayed: 1,
            shotAttempts: 0, shotSuccessRate: 0,
            counterCount: 0, forcedPassageCount: 0, penaltiesWonCount: 0, penaltySaveCount: 0));

        // ── 5 Goalkeepers ────────────────────────────────────────────────────
        // GK1 wins "The Legend": 200 saves, 1 saison → "1 saison" singular chip

        // GK1 — The Legend; SP=1 so the singular "1 saison" chip is rendered
        players.Add(Goalkeeper(90021, "Isabelle Grand-Pierrot",
            photo: null,
            teamName: "Équipe Azur",
            saveCount: 200, shotsFaced: 320, goalkeeperSaveRate: 62.5,
            matchesPlayed: 35, seasonsPlayed: 1,
            penaltySaveCount: 12));

        // GK2 — with photo
        players.Add(Goalkeeper(90022, "Martine Blanc",
            photo: "ardouin-naemi-14053.png",
            teamName: "Équipe Boreal",
            saveCount: 25, shotsFaced: 42, goalkeeperSaveRate: 59.5,
            matchesPlayed: 55, seasonsPlayed: 2,
            penaltySaveCount: 3));

        // GK3 — no photo
        players.Add(Goalkeeper(90023, "Sophie Dumont",
            photo: null,
            teamName: "Équipe Coral",
            saveCount: 18, shotsFaced: 30, goalkeeperSaveRate: 60.0,
            matchesPlayed: 40, seasonsPlayed: 2,
            penaltySaveCount: 1));

        // GK4 — ShotsFaced < MinShotsFacedSample=20 → save-rate chip shows "—"
        players.Add(Goalkeeper(90024, "Claire Morin",
            photo: null,
            teamName: "Équipe Delta",
            saveCount: 12, shotsFaced: 15, goalkeeperSaveRate: 0,
            matchesPlayed: 30, seasonsPlayed: 1,
            penaltySaveCount: 0));

        // GK5 — ShotsFaced < MinShotsFacedSample=20 → save-rate chip shows "—"
        players.Add(Goalkeeper(90025, "Anne Martin",
            photo: null,
            teamName: "Équipe Echo",
            saveCount: 8, shotsFaced: 10, goalkeeperSaveRate: 0,
            matchesPlayed: 20, seasonsPlayed: 1,
            penaltySaveCount: 0));

        return players;
    }

    private static PlayerGlobalStatsDto Field(
        int id,
        string fullName,
        string? photo,
        string teamName,
        string positionCode,
        string positionName,
        int totalGoals,
        int goalCount,
        int penaltyGoalCount,
        int assistCount,
        int interceptionCount,
        int matchesPlayed,
        int seasonsPlayed,
        int shotAttempts,
        double shotSuccessRate,
        int counterCount,
        int forcedPassageCount,
        int penaltiesWonCount,
        int penaltySaveCount) => new()
    {
        PlayerId = id,
        FullName = fullName,
        Photo = photo,
        TeamName = teamName,
        PositionCode = positionCode,
        PositionName = positionName,
        IsGoalkeeper = false,
        IsActive = true,
        TotalGoals = totalGoals,
        GoalCount = goalCount,
        PenaltyGoalCount = penaltyGoalCount,
        AssistCount = assistCount,
        InterceptionCount = interceptionCount,
        MatchesPlayed = matchesPlayed,
        SeasonsPlayed = seasonsPlayed,
        ShotAttempts = shotAttempts,
        ShotSuccessRate = shotSuccessRate,
        CounterCount = counterCount,
        ForcedPassageCount = forcedPassageCount,
        PenaltiesWonCount = penaltiesWonCount,
        PenaltySaveCount = penaltySaveCount,
    };

    private static PlayerGlobalStatsDto Goalkeeper(
        int id,
        string fullName,
        string? photo,
        string teamName,
        int saveCount,
        int shotsFaced,
        double goalkeeperSaveRate,
        int matchesPlayed,
        int seasonsPlayed,
        int penaltySaveCount) => new()
    {
        PlayerId = id,
        FullName = fullName,
        Photo = photo,
        TeamName = teamName,
        PositionCode = "GK",
        PositionName = "Gardienne",
        IsGoalkeeper = true,
        IsActive = true,
        SaveCount = saveCount,
        ShotsFaced = shotsFaced,
        GoalkeeperSaveRate = goalkeeperSaveRate,
        PenaltySaveCount = penaltySaveCount,
        MatchesPlayed = matchesPlayed,
        SeasonsPlayed = seasonsPlayed,
    };
}
