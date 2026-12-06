using System.Text.RegularExpressions;
using HandWStat.Models.Contracts;

namespace HandWStat.Models.Analytics;

/// <summary>
/// Result of ApplyScope: the filtered match list and the count of matches in that list
/// whose date year falls outside the years named by their own season label.
/// ImplausibleDateCount is 0 when no month filter is active.
/// </summary>
public readonly record struct ScopeResult(IReadOnlyList<MatchListItemDto> Matches, int ImplausibleDateCount);

public static partial class MatchFilterCatalog
{
    public static IReadOnlyList<string> GetSeasons(IEnumerable<MatchListItemDto> matches)
    {
        return matches
            .Select(match => Clean(match.Season))
            .Where(season => !string.IsNullOrWhiteSpace(season))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(season => season, StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToList();
    }

    // ── Days ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the distinct days present in <paramref name="matches"/> for any of the
    /// given seasons (unconstrained when the list is empty).
    /// </summary>
    public static IReadOnlyList<string> GetDays(IEnumerable<MatchListItemDto> matches, IReadOnlyList<string> seasons)
    {
        var query = matches;

        if (seasons.Count > 0)
            query = query.Where(m => seasons.Any(s =>
                string.Equals(Clean(m.Season), Clean(s), StringComparison.OrdinalIgnoreCase)));

        return query
            .Select(m => Clean(m.Day))
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => GetDayOrder(d))
            .ThenBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToList();
    }

    /// <summary>Mono-value overload — delegates to the list overload. Existing callers unchanged.</summary>
    public static IReadOnlyList<string> GetDays(IEnumerable<MatchListItemDto> matches, string? season = null)
        => GetDays(matches, (IReadOnlyList<string>)(string.IsNullOrWhiteSpace(season) ? [] : [season!]));

