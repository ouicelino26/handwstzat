using System.Globalization;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Models.Recruitment;
using HandWStat.Services.Recruitment;

namespace HandWStat.Components.Shared;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentSearchView — Task 13: the engine and the view models of the
// Recherche sub-tab.
//
// RecruitmentSearchPanel and RecruitmentWeightEditor are [Parameter]-driven and
// hold no logic (Ruling 10-B): neither inherits RecruitmentBase, neither injects
// a service and neither starts a load.  Everything they display is computed
// here, where it can be tested.
//
// The §7.6 invariance rule, and why it is structural rather than a convention:
//
//   RecruitmentScoring.Score min-maxes each feature over the WHOLE cohort it is
//   handed, so a score computed on a filtered subset is a different number for
//   the same player.  Run() therefore never scores anything: it receives
//   cohortScores, computed once over the entire cohort by ScoreCohort(), and
//   does nothing but select, order and truncate.  The page memoises those scores
//   on the model and the weight table alone (Recruitment.razor), so changing a
//   criterion cannot reach the scoring path at all.
//
// Two contracts this file is built around:
//
//  - Score() must be passed RecruitmentFeatureSet.All(population), never
//    Clustered(population): the clustered list drops TOTAL_GOALS and SHOT_RATE,
//    which carry 0.2778 + 0.1667 of the normalized field weight, and Score()
//    rejects that uncovered weight mass precisely because it used to cap every
//    score at 55.56.  ScoreCohort() is the module's single call site and passes
//    All(population) through Normalize() — the raw DefaultFieldWeights table
//    sums to 0.90, so an unnormalised table would cap the cohort at 90.
//
//  - Thresholds are on the FEATURE scale: a rate is 0-100, because
//    RecruitmentFeatureSet.NormalizeRate passes the API's own 0-100 value
//    through unchanged.  A threshold read as 0-1 would be cleared by every
//    player who has a value at all.
//
// End-of-contract availability ("libre en fin de saison") is deliberately absent
// from the criteria, from the candidate rows and from the panel: the API carries
// no such field, the user ruled it out of scope, and no proxy is derived for it.
//
// House rules honoured:
//  - double? means NotApplicable; 0 is never a stand-in for "no data".  A raw
//    feature the API did not provide renders "n/a", never "0".  Coverage
//    denominators are guarded, so an all-zero weight table yields a null
//    coverage — "n/a" — and not a division by zero.
//  - ClusterOfRow uses RecruitmentModelService.NoCluster (-1) for "no cluster"
//    and 0 is a real cluster id, so a cluster criterion of 0 is a real filter
//    and is never read as "no criterion".
//  - Ordering is total: score descending, then PlayerId ascending.  Candidates
//    are collected by walking the cohort rows in order, and every list below is
//    either walked out of the feature set or sorted on a comparison with a
//    tie-break, so no result depends on a dictionary's enumeration order.
//  - The score is labelled "score de compatibilite aux criteres".  It is a
//    weighted match against the coach's own criteria; the panel never presents
//    it as a measurement of a player's quality.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>
/// The §7.6 search criteria.  Every member is optional and null means "no constraint on
/// this dimension"; an empty <paramref name="TeamIds"/> and an empty
/// <paramref name="MinThresholds"/> read the same way.
/// </summary>
/// <param name="PositionCode">
///   Keep only the players whose <c>PositionCode</c> matches, ignoring case and
///   surrounding space.  A candidate whose position the API did not give does not match.
/// </param>
/// <param name="MaxAge">
///   Keep only the players at or under this age.  A candidate whose age the API did not
///   give does not match: null is NotApplicable, so it can neither pass nor be imputed.
/// </param>
/// <param name="ClusterId">
///   Keep only the members of that profile.  0 is a real cluster id; "no constraint" is
///   null.  Dropped by <see cref="RecruitmentSearch.Sanitize"/> when the model carries no
///   clustering that could name the group.
/// </param>
/// <param name="TeamIds">
///   Keep only the players of those clubs.  A candidate with no team id does not match a
///   non-empty set.
/// </param>
/// <param name="MinThresholds">
///   Feature code → minimum value, on the feature's own scale: 0-100 for a rate, and
///   per-60 or per-match for a count, following the cohort's normalization mode.  Every
///   entry must hold.  A candidate whose value for a thresholded feature is null does not
///   match — an unverifiable threshold is not a satisfied one.
/// </param>
public sealed record RecruitmentSearchCriteria(
    string? PositionCode,
    int? MaxAge,
    int? ClusterId,
    IReadOnlyCollection<int>? TeamIds,
    IReadOnlyDictionary<string, double>? MinThresholds)
{
    /// <summary>No criterion at all — the state the sub-tab opens in.</summary>
    public static RecruitmentSearchCriteria None { get; } = new(null, null, null, null, null);
}

/// <summary>
/// One weighted feature's part in a candidate's score.
/// <paramref name="Contribution"/> is <c>normalized weight × min-maxed value × 100</c>, so
/// the contributions of a candidate sum to her score.
/// </summary>
/// <param name="RawValue">
///   Her own recorded value, or null when the API gave none — in which case the score used
///   the cohort median in its place, which is what <paramref name="RawText"/> says.
/// </param>
/// <param name="RawText">
///   <paramref name="RawValue"/> as shown, with its unit, or "n/a" when it is null.
///   Formatted here rather than in the component because the unit depends on the feature
///   and on the cohort's normalization mode.
/// </param>
public sealed record SearchContribution(
    string FeatureCode,
    string Label,
    double NormalizedWeight,
    double Contribution,
    double? RawValue,
    string RawText);

/// <summary>A candidate as the Recherche sub-tab names her.</summary>
public sealed record SearchPlayer(
    int PlayerId,
    string Name,
    string? TeamName,
    string? PositionName,
    int? Age,
    bool IsHighlightTeam);

