namespace EchoPanel.Core.Prompts;

public enum PromptJobState
{
    /// <summary>Being handed to Home Assistant.</summary>
    Sending,
    /// <summary>With the agent; no answer yet.</summary>
    Working,
    /// <summary>The answer came and hasn't been put away.</summary>
    Done,
    /// <summary>Nothing came within <see cref="PromptJobs.AnswerWait"/>. An answer may still come.</summary>
    NoAnswer,
    /// <summary>Home Assistant couldn't be asked, or refused.</summary>
    Failed,
}

/// <summary>Where one tile's prompt has got to.</summary>
public sealed record PromptJob(string TileId, PromptJobState State, DateTime Started, string? Answer = null, DateTime? AnsweredAt = null)
{
    /// <summary>The tile is drawn lit: something is happening, or an answer is waiting to be read.</summary>
    public bool Lit => State is PromptJobState.Sending or PromptJobState.Working or PromptJobState.Done;

    /// <summary>The tile's state line.</summary>
    public string Text => State switch
    {
        PromptJobState.Sending => "Sending…",
        PromptJobState.Working => "Working…",
        PromptJobState.Done => "Answer ready",
        PromptJobState.NoAnswer => "No answer yet",
        _ => "Couldn't send",
    };
}

/// <summary>
/// The prompt jobs on a Show, by tile id. A tile with no job is ready. Kept apart from the tiles, so
/// a layout pushed while a job is working draws the new tiles with the same states.
/// </summary>
public sealed class PromptJobs
{
    /// <summary>How long a tile says it is working before it says there is no answer yet.</summary>
    public static readonly TimeSpan AnswerWait = TimeSpan.FromMinutes(5);

    readonly Dictionary<string, PromptJob> jobs = new(StringComparer.Ordinal);

    public PromptJob? Of(string tileId) => jobs.GetValueOrDefault(tileId);

    public void Sending(string tileId, DateTime now) => jobs[tileId] = new PromptJob(tileId, PromptJobState.Sending, now);

    /// <summary>Home Assistant took the prompt, or didn't.</summary>
    public void Sent(string tileId, bool ok)
    {
        if (Of(tileId) is { State: PromptJobState.Sending } job)
            jobs[tileId] = job with { State = ok ? PromptJobState.Working : PromptJobState.Failed };
    }

    /// <summary>The answer came: done, whatever the tile was doing, even if it had stopped waiting.</summary>
    public PromptJob Answered(PromptAnswer answer, DateTime now) =>
        jobs[answer.TileId] = new PromptJob(answer.TileId, PromptJobState.Done, Of(answer.TileId)?.Started ?? now, answer.Message, now);

    /// <summary>Jobs working for <see cref="AnswerWait"/> or longer now say there is no answer yet; returns their tiles.</summary>
    public IReadOnlyList<string> Expire(DateTime now)
    {
        var expired = jobs.Values.Where(j => j.State == PromptJobState.Working && now - j.Started >= AnswerWait).ToList();
        foreach (var job in expired) jobs[job.TileId] = job with { State = PromptJobState.NoAnswer };
        return expired.Select(j => j.TileId).ToList();
    }

    /// <summary>The answer was read, or the failure seen: the tile is ready again.</summary>
    public void Seen(string tileId)
    {
        if (Of(tileId) is { State: PromptJobState.Done or PromptJobState.Failed }) jobs.Remove(tileId);
    }
}
