using HandWStat.Models.Contracts;
using HandWStat.Services;

namespace HandWStat.Web.TestHost.WebHostServices;

/// <summary>
/// In-memory reference data and match list for the filter-bar preview
/// (HANDWSTAT_VISUAL_FIXTURE=1).
///
/// Every number here is chosen to reach a rendering case the default data does not:
///
///  - 14 teams, so the team dimension passes MultiChipFilter's collapse threshold
///    (2 rows × 5 = 10) and renders the "+N autres" toggle. "Villeurbanne" is last
///    alphabetically, so seeding it as the selected team also proves that a selected
///    value is ordered first and therefore still visible while the group is collapsed.
///  - 3 seasons, so the season dimension has something to order but stays under the
///    threshold — and it is declared Collapsible="false", so it must never collapse.
///  - 7 positions, same purpose for the position dimension.
///  - 14 days per season, so the day dimension collapses too.
///  - 12 distinct months in 2024-2025, so the month dimension collapses as well.
///  - exactly ONE match whose date year falls outside its own season ("2024-2025"
///    played in 2023), so the implausible-date indicator fires in its singular form —
///    the branch whose French agreement this task corrects.
///  - 2026-2027 has matches in two months only, so switching season leaves the month
///    cascade something to prune.
/// </summary>
internal static class FixtureFilterDataset
{
    // ── Dimensions ────────────────────────────────────────────────────────────

    public static IReadOnlyList<CompetitionDto> Competitions { get; } =
    [
        new() { CompetitionId = 1, CompetitionCode = "LBE",   CompetitionName = "Ligue Butagaz Energie", MatchCount = 60 },
        new() { CompetitionId = 2, CompetitionCode = "D2F",   CompetitionName = "Division 2 Feminine",   MatchCount = 48 },
        new() { CompetitionId = 3, CompetitionCode = "COUPE", CompetitionName = "Coupe de France",       MatchCount = 33 },
    ];

    /// <summary>
    /// 14 teams, already in alphabetical order — ReferenceDataService sorts by TeamName,
    /// so this is the order the chips appear in. "Villeurbanne" is index 13, well past
    /// the 10 chips a collapsed group shows.
    /// </summary>
    public static IReadOnlyList<TeamDto> Teams { get; } =
    [
        new() { TeamId = 1,  TeamCode = "ALB", TeamName = "Albi",           PlayerCount = 18 },
        new() { TeamId = 2,  TeamCode = "BES", TeamName = "Besancon",       PlayerCount = 17 },
        new() { TeamId = 3,  TeamCode = "CHA", TeamName = "Chambray",       PlayerCount = 19 },
        new() { TeamId = 4,  TeamCode = "DIJ", TeamName = "Dijon",          PlayerCount = 16 },
        new() { TeamId = 5,  TeamCode = "FLE", TeamName = "Fleury",         PlayerCount = 18 },
        new() { TeamId = 6,  TeamCode = "MET", TeamName = "Metz",           PlayerCount = 20 },
        new() { TeamId = 7,  TeamCode = "MOU", TeamName = "Mougins",        PlayerCount = 15 },
        new() { TeamId = 8,  TeamCode = "NAN", TeamName = "Nantes",         PlayerCount = 18 },
        new() { TeamId = 9,  TeamCode = "NIC", TeamName = "Nice",           PlayerCount = 17 },
        new() { TeamId = 10, TeamCode = "PAR", TeamName = "Paris",          PlayerCount = 21 },
        new() { TeamId = 11, TeamCode = "PLA", TeamName = "Plan-de-Cuques", PlayerCount = 16 },
        new() { TeamId = 12, TeamCode = "SAI", TeamName = "Saint-Amand",    PlayerCount = 18 },
        new() { TeamId = 13, TeamCode = "TOU", TeamName = "Toulon",         PlayerCount = 17 },
        new() { TeamId = 14, TeamCode = "VIL", TeamName = "Villeurbanne",   PlayerCount = 19 },
    ];