/// <summary>
/// One candidate of the ranking, with everything a coach needs to judge the number:
/// the score, what built it, her own statistics, what was missing and how much of the
/// weighted feature set she actually covers.
/// </summary>
/// <param name="MissingFeatures">
///   Labels of the weighted features she has no value for, in the feature set's order.
///   Those are the ones the score imputed to the cohort median, so this list is the
///   measure of how much of her score is hers.
/// </param>
/// <param name="FeatureCoverage">
///   Share of the weighted features she has a value for, in [0, 1], or null when no
///   feature carries weight at all — a guarded denominator, never a 0 that would read as
///   "no coverage".
/// </param>
/// <param name="ImputedCount">
///   Features with no value across the population's WHOLE feature set — 17 for field
///   players, 9 for goalkeepers — as <c>FeatureVector.ImputedCount</c> counted it.  It is
///   therefore wider than <paramref name="MissingFeatures"/>, which covers the weighted
///   features only.
/// </param>
public sealed record SearchCandidateRow(
    int Rank,
    SearchPlayer Player,
    double Score,
    string? ProfileName,
    IReadOnlyList<SearchContribution> Contributions,
    IReadOnlyList<string> MissingFeatures,
    double? FeatureCoverage,
    int ImputedCount);

/// <summary>What the panel renders. Exactly one reading per model.</summary>
public enum SearchPanelState
{
    /// <summary>
    /// No model, an empty cohort, or no cohort score to rank.  The page renders the panel
    /// only for a loaded cohort of at least <see cref="RecruitmentSearch.MinCohortForSearch"/>
    /// eligible players, which is none of those; this is the reading of a panel whose
    /// parameters have not been filled yet.
    /// </summary>
    NothingToScore,

    /// <summary>A scorable cohort, and criteria that leave no candidate.</summary>
    NoMatch,

    /// <summary>A scorable cohort and at least one candidate.</summary>
    Ready
}

/// <summary>
/// Everything the Recherche panel draws.  <see cref="EffectiveCriteria"/> is what was
/// actually applied: it differs from the requested set when a criterion could not be
/// honoured by the loaded model, which is also what <see cref="IsClusterFilterAvailable"/>
/// reports so the panel can explain it.
/// </summary>
/// <param name="MatchCount">
///   Candidates passing the criteria, before the top-N cut, so the panel can say how many
///   players it is showing out of how many it found.
/// </param>
/// <param name="WeightedFeatures">
///   The criteria the weight table carries, in feature-set order. Every one of them builds
///   the score and appears in each candidate's breakdown.
/// </param>
/// <param name="ThresholdFeatures">
///   The subset of <paramref name="WeightedFeatures"/> a minimum threshold is offered on:
///   those whose higher value is the better one.
/// </param>
/// <param name="FeatureCount">
///   Features in the population's whole set — 17 for field players, 9 for goalkeepers —
///   which is the denominator <c>SearchCandidateRow.ImputedCount</c> is counted against.
/// </param>
public sealed record SearchPanelModel(
    SearchPanelState State,
    RecruitmentPopulation Population,
    NormalizationMode Mode,
    int EligibleCount,
    int MatchCount,
    bool IsClusterFilterAvailable,
    RecruitmentSearchCriteria EffectiveCriteria,
    IReadOnlyList<SearchCandidateRow> Candidates,
    IReadOnlyList<ChipOption<string>> PositionChoices,
    IReadOnlyList<ChipOption<int>> TeamChoices,
    IReadOnlyList<ChipOption<int>> ClusterChoices,
    IReadOnlyList<FeatureDefinition> WeightedFeatures,
    IReadOnlyList<FeatureDefinition> ThresholdFeatures,
    double? TimeCoverage,
    int FeatureCount);

public static class RecruitmentSearch
{
    /// <summary>
    /// Eligible players a cohort must hold before the page opens this sub-tab on it.  The
    /// scorer itself has no floor — <c>RecruitmentScoring.Score</c> ranks any non-empty
    /// cohort and takes a 0.5 path on a constant column rather than dividing by a zero
    /// range — but it min-maxes every feature over the cohort, so on two or three players
    /// the best reading of a feature is 100 and the worst is 0 however small the gap
    /// between them, and the ranking would describe the cohort's size more than the
    /// players.  It is declared as
    /// <see cref="RecruitmentSimilarity.MinCohortForSimilarity"/> rather than repeating its
    /// value: both views rank on distances or on weights instead of on segmentation, both
    /// are therefore offered on the cohorts that refuse to segment, and a single floor is
    /// what keeps them from opening on different ones.  It stays far below
    /// <c>RecruitmentModelService.MinCohortForClustering</c>, which is the clustering floor
    /// and not a scoring one.
    /// </summary>
    public const int MinCohortForSearch = RecruitmentSimilarity.MinCohortForSimilarity;

    /// <summary>Candidates the panel asks for. The rest of the ranking stays one criterion away.</summary>
    public const int DefaultTopN = 12;

    /// <summary>
    /// Upper bound of a weight slider.  Only the ratios between weights matter, because
    /// <see cref="ScoreCohort"/> renormalizes the table to 1 before scoring, so this bound
    /// caps no score; it exists to give every slider the same travel.
    /// </summary>
    public const double MaxWeight = 0.5;

    /// <summary>Step of a weight slider.</summary>
    public const double WeightStep = 0.01;

    // ── Weights ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The editable default weight table of a population: the thesis notebook's §7.6 table
    /// for field players (raw sum 0.90), and the experimental preset the user accepted for
    /// goalkeepers (raw sum 1.0).  Both are returned raw — <see cref="ScoreCohort"/>
    /// normalizes — and both are the cached instances <c>RecruitmentScoring</c> exposes, so
    /// two calls return the same reference and a reset is comparable by reference.
    /// </summary>
    public static IReadOnlyDictionary<string, double> DefaultWeights(
        RecruitmentPopulation population) =>
        population == RecruitmentPopulation.Field
            ? RecruitmentScoring.DefaultFieldWeights
            : RecruitmentScoring.DefaultGoalkeeperWeights;

