namespace Pixelsaurr.App.Services;

/// <summary>
/// Runs heavy background work a few pieces at a time, below the priority of playback. A project with fifty files would
/// otherwise read them all at once and leave nothing for the sound and the picture being played.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The semaphore holds nothing to release: its wait handle is never used.")]
public sealed class WorkLane(int width)
{
    private readonly SemaphoreSlim _slots = new(width, width);

    /// <summary>Waits for a turn and runs <paramref name="work"/> on its own thread.</summary>
    public async Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Factory.StartNew(
                () =>
                {
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    return work();
                },
                cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
        }
        finally
        {
            _slots.Release();
        }
    }
}
