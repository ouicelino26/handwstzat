using System.Globalization;
using System.Text;
using HandWStat.Models.Navigation;
using Microsoft.AspNetCore.Components.Routing;

namespace HandWStat.Tests.Unit;

// Task 10 — Navigation entry for the Recruitment (Scouting) page.
//
// The four assertions below guard conventions that are invisible at the call site and
// have each already cost someone an hour:
//  - Href carries NO leading slash (the catalogue values are "export", "hall-of-legends"),
//    while the @page directive does. A leading slash renders a link to "/recruitment"
//    relative to the base href, which 404s.
//  - Descriptions are unaccented by house convention (§7.8 of the design).
//  - Index is the display ordinal, so the set has to stay a gap-free 01..N.

public class RecruitmentNavigationTests
{
    private const string RecruitmentHref = "recruitment";

    [Fact]
    public void AppNavigationCatalog_ContainsRecruitmentEntryAtIndex08()
    {
        var entry = Assert.Single(AppNavigationCatalog.All, item => item.Href == RecruitmentHref);

        Assert.Equal("08", entry.Index);
        Assert.Equal("Scouting", entry.Label);
        Assert.Equal("Talent", entry.Kicker);
        Assert.Equal(NavLinkMatch.Prefix, entry.Match);

        // No leading slash: the nav link is built straight from Href.
        Assert.DoesNotContain("/", entry.Href);

        // Appended at the end, as the index implies.
        Assert.Equal(RecruitmentHref, AppNavigationCatalog.All[^1].Href);

        // Primary is All.Where(ShowInRail); the entry is useless if it is filtered out.
        Assert.Contains(AppNavigationCatalog.Primary, item => item.Href == RecruitmentHref);

        // The icon is injected as a MarkupString by MainLayout/NavMenu, so it has to be
        // the same self-contained inline SVG shape as every other entry.
        Assert.StartsWith("""<svg viewBox="0 0 24 24">""", entry.IconMarkup);
        Assert.EndsWith("</svg>", entry.IconMarkup);
    }

    [Fact]
    public void AppNavigationCatalog_RecruitmentDescription_HasNoAccentedCharacters()
    {
        var entry = Assert.Single(AppNavigationCatalog.All, item => item.Href == RecruitmentHref);

        // A blank description would vacuously satisfy the accent rule, and MainLayout
        // renders it as the page subtitle, so require a real sentence first.
        Assert.False(string.IsNullOrWhiteSpace(entry.Description));
        Assert.True(entry.Description.Length > 20, $"Description too short: '{entry.Description}'");

        Assert.Empty(AccentedCharactersIn(entry.Description));
    }

    [Fact]
    public void AppNavigationCatalog_AllHrefsAreUnique()
    {
        var hrefs = AppNavigationCatalog.All.Select(item => item.Href).ToList();

        // Guard against the test passing on a collection that lost its entries.
        Assert.True(hrefs.Count >= 8, $"Expected at least 8 navigation entries, found {hrefs.Count}.");

        // Routing resolves the current page by case-insensitive Href match
        // (MainLayout.CurrentNavigationItem), so uniqueness has to hold case-insensitively.
        var duplicates = hrefs
            .GroupBy(href => href, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        Assert.Empty(duplicates);
        Assert.DoesNotContain(hrefs, href => string.IsNullOrWhiteSpace(href));
    }

    [Fact]
    public void AppNavigationCatalog_AllIndexesAreUnique()
    {
        var indexes = AppNavigationCatalog.All.Select(item => item.Index).ToList();

        Assert.True(indexes.Count >= 8, $"Expected at least 8 navigation entries, found {indexes.Count}.");

        var duplicates = indexes
            .GroupBy(index => index)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        Assert.Empty(duplicates);

        // The indexes are display ordinals rendered in the rail, so the set must be the
        // gap-free two-digit sequence 01..N. This is what makes "08" the only correct
        // value for an eighth entry rather than an arbitrary label.
        var expected = Enumerable
            .Range(1, indexes.Count)
            .Select(ordinal => ordinal.ToString("00", CultureInfo.InvariantCulture))
            .ToList();

        Assert.Equal(expected, indexes.OrderBy(index => index, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Characters that decompose to a combining mark (so "é" and "ç"), plus any
    /// non-ASCII character left over — the two ways an accent reaches this file.
    /// </summary>
    private static IReadOnlyList<char> AccentedCharactersIn(string value)
    {
        var offenders = new List<char>();

        foreach (char character in value)
        {
            if (character > 127)
            {
                offenders.Add(character);
                continue;
            }

            string decomposed = character.ToString().Normalize(NormalizationForm.FormD);
            if (decomposed.Any(part => CharUnicodeInfo.GetUnicodeCategory(part) == UnicodeCategory.NonSpacingMark))
            {
                offenders.Add(character);
            }
        }

        return offenders;
    }
}
