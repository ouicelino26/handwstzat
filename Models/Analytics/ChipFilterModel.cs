namespace HandWStat.Models.Analytics;

/// <summary>
/// Represents a single selectable chip option, pairing a typed value with a display label.
/// </summary>
/// <typeparam name="TValue">The underlying value type (string, int, etc.).</typeparam>
public sealed record ChipOption<TValue>(TValue Value, string Label);

/// <summary>
/// Pure-logic helpers for the MultiChipFilter component.
/// No rendering dependency — all methods are side-effect-free and easily unit-tested.
/// </summary>
public static class ChipFilterModel
{
    /// <summary>
    /// Toggles <paramref name="value"/> in <paramref name="selected"/>:
    /// adds it when absent, removes it when present.
    /// </summary>
    public static IReadOnlyList<TValue> Toggle<TValue>(
        IReadOnlyList<TValue> selected,
        TValue value)
    {
        var comparer = EqualityComparer<TValue>.Default;
        return selected.Any(v => comparer.Equals(v, value))
            ? selected.Where(v => !comparer.Equals(v, value)).ToList()
            : [.. selected, value];
    }

    /// <summary>
    /// Returns <paramref name="options"/> reordered so that selected values come first,
    /// with the original relative order preserved within each group.
    /// </summary>
    public static IReadOnlyList<ChipOption<TValue>> Order<TValue>(
        IReadOnlyList<ChipOption<TValue>> options,
        IReadOnlyList<TValue> selected)
    {
        var selectedSet = new HashSet<TValue>(selected, EqualityComparer<TValue>.Default);

        var selectedList = new List<ChipOption<TValue>>();
        var unselectedList = new List<ChipOption<TValue>>();

        foreach (var option in options)
        {
            if (selectedSet.Contains(option.Value))
                selectedList.Add(option);
            else
                unselectedList.Add(option);
        }

        return [.. selectedList, .. unselectedList];
    }

    /// <summary>
    /// How many options should be visible given the current collapse state.
    /// When <paramref name="expanded"/> is true (or the dimension is not collapsible),
    /// returns <paramref name="total"/>. Otherwise caps at
    /// <paramref name="collapsedRows"/> × <paramref name="perRow"/>.
    /// </summary>
    public static int VisibleCount(int total, int collapsedRows, int perRow, bool expanded)
    {
        if (expanded) return total;
        return Math.Min(total, collapsedRows * perRow);
    }
}
