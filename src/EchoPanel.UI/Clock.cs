using System.ComponentModel;

namespace EchoPanel.UI;

/// <summary>One clock for every page, ticking on the UI thread. Bind with {x:Static local:Clock.Instance}.</summary>
public sealed class Clock : INotifyPropertyChanged
{
    public static Clock Instance { get; } = new();

    public string Time { get; private set; } = "";
    public string Date { get; private set; } = "";

    bool use24Hour = true;

    /// <summary>"21:05" or "9:05". A wall clock this size reads fine without am/pm.</summary>
    public bool Use24Hour
    {
        get => use24Hour;
        set
        {
            if (use24Hour == value) return;
            use24Hour = value;
            Tick(force: true);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Start(IDispatcher dispatcher)
    {
        Tick();
        dispatcher.StartTimer(TimeSpan.FromSeconds(1), () => { Tick(); return true; });
    }

    void Tick(bool force = false)
    {
        var now = DateTime.Now;
        var time = now.ToString(Use24Hour ? "HH:mm" : "h:mm");
        if (time == Time && !force) return;
        Time = time;
        Date = now.ToString("dddd d MMMM");
        PropertyChanged?.Invoke(this, new(nameof(Time)));
        PropertyChanged?.Invoke(this, new(nameof(Date)));
    }
}
