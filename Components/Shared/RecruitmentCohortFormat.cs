namespace HandWStat.Components.Shared;

// ──────────────────────────────────────────────────────────────────────────────
// RecruitmentCohortFormat — the one place a cohort reading becomes text.
//
// RecruitmentCohort.TimeCoverage is double? so that no site can show a false
// "0 %" for a population with no played match to divide by.  That rule needs a
// single guard: the cohort bar and the page prose both read it from here, so it
// cannot be enforced in one of the two and lost in the other.
// ──────────────────────────────────────────────────────────────────────────────

public static class RecruitmentCohortFormat
{
    /// <summary>Text shown in place of a reading that is not available.</summary>
    public const string NotApplicable = "n/a";

    /// <summary>
    /// Playing-time coverage in [0, 1] rendered as a percentage, or
    /// <see cref="NotApplicable"/> when it is null.  Null is NotApplicable — no played
    /// match to divide by, or no current reading at all.  A measured zero is a measured
    /// value and still reads "0 %".
    /// </summary>
    public static string Coverage(double? coverage) =>
        coverage is null ? NotApplicable : $"{coverage.Value * 100d:0.#} %";
}
