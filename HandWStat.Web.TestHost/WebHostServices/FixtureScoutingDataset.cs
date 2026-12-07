using HandWStat.Models.Contracts;

namespace HandWStat.Web.TestHost.WebHostServices;

/// <summary>
/// Synthetic cohort for previewing the Scouting page.
///
/// Why this exists: FixtureApiHandler answered api/Stats/players with an empty array and
/// never routed api/Stats/compare/players, so the Scouting page could only ever be seen in
/// its "no player in this scope" state. Its three sub-tabs, its cluster map and its result
/// cards had never been rendered in a browser at all — only in bUnit, which cannot show
/// layout or density. Judging the page's ergonomics without that is guesswork.
///
/// The cohort is built from five ARCHETYPES rather than uniform noise, because K-Means on
/// noise produces clusters that are real arithmetic but meaningless shapes, and the point of
/// the preview is to see what a coach sees. Each archetype has its own centre and spread, so
/// SilhouetteSelector finds genuine structure.
///
/// Deterministic by construction: one seeded Random, consumed in a fixed order. The same
/// preview renders the same page every time, which is what makes a before/after screenshot
/// comparison worth anything.
///
/// A deliberate minority is left INELIGIBLE (too few minutes, or thin timing coverage) so
/// the excluded count and the exclusion breakdown have something to report. A handful of
/// goalkeepers carry no shots faced, which is the real production shape the eligibility gate
/// now excludes — the preview should show that gate doing its job, not hide it.
///
/// Preview only: this type is in the test host and is never referenced by the app.
/// </summary>
internal static class FixtureScoutingDataset
{
    private const int Seed = 20261207;

    private sealed record Archetype(
        string Name,
        double Goals, double Penalties, double Assists, double Turnovers,
        double Interceptions, double Sanctions, double OpenRate,
        double MissedShots, double Blocks, double Neutralisations,
        double FoulsProvoked, double PenaltiesConceded);

    // Per-match centres. Spread is applied per player in Build.
    private static readonly Archetype[] Archetypes =
    [
        new("Finisseuse",       5.4, 1.6, 1.3, 2.2, 0.9, 0.7, 62, 3.1, 0.3, 0.6, 0.8, 0.3),
        new("Meneuse",          2.1, 0.4, 4.6, 3.4, 1.4, 0.9, 54, 1.5, 0.4, 1.1, 2.1, 0.5),
        new("Defenseuse",       1.2, 0.2, 1.1, 1.6, 3.2, 1.8, 48, 1.1, 2.4, 3.1, 1.4, 1.6),
        new("Polyvalente",      3.2, 0.8, 2.6, 2.4, 1.9, 1.0, 57, 2.0, 1.0, 1.7, 1.3, 0.8),
        new("Rotation courte",  1.1, 0.2, 0.8, 1.2, 0.7, 0.5, 44, 0.9, 0.3, 0.5, 0.5, 0.3),
    ];

    private static readonly (int Id, string Code, string Name)[] FieldPositions =
    [
        (2, "ALG", "Ailiere gauche"),
        (3, "ARG", "Arriere gauche"),
        (4, "DC",  "Demi-centre"),
        (5, "ARD", "Arriere droite"),
        (6, "ALD", "Ailiere droite"),
        (7, "PIV", "Pivot"),
    ];

    private static readonly (int Id, string Name)[] Clubs =
    [
        (14, "Villeurbanne"), (21, "Merignac"), (33, "Chambray"),
        (42, "Dijon"), (55, "Besancon"), (61, "Plan-de-Cuques"),
        (72, "Nantes"), (88, "Mios"),
    ];

    private static readonly string[] FirstNames =
    [
        "Julie", "Sabrina", "Amelie", "Lea", "Chloe", "Manon", "Camille", "Ines",
        "Sarah", "Marion", "Oceane", "Laura", "Clara", "Emma", "Jade", "Alice",
        "Pauline", "Elisa", "Maelys", "Lucie", "Anais", "Noemie", "Celia", "Eva",
    ];

    private static readonly string[] LastNames =
    [
        "Martin", "Dubois", "Lefevre", "Roux", "Garnier", "Moreau", "Simon", "Caron",
        "Blanc", "Noir", "Vert", "Bleu", "Perrin", "Fontaine", "Girard", "Robin",
        "Mercier", "Chevalier", "Lambert", "Faure", "Rousseau", "Clement",
    ];

    private static readonly Lazy<Cohort> _cohort = new(Build, isThreadSafe: true);

    internal sealed record Cohort(
        List<PlayerGlobalStatsDto> Globals,
        ComparePlayersResponseDto Compare);

    public static List<PlayerGlobalStatsDto> Globals => _cohort.Value.Globals;

    public static ComparePlayersResponseDto Compare => _cohort.Value.Compare;

