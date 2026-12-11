using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BouncyBastions.Core;
using static BouncyBastions.Desktop.Rendering.Gfx;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>Animated menu background: a bouncing title over a parade of blobs.</summary>
public sealed class MenuBackdrop : Control
{
    private const string Title = "Bouncy Bastions";
    private static readonly Color[] LetterColors =
        [Color.Parse("#FF5D8F"), Color.Parse("#FFB703"), Color.Parse("#3DBE6C"), Color.Parse("#4D96FF"), Color.Parse("#C77DFF")];

    private TopLevel? _top;
    private TimeSpan? _start;
    private double _time;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.RequestAnimationFrame(Tick);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _top = null;
    }

    private void Tick(TimeSpan t)
    {
        if (_top is null)
            return;
        _start ??= t;
        _time = (t - _start.Value).TotalSeconds;
        InvalidateVisual();
        _top.RequestAnimationFrame(Tick);
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        ctx.FillRectangle(Brush(Color.Parse("#FFF0D6")), new Rect(Bounds.Size));

        // Big soft polka dots
        for (int i = 0; i < 14; i++)
        {
            double x = (i * 173.3 % 1) * w + ((i * 97) % w);
            double y = ((i * 61) % 100) / 100.0 * h * 0.7 + Math.Sin(_time * 0.6 + i) * 10;
            ctx.DrawEllipse(Brush(WithAlpha(LetterColors[i % LetterColors.Length], 0.12)), null, new Point(x % w, y), 40 + i % 4 * 18, 40 + i % 4 * 18);
        }

        // Hills
        ctx.DrawEllipse(Brush(Color.Parse("#B7E4A0")), null, new Point(w * 0.2, h * 1.05), w * 0.45, h * 0.3);
        ctx.DrawEllipse(Brush(Color.Parse("#A6DB8E")), null, new Point(w * 0.8, h * 1.08), w * 0.5, h * 0.32);

        // Title: each letter bounces on its own beat
        double size = Math.Clamp(w / 12, 36, 96);
        double x0 = w / 2 - Title.Length * size * 0.27;
        double cx = x0;
        for (int i = 0; i < Title.Length; i++)
        {
            char ch = Title[i];
            var ft = Text(ch.ToString(), size, LetterColors[i % LetterColors.Length]);
            double hop = Math.Abs(Math.Sin(_time * 3 + i * 0.45)) * size * 0.18;
            double squash = 1 + 0.08 * Math.Cos(_time * 6 + i * 0.9);
            var origin = new Point(cx, h * 0.1 - hop);
            using (ctx.PushTransform(Matrix.CreateTranslation(-origin.X - ft.Width / 2, -origin.Y - ft.Height)
                                     * Matrix.CreateScale(2 - squash, squash)
                                     * Matrix.CreateTranslation(origin.X + ft.Width / 2, origin.Y + ft.Height)))
            {
                var geo = ft.BuildGeometry(origin);
                if (geo != null)
                {
                    ctx.DrawGeometry(null, Pen(Ink, size * 0.12), geo);
                    ctx.DrawGeometry(Brush(LetterColors[i % LetterColors.Length]), null, geo);
                }
            }
            cx += ch == ' ' ? size * 0.3 : ft.Width + size * 0.02;
        }

        // A parade marching along the bottom
        double s = Math.Clamp(h / 9, 50, 90);
        var types = new[] { UnitType.Bopper, UnitType.Zoomer, UnitType.Brute, UnitType.Bopper, UnitType.Kaboomer, UnitType.Floaty, UnitType.Bopper };
        var owners = new[] { "#3A86FF", "#FF006E", "#FB5607", "#8338EC", "#06D6A0" };
        for (int i = 0; i < 12; i++)
        {
            var type = types[i % types.Length];
            double speed = Catalog.Units[type].Speed * 40;
            double x = ((i * 157 + _time * speed) % (w + 200)) - 100;
            var pose = new UnitPose { Time = _time, Phase = i * 1.9, MoveAngle = 0, Moving = true };
            Sprites.DrawUnit(ctx, type, new Point(x, h - s * 0.45), s, Color.Parse(owners[i % owners.Length]), pose);
        }

        // A few towers watching from the hills
        var towers = new[] { BuildingType.PeaShooter, BuildingType.Zapper, BuildingType.GooTower, BuildingType.Mortar };
        for (int i = 0; i < towers.Length; i++)
        {
            double x = w * (0.08 + i * 0.28);
            if (i >= 2)
                x += w * 0.06;
            var pose = new BuildingPose
            {
                Time = _time + i, Facing = Math.Sin(_time + i) * 0.8 + Math.PI / 2,
                ScaleY = 1 + 0.04 * Math.Sin(_time * 3 + i), ScaleX = 1 - 0.04 * Math.Sin(_time * 3 + i),
            };
            Sprites.DrawBuilding(ctx, towers[i], new Point(x, h - s * 0.75), s * 1.2, Color.Parse(owners[i]), pose);
        }
    }
}