    // ── Months ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns distinct months (key = "yyyy-MM", label = localised French name) present
    /// in <paramref name="matches"/> for any of the given seasons (unconstrained when empty).
    /// Undated matches are silently excluded from the month catalogue — they have no month.
    /// </summary>
    public static IReadOnlyList<(string Key, string Label)> GetMonths(
        IEnumerable<MatchListItemDto> matches,
        IReadOnlyList<string> seasons)
    {
        var query = matches;

        if (seasons.Count > 0)
            query = query.Where(m => seasons.Any(s =>
                string.Equals(Clean(m.Season), Clean(s), StringComparison.OrdinalIgnoreCase)));

        return query
            .Where(m => m.Date.HasValue)
            .Select(m => m.Date!.Value)
            .GroupBy(d => (d.Year, d.Month))
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
            .Select(g => (
                Key: $"{g.Key.Year:D4}-{g.Key.Month:D2}",
                Label: new DateTime(g.Key.Year, g.Key.Month, 1)
                    .ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))))
            .ToList();
    }

    /// <summary>Mono-value overload — delegates to the list overload. Existing callers unchanged.</summary>
    public static IReadOnlyList<(string Key, string Label)> GetMonths(
        IEnumerable<MatchListItemDto> matches,
        string? season = null)
        => GetMonths(matches, (IReadOnlyList<string>)(string.IsNullOrWhiteSpace(season) ? [] : [season!]));

    // ── ApplyScope ────────────────────────────────────────────────────────────

    /// <summary>
    /// Applies season, day, and month filters to <paramref name="matches"/>.
    /// An empty list for any dimension means "no constraint on that dimension".
    ///
    /// Month semantics:
    ///   - The key "yyyy-MM" is derived from <see cref="MatchListItemDto.Date"/>.
    ///   - Matches with no date do not match any month key and are absent from the results,
    ///     but nothing is separately "excluded" — the month filter itself handles the gap.
    ///   - When one or more months are selected, <see cref="ScopeResult.ImplausibleDateCount"/>
    ///     counts matches in the returned list whose date year falls outside the years named
    ///     by their own season label (e.g. a date in 2024 for a "2025-2026" match).
    ///   - When no month is selected the count is always 0.
    /// </summary>
    public static ScopeResult ApplyScope(
        IEnumerable<MatchListItemDto> matches,
        IReadOnlyList<string> seasons,
        IReadOnlyList<string> days,
        IReadOnlyList<string> months)
    {
        var query = matches;

        if (seasons.Count > 0)
            query = query.Where(m => seasons.Any(s =>
                string.Equals(Clean(m.Season), Clean(s), StringComparison.OrdinalIgnoreCase)));

        if (days.Count > 0)
            query = query.Where(m => days.Any(d =>
                string.Equals(Clean(m.Day), Clean(d), StringComparison.OrdinalIgnoreCase)));

        if (months.Count == 0)
            return new ScopeResult(query.ToList(), 0);

        // Month filter: build a HashSet for O(1) lookup.
        // OrdinalIgnoreCase is used here (even though "yyyy-MM" keys are always lowercase
        // digits + hyphen) to match the convention used in PruneToAvailable, keeping the
        // two lookups consistent and removing any need to reason about case.
        var monthSet = new HashSet<string>(months, StringComparer.OrdinalIgnoreCase);

        var filtered = query
            .Where(m => m.Date.HasValue &&
                        monthSet.Contains($"{m.Date!.Value.Year:D4}-{m.Date.Value.Month:D2}"))
            .ToList();

        var implausibleCount = filtered.Count(IsDateImplausible);

        return new ScopeResult(filtered, implausibleCount);
    }

    /// <summary>
    /// French label for the implausible-date indicator, or <c>null</c> when there is nothing
    /// to report — no month selected, or no match in the scope has an implausible date.
    ///
    /// Why this matters: some matches carry placeholder or mis-entered dates whose year falls
    /// outside their own season (e.g. season "2025-2026" but date in 2024). The month filter
    /// faithfully returns those matches; without this indicator the reader meets totals that
    /// do not reconcile with the season figures and has no way to learn why.
    ///
    /// Nothing is excluded — the indicator is informational only.
    /// </summary>
    public static string? DescribeImplausibleDates(int implausibleCount, IReadOnlyList<string> months)
    {
        if (months.Count == 0 || implausibleCount <= 0)
        {
            return null;
        }

        // French agreement: the noun, the verb and the possessive all change with the count.
        // A single "s" suffix is not enough — "1 match ont ... leur saison" is ungrammatical.
        return implausibleCount > 1
            ? $"{implausibleCount} matchs ont une date incohérente avec leur saison"
            : $"{implausibleCount} match a une date incohérente avec sa saison";
    }

    // ── Implausible-date helpers ──────────────────────────────────────────────

    /// <summary>
    /// Returns <c>true</c> when the match has a date whose year falls outside the years
    /// named by its own season label (format "YYYY-YYYY"). A null date or an unparseable
    /// season label is treated as plausible — we never flag a match we cannot assess.
    /// </summary>
    private static bool IsDateImplausible(MatchListItemDto match)
    {
        if (!match.Date.HasValue)
            return false;

        var years = ParseSeasonYears(match.Season);
        if (years is null)
            return false;

        return !years.Contains(match.Date.Value.Year);
    }

    /// <summary>
    /// Extracts the two four-digit years from a season label like "2025-2026".
    /// Returns <c>null</c> when the label is null, whitespace, or does not match
    /// the expected format — callers must treat <c>null</c> as "unparseable = plausible".
    /// </summary>
    private static HashSet<int>? ParseSeasonYears(string? season)
    {
        var cleaned = Clean(season);
        if (cleaned is null)
            return null;

        var m = SeasonYearsRegex().Match(cleaned);
        if (!m.Success)
            return null;

        return [int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)];
    }

    [GeneratedRegex(@"^(\d{4})-(\d{4})$")]
    private static partial Regex SeasonYearsRegex();

    // ── Client-side team / competition narrowing ──────────────────────────────
    // Not a workaround for a scalar endpoint: api/Matches accepts teamIds, competitionIds,
    // seasons and days as CSV. The pages fetch the whole match set once because their
    // filter cascades must offer values outside the current selection — a list the server
    // had already narrowed could not feed them — and use these helpers to derive the
    // subsets that do have to follow the scope.

    /// <summary>
    /// Keeps the matches in which any of <paramref name="teamIds"/> plays, on either side.
    /// An empty list means "no constraint" and returns everything.
    /// </summary>
    public static IReadOnlyList<MatchListItemDto> FilterByTeams(
        IEnumerable<MatchListItemDto> matches,
        IReadOnlyList<int> teamIds)
    {
        if (teamIds.Count == 0)
        {
            return matches as IReadOnlyList<MatchListItemDto> ?? matches.ToList();
        }

        var wanted = new HashSet<int>(teamIds);
        return matches
            .Where(m => (m.Team1Id.HasValue && wanted.Contains(m.Team1Id.Value))
                     || (m.Team2Id.HasValue && wanted.Contains(m.Team2Id.Value)))
            .ToList();
    }

    /// <summary>
    /// Keeps the matches played in any of <paramref name="competitionIds"/>.
    /// An empty list means "no constraint" and returns everything.
    /// </summary>
    public static IReadOnlyList<MatchListItemDto> FilterByCompetitions(
        IEnumerable<MatchListItemDto> matches,
        IReadOnlyList<int> competitionIds)
    {
        if (competitionIds.Count == 0)
        {
            return matches as IReadOnlyList<MatchListItemDto> ?? matches.ToList();
        }

        var wanted = new HashSet<int>(competitionIds);
        return matches
            .Where(m => m.CompetitionId.HasValue && wanted.Contains(m.CompetitionId.Value))
            .ToList();
    }

    /// <summary>
    /// Mono-value overload retained for existing callers — delegates to ApplyScope.
    /// Existing callers must keep compiling and behaving identically.
    /// </summary>
    public static IReadOnlyList<MatchListItemDto> ApplySeasonAndDay(
        IEnumerable<MatchListItemDto> matches,
        string? season,
        string? day)
        => ApplyScope(
            matches,
            string.IsNullOrWhiteSpace(season) ? [] : [season!],
            string.IsNullOrWhiteSpace(day)    ? [] : [day!],
            []).Matches;

    // ── PruneToAvailable ──────────────────────────────────────────────────────

    /// <summary>
    /// Removes from <paramref name="selected"/> any value that is not in
    /// <paramref name="available"/> (case-insensitive).
    /// Returns an empty list when nothing survives — empty means "unconstrained",
    /// not "empty result set", matching the server's convention for degenerate input.
    /// </summary>
    public static IReadOnlyList<string> PruneToAvailable(
        IReadOnlyList<string> selected,
        IEnumerable<string> available)
    {
        var availableSet = new HashSet<string>(available, StringComparer.OrdinalIgnoreCase);
        return selected.Where(s => availableSet.Contains(s)).ToList();
    }

    // ── Shared helpers ────────────────────────────────────────────────────────

    public static string FormatSeasonDay(MatchListItemDto? match)
    {
        if (match is null)
        {
            return "Non renseigne";
        }

        var season = Clean(match.Season);
        var day = Clean(match.Day);

        if (string.IsNullOrWhiteSpace(season) && string.IsNullOrWhiteSpace(day))
        {
            return "Non renseigne";
        }

        if (string.IsNullOrWhiteSpace(season))
        {
            return day ?? "Non renseigne";
        }

        if (string.IsNullOrWhiteSpace(day))
        {
            return season;
        }

        return $"{season} - {day}";
    }

    public static string? NormalizeSelection(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? Clean(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int GetDayOrder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return int.MaxValue;
        }

        var digits = DayNumberRegex().Match(value);
        if (digits.Success && int.TryParse(digits.Value, out var number))
        {
            return number;
        }

        return int.MaxValue - 1;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex DayNumberRegex();
}
