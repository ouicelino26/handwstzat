namespace HandWStat.Models.Analytics;

/// <summary>
/// Pure keyboard-navigation helpers for the Legends Wall tablist.
/// Extracted from <c>LegendsBase.OnTabKeyDownAsync</c> so the wrap-around
/// arithmetic can be unit-tested without a Blazor component host.
/// </summary>
public static class LegendsTabNavigation
{
    /// <summary>
    /// Computes the next focused tab index from a keyboard key press.
    /// Implements the WAI-ARIA roving-tabindex pattern: Left/Right move one
    /// step and wrap at both ends, Home/End jump to the extremes, any other
    /// key returns <paramref name="current"/> unchanged.
    /// </summary>
    /// <param name="current">Zero-based index of the currently active tab.</param>
    /// <param name="key">The <c>KeyboardEventArgs.Key</c> string.</param>
    /// <param name="count">Total number of tabs.</param>
    /// <returns>The zero-based index of the tab that should receive focus.</returns>
    public static int NextTabIndex(int current, string key, int count) =>
        key switch
        {
            "ArrowRight" => (current + 1) % count,
            "ArrowLeft"  => (current - 1 + count) % count,
            "Home"       => 0,
            "End"        => count - 1,
            _            => current,
        };
}
