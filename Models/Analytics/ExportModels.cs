using HandWStat.Models.Contracts;
using HandWStat.Services;
using HandWStat.Services.Api;

namespace HandWStat.Models.Analytics;

// ── Target types ──────────────────────────────────────────────────────────────

/// <summary>
/// Human-facing target selection for export.
/// Maps internally to API ExportScope values.
/// </summary>
public enum ExportTargetType
{
    FullScope,
    Team,
    Players,
    Goalkeepers,
    Matches,
}

/// <summary>
/// Maps a UI target to the API Scope string.
/// </summary>
public static class ExportTargetMapper
{
    public static string ToApiScope(ExportTargetType target, int playerCount) => target switch
    {
        ExportTargetType.FullScope => "SEASON",
        ExportTargetType.Team => "TEAM",
        ExportTargetType.Players => playerCount == 1 ? "PLAYER" : "MULTIPLE_PLAYERS",
        ExportTargetType.Goalkeepers => "GOALKEEPERS",
        ExportTargetType.Matches => "MATCH",
        _ => "SEASON",
    };
}

// ── Preset ────────────────────────────────────────────────────────────────────

public enum ExportPreset
{
    FullAnalysis,
    Staff,
    Players,
    Matches,
    Spatial,
    Custom,
}

// ── Section catalog ───────────────────────────────────────────────────────────

public sealed record ExportSectionItem(
    string ApiKey,
    string Label,
    string Description,
    bool DefaultEnabled,
    bool IsAdvanced,
    bool DependsOnShots = false);

public static class ExportSectionCatalog
{
    public static readonly IReadOnlyList<ExportSectionItem> All =
    [
        new("SEASON_PLAYER_RESULTS", "Bilan final des joueuses",  "Totaux de saison, classements et leaders dans un seul fichier", true, false),
        new("SEASON_SUMMARY",    "Synthèse du périmètre",      "Totaux agrégés sur le périmètre analysé",                  true,  false),
        new("TEAMS",             "Équipes",                     "Statistiques par équipe",                                  true,  false),
        new("PLAYERS",           "Joueuses",                    "Statistiques globales par joueuse",                        true,  false),
        new("PLAYERS_PER_MATCH", "Performances par match",      "Statistiques de chaque joueuse match par match",           true,  false),
        new("GOALKEEPERS",       "Gardiennes",                  "Métriques spécifiques aux gardiennes",                     true,  false),
        new("MATCHES",           "Matchs",                      "Liste et résultats des matchs",                            true,  false),
        new("SHOTS",             "Tirs",                        "Logs de tirs avec zones et résultats",                     true,  false),
        new("DEFENSE",           "Défense",                     "Statistiques défensives",                                  true,  false),
        new("METRIC_DICTIONARY", "Dictionnaire des métriques",  "Définition de toutes les métriques du classeur",           true,  false),
        new("DATA_QUALITY",      "Qualité des données",         "Complétude et fiabilité des données par match",            true,  false),
        new("EVENTS",            "Événements bruts",            "Log détaillé de chaque événement. Augmente la taille.",    false, true),
    ];

    public static readonly IReadOnlyDictionary<string, ExportSectionItem> ByKey =
        All.ToDictionary(s => s.ApiKey, StringComparer.OrdinalIgnoreCase);

    // Preset section sets (excluding advanced EVENTS unless explicitly enabled)
    public static IReadOnlySet<string> ForPreset(ExportPreset preset) => preset switch
    {
        ExportPreset.FullAnalysis => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SEASON_SUMMARY", "SEASON_PLAYER_RESULTS", "TEAMS", "PLAYERS", "PLAYERS_PER_MATCH",
            "GOALKEEPERS", "MATCHES", "SHOTS", "DEFENSE", "METRIC_DICTIONARY", "DATA_QUALITY",
        },
        ExportPreset.Staff => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SEASON_SUMMARY", "SEASON_PLAYER_RESULTS", "TEAMS", "PLAYERS", "MATCHES", "DATA_QUALITY",
        },
        ExportPreset.Players => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SEASON_PLAYER_RESULTS", "PLAYERS", "PLAYERS_PER_MATCH", "GOALKEEPERS", "DATA_QUALITY",
        },
        ExportPreset.Matches => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MATCHES", "PLAYERS_PER_MATCH", "SHOTS",
        },
        ExportPreset.Spatial => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SHOTS",
        },
        ExportPreset.Custom => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SEASON_SUMMARY", "SEASON_PLAYER_RESULTS", "TEAMS", "PLAYERS", "PLAYERS_PER_MATCH",
            "GOALKEEPERS", "MATCHES", "SHOTS", "DEFENSE", "METRIC_DICTIONARY", "DATA_QUALITY",
        },
    };
}

