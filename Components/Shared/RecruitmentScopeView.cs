using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;

namespace HandWStat.Components.Shared;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentScopeView — the chip catalogue of the cohort scope editor.
//
// The Scouting page sends CompetitionIds, Seasons, Days and Months to the API as
// lists and keys its cohort cache on them, but it offered no way to choose any of
// them: the scope had to be set on another page. These are the option lists that
// editor needs.
//
// Why the match list is the source. The player rows the page reads are aggregates
// over the scope that was queried; they do not carry which seasons or days exist,
// so there is nothing in them to build a catalogue from. The match list does,
// and measured against production it costs 2398 rows over 5 pages in about 2.5 s
// — against 10.8 s for the players call — which is why the page loads it lazily,
// when the drawer is first opened, and never on its reading path.
//
// Cascading, as the Matches page does it (Matches.razor:1107-1109): seasons are
// those of the selected competitions, and days and months are those of the
// selected competitions AND seasons. Without it the month list is 109 entries
// wide, measured on production, which is not a chip group anyone can read.
//
// A value already selected is kept in its list even when the cascade would drop
// it. Removing it would make the chip vanish while still filtering the cohort,
// which is the "invisible active criterion" defect this module has paid for once
// already — the coach would see a reduced cohort and no reason for it.
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>The four chip lists of the scope editor, already cascaded.</summary>
public sealed record RecruitmentScopeCatalog(
    IReadOnlyList<ChipOption<int>> Competitions,
    IReadOnlyList<ChipOption<string>> Seasons,
    IReadOnlyList<ChipOption<string>> Days,
    IReadOnlyList<ChipOption<string>> Months)
{
    public static RecruitmentScopeCatalog Empty { get; } = new([], [], [], []);

    public bool IsEmpty =>
        Competitions.Count == 0 && Seasons.Count == 0 && Days.Count == 0 && Months.Count == 0;
}

public static class RecruitmentScopeView
{
    /// <summary>
    /// Builds the four chip lists from the match catalogue, cascading days and months
    /// onto the current competition and season selection.
    /// </summary>
    /// <param name="matches">The match catalogue. Empty yields an empty catalogue, which
    /// the editor renders as "catalogue unavailable" rather than as "no filter exists".</param>
    public static RecruitmentScopeCatalog Build(
        IReadOnlyList<MatchListItemDto>? matches,
        IReadOnlyList<int>? selectedCompetitions,
        IReadOnlyList<string>? selectedSeasons,
        IReadOnlyList<string>? selectedDays = null,
        IReadOnlyList<string>? selectedMonths = null)
    {
        if (matches is null || matches.Count == 0)
        {
            return RecruitmentScopeCatalog.Empty;
        }

        IReadOnlyList<int> competitions = selectedCompetitions ?? [];
        IReadOnlyList<string> seasons = selectedSeasons ?? [];

        // Competitions come from the whole catalogue: narrowing them by the current
        // selection would leave a coach unable to widen it again.
        var competitionChips = matches
            .Where(match => match.CompetitionId is > 0)
            .GroupBy(match => match.CompetitionId!.Value)
            .Select(group => new ChipOption<int>(
                group.Key,
                group.Select(match => match.CompetitionName)
                     .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                     ?.Trim()
                 ?? $"Competition {group.Key}"))
            .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        IReadOnlyList<MatchListItemDto> inCompetitions = competitions.Count == 0
            ? matches
            : MatchFilterCatalog.FilterByCompetitions(matches, competitions);

        // The same helpers the Matches page uses, so the two pages offer the same chips
        // for the same catalogue rather than two near-identical derivations.
        var seasonChips = ScopeChipOptions.FromStrings(
            Keep(MatchFilterCatalog.GetSeasons(inCompetitions), seasons));

        var dayChips = ScopeChipOptions.FromStrings(
            Keep(MatchFilterCatalog.GetDays(inCompetitions, seasons), selectedDays));

        var monthChips = KeepMonths(
            MatchFilterCatalog.GetMonths(inCompetitions, seasons), selectedMonths);

        return new RecruitmentScopeCatalog(
            competitionChips.AsReadOnly(), seasonChips, dayChips, monthChips);
    }

    /// <summary>
    /// The available values plus any selected value the cascade dropped, so that a chip
    /// never disappears while it is still filtering the cohort.
    /// </summary>
    private static IReadOnlyList<string> Keep(
        IReadOnlyList<string> available, IReadOnlyList<string>? selected)
    {
        if (selected is null || selected.Count == 0)
        {
            return available;
        }

        var kept = new List<string>(available);
        foreach (string value in selected)
        {
            if (!string.IsNullOrWhiteSpace(value)
                && !kept.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                kept.Add(value);
            }
        }

        return kept;
    }

    /// <summary>
    /// Months carry a key and a label, so a selected month the cascade dropped is kept
    /// under its key — the label the catalogue would have given it is not available.
    /// </summary>
    private static IReadOnlyList<ChipOption<string>> KeepMonths(
        IReadOnlyList<(string Key, string Label)> available, IReadOnlyList<string>? selected)
    {
        var chips = new List<ChipOption<string>>(ScopeChipOptions.FromMonths(available));

        if (selected is null || selected.Count == 0)
        {
            return chips.AsReadOnly();
        }

        foreach (string key in selected)
        {
            if (!string.IsNullOrWhiteSpace(key)
                && !chips.Any(chip => string.Equals(chip.Value, key, StringComparison.OrdinalIgnoreCase)))
            {
                chips.Add(new ChipOption<string>(key, key));
            }
        }

        return chips.AsReadOnly();
    }
}
