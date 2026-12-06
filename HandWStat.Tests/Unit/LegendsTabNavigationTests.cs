using HandWStat.Models.Analytics;

namespace HandWStat.Tests.Unit;

public class LegendsTabNavigationTests
{
    // All tests use count=4 (the current tab count) with specific current/expected pairs
    // chosen so that swapping any two branches in the switch produces a different result.

    [Fact]
    public void NextTabIndex_ArrowRight_FromLast_WrapsToFirst()
    {
        // current=3 (last), ArrowRight → 0 (first).
        // If ArrowLeft logic were applied instead: (3-1+4)%4 = 2 ≠ 0 → test fails.
        var result = LegendsTabNavigation.NextTabIndex(current: 3, key: "ArrowRight", count: 4);
        Assert.Equal(0, result);
    }

    [Fact]
    public void NextTabIndex_ArrowLeft_FromFirst_WrapsToLast()
    {
        // current=0 (first), ArrowLeft → 3 (last).
        // If ArrowRight logic were applied instead: (0+1)%4 = 1 ≠ 3 → test fails.
        var result = LegendsTabNavigation.NextTabIndex(current: 0, key: "ArrowLeft", count: 4);
        Assert.Equal(3, result);
    }

    [Fact]
    public void NextTabIndex_Home_ReturnsZero()
    {
        // current=2, Home → 0.
        // If End logic were applied instead: count-1 = 3 ≠ 0 → test fails.
        var result = LegendsTabNavigation.NextTabIndex(current: 2, key: "Home", count: 4);
        Assert.Equal(0, result);
    }

    [Fact]
    public void NextTabIndex_End_ReturnsCountMinusOne()
    {
        // current=1, End → 3.
        // If Home logic were applied instead: 0 ≠ 3 → test fails.
        var result = LegendsTabNavigation.NextTabIndex(current: 1, key: "End", count: 4);
        Assert.Equal(3, result);
    }

    [Fact]
    public void NextTabIndex_UnknownKey_ReturnsCurrent()
    {
        // current=2, unknown key → 2 unchanged.
        // Any arrow/Home/End logic would produce a different value → test fails.
        var result = LegendsTabNavigation.NextTabIndex(current: 2, key: "Tab", count: 4);
        Assert.Equal(2, result);
    }
}