// ── Export scope state ────────────────────────────────────────────────────────

/// <summary>
/// Represents the combined export scope derived from the global analysis scope
/// plus any export-specific refinements. This is the single source of truth
/// for the export workspace — no parallel scope copy is maintained.
/// </summary>
public sealed class ExportScopeState
{
    // ── From global scope (list fields) ───────────────────────────────────
    public List<int> CompetitionIds { get; set; } = [];
    public List<string> CompetitionNames { get; set; } = [];
    public List<int> TeamIds { get; set; } = [];
    public List<string> TeamNames { get; set; } = [];
    public List<int> PositionIds { get; set; } = [];
    public List<string> Seasons { get; set; } = [];
    public List<string> Days { get; set; } = [];
    public List<string> Months { get; set; } = [];

    // ── Export-specific refinements ─────────────────────────────────────────

    public DateTime? DateFrom { get; set; }
    public DateTime? DateTo { get; set; }

    /// <summary>
    /// Lazily loaded player list scoped to the current competition/team/season.
    /// </summary>
    public IReadOnlyList<PlayerListItemDto> AvailablePlayers { get; set; } = [];

    /// <summary>
    /// Lazily loaded match list scoped to the current competition/team/season.
    /// </summary>
    public IReadOnlyList<MatchListItemDto> AvailableMatches { get; set; } = [];

    /// <summary>
    /// True when players are being loaded.
    /// </summary>
    public bool PlayersLoading { get; set; }

    /// <summary>
    /// True when matches are being loaded.
    /// </summary>
    public bool MatchesLoading { get; set; }

    // ── Factory ─────────────────────────────────────────────────────────────

