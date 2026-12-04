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
}
