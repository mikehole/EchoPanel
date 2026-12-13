namespace EchoPanel.Core.Adb;

/// <summary>
/// One adb session at a time from this PC: an install from Add a Show waits for a Show update in progress,
/// and the other way round, rather than two sessions installing over each other.
/// </summary>
public sealed class AdbSessionGate
{
    readonly SemaphoreSlim one = new(1, 1);

    /// <summary>Runs <paramref name="work"/> once no other session is running; <paramref name="onWaiting"/> is called first if it has to wait.</summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, Action onWaiting, CancellationToken ct)
    {
        if (!await one.WaitAsync(0, ct))
        {
            onWaiting();
            await one.WaitAsync(ct);
        }
        try { return await work(ct); }
        finally { one.Release(); }
    }

    public Task RunAsync(Func<CancellationToken, Task> work, Action onWaiting, CancellationToken ct) =>
        RunAsync(async c => { await work(c); return true; }, onWaiting, ct);
}
