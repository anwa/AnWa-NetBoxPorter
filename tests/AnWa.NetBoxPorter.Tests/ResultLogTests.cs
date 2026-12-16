using AnWa.NetBoxPorter.Core.Import;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ResultLogTests
{
    [Fact]
    public void SuggestsAFileNameWithProfileAndTime()
    {
        var time = new DateTimeOffset(2026, 12, 16, 9, 5, 7, TimeSpan.FromHours(1));

        Assert.Equal("netboxporter-import-lab_2-20261216-090507.json", ResultLog.SuggestedFileName("lab 2", time));
    }

    [Theory]
    [InlineData(ApplyOutcome.Created, "created")]
    [InlineData(ApplyOutcome.NotRun, "notRun")]
    public void NamesOutcomesInCamelCase(ApplyOutcome outcome, string name)
    {
        Assert.Equal(name, ResultLog.OutcomeName(outcome));
    }
}
