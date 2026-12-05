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

    public void Reset()
    {
        Update(AnalysisScopeSnapshot.Empty);
    }
}
