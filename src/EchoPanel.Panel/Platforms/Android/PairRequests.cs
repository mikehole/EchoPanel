using Android.Content;
using EchoPanel.Core.Link;

namespace EchoPanel.Panel;

/// <summary>
/// A companion asking this Show to pair with it (<see cref="PairOffer"/>), sent by Add a Show over adb.
/// Kept until the page takes it, since <c>am start</c> may create the activity before the page exists.
/// </summary>
public static class PairRequests
{
    static string? pending;

    /// <summary>A request arrived; <see cref="Take"/> it.</summary>
    public static event Action? Requested;

    public static void From(Intent? intent)
    {
        var id = intent?.GetStringExtra(PairOffer.Extra);
        if (id is null) return;
        intent!.RemoveExtra(PairOffer.Extra); // not again when the activity is recreated
        if (!PairOffer.IsCompanionId(id)) return;
        pending = id;
        Requested?.Invoke();
    }

    /// <summary>The companion id asked for, once.</summary>
    public static string? Take()
    {
        var id = pending;
        pending = null;
        return id;
    }
}