    public static IReadOnlyList<LookupItemDto> Positions { get; } =
    [
        new() { Id = 1, Code = "GB",    Name = "Gardienne" },
        new() { Id = 2, Code = "AILG",  Name = "Ailiere gauche" },
        new() { Id = 3, Code = "ARG",   Name = "Arriere gauche" },
        new() { Id = 4, Code = "DC",    Name = "Demi-centre" },
        new() { Id = 5, Code = "ARD",   Name = "Arriere droite" },
        new() { Id = 6, Code = "AILD",  Name = "Ailiere droite" },
        new() { Id = 7, Code = "PIVOT", Name = "Pivot" },
    ];

    public static IReadOnlyList<LookupItemDto> Nationalities { get; } =
    [
        new() { Id = 1, Code = "FRA", Name = "France" },
        new() { Id = 2, Code = "ESP", Name = "Espagne" },
    ];

    public static IReadOnlyList<LookupItemDto> Events { get; } =
    [
        new() { Id = 1, Code = "BUT", Name = "But" },
        new() { Id = 2, Code = "ARR", Name = "Arret" },
    ];

    public static IReadOnlyList<LookupItemDto> Attacks { get; } =
    [
        new() { Id = 1, Code = "AO", Name = "Attaque organisee" },
        new() { Id = 2, Code = "CA", Name = "Contre-attaque" },
    ];

    public static IReadOnlyList<LookupItemDto> Defenses { get; } =
    [
        new() { Id = 1, Code = "0-6", Name = "Defense 0-6" },
        new() { Id = 2, Code = "5-1", Name = "Defense 5-1" },
    ];

    // ── Matches ───────────────────────────────────────────────────────────────

    /// <summary>The 12 month slots the 2024-2025 fixture season spreads its days over.</summary>
    private static readonly (int Year, int Month)[] Season2425Months =
    [
        (2024, 8), (2024, 9), (2024, 10), (2024, 11), (2024, 12),
        (2025, 1), (2025, 2), (2025, 3), (2025, 4), (2025, 5), (2025, 6),
    ];

    private static readonly (int Year, int Month)[] Season2526Months =
    [
        (2025, 9), (2025, 10), (2025, 11), (2025, 12),
    ];

    private static readonly (int Year, int Month)[] Season2627Months =
    [
        (2026, 9), (2026, 10),
    ];

    /// <summary>
    /// Seven fixtures per day covering all 14 teams, so every team is present in every
    /// season and Villeurbanne (14) plays on every day — which is what keeps the day and
    /// month catalogues full once the scope is narrowed to that one team.
    /// </summary>
    private static readonly (int Home, int Away)[] Pairings =
    [
        (1, 2), (3, 4), (5, 6), (7, 8), (9, 10), (11, 12), (13, 14),
    ];

    public static IReadOnlyList<MatchListItemDto> Matches { get; } = BuildMatches();

    private static List<MatchListItemDto> BuildMatches()
    {
        var matches = new List<MatchListItemDto>();
        var nextId = 1000;

        AddSeason("2024-2025", dayCount: 14, Season2425Months);
        AddSeason("2025-2026", dayCount: 4, Season2526Months);
        AddSeason("2026-2027", dayCount: 2, Season2627Months);

        // The single implausible-date match: season "2024-2025" but played in 2023.
        // One and only one, so ApplyScope reports a count of 1 and
        // MatchFilterCatalog.DescribeImplausibleDates renders its singular branch.
        matches.Add(Build(
            id: nextId++,
            competitionId: 1,
            season: "2024-2025",
            day: "J1",
            date: new DateTime(2023, 7, 15, 18, 0, 0, DateTimeKind.Unspecified),
            home: 14,
            away: 1));

        return matches;

        void AddSeason(string season, int dayCount, (int Year, int Month)[] months)
        {
            for (var day = 1; day <= dayCount; day++)
            {
                var (year, month) = months[(day - 1) % months.Length];
                // Competitions rotate so a one-team, one-season scope still offers all three.
                var competitionId = ((day - 1) % Competitions.Count) + 1;

                foreach (var (home, away) in Pairings)
                {
                    matches.Add(Build(
                        id: nextId++,
                        competitionId: competitionId,
                        season: season,
                        day: $"J{day}",
                        date: new DateTime(year, month, 1 + (home % 20), 18, 0, 0, DateTimeKind.Unspecified),
                        home: home,
                        away: away));
                }
            }
        }
    }

