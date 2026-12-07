using HandWStat.Models.Recruitment;

namespace HandWStat.Services.Recruitment;

// ──────────────────────────────────────────────────────────────────────────────
// ClusterLabeler — Task 7: profile labelling and canonical cluster ordering
//
// Design decisions:
//  - Absent feature code in axis: skip it, average over those present.
//    If no features present for an axis → axis score = 0.0 (neutral).
//  - Equal absolute value tie-break for dominant axis: the axis that appears
//    first in the axis definition array wins (deterministic, stable).
//  - GK_EXPOSURE is neutral: never chosen as the primary name when another
//    axis also exceeds the threshold.  May appear as a secondary qualifier.
//  - Secondary qualifier has its first character lowercased before concatenation.
//  - CanonicalOrder tie-breaks: (1) descending key score, (2) descending size,
//    (3) ascending original index — making the order total and reproducible.
// ──────────────────────────────────────────────────────────────────────────────

public static class ClusterLabeler
{
    // ── Constants ────────────────────────────────────────────────────────────

    public const double DominanceThreshold = 0.5;

    // ── Axis definitions ──────────────────────────────────────────────────────

    private static readonly (string Name, (string Code, bool Inverted)[])[] FieldAxes =
    [
        ("OFFENSIVE_VOLUME",
            [("GOALS_IN_PLAY", false), ("GOALS_7M", false)]),
        ("CREATION",
            [("ASSISTS", false), ("ASSIST_TURNOVER_RATIO", false)]),
        ("SHOT_EFFICIENCY",
            [("OPEN_PLAY_RATE", false), ("PENALTY_RATE", false)]),
        ("BALL_SECURITY",
            [("TURNOVERS", true), ("MISSED_SHOTS", true), ("MISSED_7M", true)]),
        ("DEFENSIVE_VOLUME",
            [("INTERCEPTIONS", false), ("BLOCKS", false), ("NEUTRALISATIONS", false), ("FOULS_PROVOKED", false)]),
        ("DISCIPLINE",
            [("SANCTIONS_CONCEDED", true), ("PENALTIES_CONCEDED", true)]),
    ];

    private static readonly (string Name, (string Code, bool Inverted)[])[] GkAxes =
    [
        ("GK_SHOT_STOPPING",
            [("GK_SAVES", false), ("GK_SAVE_RATE", false)]),
        ("GK_PENALTY_SPECIALTY",
            [("GK_PENALTY_SAVES", false), ("GK_PENALTY_SAVE_RATE", false)]),
        ("GK_EXPOSURE",
            [("GK_SHOTS_FACED", false)]),
        ("GK_TIGHTNESS",
            [("GK_GOALS_CONCEDED", true), ("GK_PENALTY_GOALS_CONCEDED", true)]),
        ("GK_RELAUNCH",
            [("GK_RELAUNCH_ASSISTS", false), ("GK_BALL_LOSSES", true)]),
    ];

    // ── Cached axis-name lists and definition-order lookups ──────────────────
    // These are computed once and reused; Label and AxisNames are called once
    // per cluster per render cycle, so the per-call Dictionary allocations add
    // up and the static shape is consistent with the rest of the table-driven design.

    private static readonly IReadOnlyList<string> _fieldAxisNames =
        Array.AsReadOnly(FieldAxes.Select(a => a.Name).ToArray());

    private static readonly IReadOnlyList<string> _gkAxisNames =
        Array.AsReadOnly(GkAxes.Select(a => a.Name).ToArray());

    // Index of each axis in its population's definition array; used as the
    // tie-break key when two axes share the same |score|.
    private static readonly Dictionary<string, int> _fieldDefOrder =
        FieldAxes.Select((a, i) => (a.Name, i)).ToDictionary(x => x.Name, x => x.i);

    private static readonly Dictionary<string, int> _gkDefOrder =
        GkAxes.Select((a, i) => (a.Name, i)).ToDictionary(x => x.Name, x => x.i);

    // ── Name lookup table: (axis, positive) → French label ──────────────────

