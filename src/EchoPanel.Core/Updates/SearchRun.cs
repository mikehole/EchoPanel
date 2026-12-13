namespace EchoPanel.Core.Updates;

/// <summary>
/// The results of the current search, safe to add to from many threads: starting a search cancels the one
/// before and clears its results, results from a cancelled search are ignored, and each key appears once.
/// </summary>
public sealed class SearchRun<T>
{
    readonly Lock gate = new();
    readonly List<T> items = [];
    readonly HashSet<string> keys = [];
    CancellationTokenSource current = new();

    /// <summary>Cancels the search before, clears its results and returns the new search's token.</summary>
    public CancellationToken Start()
    {
        lock (gate)
        {
            current.Cancel();
            current.Dispose();
            current = new CancellationTokenSource();
            items.Clear();
            keys.Clear();
            return current.Token;
        }
    }

    /// <summary>Stops the current search, keeping what it found.</summary>
    public void Stop()
    {
        lock (gate) current.Cancel();
    }

    /// <summary>Adds a result of the search <paramref name="run"/>; false when that search was cancelled or the key is already there.</summary>
    public bool Add(CancellationToken run, string key, T item)
    {
        lock (gate)
        {
            if (run.IsCancellationRequested || run != current.Token || !keys.Add(key)) return false;
            items.Add(item);
            return true;
        }
    }

    public IReadOnlyList<T> Items
    {
        get { lock (gate) return [.. items]; }
    }
}
