using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>How long the listener loop waits between failed accepts, and that a stop ends the wait.</summary>
public class AcceptBackoffTests
{
    [Fact]
    public void Failed_RetriesTheFirstAtOnce_ThenDoublesUpToTheLongest()
    {
        var backoff = new AcceptBackoff();
        var waits = Enumerable.Range(0, 10).Select(_ => backoff.Failed().TotalMilliseconds).ToArray();
        Assert.Equal(new double[] { 0, 100, 200, 400, 800, 1600, 3200, 5000, 5000, 5000 }, waits);
        Assert.Equal(10, backoff.Failures);
    }

    [Fact]
    public void Succeeded_MakesTheNextFailureAFirstOneAgain()
    {
        var backoff = new AcceptBackoff();
        for (int i = 0; i < 5; i++) backoff.Failed();

        backoff.Succeeded();

        Assert.Equal(0, backoff.Failures);
        Assert.Equal(TimeSpan.Zero, backoff.Failed());
        Assert.Equal(AcceptBackoff.Shortest, backoff.Failed());
    }

    [Fact]
    public void DelayAfter_AVeryLongRunOfFailures_StaysAtTheLongest()
    {
        Assert.Equal(AcceptBackoff.Longest, AcceptBackoff.DelayAfter(int.MaxValue));
    }

    [Fact]
    public async Task WaitAsync_IsEndedByAStop_NotByTheDelay()
    {
        using var stop = new CancellationTokenSource();
        var wait = AcceptBackoff.WaitAsync(TimeSpan.FromHours(1), stop.Token);
        Assert.False(wait.IsCompleted);

        stop.Cancel();

        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(TimeSpan.FromSeconds(30))));
        Assert.False(await wait);
    }

    [Fact]
    public async Task WaitAsync_AfterAStop_DoesNotAskForAnotherAccept()
    {
        Assert.False(await AcceptBackoff.WaitAsync(TimeSpan.Zero, new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task WaitAsync_NoDelay_IsOverAtOnce()
    {
        var wait = AcceptBackoff.WaitAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.True(wait.IsCompleted);
        Assert.True(await wait);
    }
}
