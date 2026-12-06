using HandWStat.Models.Recruitment;

namespace HandWStat.Tests.Unit;

// Task 1 — Recruitment data contracts unit tests

public class RecruitmentModelsTests
{
    [Fact]
    public void RecruitmentModel_WithoutValidClustering_HasNoProfilesButKeepsScaledMatrix()
    {
        var model = RecruitmentTestData.ModelWithoutClustering(rowCount: 12);
        Assert.Null(model.KSelection.K);
        Assert.Empty(model.Profiles);
        Assert.Equal(12, model.Scaled.Values.Length);
    }

    /// <summary>
    /// The predicate both the Similarite and the Recherche sub-tabs gate one filter on.
    /// It lives here, on the model, so that there is one of it; the three conditions are
    /// removed one at a time below, so dropping any of them from the predicate fails
    /// exactly one assertion.
    /// </summary>
    [Fact]
    public void RecruitmentModel_HasUsableClustering_NeedsAKProfilesAndAMatchingClusterOfRow()
    {
        // ModelWithoutClustering already sizes ClusterOfRow to the cohort, so adding a k
        // and a profile is all it takes to make the clustering usable.
        RecruitmentModel usable = RecruitmentTestData.ModelWithoutClustering(rowCount: 12) with
        {
            KSelection = new KSelection(2, 0.5, []),
            Profiles = [Profile(0), Profile(1)],
            ClusterOfRow = Enumerable.Range(0, 12).Select(row => row % 2).ToArray()
        };

        Assert.True(usable.HasUsableClustering);

        // No k selected: the legitimate "no valid clustering" reading.
        Assert.False((usable with { KSelection = new KSelection(null, 0.0, []) }).HasUsableClustering);

        // A k with no profile names no group, so no criterion can be built on it.
        Assert.False((usable with { Profiles = [] }).HasUsableClustering);

        // One row short of the cohort: read by position, ClusterOfRow would pair a player
        // with another player's cluster or step off the array.
        Assert.False(
            (usable with { ClusterOfRow = Enumerable.Repeat(0, 11).ToArray() }).HasUsableClustering);
    }

    private static ClusterProfile Profile(int clusterId) =>
        new(clusterId, $"Profil {clusterId}", 6, [], new Dictionary<string, double>(), []);
}
