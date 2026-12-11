using EchoPanel.Core;
using EchoPanel.Core.Weather;

namespace EchoPanel.UI.Views;

/// <summary>What a <see cref="Backdrop"/> draws, back to front.</summary>
public enum BackdropLayer
{
    /// <summary>The sky, which stays put.</summary>
    Sky,
    /// <summary>Live only: the sun, the moon and the stars.</summary>
    Lights,
    /// <summary>Live only: clouds.</summary>
    Clouds,
    /// <summary>The furthest hill.</summary>
    Far,
    Middle,
    /// <summary>The nearest hill.</summary>
    Near,
    /// <summary>Live only: rain, snow or fog, in front of the hills.</summary>
    Falling,
}

/// <summary>
/// One layer of the picture behind the pages, in the layout's <see cref="Style"/> (<see cref="Backdrops"/>).
/// Every layer but the sky is wider than the screen and drifts behind the pages as they are swiped, the
/// near ones faster than the far ones (<see cref="PanelView"/> moves them), which is what makes them look
/// far away. Each is drawn once for its size, style and sky, and only moved after that, which costs the
/// Show next to nothing.
/// </summary>
public sealed class Backdrop : GraphicsView, IDrawable
{
    public Backdrop()
    {
        Drawable = this;
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
    }

    public BackdropLayer Layer { get; set; } = BackdropLayer.Sky;

    /// <summary>The style to draw, one of <see cref="Backdrops"/>; Ocean for one this build doesn't know.</summary>
    public string? Style
    {
        get => style;
        set
        {
            if (Backdrops.Known(value) == Backdrops.Known(style)) return;
            style = value;
            Invalidate();
        }
    }
    string? style;

    /// <summary>The sky the Live style draws: the part of the day and the weather.</summary>
    public SkyConditions Sky
    {
        get => sky;
        set
        {
            if (value == sky) return;
            sky = value;
            if (Backdrops.Known(style) == Backdrops.Live) Invalidate();
        }
    }
    SkyConditions sky = new(SkyTime.Night, SkyWeather.Clear);

    /// <summary>How much of a screen this layer moves for each page swiped: the nearer, the more.</summary>
    public double Drift => Layer switch
    {
        BackdropLayer.Lights => 0.03,
        BackdropLayer.Clouds => 0.08,
        BackdropLayer.Far => 0.12,
        BackdropLayer.Middle => 0.28,
        BackdropLayer.Near => 0.50,
        BackdropLayer.Falling => 0.70,
        _ => 0,
    };

    /// <summary>A style: its sky, top to bottom, and its hills, back to front.</summary>
    sealed record Look(Color Top, Color Bottom, Ridge[] Hills);

    /// <summary>A hill (ridge): how far down its middle runs, how high it swings, how many waves to a screen, and its colour.</summary>
    sealed record Ridge(float Height, float Amplitude, float Waves, float Phase, Color Colour);

    // The hills' shapes, shared by the styles that don't need their own.
    static readonly (float Height, float Amplitude, float Waves, float Phase)[] Shapes =
        [(0.42f, 0.09f, 1.3f, 0.6f), (0.58f, 0.10f, 0.9f, 2.1f), (0.76f, 0.08f, 1.6f, 4.0f)];

    // Kept dark enough everywhere that a tile's text, and a dim tile's state line, still reads over it.
    static readonly Dictionary<string, Look?> Looks = new()
    {
        // Faint bands of light over a deep blue: the hills are lighter than the sky.
        [Backdrops.Ocean] = new(Color.FromArgb("#16263A"), Color.FromArgb("#203F5E"),
        [
            new(0.38f, 0.10f, 1.3f, 0.6f, Color.FromArgb("#0DA8CCF0")),
            new(0.55f, 0.12f, 0.9f, 2.1f, Color.FromArgb("#0FB4D4F5")),
            new(0.74f, 0.09f, 1.6f, 4.0f, Color.FromArgb("#0FC4DEF8")),
        ]),
        // An evening sky, plum above and amber low down, with hills darkening toward the front.
        [Backdrops.Dusk] = new(Color.FromArgb("#1E1830"), Color.FromArgb("#4A2E3E"),
        [
            new(0.46f, 0.08f, 1.1f, 1.2f, Color.FromArgb("#B83A2A40")),
            new(0.60f, 0.10f, 0.8f, 3.0f, Color.FromArgb("#D2251B2C")),
            new(0.78f, 0.07f, 1.4f, 5.1f, Color.FromArgb("#E6181220")),
        ]),
        // Near black, the "hills" bands of green and teal light high in the sky.
        [Backdrops.Aurora] = new(Color.FromArgb("#0B1016"), Color.FromArgb("#101A20"),
        [
            new(0.22f, 0.14f, 0.7f, 0.4f, Color.FromArgb("#1F3FD6A0")),
            new(0.36f, 0.12f, 1.0f, 2.6f, Color.FromArgb("#1A2FB8C8")),
            new(0.80f, 0.05f, 1.8f, 4.4f, Color.FromArgb("#F00A1014")),
        ]),
        // Dark green, layered wooded hills, each darker and nearer.
        [Backdrops.Forest] = new(Color.FromArgb("#142420"), Color.FromArgb("#1E3A2E"),
        [
            new(0.42f, 0.09f, 1.7f, 0.9f, Color.FromArgb("#8C2E5242")),
            new(0.58f, 0.10f, 1.2f, 2.7f, Color.FromArgb("#B4213D30")),
            new(0.76f, 0.08f, 2.1f, 4.6f, Color.FromArgb("#DC152A20")),
        ]),
        // Nothing drawn: the panel's own background shows.
        [Backdrops.Plain] = null,
    };

