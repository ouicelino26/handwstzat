using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Components.Shared;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentSimilarityView — Task 12: the engine and the view models of the
// Similarite sub-tab.
//
// RecruitmentSimilarityPanel is [Parameter]-driven and holds no logic; the search,
// the filters and everything it displays are computed here, where they can be
// tested.
//
// Two contracts this file is built around:
//
//  - KnnIndex.Nearest takes a non-defaulted int? excludePlayerId.  Search passes
//    the reference player's id and does NOT skip her row itself, so the exclusion
//    has exactly one implementation and a call that lost the argument would put
//    the reference back at the top of her own result list.
//
//  - KSelection.K is null is a legitimate state, not an error
//    (RecruitmentModels.cs:16-17).  Playing-time coverage is 99.5 % for season
//    2024-2025 but 4.1 % for 2025-2026, so a cohort that does not segment is the
//    ordinary reading of the current season.  Similarity needs distances, not
//    clusters: the search keeps working on any cohort of at least
//    MinCohortForSimilarity eligible players, and the "meme profil" filter is the
//    only thing the missing clustering takes away.
//
// House rules honoured:
//  - Neighbor.Similarity is an index in [0, 100] derived from a cosine distance.
//    It is labelled "indice de similarite statistique" and is never presented as
//    a probability of anything.
//  - ClusterOfRow uses -1 for "no cluster" and 0 is a real cluster id, so absence
//    is tested against RecruitmentModelService.NoCluster and never against 0.
//  - A z-score of 0, and a z gap of 0, are real readings — the cohort mean, and
//    two players level on a feature — so neither stands in for a missing value.
//  - Ordering is total: KnnIndex sorts by similarity descending then PlayerId
//    ascending, Differences by |delta| descending then feature code ordinal, and
//    the candidate list is built by walking the cohort rows in order.  No result
//    depends on a dictionary's enumeration order.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>
/// One feature's signed z gap between a neighbour and the reference player.
/// <paramref name="Delta"/> is the neighbour's z minus the reference's, so a positive
/// delta means the neighbour is above the reference on that feature.
/// </summary>
public sealed record SimilarityDifference(string FeatureCode, string Label, double Delta);

/// <summary>A player as the Similarite sub-tab names her.</summary>
public sealed record SimilarityPlayer(
    int PlayerId,
    string Name,
    string? TeamName,
    string? PositionName,
    bool IsHighlightTeam);

/// <summary>One neighbour of the reference player, as shown.</summary>
public sealed record SimilarityNeighborRow(
    int Rank,
    SimilarityPlayer Player,
    double SimilarityIndex,
    string? ProfileName,
    IReadOnlyList<SimilarityDifference> TopDifferences);

/// <summary>
/// The three filters of §7.7. <see cref="SameProfile"/> needs a clustering, which the
/// other two do not.
/// </summary>
public sealed record SimilarityFilters(bool SameProfile, bool SamePosition, bool ExcludeSameTeam)
{
    /// <summary>No filter applied — the state the sub-tab opens in.</summary>
    public static SimilarityFilters None { get; } = new(false, false, false);
}

/// <summary>What the panel renders. Exactly one reading per model.</summary>
public enum SimilarityPanelState
{
    /// <summary>No model, or fewer than <c>MinCohortForSimilarity</c> eligible players.</summary>
    CohortTooSmall,

    /// <summary>A searchable cohort, with no reference player chosen (or one outside it).</summary>
    NoReference,

    /// <summary>A reference player, and filters that leave no candidate at all.</summary>
    NoNeighbor,

    /// <summary>A reference player and at least one neighbour.</summary>
    Ready
}

