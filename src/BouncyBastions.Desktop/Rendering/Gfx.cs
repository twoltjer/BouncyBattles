using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>Drawing helpers: cached brushes and pens, color math, easing and text.</summary>
public static class Gfx
{
    private static readonly Dictionary<uint, IImmutableSolidColorBrush> Brushes = [];
    private static readonly Dictionary<(uint, double), IPen> Pens = [];
    private static readonly Dictionary<(string, double, bool), FormattedText> TextCache = [];

    public static readonly FontFamily FunFont = new("avares://BouncyBastions/Assets/Fonts#Fredoka");
    public static readonly Typeface Regular = new(FunFont, FontStyle.Normal, FontWeight.Medium);
    public static readonly Typeface Bold = new(FunFont, FontStyle.Normal, FontWeight.Bold);

    public static readonly Color Ink = Color.Parse("#3D2C4E");
    public static readonly Color Cream = Color.Parse("#FFF6E5");
    public static readonly Color White = Colors.White;

    public static Color C(uint argb) => Color.FromUInt32(argb);

    public static IBrush Brush(Color c)
    {
        uint key = c.ToUInt32();
        if (!Brushes.TryGetValue(key, out var b))
        {
            b = new ImmutableSolidColorBrush(c);
            Brushes[key] = b;
        }
        return b;
    }

    public static IBrush Brush(uint argb) => Brush(C(argb));

    public static IPen Pen(Color c, double thickness)
    {
        // Round thickness so the cache doesn't grow without bound when it animates.
        thickness = Math.Round(thickness * 4) / 4;
        var key = (c.ToUInt32(), thickness);
        if (!Pens.TryGetValue(key, out var p))
        {
            p = new ImmutablePen(c.ToUInt32(), thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            Pens[key] = p;
            if (Pens.Count > 4000)
                Pens.Clear();
        }
        return p;
    }

    public static IPen DashedPen(Color c, double thickness, double dash, double gap) =>
        new ImmutablePen(c.ToUInt32(), thickness, new ImmutableDashStyle([dash, gap], 0), PenLineCap.Round, PenLineJoin.Round);

    public static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t),
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }

    public static Color Lighten(Color c, double t) => Mix(c, Colors.White, t);
    public static Color Darken(Color c, double t) => Mix(c, Colors.Black, t);

    // --------------------------------------------------------------- easing

    public static double EaseOutElastic(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        const double c4 = 2 * Math.PI / 3;
        return Math.Pow(2, -10 * t) * Math.Sin((t * 10 - 0.75) * c4) + 1;
    }

    public static double EaseOutBack(double t)
    {
        t = Math.Clamp(t, 0, 1);
        const double c1 = 1.70158, c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }

    public static double EaseOutCubic(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    /// <summary>A damped wobble: starts at 1, decays to 0 while oscillating.</summary>
    public static double Wobble(double t, double frequency = 18, double decay = 7) =>
        t < 0 || t > 3 || double.IsNaN(t) ? 0 : Math.Exp(-decay * t) * Math.Cos(frequency * t);

    // ----------------------------------------------------------------- text

    public static FormattedText Text(string text, double size, Color color, bool bold = true)
    {
        var key = (text + "|" + color.ToUInt32(), size, bold);
        if (!TextCache.TryGetValue(key, out var ft))
        {
            ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                bold ? Bold : Regular, size, Brush(color));
            if (TextCache.Count > 3000)
                TextCache.Clear();
            TextCache[key] = ft;
        }
        return ft;
    }

    /// <summary>Draws text centered on a point, with an optional outline for legibility.</summary>
    public static void DrawCenteredText(DrawingContext ctx, string text, Point center, double size, Color color, Color? outline = null, bool bold = true)
    {
        var ft = Text(text, size, color, bold);
        var origin = new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2);
        if (outline is Color o)
        {
            var geo = ft.BuildGeometry(origin);
            if (geo != null)
            {
                ctx.DrawGeometry(null, Pen(o, Math.Max(2, size * 0.22)), geo);
                ctx.DrawGeometry(Brush(color), null, geo);
                return;
            }
        }
        ctx.DrawText(ft, origin);
    }

    /// <summary>A rounded "pill" label with text, centered on a point.</summary>
    public static void DrawPill(DrawingContext ctx, string text, Point center, double size, Color fill, Color textColor)
    {
        var ft = Text(text, size, textColor);
        double w = ft.Width + size * 1.1, h = ft.Height + size * 0.35;
        var rect = new Rect(center.X - w / 2, center.Y - h / 2, w, h);
        ctx.DrawRectangle(Brush(fill), null, rect, h / 2, h / 2);
        ctx.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    public static Point P(double x, double y) => new(x, y);
}
