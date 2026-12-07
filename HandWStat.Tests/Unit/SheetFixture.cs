using HandWStat.Components.Shared;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Tests.Unit;

// ──────────────────────────────────────────────────────────────────────────────
// The cohort the player-sheet tests are built on, shared by the view-model tests
// and the render tests so that one fixture describes the readings under test.
//
// It is deliberately awkward: every case the sheet has to distinguish is present
// at once — an absent value beside a genuine reading at the cohort mean, a
// deviation on an inverted feature, a column with no spread at all, and a
// deviation inside the neutral band. A fixture of well-behaved numbers would let
// the conflations the sheet exists to prevent pass unnoticed.
// ──────────────────────────────────────────────────────────────────────────────

internal static class SheetFixture
{
    internal const int HighlightTeamId = 77;



    /// <summary>
    /// A marker value per feature code, distinct enough that reading the wrong column is
    /// visible: the index in <c>All(Field)</c>, plus a fraction so no two are equal and
    /// none is zero.
    /// </summary>
    internal static double MarkerValue(string code)
    {
        IReadOnlyList<FeatureDefinition> all = RecruitmentFeatureSet.All(RecruitmentPopulation.Field);
        for (int index = 0; index < all.Count; index++)
        {
            if (string.Equals(all[index].Code, code, StringComparison.Ordinal))
            {
                return 10.0 + index + (index / 100.0);
            }
        }

        throw new ArgumentException($"Unknown field feature code '{code}'.", nameof(code));
    }

    internal static RecruitmentSheetFeature Feature(RecruitmentPlayerSheetModel sheet, string code) =>
        Assert.Single(sheet.Features, feature => string.Equals(feature.Code, code, StringComparison.Ordinal));

    internal static int RowOf(RecruitmentModel model, int playerId)
    {
        for (int row = 0; row < model.Cohort.Eligible.Count; row++)
        {
            if (model.Cohort.Eligible[row].PlayerId == playerId)
            {
                return row;
            }
        }

        throw new ArgumentException($"Player {playerId} is not in the cohort.", nameof(playerId));
    }

