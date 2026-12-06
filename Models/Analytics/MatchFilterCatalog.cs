using System.Text.RegularExpressions;
using HandWStat.Models.Contracts;

namespace HandWStat.Models.Analytics;

/// <summary>
/// Result of ApplyScope: the filtered match list and the count of matches that were
/// excluded solely because they had no date (and at least one month was selected).
/// ExcludedUndatedCount is 0 when no month filter is active.
/// </summary>
public readonly record struct ScopeResult(IReadOnlyList<MatchListItemDto> Matches, int ExcludedUndatedCount);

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

    // ── ParseMonthKey ─────────────────────────────────────────────────────────
    // NOTE: This helper derives a last-day-of-month upper bound, which is incorrect
    // for datetime values that carry a time component (a 20:30 match on the 31st
    // falls outside "31 Jan at 00:00"). The API solved this with an exclusive next-month
    // bound. It is also now unused by the pages: Players and Teams went multi-month and
    // send the Months dimension instead, because one month key cannot express two checked
    // months. Left in place rather than fixed — a corrected version has no caller.

    public static (DateTime? From, DateTime? To) ParseMonthKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return (null, null);
        var parts = key.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var year) || !int.TryParse(parts[1], out var month))
            return (null, null);
        var from = new DateTime(year, month, 1);
        return (from, from.AddMonths(1).AddDays(-1));
    }

    // ── ApplyScope ────────────────────────────────────────────────────────────

    /// <summary>
    /// Applies season, day, and month filters to <paramref name="matches"/>.
    /// An empty list for any dimension means "no constraint on that dimension".
    ///
    /// Month semantics:
    ///   - The key "yyyy-MM" is derived from <see cref="MatchListItemDto.Date"/>.
    ///   - When one or more months are selected, matches with no Date cannot be filed
    ///     under any month and are excluded; their count is returned as
    ///     <see cref="ScopeResult.ExcludedUndatedCount"/> so the page can display it.
    ///   - When no month is selected, undated matches are included and the count is 0.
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

        var list = query.ToList();
        var undatedCount = list.Count(m => !m.Date.HasValue);
        var filtered = list
            .Where(m => m.Date.HasValue)
            .Where(m => monthSet.Contains($"{m.Date!.Value.Year:D4}-{m.Date.Value.Month:D2}"))
            .ToList();

        return new ScopeResult(filtered, undatedCount);
    }

    /// <summary>
    /// French label for the undated-match indicator, or <c>null</c> when there is nothing
    /// to report — no month selected, or no undated match excluded.
    ///
    /// Why this matters: a match with no date belongs to a season but to no month, so
    /// "all months of 2025-2026" genuinely does not equal "season 2025-2026". Without the
    /// indicator the reader meets totals that do not reconcile and no way to learn why.
    /// </summary>
    public static string? DescribeExcludedUndated(int excludedCount, IReadOnlyList<string> months)
    {
        if (months.Count == 0 || excludedCount <= 0)
        {
            return null;
        }

        var plural = excludedCount > 1 ? "s" : string.Empty;
        return $"{excludedCount} match{plural} sans date écarté{plural}";
    }

    // ── Client-side team / competition narrowing ──────────────────────────────
    // api/Matches only accepts a single teamId and a single competitionId, so a
    // multi-team or multi-competition scope is applied here, over one unconstrained
    // fetch, instead of one request per selected value.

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