    public static ExportScopeState FromSnapshot(AnalysisScopeSnapshot snapshot) => new()
    {
        CompetitionIds   = [.. snapshot.CompetitionIds],
        CompetitionNames = [.. snapshot.CompetitionNames],
        TeamIds          = [.. snapshot.TeamIds],
        TeamNames        = [.. snapshot.TeamNames],
        PositionIds      = [.. snapshot.PositionIds],
        Seasons          = [.. snapshot.Seasons],
        Days             = [.. snapshot.Days],
        Months           = [.. snapshot.Months],
    };

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Produces a human-readable summary line.
    /// Up to 3 values are joined with ", "; more than 3 are abbreviated ("4 équipes").
    /// </summary>
    public string ToDisplayLine()
    {
        var competitionDisplay = CompetitionNames.Count > 0 ? FormatValueList(CompetitionNames, "compétitions") : null;
        var teamDisplay        = TeamNames.Count > 0        ? FormatValueList(TeamNames, "équipes")             : null;
        var seasonDisplay      = Seasons.Count > 0          ? FormatValueList(Seasons, "saisons")               : null;
        var dayDisplay         = Days.Count > 0             ? FormatValueList(Days, "journées")                 : null;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(competitionDisplay)) parts.Add(competitionDisplay!);
        if (!string.IsNullOrWhiteSpace(teamDisplay)) parts.Add(teamDisplay!);
        if (!string.IsNullOrWhiteSpace(seasonDisplay)) parts.Add(seasonDisplay!);
        if (!string.IsNullOrWhiteSpace(dayDisplay)) parts.Add(dayDisplay!);
        return parts.Count > 0 ? string.Join(" · ", parts) : "Périmètre global";
    }

    private static string FormatValueList(IReadOnlyList<string> items, string pluralLabel)
    {
        if (items.Count <= 3) return string.Join(", ", items);
        return $"{items.Count} {pluralLabel}";
    }

    /// <summary>
    /// Returns filtered teams from reference data based on the currently selected competitions.
    /// When no competition is selected, all teams are returned (wider scope).
    /// When one or more competitions are selected, teams are derived from loaded matches.
    /// </summary>
    public IReadOnlyList<TeamDto> GetFilteredTeams(AnalyticsReferenceData refData)
    {
        if (refData.Teams.Count == 0) return [];

        if (CompetitionIds.Count == 0) return refData.Teams;

        // Filter teams appearing in matches of the selected competitions
        // (SmartFilterCatalog requires a match list; fall back to all teams when unavailable)
        var teamsFromMatches = SmartFilterCatalog.GetTeams(refData, AvailableMatches, AvailableMatches.Count > 0);
        return teamsFromMatches;
    }

    /// <summary>
    /// Returns seasons derived from available matches.
    /// </summary>
    public IReadOnlyList<string> GetSeasons()
        => MatchFilterCatalog.GetSeasons(AvailableMatches);

    /// <summary>
    /// Returns the days offered by the selected seasons: the union of the days of every
    /// selected season, and every day on record when no season is selected. Narrowing to
    /// one season at a time would offer days from the other seasons too, which is how a
    /// day cascade ends up proposing a journée that exists nowhere in the scope.
    /// </summary>
    public IReadOnlyList<string> GetDays()
        => MatchFilterCatalog.GetDays(AvailableMatches, Seasons);

    /// <summary>
    /// The scope dimensions the export contract cannot carry for the current selection.
    ///
    /// AnalyticsExportRequestDto holds one CompetitionId, one TeamId, one SeasonLabel and
    /// one Day, and no month at all. ExportRequestBuilder.Build widens a multi-value
    /// dimension to null rather than silently pick one value, which is the right call —
    /// but it means the workbook covers more than the chips on screen say it does. The
    /// reader has to be told, so this names every dimension the file will ignore.
    /// </summary>
    public IReadOnlyList<string> UnexportableDimensions(ExportTargetType target)
    {
        var ignored = new List<string>();

        if (CompetitionIds.Count > 1) ignored.Add("compétition");
        // The Équipe target pins one team itself and refuses outright when the scope
        // names several, so it is not a silent widening there.
        if (target != ExportTargetType.Team && TeamIds.Count > 1) ignored.Add("équipe");
        if (Seasons.Count > 1) ignored.Add("saison");
        if (Days.Count > 1) ignored.Add("journée");
        // Any month at all: there is no month field in the export contract.
        if (Months.Count > 0) ignored.Add("mois");

        return ignored;
    }

    /// <summary>
    /// The warning to show next to the scope when <see cref="UnexportableDimensions"/> is
    /// not empty, and null when the workbook will match the filters on screen.
    /// </summary>
    public string? UnexportableScopeWarning(ExportTargetType target)
    {
        var ignored = UnexportableDimensions(target);
        if (ignored.Count == 0) return null;

        var monthNote = Months.Count > 0 ? ", et aucune pour le mois" : string.Empty;
        return $"Le classeur couvrira tout le périmètre pour : {string.Join(", ", ignored)}. "
             + $"Le format d'export ne transporte qu'une valeur par dimension{monthNote}.";
    }
}

// ── Export generation state machine ─────────────────────────────────────────

public enum ExportGenerationStatus
{
    Ready,
    Validating,
    Generating,
    Downloading,
    Saving,
    Completed,
    Cancelled,
    Error,
}

// ── Preview model ─────────────────────────────────────────────────────────────

/// <summary>
/// Derived model that feeds the summary panel AND BuildRequest.
/// What the user sees in the summary is exactly what goes to the server.
/// </summary>
public sealed class ExportPreviewModel
{
    public string ScopeDisplayLine { get; init; } = "";
    public string TargetLabel { get; init; } = "";
    public int PlayerCount { get; init; }
    public int MatchCount { get; init; }
    public int SectionCount { get; init; }
    public IReadOnlyList<string> EnabledSectionLabels { get; init; } = [];
    public bool IncludeRawEvents { get; init; }
    public bool IncludeShotCoordinates { get; init; }
    public bool IncludeDataQuality { get; init; }
    public string FormatLabel { get; init; } = "Excel (.xlsx)";

    // Day propagation warning
    public bool DayFilterIsDisplayOnly { get; init; }
    public string? DayDisplayValue { get; init; }
}

// ── Validation ────────────────────────────────────────────────────────────────

public sealed record ExportValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static ExportValidationResult Ok() => new(true, []);
    public static ExportValidationResult Fail(params string[] errors) => new(false, errors);
}