    private static MatchListItemDto Build(
        int id,
        int competitionId,
        string season,
        string day,
        DateTime date,
        int home,
        int away)
    {
        var competition = Competitions.First(c => c.CompetitionId == competitionId);
        var homeTeam = Teams.First(t => t.TeamId == home);
        var awayTeam = Teams.First(t => t.TeamId == away);

        return new MatchListItemDto
        {
            MatchId = id,
            CompetitionId = competition.CompetitionId,
            CompetitionCode = competition.CompetitionCode,
            CompetitionName = competition.CompetitionName,
            Date = date,
            Year = date.Year,
            Season = season,
            Day = day,
            Team1Id = homeTeam.TeamId,
            Team1Code = homeTeam.TeamCode,
            Team1Name = homeTeam.TeamName,
            Team2Id = awayTeam.TeamId,
            Team2Code = awayTeam.TeamCode,
            Team2Name = awayTeam.TeamName,
            Team1Score = 24 + (id % 7),
            Team2Score = 22 + (id % 5),
        };
    }

    // ── Players ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Two players per position, all on Villeurbanne (14) — the team the seeded scope
    /// selects. PositionProfiles narrows the position chips to the positions actually
    /// present in the directory, and the directory is team-filtered client-side, so
    /// without these the position group would collapse to a single chip.
    /// </summary>
    public static IReadOnlyList<PlayerListItemDto> Players { get; } = BuildPlayers();

    private static List<PlayerListItemDto> BuildPlayers()
    {
        var team = Teams.First(t => t.TeamId == 14);
        var players = new List<PlayerListItemDto>();
        var id = 500;

        foreach (var position in Positions)
        {
            for (var copy = 1; copy <= 2; copy++)
            {
                players.Add(new PlayerListItemDto
                {
                    PlayerId = id++,
                    FullName = $"{position.Code} Joueuse {copy}",
                    TeamId = team.TeamId,
                    TeamCode = team.TeamCode,
                    TeamName = team.TeamName,
                    PositionId = position.Id,
                    PositionCode = position.Code,
                    PositionName = position.Name,
                    Nationality = "France",
                    Age = 22 + copy,
                    Number = id % 40,
                    IsGoalkeeper = position.Code == "GB",
                    IsActive = true,
                });
            }
        }

        return players;
    }

    // ── Seeded scope ──────────────────────────────────────────────────────────

    /// <summary>
    /// The scope the host publishes at startup in fixture mode.
    ///
    /// Two dimensions are selected and two are left empty on purpose, so one page fetch
    /// exercises both sides of every rule at once:
    ///  - team "Villeurbanne" (alphabetically last of 14) and season "2024-2025"
    ///    (last of three in the descending order the catalogue produces) are selected,
    ///    so each must be reordered to the front of its group and its "Tous" chip must
    ///    read aria-checked="false";
    ///  - competition and position are left empty, so their "Tous" chip must read
    ///    aria-checked="true" — empty means no constraint, never an empty result.
    /// </summary>
    public static AnalysisScopeSnapshot SeedScope { get; } = new(
        CompetitionIds: [],
        CompetitionNames: [],
        TeamIds: [14],
        TeamNames: ["Villeurbanne"],
        PositionIds: [],
        Seasons: ["2024-2025"],
        Days: [],
        Months: []);
}
