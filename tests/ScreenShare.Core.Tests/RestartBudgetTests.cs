using ScreenShare.Core.Playback;
using Xunit;

namespace ScreenShare.Core.Tests;

public class RestartBudgetTests
{
    private static TimeSpan S(int value) => TimeSpan.FromSeconds(value);

    [Fact]
    public void RefusesOnceTheLimitIsReachedInsideTheWindow()
    {
        var budget = new RestartBudget(3, S(10));

        Assert.True(budget.TrySpend(S(0)));
        Assert.True(budget.TrySpend(S(1)));
        Assert.True(budget.TrySpend(S(2)));
        Assert.False(budget.TrySpend(S(3)));
    }

    [Fact]
    public void OldRestarts_ExpireAfterTheWindow()
    {
        var budget = new RestartBudget(1, S(10));

        Assert.True(budget.TrySpend(S(0)));
        Assert.False(budget.TrySpend(S(10)));
        Assert.True(budget.TrySpend(S(11)));
    }
}