    private static readonly Dictionary<(string Axis, bool Positive), string> NameTable =
        new(22)
        {
            { ("OFFENSIVE_VOLUME",    true),  "Scoreuse"              },
            { ("OFFENSIVE_VOLUME",    false), "Faible volume offensif" },
            { ("CREATION",            true),  "Créatrice"             },
            { ("CREATION",            false), "Peu créatrice"         },
            { ("SHOT_EFFICIENCY",     true),  "Finisseuse efficace"   },
            { ("SHOT_EFFICIENCY",     false), "Finition fragile"      },
            { ("BALL_SECURITY",       true),  "Joueuse sûre"          },
            { ("BALL_SECURITY",       false), "Joueuse déchet"        },
            { ("DEFENSIVE_VOLUME",    true),  "Spécialiste défense"   },
            { ("DEFENSIVE_VOLUME",    false), "Apport défensif limité"},
            { ("DISCIPLINE",          true),  "Joueuse disciplinée"   },
            { ("DISCIPLINE",          false), "Joueuse sanctionnée"   },
            { ("GK_SHOT_STOPPING",    true),  "Mur"                   },
            { ("GK_SHOT_STOPPING",    false), "Gardienne en difficulté"},
            { ("GK_PENALTY_SPECIALTY",true),  "Spécialiste 7m"        },
            { ("GK_PENALTY_SPECIALTY",false), "Vulnérable sur 7m"     },
            { ("GK_TIGHTNESS",        true),  "Gardienne étanche"     },
            { ("GK_TIGHTNESS",        false), "Gardienne perméable"   },
            { ("GK_RELAUNCH",         true),  "Relanceuse"            },
            { ("GK_RELAUNCH",         false), "Relance limitée"       },
            { ("GK_EXPOSURE",         true),  "Gardienne très sollicitée"},
            { ("GK_EXPOSURE",         false), "Gardienne peu sollicitée" },
        };

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the axis names for the population, in definition order.
    /// Field: 6 axes.  Goalkeeper: 5 axes (including GK_EXPOSURE).
    /// </summary>
    public static IReadOnlyList<string> AxisNames(RecruitmentPopulation population) =>
        population == RecruitmentPopulation.Field ? _fieldAxisNames : _gkAxisNames;

    /// <summary>
    /// Computes axis scores from a centroid z-score vector.
    /// Each axis score is the mean of its features' z-scores, with inverted features
    /// contributing with negated sign.  Feature codes absent from featureCodes are
    /// skipped, and the axis is averaged over those present.
    /// <para>
    /// An axis with NO present feature throws <see cref="ArgumentException"/> naming
    /// the population.  It used to be emitted as 0.0, which made this the only
    /// code-to-index resolution in the feature that failed silently — StandardScaler,
    /// RecruitmentScoring and RecruitmentSearch all throw on a code that belongs to
    /// another population.  The failure it allowed: pass field codes with
    /// <see cref="RecruitmentPopulation.Goalkeeper"/> and every axis scores 0.0, so
    /// every centroid plots exactly on the line labelled "moyenne de la cohorte",
    /// every profile is named "Profil médian" and every card's bar sits at zero — a
    /// complete, plausible-looking screen with no exception anywhere.  Nothing
    /// downstream could catch it: ComputeAxes always emits all of its own
    /// population's axis keys, so RecruitmentProfilesView.IsPlottable's ContainsKey
    /// check is vacuous.  Emitting 0.0 was also the house contract's prohibited move,
    /// since the axis was not measured at zero but not measured at all.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">
    /// An axis of <paramref name="population"/> has none of its feature codes in
    /// <paramref name="featureCodes"/>.
    /// </exception>
    public static IReadOnlyDictionary<string, double> ComputeAxes(
        double[] centroidZ, IReadOnlyList<string> featureCodes, RecruitmentPopulation population)
    {
        // O(1) lookup by code
        var codeIndex = BuildIndex(featureCodes);
        var defs = population == RecruitmentPopulation.Field ? FieldAxes : GkAxes;
        var result = new Dictionary<string, double>(defs.Length);

        foreach (var (axisName, features) in defs)
        {
            double sum = 0.0;
            int count = 0;
            foreach (var (code, inverted) in features)
            {
                if (!codeIndex.TryGetValue(code, out int idx)) continue;
                sum += inverted ? -centroidZ[idx] : centroidZ[idx];
                count++;
            }
            if (count == 0)
                throw new ArgumentException(
                    $"Axis '{axisName}' of population {population} has none of its " +
                    $"feature codes in the supplied list. Pass the feature codes of " +
                    $"{population}, typically model.Scaled.FeatureCodes of a model " +
                    $"trained on that population.",
                    nameof(featureCodes));

            result[axisName] = sum / count;
        }

        return result;
    }

