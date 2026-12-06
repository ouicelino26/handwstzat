namespace HandWStat.Models.Contracts;

/// <summary>
/// Fills the scalar scope fields from a single-valued list, for the endpoints that still
/// read only the scalar scope.
///
/// Most of the API reads the plural CSV scope, and the server unions a scalar into its
/// matching list (StatsScopeNormalizer.Resolve merges them), so sending both never
/// narrows anything. Three endpoints have not been converted:
///
///   GET  api/Players/{id}/profile
///   GET  api/Players/{id}/matches
///   GET  api/Players/{id}/position-profile
///   POST api/Stats/compare
///
/// The first three bind only competitionId/teamId/positionId/season/day/from/to from the
/// query string — even though PositionProfileService behind them already honours the
/// plural lists. The fourth rebuilds its internal options from the request's scalar
/// fields and ignores the plural ones.
///
/// So a client that sends only the plural fields loses the scope entirely on those four,
/// even for a single selected value. These helpers restore it: each scalar takes the lone
/// value of its list, which reproduces single-selection behaviour exactly.
///
/// A multi-value dimension has no scalar form, so it is left unset and those four
/// endpoints answer over a wider scope than was asked — the project's convention for a
/// scope it cannot express is to widen, never to empty or to silently pick one value.
/// Closing that gap needs the four to read the CSV parameters, the way the other 25 do.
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