    /// <summary>
    /// The features a weight table carries, in <c>All(population)</c> order — never in the
    /// table's enumeration order, so the editor's rows and the breakdown's keys cannot move
    /// between two renders.  A key that is not a feature of the population is skipped here;
    /// <see cref="ScoreCohort"/> would reject it, and <see cref="Sanitize"/> is what keeps
    /// a stale table from ever reaching it.
    /// </summary>
    public static IReadOnlyList<FeatureDefinition> WeightedFeatures(
        RecruitmentPopulation population,
        IReadOnlyDictionary<string, double> weights) =>
        RecruitmentFeatureSet.All(population)
            .Where(feature => weights.ContainsKey(feature.Code))
            .ToList()
            .AsReadOnly();

    /// <summary>
    /// A copy of <paramref name="weights"/> with one weight replaced.  The input is never
    /// mutated: <c>DefaultWeights</c> hands out a shared cached dictionary, and editing a
    /// slider through a cast would change the default for every later reset.
    /// A code the table does not already carry is added, so the caller decides the key set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///   <paramref name="weight"/> is negative or not finite.  Direction belongs on
    ///   <c>FeatureDefinition.LowerIsBetter</c>, and both <c>Normalize</c> and <c>Score</c>
    ///   reject a negative weight; a non-finite one would make every score NaN, which the
    ///   house contract forbids.
    /// </exception>
    public static IReadOnlyDictionary<string, double> WithWeight(
        IReadOnlyDictionary<string, double> weights,
        string code,
        double weight)
    {
        if (!double.IsFinite(weight) || weight < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(weight),
                weight,
                "A criterion weight must be finite and non-negative. Declare an unfavourable "
                + "direction via FeatureDefinition.LowerIsBetter, not by sign.");
        }

        var edited = new Dictionary<string, double>(weights, StringComparer.Ordinal)
        {
            [code] = weight
        };

