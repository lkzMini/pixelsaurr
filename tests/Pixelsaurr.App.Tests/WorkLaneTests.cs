using Pixelsaurr.App.Services;

namespace Pixelsaurr.App.Tests;

public class WorkLaneTests
{
    [Fact]
    public async Task No_more_than_its_width_runs_at_once_and_a_failure_frees_its_place()
    {
        var lane = new WorkLane(2);
        var (running, most) = (0, 0);
        var gate = new Lock();
        var work = Enumerable.Range(0, 12).Select(n => lane.RunAsync(
            () =>
            {
                lock (gate)
                {
                    most = Math.Max(most, ++running);
                }

                Thread.Sleep(5);
                lock (gate)
                {
                    running--;
                }

                return n % 3 == 0 ? throw new InvalidOperationException() : n;
            },
            TestContext.Current.CancellationToken)).ToList();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.WhenAll(work));

        Assert.Equal(2, most);
        Assert.Equal(8, work.Count(t => t.IsCompletedSuccessfully));
    }

    [Fact]
    public async Task Work_still_waiting_can_be_cancelled()
    {
        var lane = new WorkLane(1);
        using var release = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var first = lane.RunAsync(() => { release.Wait(); return 1; }, TestContext.Current.CancellationToken);
        var second = lane.RunAsync(() => 2, cancellation.Token);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        release.Set();

        Assert.Equal(1, await first);
        Assert.Equal(3, await lane.RunAsync(() => 3, TestContext.Current.CancellationToken));
    }
}