public static class ExportRequestValidator
{
    public static ExportValidationResult Validate(
        ExportTargetType target,
        int? teamId,
        IReadOnlyList<int> selectedPlayerIds,
        IReadOnlyList<int> selectedMatchIds,
        DateTime? dateFrom,
        DateTime? dateTo,
        IReadOnlyList<string> sections)
    {
        var errors = new List<string>();

        if (target == ExportTargetType.Team && !teamId.HasValue)
        {
            errors.Add("Sélectionnez une équipe pour l'export Équipe.");
        }

        if (target == ExportTargetType.Players && selectedPlayerIds.Count == 0)
        {
            errors.Add("Sélectionnez au moins une joueuse.");
        }

        if (target == ExportTargetType.Matches && selectedMatchIds.Count == 0)
        {
            errors.Add("Sélectionnez au moins un match.");
        }

        if (dateFrom.HasValue && dateTo.HasValue && dateFrom > dateTo)
        {
            errors.Add("La date de début doit être antérieure à la date de fin.");
        }

        if (sections.Count == 0)
        {
            errors.Add("Sélectionnez au moins une feuille à inclure.");
        }

        return errors.Count == 0 ? ExportValidationResult.Ok() : new(false, errors);
    }
}

// ── BuildRequest helper ───────────────────────────────────────────────────────

public static class ExportRequestBuilder
{
    /// <summary>
    /// Builds the DTO sent to the server. This is the only place where
    /// sections are assembled — the preview model must derive from the same call.
    /// Sections are deduped with a HashSet to prevent duplicates.
    /// </summary>
    public static AnalyticsExportRequestDto Build(
        ExportScopeState scope,
        ExportTargetType target,
        int? selectedTeamId,
        IReadOnlyList<int> selectedPlayerIds,
        IReadOnlyList<int> selectedMatchIds,
        IReadOnlySet<string> selectedSections,
        bool includeRawEvents,
        bool includeShotCoordinates,
        bool includeDataQuality)
    {
        // Deduplicate sections
        var sections = new HashSet<string>(selectedSections, StringComparer.OrdinalIgnoreCase);
        if (includeDataQuality) sections.Add("DATA_QUALITY");
        if (includeRawEvents) sections.Add("EVENTS");
        // IncludeShotCoordinates requires SHOTS section
        if (includeShotCoordinates) sections.Add("SHOTS");

        var apiScope = ExportTargetMapper.ToApiScope(target, selectedPlayerIds.Count);

        // For scalar fields in the export DTO (the export API has no plural equivalents),
        // the convention when multi-value cannot be expressed is to widen (pass null),
        // never to silently pick one value.
        return new AnalyticsExportRequestDto
        {
            Scope = apiScope,
            SeasonLabel = scope.Seasons.Count == 1 ? scope.Seasons[0].Trim() : null,
            // SeasonLabel is the same canonical filter used by the dashboard.
            // Sending 2025 together with "2025-2026" can exclude 2026 matches.
            SeasonYear = null,
            CompetitionId = scope.CompetitionIds.Count == 1 ? scope.CompetitionIds[0] : (int?)null,
            TeamId = target == ExportTargetType.Team ? selectedTeamId : (scope.TeamIds.Count == 1 ? scope.TeamIds[0] : (int?)null),
            PlayerIds = selectedPlayerIds.Count > 0 ? selectedPlayerIds.ToList() : null,
            MatchIds = selectedMatchIds.Count > 0 ? selectedMatchIds.ToList() : null,
            DateFrom = scope.DateFrom,
            DateTo = scope.DateTo,
            Day = scope.Days.Count == 1 ? scope.Days[0].Trim() : null,
            Sections = sections.ToList(),
            IncludeRawEvents = includeRawEvents,
            IncludeShotCoordinates = includeShotCoordinates,
            IncludeDataQuality = includeDataQuality,
            RequestedBy = "HandWStat",
        };
    }

    /// <summary>
    /// Builds the one-click season workbook request for the current analysis scope.
    /// The workbook contains the consolidated player results, season leaders,
    /// and the complete analytics columns used by the global player table.
    /// </summary>
    public static AnalyticsExportRequestDto BuildSeasonResults(ExportScopeState scope) =>
        Build(
            scope,
            ExportTargetType.FullScope,
            scope.TeamIds.Count == 1 ? scope.TeamIds[0] : (int?)null,
            [],
            [],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "SEASON_PLAYER_RESULTS",
                "PLAYERS"
            },
            includeRawEvents: false,
            includeShotCoordinates: false,
            includeDataQuality: false);

}