    /// <summary>
    /// Four field players in two clusters, built so that every reading the sheet has to get
    /// right is present at once: an absent value sitting beside a genuine reading at the
    /// cohort mean, a deviation on an inverted feature, a column with no spread at all, and
    /// a deviation inside the neutral band.
    /// <para>
    /// Raw is filled from the canonical <c>All(Field)</c> order, which is what
    /// <c>FeatureVector.Raw</c> is indexed by, while <paramref name="reverseCodeOrder"/>
    /// fits the scaler on the clustered codes reversed — a list order StandardScaler
    /// supports — so that resolving Raw by column instead of by code reads the wrong one.
    /// </para>
    /// </summary>
    internal static (RecruitmentModel Model, IReadOnlyDictionary<int, PlayerGlobalStatsDto> Directory)
        Build(bool reverseCodeOrder = false)
    {
        IReadOnlyList<FeatureDefinition> all =
            RecruitmentFeatureSet.All(RecruitmentPopulation.Field);
        IReadOnlyList<string> clustered = RecruitmentFeatureSet
            .Clustered(RecruitmentPopulation.Field)
            .Select(feature => feature.Code)
            .ToList();

        IReadOnlyList<string> codes = reverseCodeOrder
            ? clustered.Reverse().ToList()
            : clustered;

        (int PlayerId, int Cluster, string Name, string? Team, int? TeamId)[] rows =
        [
            (101, 0, "Alice Martin", "Chambray", 12),
            (102, 0, "Berthe Dubois", "Besancon", HighlightTeamId),
            (103, 0, "Chloe Lefevre", "Dijon", 12),
            (104, 1, "Zoe Petit", "Mios", 12)
        ];

        // Raw: the canonical All() order, every value its own marker, so a misread column
        // shows up as another feature's number.
        var eligible = rows
            .Select(row =>
            {
                var raw = new double?[all.Count];
                for (int index = 0; index < all.Count; index++)
                {
                    raw[index] = MarkerValue(all[index].Code);
                }

                // 101 has no interceptions recorded at all. The scaler imputes it to the
                // cohort mean, so its z lands at 0.0 — the same place a genuine average
                // performance lands, which is the conflation these tests exist to prevent.
                if (row.PlayerId == 101)
                {
                    raw[IndexOf(all, "INTERCEPTIONS")] = null;
                }

                return new FeatureVector(
                    row.PlayerId, raw, raw.Count(value => value is null));
            })
            .ToList()
            .AsReadOnly();

        // z-scores, written directly so each reading under test is exact rather than a
        // by-product of a scaler run. Indexed by `codes`, which may be reversed.
        double[][] values = rows
            .Select(row => Z(codes, row.PlayerId))
            .ToArray();

        // StdDevs: zero for BLOCKS alone, which is the degenerate column. Means at zero so
        // that a z of 0.0 is also the mean, keeping the absence test honest.
        var stdDevs = new double[codes.Count];
        for (int column = 0; column < codes.Count; column++)
        {
            stdDevs[column] =
                string.Equals(codes[column], "BLOCKS", StringComparison.Ordinal) ? 0.0 : 1.0;
        }

        var scaled = new ScaledMatrix(values, new double[codes.Count], stdDevs, codes);
        int[] clusterOfRow = rows.Select(row => row.Cluster).ToArray();

        var profiles = new List<ClusterProfile>();
        string[] names = ["Scoreuse", "Profil median"];
        for (int cluster = 0; cluster < names.Length; cluster++)
        {
            int[] memberRows = Enumerable.Range(0, rows.Length)
                .Where(row => clusterOfRow[row] == cluster)
                .ToArray();

            var centroid = new double[codes.Count];
            foreach (int row in memberRows)
            {
                for (int column = 0; column < centroid.Length; column++)
                {
                    centroid[column] += values[row][column] / memberRows.Length;
                }
            }

            profiles.Add(new ClusterProfile(
                cluster,
                names[cluster],
                memberRows.Length,
                centroid,
                ClusterLabeler.ComputeAxes(centroid, codes, RecruitmentPopulation.Field),
                memberRows.Select(row => rows[row].PlayerId).ToList()));
        }

        var cohort = new RecruitmentCohort(
            RecruitmentPopulation.Field,
            NormalizationMode.Per60,
            EligibilityPreset.Large,
            eligible,
            [],
            1.0);

        var model = new RecruitmentModel(
            cohort,
            scaled,
            new KSelection(names.Length, 0.5, []),
            profiles.AsReadOnly(),
            clusterOfRow);

        var directory = rows.ToDictionary(
            row => row.PlayerId,
            row => new PlayerGlobalStatsDto
            {
                PlayerId = row.PlayerId,
                FullName = row.Name,
                TeamName = row.Team,
                TeamId = row.TeamId,
                PositionName = "Arriere droite",
                Age = 24
            });

        return (model, directory);
    }

    internal static int IndexOf(IReadOnlyList<FeatureDefinition> all, string code)
    {
        for (int index = 0; index < all.Count; index++)
        {
            if (string.Equals(all[index].Code, code, StringComparison.Ordinal))
            {
                return index;
            }
        }

        throw new ArgumentException($"Unknown field feature code '{code}'.", nameof(code));
    }

    /// <summary>
    /// The z vector of one player, by feature code so that reversing the code list moves
    /// the columns without changing any reading.
    /// </summary>
    internal static double[] Z(IReadOnlyList<string> codes, int playerId)
    {
        Dictionary<string, double> byCode = playerId switch
        {
            // At the cohort mean on goals, absent on interceptions: both are 0.0.
            101 => new() { ["GOALS_IN_PLAY"] = 0.0, ["INTERCEPTIONS"] = 0.0, ["TURNOVERS"] = -0.4 },

            // Above the cohort on goals (a strength) and on turnovers (a weakness).
            102 => new() { ["GOALS_IN_PLAY"] = 1.3, ["TURNOVERS"] = 1.1, ["INTERCEPTIONS"] = 0.6 },

            // Inside the neutral band on assists.
            103 => new() { ["ASSISTS"] = 0.1, ["GOALS_IN_PLAY"] = 0.5 },

            _ => new() { ["GOALS_IN_PLAY"] = -1.0, ["INTERCEPTIONS"] = -0.8 }
        };

        var vector = new double[codes.Count];
        for (int column = 0; column < codes.Count; column++)
        {
            vector[column] = byCode.TryGetValue(codes[column], out double z) ? z : 0.0;
        }

        return vector;
    }
}