/// <summary>
/// Everything the Similarite panel draws.  <see cref="EffectiveFilters"/> is what was
/// actually applied: it differs from the requested set when the clustering is missing and
/// the profile filter had to be dropped, which is also what
/// <see cref="IsProfileFilterAvailable"/> reports so the panel can explain it.
/// </summary>
public sealed record SimilarityPanelModel(
    SimilarityPanelState State,
    int EligibleCount,
    bool IsProfileFilterAvailable,
    SimilarityFilters EffectiveFilters,
    IReadOnlyList<SimilarityPlayer> Selectable,
    SimilarityPlayer? Reference,
    string? ReferenceProfileName,
    IReadOnlyList<SimilarityNeighborRow> Highlighted,
    IReadOnlyList<SimilarityNeighborRow> Others);

public static class RecruitmentSimilarity
{
    /// <summary>
    /// Eligible players a cohort must hold before similarity is searched at all.  It is
    /// far below <c>RecruitmentModelService.MinCohortForClustering</c> on purpose: ranking
    /// distances needs no segmentation, so a cohort that cannot be clustered can still be
    /// explored. Under this floor the search returns nothing rather than ranking a handful
    /// of players against each other.
    /// </summary>
    public const int MinCohortForSimilarity = 10;

    /// <summary>Neighbours put forward; the rest of the result stays explorable below them.</summary>
    public const int HighlightCount = 3;

    /// <summary>Neighbours the panel asks for.</summary>
    public const int DefaultTopN = 12;

    /// <summary>Feature gaps listed for one highlighted neighbour.</summary>
    public const int DifferenceCount = 4;

    // ── The search ───────────────────────────────────────────────────────────

