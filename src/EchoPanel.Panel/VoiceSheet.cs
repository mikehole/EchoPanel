using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Panel;

/// <summary>
/// What a voice tile shows while it works, over the dimmed page: its icon and what it's doing (listening,
/// with a level that moves with the voice; thinking; speaking), and for Dictate what was heard, with a
/// choice of typing it or not. A tap anywhere stops it and closes it (for the Assistant, that is the
/// action button: it ends the conversation), except while it asks that choice, when only its two buttons
/// answer; it closes itself when the work is done.
/// </summary>
/// <summary>What the person chose when asked to go ahead with what was heard.</summary>
public enum Typing { Cancel, Type, TypeAndEnter }

public sealed class VoiceSheet : ContentView
{
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);
    /// <summary>How long it waits for an answer to <see cref="Confirm"/> before taking it as no.</summary>
    static readonly TimeSpan ConfirmWait = TimeSpan.FromSeconds(30);

    readonly IconView icon = new() { Size = 40, HorizontalOptions = LayoutOptions.Center };
    readonly Label status = new()
    {
        FontFamily = "OpenSansSemibold", FontSize = 24, TextColor = Theme.Text, HorizontalTextAlignment = TextAlignment.Center,
    };
    readonly BoxView level = new() { HeightRequest = 6, CornerRadius = 3, HorizontalOptions = LayoutOptions.Center, WidthRequest = 0 };
    readonly Label heard = new()
    {
        FontSize = 18, TextColor = Theme.TextSecondary, HorizontalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.WordWrap, FontAttributes = FontAttributes.Italic,
    };
    readonly HorizontalStackLayout choices;
    readonly IDispatcherTimer closer, unanswered;
    TaskCompletionSource<Typing>? confirming;
    readonly List<Button> primaryChoices = [];
    /// <summary>Taps before this are ignored: the tap that opened it, or a button press reaching the card too.</summary>
    DateTime ignoreTapsUntil;
    Color accent = Theme.Teal;

    /// <summary>The person tapped to stop: cancel whatever is going on.</summary>
    public event Action? Stopped;

    public VoiceSheet()
    {
        IsVisible = false;
        closer = Dispatcher.CreateTimer();
        closer.IsRepeating = false;
        closer.Tick += (_, _) => Close();
        unanswered = Dispatcher.CreateTimer();
        unanswered.IsRepeating = false;
        unanswered.Interval = ConfirmWait;
        unanswered.Tick += (_, _) => Answer(Typing.Cancel);

        choices = new HorizontalStackLayout
        {
            Spacing = 12, HorizontalOptions = LayoutOptions.Center, IsVisible = false, Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                Choice("Cancel", primary: false, Typing.Cancel),
                Choice("Type it", primary: true, Typing.Type),
                Choice("Type it & press Enter", primary: true, Typing.TypeAndEnter),
            },
        };

        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Padding = new Thickness(36, 28),
            WidthRequest = 680,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 14,
                Children =
                {
                    icon, status,
                    new Grid { HeightRequest = 6, WidthRequest = 240, HorizontalOptions = LayoutOptions.Center, Children = { level } },
                    heard, choices,
                },
            },
        };
        var backdrop = new Grid { BackgroundColor = Color.FromArgb("#D90F1317"), Children = { card } };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (DateTime.UtcNow < ignoreTapsUntil || confirming is not null) return;
            Stopped?.Invoke();
            Close();
        };
        backdrop.GestureRecognizers.Add(tap);
        card.GestureRecognizers.Add(tap);
        Content = backdrop;
    }

    public void Open(TileState tile) => Open(tile.Icon, tile.Accent);

    public bool IsOpen => IsVisible;

    public void Open(string? iconName, Color tileAccent)
    {
        closer.Stop();
        Answer(Typing.Cancel);
        ignoreTapsUntil = DateTime.UtcNow + Settle;
        accent = tileAccent;
        foreach (var choice in primaryChoices) choice.BackgroundColor = Theme.Tint(accent, 0.3f);
        icon.Icon = iconName;
        icon.Color = Theme.Soft(accent);
        level.Color = accent;
        heard.Text = "";
        IsVisible = true;
    }

    /// <summary>What it's doing, in a word or two: "Listening…".</summary>
    public void Show(string doing, bool listening = false)
    {
        closer.Stop();
        status.Text = doing;
        status.TextColor = Theme.Text;
        level.IsVisible = listening;
        if (!listening) level.WidthRequest = 0;
    }

    /// <summary>The loudness, 0 to 1, while listening.</summary>
    public void Level(double loudness) => level.WidthRequest = 240 * Math.Clamp(loudness, 0, 1);

    public void Heard(string text) => heard.Text = $"“{text}”";

    /// <summary>
    /// Asks whether to go ahead with what was heard: type it, type it and press Enter, or
    /// <see cref="Typing.Cancel"/>, which is also the answer to no answer within <see cref="ConfirmWait"/>, or
    /// to the sheet closing or being opened again meanwhile.
    /// </summary>
    public Task<Typing> Confirm(string doing)
    {
        Answer(Typing.Cancel);
        Show(doing);
        var asked = confirming = new TaskCompletionSource<Typing>(TaskCreationOptions.RunContinuationsAsynchronously);
        choices.IsVisible = true;
        unanswered.Start();
        return asked.Task;
    }

    void Answer(Typing answer)
    {
        unanswered.Stop();
        choices.IsVisible = false;
        if (confirming is not { } asked) return;
        confirming = null;
        ignoreTapsUntil = DateTime.UtcNow + Settle;
        asked.TrySetResult(answer);
    }

    Button Choice(string text, bool primary, Typing answer)
    {
        var button = new Button
        {
            Text = text,
            FontSize = 18,
            BackgroundColor = primary ? Theme.Tint(accent, 0.3f) : Theme.Background,
            TextColor = Theme.Text,
            CornerRadius = 14,
            Padding = new Thickness(22, 12),
            MinimumWidthRequest = 140,
        };
        button.Clicked += (_, _) => Answer(answer);
        if (primary) primaryChoices.Add(button);
        return button;
    }

    /// <summary>Something went wrong: says what, and closes after long enough to read it.</summary>
    public void Problem(string message)
    {
        level.IsVisible = false;
        status.Text = message;
        status.TextColor = Theme.Coral;
        CloseIn(TimeSpan.FromSeconds(Math.Clamp(message.Length / 12.0, 6, 30)));
    }

    /// <summary>Closes after <paramref name="wait"/> unless something opens it again first.</summary>
    public void CloseIn(TimeSpan wait)
    {
        closer.Stop();
        closer.Interval = wait;
        closer.Start();
    }

    public void Close()
    {
        closer.Stop();
        Answer(Typing.Cancel);
        IsVisible = false;
    }
}