        return edited;
    }

    /// <summary>
    /// True when <paramref name="weights"/> holds exactly the population's default table,
    /// key for key and value for value — which is what lets the editor disable its own
    /// reset instead of offering one that changes nothing.
    /// </summary>
    public static bool IsDefaultWeights(
        RecruitmentPopulation population,
        IReadOnlyDictionary<string, double> weights)
    {
        IReadOnlyDictionary<string, double> defaults = DefaultWeights(population);
        if (weights.Count != defaults.Count)
        {
            return false;
        }

        foreach (KeyValuePair<string, double> entry in defaults)
        {
            if (!weights.TryGetValue(entry.Key, out double weight) || weight != entry.Value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The share of the total weight one criterion carries, in [0, 1], or null when the
    /// whole table is at zero — a guarded denominator, and "no share" rather than a 0 that
    /// would read as a weight the coach had set.
    /// </summary>
    public static double? NormalizedShare(
        IReadOnlyDictionary<string, double> weights,
        string code)
    {
        if (!weights.TryGetValue(code, out double weight))
        {
            return null;
        }

        // Summed over ordinally sorted keys, like RecruitmentScoring.Normalize, so the
        // displayed share cannot differ from the scored one by a floating-point ulp.
        List<string> keys = weights.Keys.ToList();
        keys.Sort(StringComparer.Ordinal);

        double total = 0.0;
        foreach (string key in keys)
        {
            total += weights[key];
        }

        return total == 0.0 ? null : weight / total;
    }

    // ── Scoring the whole cohort, once ───────────────────────────────────────

    /// <summary>
    /// Scores the entire eligible cohort.  The module's only call into
    /// <c>RecruitmentScoring.Score</c>, and the reason the §7.6 invariance holds: it reads
    /// nothing from the criteria, so no filter can change a score.
    /// <para>
    /// It passes <c>All(population)</c> — not <c>Clustered(population)</c>, which Score
    /// rejects for the default field weights because dropping TOTAL_GOALS and SHOT_RATE
    /// would cap every score at 55.56 — and it normalizes the weight table first, because
    /// the raw field table sums to 0.90 and would otherwise cap the cohort at 90.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">
    ///   <paramref name="weights"/> carries a positive weight for a code that is not a
    ///   feature of the model's population — a table left over from the other population,
    ///   which <see cref="Sanitize"/> drops before it reaches here.
    /// </exception>
    public static IReadOnlyList<ScoreBreakdown> ScoreCohort(
        RecruitmentModel model,
        IReadOnlyDictionary<string, double> weights)
    {
        RecruitmentPopulation population = model.Cohort.Population;

        return RecruitmentScoring.Score(
            model.Cohort.Eligible,
            RecruitmentFeatureSet.All(population),
            RecruitmentScoring.Normalize(weights),
            population);
    }

    // ── The search ───────────────────────────────────────────────────────────

    /// <summary>
    /// Selects the cohort members that pass <paramref name="criteria"/> and returns their
    /// scores, best first.  It scores nothing: <paramref name="cohortScores"/> is computed
    /// once over the whole cohort by <see cref="ScoreCohort"/>, and a player's score is
    /// therefore the same whatever the other players are filtered on (§7.6).
    /// <para>
    /// Candidates are collected by walking the cohort rows in order — which is also what
    /// keeps each row's cluster and <c>Raw</c> array aligned with its score — then sorted by
    /// score descending and PlayerId ascending.  That order is total, so the result is
    /// reproducible.
    /// </para>
    /// <para>
    /// Returns an empty list — never a partial or a fabricated one — when
    /// <paramref name="topN"/> is under 1.  A cohort row that <paramref name="cohortScores"/>
    /// has no entry for is skipped, and a score for a player who is not a cohort row is
    /// ignored: neither can be checked against the criteria.
    /// </para>
    /// </summary>
    /// <param name="players">
    ///   Identity of the cohort rows, keyed by PlayerId.  The cohort carries ids only, so
    ///   the position, the age and the club that three of the five criteria read can come
    ///   from nowhere else.  A null directory, or a row missing from it, leaves those three
    ///   with nothing to compare, and the row does not match them.
    /// </param>
    /// <param name="criteria">
    ///   Put through <see cref="Sanitize"/> first when it may not match the model — a
    ///   cluster id the model has no profile for is simply never matched here, but a
    ///   threshold on a feature of the other population is rejected.
    /// </param>
    /// <exception cref="ArgumentException">
    ///   A threshold key that is not a feature of the model's population, or a threshold
    ///   that is not finite.  Both are refused rather than skipped: a criterion that
    ///   silently stops applying is the defect class <c>Score</c> already rejects for
    ///   weights, and a NaN threshold would quietly match nobody.
    /// </exception>
    public static IReadOnlyList<ScoreBreakdown> Run(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        IReadOnlyList<ScoreBreakdown> cohortScores,
        RecruitmentSearchCriteria criteria,
        int topN)
    {
        if (topN < 1)
        {
            return [];
        }

        IReadOnlyList<FeatureVector> rows = model.Cohort.Eligible;
        IReadOnlyDictionary<string, int>? thresholds =
            ResolveThresholds(criteria.MinThresholds, model.Cohort.Population);

        // Keyed by PlayerId rather than by position, so a score list in another order than
        // the cohort cannot pair one player's vector with another player's score. The
        // service deduplicates the cohort by PlayerId; were that ever to stop holding, the
        // last entry for an id wins.
        var scoreOf = new Dictionary<int, ScoreBreakdown>(cohortScores.Count);
        foreach (ScoreBreakdown score in cohortScores)
        {
            scoreOf[score.PlayerId] = score;
        }

        bool byCluster = criteria.ClusterId is not null && model.HasUsableClustering;
        string? position = Trimmed(criteria.PositionCode);
        HashSet<int>? teams = criteria.TeamIds is { Count: > 0 }
            ? new HashSet<int>(criteria.TeamIds)
            : null;

        var matches = new List<ScoreBreakdown>(rows.Count);
        for (int row = 0; row < rows.Count; row++)
        {
            FeatureVector vector = rows[row];
            if (!scoreOf.TryGetValue(vector.PlayerId, out ScoreBreakdown? score))
            {
                continue;
            }

            // Compared against the criterion's own value: 0 is a real cluster id, so a
            // test for "is it set" belongs on the nullable and never on the id.
            if (byCluster && model.ClusterOfRow[row] != criteria.ClusterId!.Value)
            {
                continue;
            }

            PlayerGlobalStatsDto? player = Lookup(players, vector.PlayerId);

            if (position is not null
                && !string.Equals(Position(player), position, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // An age the API did not give is NotApplicable: it neither passes the
            // ceiling nor is guessed at, the same rule an unknown position follows.
            if (criteria.MaxAge is { } maxAge && (player?.Age is not { } age || age > maxAge))
            {
                continue;
            }

            if (teams is not null && (player?.TeamId is not { } teamId || !teams.Contains(teamId)))
            {
                continue;
            }

            if (thresholds is not null
                && !MeetsThresholds(vector, thresholds, criteria.MinThresholds!))
            {
                continue;
            }

            matches.Add(score);
        }

        matches.Sort(static (left, right) =>
        {
            int cmp = right.Score.CompareTo(left.Score);
            return cmp != 0 ? cmp : left.PlayerId.CompareTo(right.PlayerId);
        });

        return matches.Count <= topN ? matches : matches.GetRange(0, topN);
    }

    /// <summary>
    /// The criteria the loaded model can actually honour.  Returns
    /// <paramref name="criteria"/> itself when nothing had to be dropped, so a caller that
    /// holds one instance keeps comparing equal between renders.
    /// <list type="bullet">
    ///   <item><c>ClusterId</c> goes when the model carries no usable clustering, or no
    ///         profile with that id — a population or preset switch retrains with its own
    ///         k, and cluster 5 of the previous model may simply not exist in this one.</item>
    ///   <item>A threshold on a feature of the other population goes, because the panel
    ///         rebuilds its threshold inputs from the new population's features and the
    ///         stale entry is no longer visible anywhere; left in place it would make
    ///         <see cref="Run"/> throw.</item>
    ///   <item><c>PositionCode</c> and <c>TeamIds</c> go when the loaded cohort offers no
    ///         such choice.  They are dropped against <paramref name="positionChoices"/>
    ///         and <paramref name="teamChoices"/> — the very lists the panel renders —
    ///         so the criterion a coach can see and the criterion <see cref="Run"/>
    ///         applies cannot diverge by construction.</item>
    /// </list>
    /// <para>
    /// An earlier version kept position and club on the reasoning that, being checked
    /// against the player directory, they "can only fail to match, never fail to apply".
    /// That premise was the bug: failing to match is indistinguishable from having no
    /// constraint once the control can no longer display the value.  Pick
    /// <c>Poste = Arriere gauche</c> on the field cohort, then switch to Gardiennes: the
    /// choice list rebuilds to {GB}, so neither the stale option nor "Tous les postes"
    /// carries <c>selected</c>, the browser falls back to showing the first one, and the
    /// panel reports "aucune des N joueuses eligibles ne passe les criteres retenus"
    /// while every visible control reads "no criterion".  A coach reads that as "no
    /// keeper is worth looking at".  Clubs had the same shape through
    /// <c>MultiChipFilter</c>, where a selected id absent from the options renders no
    /// chip AND leaves "Tous les clubs" inactive, making the filter unremovable except
    /// by chance.  Age is unaffected: a number is always displayable.
    /// </para>
    /// <para>
    /// Only applied when a model is loaded.  With no model the choice lists are empty
    /// because nothing is known, not because nothing matches, and wiping the criteria on
    /// a transient load would discard a coach's work.
    /// </para>
    /// </summary>
    public static RecruitmentSearchCriteria Sanitize(
        RecruitmentSearchCriteria criteria,
        RecruitmentModel? model,
        IReadOnlyList<ChipOption<string>> positionChoices,
        IReadOnlyList<ChipOption<int>> teamChoices)
    {
        int? cluster = criteria.ClusterId;
        if (cluster is { } id
            && (model is null
                || !model.HasUsableClustering
                || !model.Profiles.Any(profile => profile.ClusterId == id)))
        {
            cluster = null;
        }

        IReadOnlyDictionary<string, double>? thresholds = criteria.MinThresholds;
        if (thresholds is { Count: > 0 })
        {
            IReadOnlyDictionary<string, int> known = model is null
                ? new Dictionary<string, int>(StringComparer.Ordinal)
                : IndexOf(model.Cohort.Population);

            if (!thresholds.Keys.All(known.ContainsKey))
            {
                var kept = new Dictionary<string, double>(StringComparer.Ordinal);

                // Walked in feature-set order so the kept table never depends on the
                // enumeration order of the one it came from.
                foreach (KeyValuePair<string, int> entry in known.OrderBy(entry => entry.Value))
                {
                    if (thresholds.TryGetValue(entry.Key, out double threshold))
                    {
                        kept[entry.Key] = threshold;
                    }
                }

                thresholds = kept;
            }
        }

        string? position = criteria.PositionCode;
        IReadOnlyCollection<int>? teams = criteria.TeamIds;

        if (model is not null)
        {
            if (position is not null
                && !positionChoices.Any(option =>
                    string.Equals(option.Value, position, StringComparison.OrdinalIgnoreCase)))
            {
                position = null;
            }

            if (teams is { Count: > 0 })
            {
                // Walked in choice order, not in the criterion's order, so the kept
                // list never depends on the enumeration order of the one it came from.
                var keptTeams = teamChoices
                    .Where(option => teams.Contains(option.Value))
                    .Select(option => option.Value)
                    .ToList();

                if (keptTeams.Count != teams.Count)
                {
                    teams = keptTeams;
                }
            }
        }

        return cluster == criteria.ClusterId
            && ReferenceEquals(thresholds, criteria.MinThresholds)
            && position == criteria.PositionCode
            && ReferenceEquals(teams, criteria.TeamIds)
                ? criteria
                : criteria with
                {
                    ClusterId = cluster,
                    MinThresholds = thresholds,
                    PositionCode = position,
                    TeamIds = teams,
                };
    }

    // ── The panel ────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds everything the panel draws.  Always returns a model: the state says which of
    /// the three readings it is, so the component branches on one value instead of on a
    /// null.
    /// </summary>
    /// <param name="cohortScores">
    ///   Scores of the whole cohort, from <see cref="ScoreCohort"/>.  They are filtered
    ///   here, never recomputed, which is the §7.6 guarantee.
    /// </param>
    /// <param name="weights">
    ///   The raw weight table the scores were computed from.  Read only to show each
    ///   criterion's normalized share and to name the features whose absence the score
    ///   papered over.
    /// </param>
    /// <param name="highlightTeamId">
    ///   Team followed in the global scope.  It never reduces the cohort (§7.1); it only
    ///   marks its own players.  Narrowing the search to a club is the
    ///   <c>TeamIds</c> criterion, which is a separate, explicit choice.
    /// </param>
    /// <param name="topN">
    ///   Candidates to describe.  Under 1 reads as <see cref="SearchPanelState.NothingToScore"/>:
    ///   a panel asked for no candidate has nothing to rank into.
    /// </param>
    public static SearchPanelModel BuildPanel(
        RecruitmentModel? model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        IReadOnlyList<ScoreBreakdown>? cohortScores,
        IReadOnlyDictionary<string, double> weights,
        RecruitmentSearchCriteria criteria,
        int? highlightTeamId,
        int topN)
    {
        RecruitmentPopulation population = model?.Cohort.Population ?? RecruitmentPopulation.Field;
        NormalizationMode mode = model?.Cohort.Mode ?? NormalizationMode.Per60;
        int eligible = model?.Cohort.Eligible.Count ?? 0;
        bool clusterFilterAvailable = model is not null && model.HasUsableClustering;

        // Computed before Sanitize and reused by it, so the options the panel renders
        // and the criteria Run applies come from one source and cannot drift apart.
        IReadOnlyList<ChipOption<string>> positionChoices =
            model is null ? [] : PositionChoicesOf(model, players);
        IReadOnlyList<ChipOption<int>> teamChoices =
            model is null ? [] : TeamChoicesOf(model, players);

        RecruitmentSearchCriteria effective =
            Sanitize(criteria, model, positionChoices, teamChoices);
        IReadOnlyList<FeatureDefinition> weighted = WeightedFeatures(population, weights);

        if (model is null || eligible == 0 || cohortScores is null || cohortScores.Count == 0
            || topN < 1)
        {
            return new SearchPanelModel(
                SearchPanelState.NothingToScore,
                population,
                mode,
                eligible,
                0,
                clusterFilterAvailable,
                effective,
                [],
                [],
                [],
                [],
                weighted,
                ThresholdFeaturesOf(weighted),
                model?.Cohort.TimeCoverage,
                RecruitmentFeatureSet.All(population).Count);
        }

        // Asked for the whole matching set, so MatchCount reports what was found and the
        // top-N cut below is the only truncation. Run cannot return more than the cohort.
        IReadOnlyList<ScoreBreakdown> matches =
            Run(model, players, cohortScores, effective, eligible);

        IReadOnlyDictionary<string, double> normalized = RecruitmentScoring.Normalize(weights);
        IReadOnlyDictionary<string, int> columnOf = IndexOf(population);
        var rows = new List<SearchCandidateRow>(Math.Min(matches.Count, topN));
        for (int index = 0; index < matches.Count && index < topN; index++)
        {
            rows.Add(Describe(
                matches[index],
                index + 1,
                model,
                players,
                weighted,
                normalized,
                columnOf,
                mode,
                highlightTeamId));
        }

        return new SearchPanelModel(
            matches.Count == 0 ? SearchPanelState.NoMatch : SearchPanelState.Ready,
            population,
            mode,
            eligible,
            matches.Count,
            clusterFilterAvailable,
            effective,
            rows.AsReadOnly(),
            positionChoices,
            teamChoices,
            ClusterChoicesOf(model, clusterFilterAvailable),
            weighted,
            ThresholdFeaturesOf(weighted),
            model.Cohort.TimeCoverage,
            RecruitmentFeatureSet.All(population).Count);
    }

    // -- Active criteria, as a removable chip row ------------------------------
    //
    // The 19 controls moved into the house filter drawer, which hides them. NN/g's
    // hamburger study measured what that costs: hidden navigation is used 27 % of the
    // time against 48-50 % when visible, and users are at least 39 % slower. The chip
    // row is what pays for it -- Carbon mandates a count indicator on the closed state,
    // and Baymard found that an applied-filter overview must carry filter NAMES, never
    // a bare count, with 28 % of sites showing no overview at all.
    //
    // Worth noting: across the shipping scouting products surveyed, none offers
    // removable active-filter chips. Wyscout comes closest with a "CURRENT FILTERS"
    // list of rows; Transfermarkt just tints active inputs green.
    //
    // Pure functions on the panel model, so the row and its removals are unit-testable
    // without a DOM, and so the chips cannot disagree with the criteria Run applies:
    // both read EffectiveCriteria, which Sanitize has already pruned.

    public enum SearchCriterionKind { Position, MaxAge, Cluster, Team, Threshold }

    /// <summary>
    /// One active criterion, named for display and carrying what <see cref="Remove"/>
    /// needs to take it off. <c>FeatureCode</c> is set for a threshold and <c>TeamId</c>
    /// for a club; both are null for the single-valued kinds.
    /// </summary>
    public sealed record ActiveCriterion(
        SearchCriterionKind Kind,
        string Label,
        string? FeatureCode = null,
        int? TeamId = null);

    /// <summary>
    /// The criteria currently narrowing the ranking, in a fixed order so the row never
    /// reshuffles between renders. Reads the panel's EffectiveCriteria, so a criterion the
    /// cohort can no longer honour is already gone and cannot appear as a chip the coach
    /// is unable to act on.
    /// </summary>
    public static IReadOnlyList<ActiveCriterion> ActiveCriteria(SearchPanelModel panel)
    {
        RecruitmentSearchCriteria c = panel.EffectiveCriteria;
        var chips = new List<ActiveCriterion>();

        if (c.PositionCode is { } position)
        {
            chips.Add(new ActiveCriterion(
                SearchCriterionKind.Position,
                $"Poste : {LabelOf(panel.PositionChoices, position)}"));
        }

        if (c.MaxAge is { } age)
        {
            chips.Add(new ActiveCriterion(SearchCriterionKind.MaxAge, $"Age maximum : {age} ans"));
        }

        if (c.ClusterId is { } cluster)
        {
            chips.Add(new ActiveCriterion(
                SearchCriterionKind.Cluster,
                $"Profil : {LabelOf(panel.ClusterChoices, cluster)}"));
        }

        if (c.TeamIds is { Count: > 0 } teams)
        {
            // Walked in choice order rather than in the criterion's order, so the row does
            // not depend on the enumeration order of the selection it came from.
            foreach (ChipOption<int> option in panel.TeamChoices)
            {
                if (teams.Contains(option.Value))
                {
                    chips.Add(new ActiveCriterion(
                        SearchCriterionKind.Team, $"Club : {option.Label}", TeamId: option.Value));
                }
            }
        }

        if (c.MinThresholds is { Count: > 0 } thresholds)
        {
            // Feature-set order, for the same reason.
            foreach (FeatureDefinition feature in panel.ThresholdFeatures)
            {
                if (!thresholds.TryGetValue(feature.Code, out double value))
                {
                    continue;
                }

                string unit = feature.IsRate ? "%" : UnitOf(panel.Mode);
                chips.Add(new ActiveCriterion(
                    SearchCriterionKind.Threshold,
                    $"{feature.Label} >= {value.ToString("0.#", CultureInfo.InvariantCulture)} {unit}",
                    FeatureCode: feature.Code));
            }
        }

        return chips;
    }

    /// <summary>
    /// The criteria with one chip taken off. Returns <paramref name="criteria"/> itself
    /// when nothing changed, so a caller holding one instance keeps comparing equal
    /// between renders.
    /// </summary>
    public static RecruitmentSearchCriteria Remove(
        RecruitmentSearchCriteria criteria,
        ActiveCriterion criterion)
    {
        switch (criterion.Kind)
        {
            case SearchCriterionKind.Position:
                return criteria.PositionCode is null ? criteria : criteria with { PositionCode = null };

            case SearchCriterionKind.MaxAge:
                return criteria.MaxAge is null ? criteria : criteria with { MaxAge = null };

            case SearchCriterionKind.Cluster:
                return criteria.ClusterId is null ? criteria : criteria with { ClusterId = null };

            case SearchCriterionKind.Team:
                if (criterion.TeamId is not { } teamId || criteria.TeamIds is not { Count: > 0 } teams)
                {
                    return criteria;
                }

                var keptTeams = teams.Where(id => id != teamId).ToList();
                return keptTeams.Count == teams.Count ? criteria : criteria with { TeamIds = keptTeams };

            case SearchCriterionKind.Threshold:
                if (criterion.FeatureCode is not { } code
                    || criteria.MinThresholds is not { Count: > 0 } current
                    || !current.ContainsKey(code))
                {
                    return criteria;
                }

                var keptThresholds = new Dictionary<string, double>(current, StringComparer.Ordinal);
                keptThresholds.Remove(code);
                return criteria with { MinThresholds = keptThresholds };

            default:
                // A kind added later must get its own branch. Silently returning the
                // criteria unchanged would render a chip whose cross does nothing.
                throw new ArgumentOutOfRangeException(
                    nameof(criterion),
                    criterion.Kind,
                    "No removal defined for this criterion kind.");
        }
    }

    /// <summary>
    /// Every criterion off at once, keeping the weight table: "Tout effacer" clears what
    /// narrows the cohort, not how the remaining players are ranked. Carbon requires a
    /// clear-all that works without reopening the panel the filters live in.
    /// </summary>
    public static RecruitmentSearchCriteria ClearCriteria(RecruitmentSearchCriteria criteria) =>
        criteria with
        {
            PositionCode = null,
            MaxAge = null,
            ClusterId = null,
            TeamIds = null,
            MinThresholds = null,
        };

    private static string LabelOf(IReadOnlyList<ChipOption<string>> options, string value) =>
        options.FirstOrDefault(o =>
            string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase))?.Label ?? value;

    private static string LabelOf(IReadOnlyList<ChipOption<int>> options, int value) =>
        options.FirstOrDefault(o => o.Value == value)?.Label
        ?? value.ToString(CultureInfo.InvariantCulture);

    // ── Formatting ───────────────────────────────────────────────────────────

    /// <summary>
    /// A compatibility score as shown, on the [0, 100] scale <c>Score</c> produces for a
    /// weight table that sums to 1.  It reports how closely a player matches the criteria
    /// the coach weighted, and the panel labels it as exactly that.
    /// </summary>
    public static string ScoreText(double score) => score.ToString("0.#");

    /// <summary>One criterion's contribution to a score, on the same [0, 100] scale.</summary>
    public static string ContributionText(double contribution) => contribution.ToString("0.#");

    /// <summary>
    /// A weight as a share of the table's total, or "n/a" when every weight is at zero and
    /// there is no share to report.
    /// </summary>
    public static string ShareText(double? share) => RecruitmentCohortFormat.Coverage(share);

    /// <summary>The unit a count feature is expressed in, which is the cohort's own mode.</summary>
    public static string UnitOf(NormalizationMode mode) =>
        mode == NormalizationMode.Per60 ? "/60" : "/match";

    // ── Internals ────────────────────────────────────────────────────────────

    /// <summary>Feature code → <c>FeatureVector.Raw</c> column index, for one population.</summary>
    private static IReadOnlyDictionary<string, int> IndexOf(RecruitmentPopulation population)
    {
        IReadOnlyList<FeatureDefinition> features = RecruitmentFeatureSet.All(population);
        var index = new Dictionary<string, int>(features.Count, StringComparer.Ordinal);
        for (int column = 0; column < features.Count; column++)
        {
            index[features[column].Code] = column;
        }

        return index;
    }

    /// <summary>
    /// The <c>Raw</c> column of each thresholded feature, or null when there is no
    /// threshold to check.
    /// </summary>
    private static IReadOnlyDictionary<string, int>? ResolveThresholds(
        IReadOnlyDictionary<string, double>? thresholds,
        RecruitmentPopulation population)
    {
        if (thresholds is null || thresholds.Count == 0)
        {
            return null;
        }

        IReadOnlyDictionary<string, int> known = IndexOf(population);
        var resolved = new Dictionary<string, int>(thresholds.Count, StringComparer.Ordinal);

        foreach (KeyValuePair<string, double> entry in thresholds)
        {
            if (!known.TryGetValue(entry.Key, out int column))
            {
                throw new ArgumentException(
                    $"Unknown threshold feature code '{entry.Key}' for population {population}. "
                    + "Must be a code defined in RecruitmentFeatureSet for that population; "
                    + "put the criteria through Sanitize after a population switch.",
                    nameof(thresholds));
            }

            if (!double.IsFinite(entry.Value))
            {
                throw new ArgumentException(
                    $"Threshold for feature '{entry.Key}' is {entry.Value}, which is not a "
                    + "finite value and would match nobody without saying so.",
                    nameof(thresholds));
            }

            resolved[entry.Key] = column;
        }

        return resolved;
    }

    /// <summary>
    /// True when the player clears every threshold.  Thresholds are compared on the
    /// feature's own scale — a rate is 0-100, because <c>NormalizeRate</c> passes the API's
    /// 0-100 value through — and a value she has none of fails: an unverifiable threshold is
    /// not a satisfied one, and the house contract forbids reading the missing value as 0.
    /// </summary>
    private static bool MeetsThresholds(
        FeatureVector vector,
        IReadOnlyDictionary<string, int> columnOf,
        IReadOnlyDictionary<string, double> thresholds)
    {
        // Every threshold must hold, so the order they are checked in cannot change the
        // verdict.
        foreach (KeyValuePair<string, double> entry in thresholds)
        {
            int column = columnOf[entry.Key];

            // RecruitmentModelService builds Raw at the population's full width, so a
            // narrower array belongs to a model assembled elsewhere. It reads as "no
            // value", which fails the threshold rather than throwing at a UI.
            double? raw = column < vector.Raw.Length ? vector.Raw[column] : null;
            if (raw is null || raw.Value < entry.Value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The features a minimum threshold is offered on: the weighted features whose higher
    /// value is the better one.  A minimum on an unfavourable feature — "at least this many
    /// turnovers" — would select the worst players, so the panel does not offer one, while
    /// <see cref="Run"/> still applies any threshold it is handed.
    /// </summary>
    private static IReadOnlyList<FeatureDefinition> ThresholdFeaturesOf(
        IReadOnlyList<FeatureDefinition> weighted) =>
        weighted.Where(feature => !feature.LowerIsBetter).ToList().AsReadOnly();

    private static SearchCandidateRow Describe(
        ScoreBreakdown score,
        int rank,
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        IReadOnlyList<FeatureDefinition> weighted,
        IReadOnlyDictionary<string, double> normalizedWeights,
        IReadOnlyDictionary<string, int> columnOf,
        NormalizationMode mode,
        int? highlightTeamId)
    {
        int row = RowOf(model.Cohort.Eligible, score.PlayerId);
        double?[] raw = row < 0 ? [] : model.Cohort.Eligible[row].Raw;
        int imputed = row < 0 ? 0 : model.Cohort.Eligible[row].ImputedCount;

        var contributions = new List<SearchContribution>(weighted.Count);
        var missing = new List<string>();
        int covered = 0;
        int weightCarrying = 0;

        foreach (FeatureDefinition feature in weighted)
        {
            int column = columnOf[feature.Code];
            double? value = column < raw.Length ? raw[column] : null;

            // Score gives every weighted feature a Contributions entry, including one whose
            // weight is exactly 0, so this is read by key with no ContainsKey check — the
            // case of a coach who zeroed every slider included.
            double contribution = score.Contributions[feature.Code];
            double weight = normalizedWeights.TryGetValue(feature.Code, out double share)
                ? share
                : 0.0;

            contributions.Add(new SearchContribution(
                feature.Code,
                feature.Label,
                weight,
                contribution,
                value,
                RawTextOf(value, feature, mode)));

            // Coverage and the missing list cover the features that actually build the
            // score: a feature at weight 0 changes nothing by being absent, so counting it
            // would overstate what is missing.
            if (weight > 0.0)
            {
                weightCarrying++;
                if (value is null)
                {
                    missing.Add(feature.Label);
                }
                else
                {
                    covered++;
                }
            }
        }

        contributions.Sort(static (left, right) =>
        {
            int cmp = right.Contribution.CompareTo(left.Contribution);
            return cmp != 0 ? cmp : string.CompareOrdinal(left.FeatureCode, right.FeatureCode);
        });

        return new SearchCandidateRow(
            rank,
            DescribePlayer(score.PlayerId, players, highlightTeamId),
            score.Score,
            row < 0 ? null : ProfileOfRow(model, row),
            contributions.AsReadOnly(),
            missing.AsReadOnly(),
            weightCarrying == 0 ? null : (double)covered / weightCarrying,
            imputed);
    }

    /// <summary>
    /// A raw feature value as shown.  A rate carries "%", on the 0-100 scale the API
    /// delivers; every other feature of the two default weight tables is a count normalized
    /// by the cohort's mode, so it carries that mode's unit.  This does not hold for the
    /// whole feature set — ASSIST_TURNOVER_RATIO is mode-independent and is not a rate —
    /// which is why nothing outside the weighted features is formatted here.
    /// </summary>
    private static string RawTextOf(double? value, FeatureDefinition feature, NormalizationMode mode)
    {
        if (value is null)
        {
            return RecruitmentCohortFormat.NotApplicable;
        }

        return feature.IsRate
            ? $"{value.Value:0.#} %"
            : $"{value.Value:0.##} {UnitOf(mode)}";
    }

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
    /// Name of the profile a cohort row belongs to, or null when the row is attached to
    /// none.  Tested against <c>RecruitmentModelService.NoCluster</c>, because 0 is a real
    /// cluster id.
    /// </summary>
    private static string? ProfileOfRow(RecruitmentModel model, int row)
    {
        if (!model.HasUsableClustering)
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

    private static PlayerGlobalStatsDto? Lookup(
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        int playerId) =>
        players is not null && players.TryGetValue(playerId, out PlayerGlobalStatsDto? player)
            ? player
            : null;

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Trimmed position code, or null when the API did not give one.</summary>
    private static string? Position(PlayerGlobalStatsDto? player) => Trimmed(player?.PositionCode);

    /// <summary>
    /// A listed candidate.  A row absent from the directory, or one the API returned without
    /// a name, is shown by id rather than as a blank line — the cohort is keyed on ids and
    /// the staff can still look the player up.  Same rule as
    /// <c>RecruitmentSimilarity.Describe</c>.
    /// </summary>
    private static SearchPlayer DescribePlayer(
        int playerId,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players,
        int? highlightTeamId)
    {
        PlayerGlobalStatsDto? player = Lookup(players, playerId);

        string name = string.IsNullOrWhiteSpace(player?.FullName)
            ? $"Joueuse #{playerId}"
            : player!.FullName;

        return new SearchPlayer(
            playerId,
            name,
            player?.TeamName,
            player?.PositionName,
            player?.Age,
            highlightTeamId is { } team && player?.TeamId == team);
    }

    /// <summary>
    /// The positions the cohort actually holds, labelled with the API's own position name
    /// and ordered by that label, ties broken by code so the order is total.
    /// </summary>
    private static IReadOnlyList<ChipOption<string>> PositionChoicesOf(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players)
    {
        var labelOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (FeatureVector vector in model.Cohort.Eligible)
        {
            PlayerGlobalStatsDto? player = Lookup(players, vector.PlayerId);
            string? code = Position(player);
            if (code is null)
            {
                continue;
            }

            if (!labelOf.ContainsKey(code))
            {
                labelOf[code] = string.IsNullOrWhiteSpace(player?.PositionName)
                    ? code
                    : player!.PositionName!;
            }
        }

        return labelOf
            .OrderBy(entry => entry.Value, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new ChipOption<string>(entry.Key, entry.Value))
            .ToList()
            .AsReadOnly();
    }

    /// <summary>
    /// The clubs the cohort actually holds.  A club the API named is labelled with that
    /// name; one it did not is labelled by id, so it stays selectable instead of vanishing.
    /// </summary>
    private static IReadOnlyList<ChipOption<int>> TeamChoicesOf(
        RecruitmentModel model,
        IReadOnlyDictionary<int, PlayerGlobalStatsDto>? players)
    {
        var labelOf = new Dictionary<int, string>();

        foreach (FeatureVector vector in model.Cohort.Eligible)
        {
            PlayerGlobalStatsDto? player = Lookup(players, vector.PlayerId);
            if (player?.TeamId is not { } teamId || labelOf.ContainsKey(teamId))
            {
                continue;
            }

            labelOf[teamId] = string.IsNullOrWhiteSpace(player.TeamName)
                ? $"Club #{teamId}"
                : player.TeamName!;
        }

        return labelOf
            .OrderBy(entry => entry.Value, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Key)
            .Select(entry => new ChipOption<int>(entry.Key, entry.Value))
            .ToList()
            .AsReadOnly();
    }

    /// <summary>
    /// The profiles a cluster criterion can name, in the canonical order the model carries
    /// them, or none when the model has no clustering this view could apply.
    /// </summary>
    private static IReadOnlyList<ChipOption<int>> ClusterChoicesOf(
        RecruitmentModel model,
        bool clusterFilterAvailable) =>
        clusterFilterAvailable
            ? model.Profiles
                .Select(profile => new ChipOption<int>(profile.ClusterId, profile.Name))
                .ToList()
                .AsReadOnly()
            : [];
}