    /// <summary>
    /// Ranks the cohort by similarity to <paramref name="referencePlayerId"/>, best first.
    /// Returns an empty list — never a partial or a fabricated one — when the cohort is
    /// under <see cref="MinCohortForSimilarity"/>, when the reference player is not one of
    /// its eligible rows, or when <paramref name="topN"/> is under 1.
    /// </summary>
    /// <param name="model">The trained model; only its eligible rows are ranked.</param>
    /// <param name="players">
    ///   Identity of those rows, keyed by PlayerId.  The cohort carries ids only, so the
    ///   position and the team the two identity filters need can come from nowhere else.
    ///   A null directory, or a row missing from it, leaves those two filters with nothing
    ///   to compare: see <paramref name="samePosition"/> and <paramref name="excludeSameTeam"/>.
    /// </param>
    /// <param name="referencePlayerId">
    ///   The player to rank against.  She is excluded from her own results by
    ///   <c>KnnIndex.Nearest</c>, which is given this id.
    /// </param>
    /// <param name="sameProfile">
    ///   Keep only the players of the reference's cluster.  Ignored — not refused — when
    ///   the model carries no usable clustering, or when the reference herself belongs to
    ///   no cluster, because "same profile" then names no group.
    /// </param>
    /// <param name="samePosition">
    ///   Keep only the players whose <c>PositionCode</c> matches the reference's, ignoring
    ///   case and surrounding space.  A candidate whose position is unknown does not match.
    ///   Ignored when the reference's own position is unknown.
    /// </param>
    /// <param name="excludeSameTeam">
    ///   Drop the reference's team-mates.  Has no effect when the reference's team is
    ///   unknown, since there is then no team to compare against.
    /// </param>
    /// <param name="topN">Maximum number of neighbours to return.</param>
    public static IReadOnlyList<Neighbor> Search(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        int referencePlayerId,
        bool sameProfile,
        bool samePosition,
        bool excludeSameTeam,
        int topN)
    {
        IReadOnlyList<FeatureVector> rows = model.Cohort.Eligible;
        double[][] vectors = model.Scaled.Values;

        if (topN < 1 || rows.Count < MinCohortForSimilarity)
        {
            return [];
        }

        // Parallel arrays: a disagreement would mean scoring one player's vector under
        // another player's id, so the search declines instead of guessing the pairing.
        if (vectors.Length != rows.Count)
        {
            return [];
        }

        int referenceRow = RowOf(rows, referencePlayerId);
        if (referenceRow < 0)
        {
            return [];
        }

        double[] target = vectors[referenceRow];

        bool byProfile = sameProfile && IsClusteringUsable(model);
        int referenceCluster = byProfile
            ? model.ClusterOfRow[referenceRow]
            : RecruitmentModelService.NoCluster;
        if (referenceCluster == RecruitmentModelService.NoCluster)
        {
            byProfile = false;
        }

        PlayerGlobalStatsDto? reference = Lookup(players, referencePlayerId);
        string? referencePosition = Position(reference);
        bool byPosition = samePosition && referencePosition is not null;
        int? excludedTeam = excludeSameTeam ? reference?.TeamId : null;

        var candidates = new List<(int PlayerId, double[] Vector)>(rows.Count);
        for (int row = 0; row < rows.Count; row++)
        {
            // KnnIndex.Similarity throws on a length mismatch, so a row the scaler did
            // not produce at full width is dropped rather than allowed to abort the search.
            if (vectors[row].Length != target.Length)
            {
                continue;
            }

            if (byProfile && model.ClusterOfRow[row] != referenceCluster)
            {
                continue;
            }

            int playerId = rows[row].PlayerId;
            PlayerGlobalStatsDto? candidate = Lookup(players, playerId);

            if (byPosition
                && !string.Equals(Position(candidate), referencePosition, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (excludedTeam is { } team && candidate?.TeamId == team)
            {
                continue;
            }

            candidates.Add((playerId, vectors[row]));
        }

        // The reference's own row is still in that list: excluding her is Nearest's job,
        // and giving it the id is what keeps the exclusion in one place.
        return KnnIndex.Nearest(target, referencePlayerId, candidates, topN);
    }

    /// <summary>
    /// The largest standardised gaps between two cohort members, biggest first, tie-broken
    /// by feature code so the order is total.  <c>Delta</c> is the neighbour's z minus the
    /// reference's. Empty when <paramref name="topN"/> is under 1, when either player is
    /// outside the cohort, or when the model's parallel arrays disagree — the same
    /// refusal <see cref="Search"/> makes, and for the same reason.
    /// </summary>
    public static IReadOnlyList<(string FeatureCode, double Delta)> Differences(
        RecruitmentModel model,
        int referencePlayerId,
        int neighborPlayerId,
        int topN)
    {
        if (topN < 1)
        {
            return [];
        }

        IReadOnlyList<FeatureVector> rows = model.Cohort.Eligible;
        double[][] vectors = model.Scaled.Values;
        if (vectors.Length != rows.Count)
        {
            return [];
        }

        int referenceRow = RowOf(rows, referencePlayerId);
        int neighborRow = RowOf(rows, neighborPlayerId);
        if (referenceRow < 0 || neighborRow < 0)
        {
            return [];
        }

        double[] reference = vectors[referenceRow];
        double[] neighbor = vectors[neighborRow];
        IReadOnlyList<string> codes = model.Scaled.FeatureCodes;

        // Only the features all three carry: a short vector or a short code list means the
        // remaining columns cannot be named, and an unnamed gap explains nothing.
        int features = Math.Min(codes.Count, Math.Min(reference.Length, neighbor.Length));

        var gaps = new List<(string FeatureCode, double Delta)>(features);
        for (int feature = 0; feature < features; feature++)
        {
            double delta = neighbor[feature] - reference[feature];

            // House contract: no NaN and no Infinity reaches a caller.
            if (!double.IsFinite(delta))
            {
                continue;
            }

            gaps.Add((codes[feature], delta));
        }

        gaps.Sort(static (x, y) =>
        {
            int cmp = Math.Abs(y.Delta).CompareTo(Math.Abs(x.Delta));
            return cmp != 0 ? cmp : string.CompareOrdinal(x.FeatureCode, y.FeatureCode);
        });

        return gaps.Count <= topN ? gaps : gaps.GetRange(0, topN);
    }

    // ── The panel ────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds everything the panel draws.  Always returns a model: the state says which of
    /// the four readings it is, so the component branches on one value instead of on a
    /// null.
    /// </summary>
    /// <param name="referencePlayerId">
    ///   Chosen reference, or null for none.  A player who is not an eligible row of this
    ///   model — after a population or preset switch, for instance — reads as
    ///   <see cref="SimilarityPanelState.NoReference"/>.
    /// </param>
    /// <param name="filters">
    ///   The requested filters.  <see cref="SimilarityPanelModel.EffectiveFilters"/> is
    ///   what was applied.
    /// </param>
    /// <param name="highlightTeamId">
    ///   Team followed in the global scope.  It never filters the cohort (§7.1); it only
    ///   marks its own players.
    /// </param>
    public static SimilarityPanelModel BuildPanel(
        RecruitmentModel? model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        int? referencePlayerId,
        SimilarityFilters filters,
        int? highlightTeamId,
        int topN)
    {
        int eligible = model?.Cohort.Eligible.Count ?? 0;
        bool profileFilterAvailable = model is not null && IsClusteringUsable(model);
        SimilarityFilters effective = filters with
        {
            SameProfile = filters.SameProfile && profileFilterAvailable
        };

        if (model is null || eligible < MinCohortForSimilarity)
        {
            return new SimilarityPanelModel(
                SimilarityPanelState.CohortTooSmall,
                eligible,
                profileFilterAvailable,
                effective,
                [],
                null,
                null,
                [],
                []);
        }

        // Sorted by name with a PlayerId tie-break, and on an ordinal comparison so the
        // order of the picker does not move with the machine's culture.
        IReadOnlyList<SimilarityPlayer> selectable = model.Cohort.Eligible
            .Select(vector => Describe(vector.PlayerId, players, highlightTeamId))
            .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(player => player.PlayerId)
            .ToList()
            .AsReadOnly();

        int referenceRow = referencePlayerId is { } chosen
            ? RowOf(model.Cohort.Eligible, chosen)
            : -1;

        if (referenceRow < 0)
        {
            return new SimilarityPanelModel(
                SimilarityPanelState.NoReference,
                eligible,
                profileFilterAvailable,
                effective,
                selectable,
                null,
                null,
                [],
                []);
        }

        SimilarityPlayer reference =
            Describe(model.Cohort.Eligible[referenceRow].PlayerId, players, highlightTeamId);
        string? referenceProfile = ProfileOfRow(model, referenceRow);

        IReadOnlyList<Neighbor> neighbors = Search(
            model,
            players,
            reference.PlayerId,
            effective.SameProfile,
            effective.SamePosition,
            effective.ExcludeSameTeam,
            topN);

        if (neighbors.Count == 0)
        {
            return new SimilarityPanelModel(
                SimilarityPanelState.NoNeighbor,
                eligible,
                profileFilterAvailable,
                effective,
                selectable,
                reference,
                referenceProfile,
                [],
                []);
        }

        IReadOnlyDictionary<string, string> labels = Labels(model.Cohort.Population);
        var ranked = new List<SimilarityNeighborRow>(neighbors.Count);
        for (int index = 0; index < neighbors.Count; index++)
        {
            Neighbor neighbor = neighbors[index];
            IReadOnlyList<SimilarityDifference> gaps = Differences(
                    model, reference.PlayerId, neighbor.PlayerId, DifferenceCount)
                .Select(gap => new SimilarityDifference(
                    gap.FeatureCode,
                    labels.TryGetValue(gap.FeatureCode, out string? label) ? label : gap.FeatureCode,
                    gap.Delta))
                .ToList()
                .AsReadOnly();

            ranked.Add(new SimilarityNeighborRow(
                index + 1,
                Describe(neighbor.PlayerId, players, highlightTeamId),
                neighbor.Similarity,
                ProfileOfPlayer(model, neighbor.PlayerId),
                gaps));
        }

        return new SimilarityPanelModel(
            SimilarityPanelState.Ready,
            eligible,
            profileFilterAvailable,
            effective,
            selectable,
            reference,
            referenceProfile,
            ranked.Take(HighlightCount).ToList().AsReadOnly(),
            ranked.Skip(HighlightCount).ToList().AsReadOnly());
    }

    // ── Formatting ───────────────────────────────────────────────────────────

    /// <summary>
    /// The similarity index as shown, on the [0, 100] scale <c>KnnIndex</c> produces.  It
    /// is a statistical index of resemblance between standardised profiles, and the panel
    /// labels it as one.
    /// </summary>
    public static string Index(double similarity) => $"{similarity:0.#} %";

    /// <summary>
    /// A signed z gap as shown: two decimals, with the sign always written so the
    /// direction is readable without comparing to anything. A real 0 prints as 0,00 and
    /// means the two players are level on that feature.
    /// </summary>
    public static string Gap(double delta) => delta.ToString("+0.00;-0.00;0.00");

    // ── Internals ────────────────────────────────────────────────────────────

    /// <summary>
    /// True when the model carries a clustering the profile filter can use: a selected k,
    /// at least one profile, and a <c>ClusterOfRow</c> that lines up with the cohort.
    /// </summary>
    private static bool IsClusteringUsable(RecruitmentModel model) =>
        model.KSelection.K is not null
        && model.Profiles.Count > 0
        && model.ClusterOfRow.Length == model.Cohort.Eligible.Count;

    private static int RowOf(IReadOnlyList<FeatureVector> rows, int playerId)
    {
        for (int row = 0; row < rows.Count; row++)
        {
            if (rows[row].PlayerId == playerId)
            {
                return row;
            }
        }

        return -1;
    }

    /// <summary>
    /// Name of the profile a cohort row belongs to, or null when there is no usable
    /// clustering or the row is attached to none.  Tested against
    /// <c>RecruitmentModelService.NoCluster</c>, because 0 is a real cluster id.
    /// </summary>
    private static string? ProfileOfRow(RecruitmentModel model, int row)
    {
        if (!IsClusteringUsable(model))
        {
            return null;
        }

        int cluster = model.ClusterOfRow[row];
        if (cluster == RecruitmentModelService.NoCluster)
        {
            return null;
        }

        return model.Profiles.FirstOrDefault(profile => profile.ClusterId == cluster)?.Name;
    }

    private static string? ProfileOfPlayer(RecruitmentModel model, int playerId)
    {
        int row = RowOf(model.Cohort.Eligible, playerId);
        return row < 0 ? null : ProfileOfRow(model, row);
    }

    private static PlayerGlobalStatsDto? Lookup(
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        int playerId) =>
        players is not null && players.TryGetValue(playerId, out PlayerGlobalStatsDto? player)
            ? player
            : null;

    /// <summary>Trimmed position code, or null when the API did not give one.</summary>
    private static string? Position(PlayerGlobalStatsDto? player) =>
        string.IsNullOrWhiteSpace(player?.PositionCode) ? null : player!.PositionCode!.Trim();

    /// <summary>
    /// A listed player.  A row absent from the directory, or one the API returned without
    /// a name, is shown by id rather than as a blank line — the cohort is keyed on ids and
    /// the staff can still look the player up.  Same rule as
    /// <c>RecruitmentProfilesView.Member</c>.
    /// </summary>
    private static SimilarityPlayer Describe(
        int playerId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        int? highlightTeamId)
    {
        PlayerGlobalStatsDto? player = Lookup(players, playerId);

        string name = string.IsNullOrWhiteSpace(player?.FullName)
            ? $"Joueuse #{playerId}"
            : player!.FullName;

        return new SimilarityPlayer(
            playerId,
            name,
            player?.TeamName,
            player?.PositionName,
            highlightTeamId is { } team && player?.TeamId == team);
    }

    /// <summary>
    /// Feature code to label, for the population's whole feature set — the clustered
    /// features plus the display-only ones — so a code the scaler carries is always
    /// nameable. Built per call and read by key only; no result depends on its order.
    /// </summary>
    private static IReadOnlyDictionary<string, string> Labels(RecruitmentPopulation population)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (FeatureDefinition feature in RecruitmentFeatureSet.All(population))
        {
            labels[feature.Code] = feature.Label;
        }

        return labels;
    }
}
