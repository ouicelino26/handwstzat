using HandWStat.Models.Contracts;

namespace HandWStat.Models.Analytics;

/// <summary>
/// Turns the reference-data and catalogue lists the pages already compute into
/// <see cref="ChipOption{TValue}"/> lists for <c>MultiChipFilter</c>.
/// One place per dimension so the six filter bars label their chips identically.
/// </summary>
public static class ScopeChipOptions
{
    public static IReadOnlyList<ChipOption<int>> FromCompetitions(IEnumerable<CompetitionDto> competitions) =>
        competitions
            .Select(c => new ChipOption<int>(c.CompetitionId, Label(c.CompetitionName, c.CompetitionCode, c.CompetitionId)))
            .ToList();

    public static IReadOnlyList<ChipOption<int>> FromTeams(IEnumerable<TeamDto> teams) =>
        teams
            .Select(t => new ChipOption<int>(t.TeamId, Label(t.TeamName, t.TeamCode, t.TeamId)))
            .ToList();

    public static IReadOnlyList<ChipOption<int>> FromLookups(IEnumerable<LookupItemDto> items) =>
        items
            .Select(i => new ChipOption<int>(i.Id, Label(i.Name, i.Code, i.Id)))
            .ToList();

    public static IReadOnlyList<ChipOption<string>> FromStrings(IEnumerable<string> values) =>
        values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => new ChipOption<string>(v, v))
            .ToList();

    public static IReadOnlyList<ChipOption<string>> FromMonths(IEnumerable<(string Key, string Label)> months) =>
        months
            .Select(m => new ChipOption<string>(m.Key, m.Label))
            .ToList();

    /// <summary>
    /// Summary label for one selected dimension, for the scope ribbons: the empty label
    /// when nothing is selected (empty means the full scope), the values joined up to
    /// three, then "N <paramref name="pluralLabel"/>". Same rule as ExportScopeState.
    /// </summary>
    public static string Summarize(
        IReadOnlyList<string> values,
        string pluralLabel,
        string emptyLabel = "Toutes")
    {
        if (values.Count == 0) return emptyLabel;
        return values.Count <= 3 ? string.Join(", ", values) : $"{values.Count} {pluralLabel}";
    }

    /// <summary>
    /// Resolves selected ids to display names through <paramref name="options"/>, keeping the
    /// selection order, and falls back to "#id" for an id the options no longer offer.
    /// </summary>
    public static IReadOnlyList<string> NamesOf(
        IReadOnlyList<int> selected,
        IReadOnlyList<ChipOption<int>> options) =>
        selected
            .Select(id => options.FirstOrDefault(o => o.Value == id)?.Label ?? $"#{id}")
            .ToList();

    // Chips are narrow: prefer the short label when the long one is missing, and never
    // render an empty chip — an unnamed row still has to be clickable.
    private static string Label(string? preferred, string? fallback, int id) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred!.Trim()
        : !string.IsNullOrWhiteSpace(fallback) ? fallback!.Trim()
        : $"#{id}";
}