    /// <summary>The Live style's sky for the part of the day, before the weather greys it.</summary>
    static (Color Top, Color Bottom) SkyFor(SkyTime time) => time switch
    {
        SkyTime.Day => (Color.FromArgb("#24507A"), Color.FromArgb("#4A79A2")),
        SkyTime.Dawn => (Color.FromArgb("#232442"), Color.FromArgb("#7A5266")),
        SkyTime.Dusk => (Color.FromArgb("#22193A"), Color.FromArgb("#6E4040")),
        _ => (Color.FromArgb("#0E1626"), Color.FromArgb("#1B2D48")),
    };

    /// <summary>The Live style's look: the part of the day's sky, greyed by the weather, with hills darker than it.</summary>
    static Look LiveLook(SkyConditions sky)
    {
        var (top, bottom) = SkyFor(sky.Time);
        var night = sky.Time == SkyTime.Night;
        var (grey, amount) = sky.Weather switch
        {
            SkyWeather.Cloudy => (night ? "#1A1E26" : "#3A4350", 0.45f),
            SkyWeather.Fog => (night ? "#2A3038" : "#5A636E", 0.60f),
            SkyWeather.Rain => (night ? "#141A22" : "#26303B", 0.55f),
            SkyWeather.Snow => (night ? "#262C36" : "#56606C", 0.45f),
            SkyWeather.Storm => ("#12151B", 0.70f),
            _ => ("#000000", 0f),
        };
        top = Mix(top, Color.FromArgb(grey), amount);
        bottom = Mix(bottom, Color.FromArgb(grey), amount);

        // In fog the hills fade into it; otherwise each is darker than the sky, the nearest darkest.
        var fog = sky.Weather == SkyWeather.Fog;
        var hills = Shapes.Select((s, i) =>
        {
            var colour = Mix(bottom, Color.FromArgb("#05080C"), fog ? 0.10f + 0.10f * i : 0.22f + 0.16f * i)
                .WithAlpha(fog ? 0.35f + 0.15f * i : 0.92f);
            return new Ridge(s.Height, s.Amplitude, s.Waves, s.Phase, colour);
        }).ToArray();
        return new(top, bottom, hills);
    }

    static Color Mix(Color a, Color b, float amount) => new(
        a.Red + (b.Red - a.Red) * amount,
        a.Green + (b.Green - a.Green) * amount,
        a.Blue + (b.Blue - a.Blue) * amount,
        a.Alpha + (b.Alpha - a.Alpha) * amount);