    /// <summary>
    /// Returns the French profile name for a centroid given its axis scores.
    /// Rules:
    ///  - If all axis |scores| are below DominanceThreshold → "Profil médian".
    ///  - GK_EXPOSURE is only eligible as the dominant axis when no other axis
    ///    exceeds the threshold.
    ///  - Dominant = axis with greatest |score| (definition-order tie-break).
    ///  - If a second axis also exceeds the threshold, its name is appended
    ///    lowercase after " · ".
    /// </summary>
    public static string Label(IReadOnlyDictionary<string, double> axes, RecruitmentPopulation population)
    {
        var defOrder = population == RecruitmentPopulation.Field ? _fieldDefOrder : _gkDefOrder;

        // Collect axes above threshold, sorted by |score| desc then by definition order
        var above = axes
            .Where(kv => Math.Abs(kv.Value) >= DominanceThreshold)
            .OrderByDescending(kv => Math.Abs(kv.Value))
            .ThenBy(kv => defOrder.TryGetValue(kv.Key, out int o) ? o : int.MaxValue)
            .ToList();

        if (above.Count == 0) return "Profil médian";

        // GK_EXPOSURE is a pure volume axis: a keeper who faces many shots is not thereby
        // good or bad.  It therefore cannot be the dominant axis while a real quality axis
        // also qualifies — that would let volume masquerade as quality.
        // However, as a secondary qualifier it is *conditioning* a quality claim made by the
        // dominant axis ("Mur · gardienne très sollicitée" means high save rate under heavy
        // fire), which is materially useful context, not a misleading quality judgement.
        // So GK_EXPOSURE is excluded from the dominant slot only when another axis is above
        // threshold, but remains eligible as a secondary qualifier.
        var nonExposure = above.Where(kv => kv.Key != "GK_EXPOSURE").ToList();
        var dominant = nonExposure.Count > 0 ? nonExposure[0] : above[0];

        string primaryName = NameTable[(dominant.Key, dominant.Value > 0)];

        // Find the highest-|score| secondary axis (above threshold, different from dominant)
        var secondary = above.FirstOrDefault(kv => kv.Key != dominant.Key);
        if (secondary.Key is not null)
        {
            string qualifierFull = NameTable[(secondary.Key, secondary.Value > 0)];
            string qualifier = char.ToLowerInvariant(qualifierFull[0]) + qualifierFull[1..];
            return $"{primaryName} · {qualifier}";
        }

        return primaryName;
    }

    /// <summary>
    /// Returns the permutation of cluster indices in canonical order.
    /// Field:      descending sum of z-scores for GOALS_IN_PLAY, GOALS_7M, ASSISTS, OPEN_PLAY_RATE.
    /// Goalkeeper: descending z-score of GK_SAVE_RATE.
    /// Tie-break 1: descending size.
    /// Tie-break 2: ascending original cluster index (makes order total and reproducible).
    /// </summary>
    public static int[] CanonicalOrder(
        double[][] centroidsZ, int[] sizes,
        IReadOnlyList<string> featureCodes, RecruitmentPopulation population)
    {
        int n = centroidsZ.Length;
        var codeIndex = BuildIndex(featureCodes);

        if (population == RecruitmentPopulation.Field)
        {
            string[] keyCodes = ["GOALS_IN_PLAY", "GOALS_7M", "ASSISTS", "OPEN_PLAY_RATE"];
            int[] keyIndices = keyCodes
                .Where(codeIndex.ContainsKey)
                .Select(c => codeIndex[c])
                .ToArray();

            return Enumerable.Range(0, n)
                .OrderByDescending(i => keyIndices.Sum(idx => centroidsZ[i][idx]))
                .ThenByDescending(i => sizes[i])
                .ThenBy(i => i)
                .ToArray();
        }
        else
        {
            bool hasSaveRate = codeIndex.TryGetValue("GK_SAVE_RATE", out int srIdx);

            return Enumerable.Range(0, n)
                .OrderByDescending(i => hasSaveRate ? centroidsZ[i][srIdx] : 0.0)
                .ThenByDescending(i => sizes[i])
                .ThenBy(i => i)
                .ToArray();
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static Dictionary<string, int> BuildIndex(IReadOnlyList<string> featureCodes)
    {
        var dict = new Dictionary<string, int>(featureCodes.Count);
        for (int i = 0; i < featureCodes.Count; i++)
            dict[featureCodes[i]] = i;
        return dict;
    }
}
