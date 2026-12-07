namespace HandWStat.Services;

public sealed record AnalysisScopeSnapshot(
    IReadOnlyList<int> CompetitionIds,
    IReadOnlyList<string> CompetitionNames,
    IReadOnlyList<int> TeamIds,
    IReadOnlyList<string> TeamNames,
    IReadOnlyList<int> PositionIds,
    IReadOnlyList<string> Seasons,
    IReadOnlyList<string> Days,
    IReadOnlyList<string> Months)
{
    public static AnalysisScopeSnapshot Empty { get; } = new([], [], [], [], [], [], [], []);

    public bool HasValue =>
        CompetitionIds.Count > 0
        || TeamIds.Count > 0
        || PositionIds.Count > 0
        || Seasons.Count > 0
        || Days.Count > 0
        || Months.Count > 0;

    /// <summary>
    /// A copy of this snapshot carrying the dimensions the caller owns, with every other
    /// dimension kept exactly as it is.
    ///
    /// No page offers all six filter groups, so every page publishes a mix of dimensions
    /// it controls and dimensions it merely passes on. <c>null</c> means "I do not own
    /// this one": it is forwarded untouched. An empty list means "I own it and nothing is
    /// selected", which is the full scope for that dimension. Passing an empty list for a
    /// dimension with no group on screen is the bug this method exists to prevent — it
    /// erases a selection made on a page that does have one, with nothing on screen to
    /// explain it.
    ///
    /// Competition and team ids travel with their display names so a caller cannot
    /// publish ids under the previous page's labels.
    ///
    /// Every list is copied: the pages hold mutable lists and rebind them on every chip
    /// change, so a snapshot that aliased them would not be a snapshot.
    /// </summary>
    public AnalysisScopeSnapshot WithOwned(
        (IReadOnlyList<int> Ids, IReadOnlyList<string> Names)? competitions = null,
        (IReadOnlyList<int> Ids, IReadOnlyList<string> Names)? teams = null,
        IReadOnlyList<int>? positionIds = null,
        IReadOnlyList<string>? seasons = null,
        IReadOnlyList<string>? days = null,
        IReadOnlyList<string>? months = null) =>
        new(
            [.. competitions?.Ids ?? CompetitionIds],
            [.. competitions?.Names ?? CompetitionNames],
            [.. teams?.Ids ?? TeamIds],
            [.. teams?.Names ?? TeamNames],
            [.. positionIds ?? PositionIds],
            [.. seasons ?? Seasons],
            [.. days ?? Days],
            [.. months ?? Months]);
}

public sealed class AnalysisScopeService
{
    public AnalysisScopeSnapshot Current { get; private set; } = AnalysisScopeSnapshot.Empty;

    public event Action? Changed;

    public void Update(AnalysisScopeSnapshot next)
    {
        if (Current == next)
        {
            return;
        }

        Current = next;
        Changed?.Invoke();
    }

    /// <summary>
    /// Publishes the dimensions the caller owns and forwards the rest from the current
    /// snapshot. The one way a page should publish: see
    /// <see cref="AnalysisScopeSnapshot.WithOwned"/> for what owning a dimension means.
    /// </summary>
    public void PublishOwned(
        (IReadOnlyList<int> Ids, IReadOnlyList<string> Names)? competitions = null,
        (IReadOnlyList<int> Ids, IReadOnlyList<string> Names)? teams = null,
        IReadOnlyList<int>? positionIds = null,
        IReadOnlyList<string>? seasons = null,
        IReadOnlyList<string>? days = null,
        IReadOnlyList<string>? months = null)
    {
        Update(Current.WithOwned(competitions, teams, positionIds, seasons, days, months));
    }

    public void Reset()
    {
        Update(AnalysisScopeSnapshot.Empty);
    }
}
