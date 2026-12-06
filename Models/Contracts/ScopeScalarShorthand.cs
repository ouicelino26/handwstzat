namespace HandWStat.Models.Contracts;

/// <summary>
/// Fills the scalar scope fields from a single-valued list. The API has been fully
/// converted to read the plural CSV scope (StatsScopeNormalizer.Resolve merges a scalar
/// into its list, so sending both never narrows anything). The scalar form is now
/// redundant and is kept as a safety net for any surface that might still be reached by
/// an older path.
///
/// Each helper is idempotent: if the scalar is already set, ??= leaves it alone; if the
/// list has exactly one value, the scalar is restored to that value; if the list is
/// empty or has more than one value, the scalar stays null — consistent with the
/// project's convention of widening rather than silently picking one value.
/// </summary>
public static class ScopeScalarShorthand
{
    public static StatsQueryOptionsDto WithScalarShorthand(this StatsQueryOptionsDto options)
    {
        options.CompetitionId ??= Only(options.CompetitionIds);
        options.TeamId        ??= Only(options.TeamIds);
        options.PositionId    ??= Only(options.PositionIds);
        options.Season        ??= Only(options.Seasons);
        options.Day           ??= Only(options.Days);

        var (from, to) = MonthWindow(options.Months);
        options.From ??= from;
        options.To   ??= to;

        return options;
    }

    public static ComparePlayersRequestDto WithScalarShorthand(this ComparePlayersRequestDto request)
    {
        request.CompetitionId ??= Only(request.CompetitionIds);
        request.TeamId        ??= Only(request.TeamIds);
        request.PositionId    ??= Only(request.PositionIds);
        request.Season        ??= Only(request.Seasons);
        request.Day           ??= Only(request.Days);

        var (from, to) = MonthWindow(request.Months);
        request.From ??= from;
        request.To   ??= to;

        return request;
    }

    private static int? Only(List<int> values) => values.Count == 1 ? values[0] : null;

    private static string? Only(List<string> values) => values.Count == 1 ? values[0] : null;

    /// <summary>
    /// A single selected month as a from/to window, the only form a scalar endpoint can
    /// read. The upper bound is the first day of the next month rather than the last day
    /// of this one: the server compares against the bound's date at midnight, so a
    /// last-day evening match falls outside "the 31st at 00:00" and would be lost.
    /// </summary>
    private static (DateTime? From, DateTime? To) MonthWindow(List<string> months)
    {
        if (months.Count != 1)
        {
            return (null, null);
        }

        var parts = months[0].Split('-');
        if (parts.Length != 2
            || !int.TryParse(parts[0], out var year)
            || !int.TryParse(parts[1], out var month)
            || month is < 1 or > 12)
        {
            return (null, null);
        }

        var from = new DateTime(year, month, 1);
        return (from, from.AddMonths(1));
    }
}
