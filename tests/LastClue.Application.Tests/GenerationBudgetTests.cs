using LastClue.Application.Cases;

namespace LastClue.Application.Tests;

public sealed class GenerationBudgetTests
{
    [Fact]
    public void The_ai_budget_is_thirty_seconds_and_the_lease_outlasts_it()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), GenerationBudget.AiBudget);
        // A worker must keep its lease for the whole provider call, or another worker could claim the job mid-call.
        Assert.True(GenerationBudget.LeaseDuration > GenerationBudget.AiBudget);
    }
}