    public void Draw(ICanvas canvas, RectF rect)
    {
        var live = Backdrops.Known(Style) == Backdrops.Live;
        if ((live ? LiveLook(Sky) : Looks[Backdrops.Known(Style)]) is not { } look) return;
        switch (Layer)
        {
            case BackdropLayer.Sky:
                canvas.SetFillPaint(new LinearGradientPaint
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops = [new PaintGradientStop(0, look.Top), new PaintGradientStop(1, look.Bottom)],
                }, rect);
                canvas.FillRectangle(rect);
                break;
            case BackdropLayer.Far or BackdropLayer.Middle or BackdropLayer.Near:
                DrawHill(canvas, rect, look.Hills[Layer - BackdropLayer.Far]);
                break;
            case BackdropLayer.Lights when live:
                DrawLights(canvas, rect, Sky);
                break;
            case BackdropLayer.Clouds when live:
                DrawClouds(canvas, rect, Sky);
                break;
            case BackdropLayer.Falling when live:
                DrawFalling(canvas, rect, Sky);
                break;
        }
    }

    /// <summary>How many screens' worth of width a layer is: what it scatters is counted per screen.</summary>
    static float Screens(RectF rect) => Math.Max(1f, rect.Width / Math.Max(1f, rect.Height * 2f));

    static void DrawHill(ICanvas canvas, RectF rect, Ridge hill)
    {
        // The hill rolls across the whole width, so it keeps its shape however far it has drifted.
        var path = new PathF();
        var top = rect.Height * hill.Height;
        var swing = rect.Height * hill.Amplitude;
        // Waves are counted per screen's worth of width, so a wider layer has more of them, not wider ones.
        var screens = Screens(rect);
        const int steps = 48;
        path.MoveTo(rect.Left, rect.Bottom);
        for (var i = 0; i <= steps * screens; i++)
        {
            var x = rect.Left + rect.Width * i / (steps * screens);
            var t = (x - rect.Left) / (rect.Height * 2f);
            path.LineTo(x, top + swing * MathF.Sin(t * hill.Waves * MathF.Tau + hill.Phase));
        }
        path.LineTo(rect.Right, rect.Bottom);
        path.Close();
        canvas.FillColor = hill.Colour;
        canvas.FillPath(path);
    }

    /// <summary>
    /// The sun by day, a low glow at dawn and dusk, the moon and stars at night; hidden by thick weather.
    /// The sun and moon sit above the home page's clock, the open sky between its text and the tiles.
    /// </summary>
    static void DrawLights(ICanvas canvas, RectF rect, SkyConditions sky)
    {
        if (sky.Weather is SkyWeather.Fog or SkyWeather.Rain or SkyWeather.Storm or SkyWeather.Snow) return;
        var h = rect.Height;
        var cloudy = sky.Weather == SkyWeather.Cloudy;
        switch (sky.Time)
        {
            case SkyTime.Night:
                // The same stars every time: a fixed seed.
                var random = new Random(7);
                var stars = (int)((cloudy ? 18 : 70) * Screens(rect));
                for (var i = 0; i < stars; i++)
                {
                    var x = rect.Left + (float)random.NextDouble() * rect.Width;
                    var y = (float)random.NextDouble() * h * 0.55f;
                    var r = 0.6f + (float)random.NextDouble() * 0.9f;
                    canvas.FillColor = Colors.White.WithAlpha(0.25f + (float)random.NextDouble() * 0.5f);
                    canvas.FillCircle(x, y, r);
                }
                Glow(canvas, h * 0.62f, h * 0.14f, h * 0.16f, Color.FromArgb("#DDE6F2"), cloudy ? 0.05f : 0.10f);
                canvas.FillColor = Color.FromArgb("#E6ECF4").WithAlpha(cloudy ? 0.45f : 0.85f);
                canvas.FillCircle(h * 0.62f, h * 0.14f, h * 0.04f);
                break;
            case SkyTime.Day:
                Glow(canvas, h * 0.62f, h * 0.14f, h * 0.42f, Color.FromArgb("#FFF0B8"), cloudy ? 0.12f : 0.30f);
                if (!cloudy)
                {
                    canvas.FillColor = Color.FromArgb("#FFF6DA").WithAlpha(0.9f);
                    canvas.FillCircle(h * 0.62f, h * 0.14f, h * 0.05f);
                }
                break;
            default:
                // Dawn and dusk: the sun just under the hills, lighting the sky above them.
                Glow(canvas, h * 1.2f, h * 0.62f, h * 0.6f, Color.FromArgb("#FFB070"), cloudy ? 0.18f : 0.38f);
                break;
        }
    }

    static void Glow(ICanvas canvas, float x, float y, float radius, Color colour, float strength)
    {
        var area = new RectF(x - radius, y - radius, radius * 2, radius * 2);
        // On Android a gradient stays the fill until the state is restored: the moon after it would be drawn in it.
        canvas.SaveState();
        canvas.SetFillPaint(new RadialGradientPaint
        {
            Center = new Point(0.5, 0.5),
            Radius = 0.5,
            GradientStops = [new PaintGradientStop(0, colour.WithAlpha(strength)), new PaintGradientStop(1, colour.WithAlpha(0))],
        }, area);
        canvas.FillEllipse(area);
        canvas.RestoreState();
    }

    /// <summary>Soft clouds across the sky: a few when it is cloudy, more and darker in rain and storms.</summary>
    static void DrawClouds(ICanvas canvas, RectF rect, SkyConditions sky)
    {
        var perScreen = sky.Weather switch
        {
            SkyWeather.Cloudy => 5,
            SkyWeather.Rain or SkyWeather.Snow => 7,
            SkyWeather.Storm => 8,
            _ => sky.Time is SkyTime.Dawn or SkyTime.Dusk ? 2 : 0,
        };
        if (perScreen == 0) return;
        var h = rect.Height;
        var colour = sky.Weather == SkyWeather.Storm ? Color.FromArgb("#080A0E").WithAlpha(0.35f)
            : sky.Time == SkyTime.Night ? Color.FromArgb("#C8D0DC").WithAlpha(0.045f)
            : Colors.White.WithAlpha(0.10f);
        var random = new Random(11);
        var clouds = (int)(perScreen * Screens(rect));
        for (var c = 0; c < clouds; c++)
        {
            var cx = rect.Left + (float)random.NextDouble() * rect.Width;
            var cy = h * (0.08f + (float)random.NextDouble() * 0.32f);
            var size = h * (0.10f + (float)random.NextDouble() * 0.08f);
            // A cloud: one outline, a gently rounded base and a top of puffs that run into each other.
            // Drawn as overlapping ellipses instead, Android lit each overlap twice.
            const int puffs = 4;
            var width = size * 3.6f;
            var left = cx - width / 2;
            var right = left + width;
            var baseY = cy + size * 0.35f;
            var cloud = new PathF();
            cloud.MoveTo(left, baseY);
            var step = width / puffs;
            for (var p = 0; p < puffs; p++)
            {
                // The middle puffs rise highest; between puffs the outline dips, but not to the base.
                var rise = size * (0.7f + 0.5f * (1 - Math.Abs(p - (puffs - 1) / 2f) / puffs * 2)) * (0.85f + (float)random.NextDouble() * 0.3f);
                var x0 = left + step * p;
                var endY = p == puffs - 1 ? baseY : baseY - size * 0.45f;
                cloud.CurveTo(x0 - step * 0.15f, baseY - rise, x0 + step * 1.15f, baseY - rise, x0 + step, endY);
            }
            cloud.CurveTo(right - width * 0.25f, baseY + size * 0.2f, left + width * 0.25f, baseY + size * 0.2f, left, baseY);
            cloud.Close();
            canvas.FillColor = colour;
            canvas.FillPath(cloud);
        }
    }

    /// <summary>Rain as fine slanting streaks, snow as soft flakes, fog as pale bands, in front of the hills.</summary>
    static void DrawFalling(ICanvas canvas, RectF rect, SkyConditions sky)
    {
        var h = rect.Height;
        var random = new Random(23);
        var screens = Screens(rect);
        switch (sky.Weather)
        {
            case SkyWeather.Rain or SkyWeather.Storm:
                canvas.StrokeColor = Color.FromArgb("#C8D8EC").WithAlpha(sky.Weather == SkyWeather.Storm ? 0.16f : 0.12f);
                canvas.StrokeSize = 1;
                var drops = (int)((sky.Weather == SkyWeather.Storm ? 220 : 150) * screens);
                for (var i = 0; i < drops; i++)
                {
                    var x = rect.Left + (float)random.NextDouble() * rect.Width;
                    var y = (float)random.NextDouble() * h;
                    var length = h * (0.025f + (float)random.NextDouble() * 0.02f);
                    canvas.DrawLine(x, y, x - length * 0.3f, y + length);
                }
                break;
            case SkyWeather.Snow:
                var flakes = (int)(90 * screens);
                for (var i = 0; i < flakes; i++)
                {
                    var x = rect.Left + (float)random.NextDouble() * rect.Width;
                    var y = (float)random.NextDouble() * h;
                    canvas.FillColor = Colors.White.WithAlpha(0.3f + (float)random.NextDouble() * 0.35f);
                    canvas.FillCircle(x, y, 1f + (float)random.NextDouble() * 1.6f);
                }
                break;
            case SkyWeather.Fog:
                var bands = (int)(4 * screens);
                for (var i = 0; i < bands; i++)
                {
                    var x = rect.Left + (float)random.NextDouble() * rect.Width;
                    var y = h * (0.45f + (float)random.NextDouble() * 0.45f);
                    var w = h * (1.2f + (float)random.NextDouble());
                    canvas.FillColor = Color.FromArgb("#D8DEE6").WithAlpha(0.07f);
                    canvas.FillEllipse(x - w / 2, y - h * 0.06f, w, h * 0.12f);
                }
                break;
        }
    }
}