    private static Cohort Build()
    {
        var rng = new Random(Seed);
        var globals = new List<PlayerGlobalStatsDto>(170);
        var offense = new List<PlayerOffenseStatsDto>(170);
        var defense = new List<PlayerDefenseStatsDto>(170);
        var sanctions = new List<PlayerSanctionStatsDto>(170);
        var goalkeepers = new List<PlayerGoalkeeperStatsDto>(170);

        int id = 1001;

        // ── Field players ─────────────────────────────────────────────────────
        for (int i = 0; i < 156; i++, id++)
        {
            Archetype a = Archetypes[i % Archetypes.Length];
            var (posId, posCode, posName) = FieldPositions[i % FieldPositions.Length];
            var (teamId, teamName) = Clubs[i % Clubs.Length];

            // Every eighth player is deliberately short of playing time, and every
            // fifteenth has thin timing coverage, so the eligibility gate has work to do
            // and the excluded breakdown is not empty in the preview.
            bool thin = i % 8 == 0;
            bool poorCoverage = i % 15 == 7;

            int played = thin ? 3 + rng.Next(2) : 12 + rng.Next(10);
            int timed = poorCoverage ? Math.Max(1, played / 4) : played;
            double minutesPerMatch = a.Name == "Rotation courte" ? 11 + rng.NextDouble() * 7
                                                                 : 23 + rng.NextDouble() * 14;
            double minutes = Math.Round(timed * minutesPerMatch, 1);

            int goals = Count(rng, a.Goals, played, 0.30);
            int penalties = Count(rng, a.Penalties, played, 0.55);
            int assists = Count(rng, a.Assists, played, 0.30);
            int turnovers = Count(rng, a.Turnovers, played, 0.28);
            int interceptions = Count(rng, a.Interceptions, played, 0.35);
            int sanctionCount = Count(rng, a.Sanctions, played, 0.45);
            int missedShots = Count(rng, a.MissedShots, played, 0.30);
            int blocks = Count(rng, a.Blocks, played, 0.45);
            int neutralisations = Count(rng, a.Neutralisations, played, 0.40);
            int foulsProvoked = Count(rng, a.FoulsProvoked, played, 0.40);
            int penaltiesConceded = Count(rng, a.PenaltiesConceded, played, 0.50);
            int missedPenalties = penalties > 0 ? rng.Next(0, 3) : 0;

            // Open-play attempts derived from the archetype's success rate, so
            // OPEN_PLAY_RATE lands near its centre instead of drifting free of the goals.
            double openRate = Clamp(a.OpenRate + (rng.NextDouble() - 0.5) * 14, 25, 85);
            int openAttempts = Math.Max(goals + missedShots, (int)Math.Round(goals / (openRate / 100.0)));
            int penaltyAttempts = penalties + missedPenalties;
            int shotAttempts = openAttempts + penaltyAttempts;
            int totalGoals = goals + penalties;

            globals.Add(new PlayerGlobalStatsDto
            {
                PlayerId = id,
                Id = id,
                FullName = Name(rng, i),
                TeamId = teamId,
                TeamName = teamName,
                PositionId = posId,
                PositionCode = posCode,
                PositionName = posName,
                Age = 18 + rng.Next(16),
                Number = 1 + (i % 29),
                IsGoalkeeper = false,
                IsActive = true,
                MatchesPlayed = played,
                MatchesWithPlayingTime = timed,
                PlayingTimeMinutes = minutes,
                AveragePlayingTimePerMatchMinutes = timed > 0 ? Math.Round(minutes / timed, 1) : 0,
                GoalCount = goals,
                PenaltyGoalCount = penalties,
                TotalGoals = totalGoals,
                AssistCount = assists,
                TurnoverCount = turnovers,
                InterceptionCount = interceptions,
                SanctionCount = sanctionCount,
                OpenShotAttempts = openAttempts,
                ShotAttempts = shotAttempts,
                PenaltyAttempts = penaltyAttempts,
                ShotSuccessRate = shotAttempts > 0 ? Math.Round(totalGoals * 100.0 / shotAttempts, 2) : 0,
                PenaltySuccessRate = penaltyAttempts > 0 ? Math.Round(penalties * 100.0 / penaltyAttempts, 2) : 0,
                ShotsFaced = 0,
                SaveCount = 0,
                PenaltySaveCount = 0,
                GoalkeeperSaveRate = 0,
                SeasonsPlayed = 1 + rng.Next(8),
            });

            offense.Add(new PlayerOffenseStatsDto
            {
                PlayerId = id, Id = id, MatchesPlayed = played,
                Buts = goals, Buts7m = penalties, TotalButs = totalGoals,
                TirsRates = missedShots, PenaltyRate = missedPenalties,
                TirContre = blocks,
            });

            defense.Add(new PlayerDefenseStatsDto
            {
                PlayerId = id, Id = id, MatchesPlayed = played,
                Interceptions = interceptions, Contres = blocks,
                Neutralisations = neutralisations, PassageForce = foulsProvoked,
            });

            sanctions.Add(new PlayerSanctionStatsDto
            {
                PlayerId = id, Id = id, MatchesPlayed = played,
                Avertissements = sanctionCount, DeuxMinutes = sanctionCount / 2,
                Exclusions = 0, PenaltyConcede = penaltiesConceded,
            });

            // The compare endpoint returns a goalkeeper block for EVERY requested player,
            // so a field player's block is present and zeroed. Reproduced here, because
            // the eligibility gate is scoped to the goalkeeper population precisely so
            // these rows do not empty the field cohort.
            goalkeepers.Add(new PlayerGoalkeeperStatsDto { PlayerId = id, Id = id, MatchesPlayed = played });
        }

        // ── Goalkeepers ───────────────────────────────────────────────────────
        for (int i = 0; i < 14; i++, id++)
        {
            var (teamId, teamName) = Clubs[i % Clubs.Length];

            // Three keepers have no recorded shots faced: the real production shape the
            // exposure gate excludes. The preview should show the gate working.
            bool noExposure = i % 5 == 3;

            int played = 10 + rng.Next(12);
            double minutes = Math.Round(played * (38 + rng.NextDouble() * 18), 1);

            int shotsFaced = noExposure ? 0 : 90 + rng.Next(160);
            int penaltyShots = noExposure ? 0 : rng.Next(4, 22);
            int penaltySaves = noExposure ? 0 : (int)Math.Round(penaltyShots * (0.18 + rng.NextDouble() * 0.3));
            int penaltyConceded = penaltyShots - penaltySaves;
            int openSaves = noExposure ? 0 : (int)Math.Round(shotsFaced * (0.24 + rng.NextDouble() * 0.16));
            int openConceded = Math.Max(0, shotsFaced - penaltyShots - openSaves);

            globals.Add(new PlayerGlobalStatsDto
            {
                PlayerId = id,
                Id = id,
                FullName = Name(rng, 500 + i),
                TeamId = teamId,
                TeamName = teamName,
                PositionId = 1,
                PositionCode = "GB",
                PositionName = "Gardienne",
                Age = 19 + rng.Next(15),
                Number = 1 + (i % 3) * 11,
                IsGoalkeeper = true,
                IsActive = true,
                MatchesPlayed = played,
                MatchesWithPlayingTime = played,
                PlayingTimeMinutes = minutes,
                AveragePlayingTimePerMatchMinutes = Math.Round(minutes / played, 1),
                ShotsFaced = shotsFaced,
                SaveCount = openSaves,
                PenaltySaveCount = penaltySaves,
                GoalkeeperSaveRate = shotsFaced > 0
                    ? Math.Round((openSaves + penaltySaves) * 100.0 / shotsFaced, 2)
                    : 0,
                SeasonsPlayed = 1 + rng.Next(10),
            });

            offense.Add(new PlayerOffenseStatsDto { PlayerId = id, Id = id, MatchesPlayed = played });
            defense.Add(new PlayerDefenseStatsDto { PlayerId = id, Id = id, MatchesPlayed = played });
            sanctions.Add(new PlayerSanctionStatsDto { PlayerId = id, Id = id, MatchesPlayed = played });

            goalkeepers.Add(new PlayerGoalkeeperStatsDto
            {
                PlayerId = id, Id = id, MatchesPlayed = played,
                TirsSubis = shotsFaced,
                Arrets = openSaves,
                ArretsPenalty = penaltySaves,
                ButsPris = openConceded,
                ButsPenalty = penaltyConceded,
                PerteDeBalle = rng.Next(0, 14),
                MauvaisePasse = rng.Next(0, 11),
                PasseDecisives = rng.Next(0, 18),
                TauxArret = shotsFaced > 0
                    ? Math.Round((openSaves + penaltySaves) * 100.0 / shotsFaced, 2)
                    : 0,
            });
        }

        var compare = new ComparePlayersResponseDto
        {
            Players = globals,
            Offense = offense,
            Defense = defense,
            Sanctions = sanctions,
            Goalkeeper = goalkeepers,
            Technical = [],
            Passing = [],
        };

        return new Cohort(globals, compare);
    }

    /// <summary>
    /// A season total from a per-match centre, with proportional spread. Never negative:
    /// a count is a count, and a negative one would reach the features as a real value
    /// rather than as missing data.
    /// </summary>
    private static int Count(Random rng, double perMatch, int matches, double spread)
    {
        double jitter = 1.0 + (rng.NextDouble() - 0.5) * 2.0 * spread;
        return Math.Max(0, (int)Math.Round(perMatch * matches * jitter));
    }

    private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

    private static string Name(Random rng, int i) =>
        $"{FirstNames[(i * 7 + rng.Next(3)) % FirstNames.Length]} "
        + $"{LastNames[(i * 11 + rng.Next(3)) % LastNames.Length]}";
}
