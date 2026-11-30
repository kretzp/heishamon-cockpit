using Xunit;

namespace Cockpit.Integration;

public sealed class WriteLimiterTests
{
    [Fact]
    public void SharedBudgetIsNotEvictedAfterAnIdleHttpRequest()
    {
        using var budget = new CockpitWriteLimiter();
        using (var lease = budget.Limiter.AttemptAcquire()) Assert.True(lease.IsAcquired);
        Assert.Null(budget.Limiter.IdleDuration);
    }

    [Fact]
    public void DisposingHttpPartitionDoesNotDisposeOrResetSharedMcpBudget()
    {
        using var budget = new CockpitWriteLimiter();
        using (var lease = budget.Limiter.AttemptAcquire(29)) Assert.True(lease.IsAcquired);
        budget.Limiter.Dispose();
        using var remaining = budget.Limiter.AttemptAcquire();
        Assert.True(remaining.IsAcquired);
        using var rejected = budget.Limiter.AttemptAcquire();
        Assert.False(rejected.IsAcquired);
    }

    [Fact]
    public async Task DisposingHttpPartitionAsynchronouslyPreservesSharedBudget()
    {
        using var budget = new CockpitWriteLimiter();
        using (var lease = await budget.Limiter.AcquireAsync(29)) Assert.True(lease.IsAcquired);
        await budget.Limiter.DisposeAsync();
        using var remaining = await budget.Limiter.AcquireAsync();
        Assert.True(remaining.IsAcquired);
        using var rejected = await budget.Limiter.AcquireAsync();
        Assert.False(rejected.IsAcquired);
    }

    [Fact]
    public void DisposingBudgetOwnerStopsFurtherRequests()
    {
        var budget = new CockpitWriteLimiter();
        budget.Dispose();
        Assert.Throws<ObjectDisposedException>(() => budget.Limiter.AttemptAcquire());
    }
}
