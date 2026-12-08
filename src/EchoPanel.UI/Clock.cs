using System.ComponentModel;

namespace EchoPanel.UI;

/// <summary>One clock for every page, ticking on the UI thread. Bind with {x:Static local:Clock.Instance}.</summary>
public sealed class Clock : INotifyPropertyChanged
{
    public static Clock Instance { get; } = new();

    public string Time { get; private set; } = "";
    public string Date { get; private set; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Start(IDispatcher dispatcher)
    {
        Tick();
        dispatcher.StartTimer(TimeSpan.FromSeconds(1), () => { Tick(); return true; });
    }

    void Tick()
    {
        var now = DateTime.Now;
        var time = now.ToString("HH:mm");
        if (time == Time) return;
        Time = time;
        Date = now.ToString("dddd d MMMM");
        PropertyChanged?.Invoke(this, new(nameof(Time)));
        PropertyChanged?.Invoke(this, new(nameof(Date)));
    }
}
