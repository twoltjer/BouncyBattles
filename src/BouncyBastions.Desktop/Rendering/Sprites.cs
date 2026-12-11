using Avalonia;
using Avalonia.Media;
using BouncyBastions.Core;
using static BouncyBastions.Desktop.Rendering.Gfx;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>How a building should look this frame.</summary>
public struct BuildingPose
{
    public double ScaleX = 1, ScaleY = 1;
    /// <summary>White flash after being hit, 0..1.</summary>
    public double Flash;
    public double Rotation;
    public double Facing = -Math.PI / 2;
    /// <summary>Seconds of animation time, for idle wiggles.</summary>
    public double Time;
    /// <summary>0 right after firing, 1 when ready.</summary>
    public double Charge = 1;
    public double HpFraction = 1;

    public BuildingPose() { }
}

/// <summary>How a unit should look this frame.</summary>
public struct UnitPose
{
    public double Time;
    /// <summary>Distinct per unit so a crowd doesn't hop in sync.</summary>
    public double Phase;
    public double MoveAngle;
    public bool Moving;
    public bool Attacking;
    public bool Slowed;
    public double Flash;
}

/// <summary>
/// All game art is drawn with vector shapes: round, squishy, googly-eyed.
/// Coordinates are in pixels; <c>s</c> is the pixel length of one hex step.
/// </summary>
public static class Sprites
{
    private static readonly Color Shadow = Color.FromArgb(48, 40, 20, 60);
    private static readonly Color Outline = Color.Parse("#3D2C4E");

    private static void Ell(DrawingContext ctx, Color fill, double x, double y, double rx, double ry, IPen? pen = null) =>
        ctx.DrawEllipse(Brush(fill), pen, new Point(x, y), rx, ry);

    private static void RRect(DrawingContext ctx, Color fill, double x, double y, double w, double h, double r, IPen? pen = null) =>
        ctx.DrawRectangle(Brush(fill), pen, new Rect(x, y, w, h), r, r);

    /// <summary>Two googly eyes looking toward <paramref name="look"/>.</summary>
    public static void Eyes(DrawingContext ctx, double x, double y, double size, double look, bool angry = false, double spacing = 1.1, double blink = 0)
    {
        double lx = Math.Cos(look) * size * 0.35, ly = Math.Sin(look) * size * 0.35;
        for (int side = -1; side <= 1; side += 2)
        {
            double ex = x + side * size * spacing * 0.5;
            if (blink > 0.5)
            {
                ctx.DrawLine(Pen(Outline, size * 0.25), new Point(ex - size * 0.45, y), new Point(ex + size * 0.45, y));
                continue;
            }
            Ell(ctx, Colors.White, ex, y, size * 0.55, size * 0.62, Pen(Outline, size * 0.12));
            Ell(ctx, Outline, ex + lx, y + ly, size * 0.27, size * 0.3);
            Ell(ctx, Colors.White, ex + lx - size * 0.1, y + ly - size * 0.12, size * 0.08, size * 0.08);
            if (angry)
                ctx.DrawLine(Pen(Outline, size * 0.22),
                    new Point(ex - size * 0.6, y - size * (side < 0 ? 0.95 : 0.55)),
                    new Point(ex + size * 0.6, y - size * (side < 0 ? 0.55 : 0.95)));
        }
    }

    private static double Blink(double time, double seed)
    {
        double t = (time + seed * 3.7) % 4.3;
        return t < 0.12 ? 1 : 0;
    }

    // ------------------------------------------------------------ buildings

    public static void DrawBuilding(DrawingContext ctx, BuildingType type, Point c, double s, Color owner, in BuildingPose pose)
    {
        // Ground shadow stays put while the body squashes.
        Ell(ctx, Shadow, c.X, c.Y + s * 0.26, s * 0.4, s * 0.13);

        double bottom = s * 0.28;
        var m = Matrix.CreateTranslation(0, -bottom)
                * Matrix.CreateScale(pose.ScaleX, pose.ScaleY)
                * Matrix.CreateRotation(pose.Rotation)
                * Matrix.CreateTranslation(c.X, c.Y + bottom);

        using (ctx.PushTransform(m))
        {
            var def = Catalog.Buildings[type];
            var body = Mix(C(def.Color), Colors.White, pose.Flash * 0.85);
            var pen = Pen(Darken(C(def.Color), 0.45), Math.Max(1, s * 0.035));
            switch (type)
            {
                case BuildingType.Hq: DrawCastle(ctx, s, body, pen, owner, pose); break;
                case BuildingType.GoldMine: DrawMine(ctx, s, body, pen, pose); break;
                case BuildingType.PeaShooter: DrawPea(ctx, s, body, pen, pose); break;
                case BuildingType.Mortar: DrawMortar(ctx, s, body, pen, pose); break;
                case BuildingType.Zapper: DrawZapper(ctx, s, body, pen, pose); break;
                case BuildingType.GooTower: DrawGoo(ctx, s, body, pen, pose); break;
                case BuildingType.Wall: DrawWall(ctx, s, body, pen, pose); break;
            }

            // Owner badge for towers so you can tell whose base you're looking at.
            if (type != BuildingType.Wall && type != BuildingType.Hq)
                Ell(ctx, owner, s * 0.24, s * 0.2, s * 0.07, s * 0.07, Pen(Colors.White, Math.Max(1, s * 0.025)));
        }
    }

    private static void DrawCastle(DrawingContext ctx, double s, Color body, IPen pen, Color owner, in BuildingPose pose)
    {
        // Flag
        double wave = Math.Sin(pose.Time * 5) * s * 0.05;
        ctx.DrawLine(Pen(Outline, s * 0.03), new Point(0, -s * 0.38), new Point(0, -s * 0.72));
        var flag = new StreamGeometry();
        using (var g = flag.Open())
        {
            g.BeginFigure(new Point(0, -s * 0.72), true);
            g.QuadraticBezierTo(new Point(s * 0.15, -s * 0.72 + wave), new Point(s * 0.3, -s * 0.64));
            g.QuadraticBezierTo(new Point(s * 0.15, -s * 0.58 - wave), new Point(0, -s * 0.56));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(owner), Pen(Darken(owner, 0.4), s * 0.02), flag);

        // Towers on the sides
        RRect(ctx, Darken(body, 0.08), -s * 0.46, -s * 0.34, s * 0.22, s * 0.62, s * 0.06, pen);
        RRect(ctx, Darken(body, 0.08), s * 0.24, -s * 0.34, s * 0.22, s * 0.62, s * 0.06, pen);
        Ell(ctx, owner, -s * 0.35, -s * 0.36, s * 0.13, s * 0.07, pen);
        Ell(ctx, owner, s * 0.35, -s * 0.36, s * 0.13, s * 0.07, pen);
        // Keep
        RRect(ctx, body, -s * 0.3, -s * 0.38, s * 0.6, s * 0.66, s * 0.1, pen);
        for (int i = -1; i <= 1; i++)
            RRect(ctx, body, i * s * 0.18 - s * 0.06, -s * 0.47, s * 0.12, s * 0.12, s * 0.03, pen);
        // Door
        RRect(ctx, Color.Parse("#7A4E2D"), -s * 0.1, s * 0.06, s * 0.2, s * 0.22, s * 0.09);
        Eyes(ctx, 0, -s * 0.13, s * 0.1, pose.Facing, blink: Blink(pose.Time, 1));
        // Cheeks
        Ell(ctx, Color.FromArgb(90, 255, 100, 130), -s * 0.18, -s * 0.03, s * 0.05, s * 0.03);
        Ell(ctx, Color.FromArgb(90, 255, 100, 130), s * 0.18, -s * 0.03, s * 0.05, s * 0.03);
    }

    private static void DrawMine(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        Ell(ctx, Color.Parse("#A47551"), 0, s * 0.08, s * 0.42, s * 0.24, Pen(Color.Parse("#6D4C33"), s * 0.035));
        RRect(ctx, Color.Parse("#4A3426"), -s * 0.13, -s * 0.02, s * 0.26, s * 0.2, s * 0.12);
        // Gold nuggets
        Ell(ctx, body, -s * 0.24, s * 0.02, s * 0.1, s * 0.08, pen);
        Ell(ctx, body, s * 0.22, -s * 0.02, s * 0.12, s * 0.09, pen);
        Ell(ctx, body, s * 0.05, -s * 0.15, s * 0.09, s * 0.07, pen);
        // Sparkle
        double tw = Math.Max(0, Math.Sin(pose.Time * 3.1 + 1));
        if (tw > 0.2)
        {
            double r = s * 0.09 * tw;
            var sp = Pen(Colors.White, s * 0.025);
            ctx.DrawLine(sp, new Point(s * 0.22 - r, -s * 0.06), new Point(s * 0.22 + r, -s * 0.06));
            ctx.DrawLine(sp, new Point(s * 0.22, -s * 0.06 - r), new Point(s * 0.22, -s * 0.06 + r));
        }
        Eyes(ctx, 0, s * 0.15, s * 0.07, Math.PI / 2, blink: Blink(pose.Time, 2));
    }

    private static void DrawPea(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        // Barrel aims at the target and kicks back when it fires.
        double kick = (1 - pose.Charge) * s * 0.06;
        using (ctx.PushTransform(Matrix.CreateRotation(pose.Facing) * Matrix.CreateTranslation(0, -s * 0.06)))
        {
            RRect(ctx, Darken(body, 0.15), s * 0.05 - kick, -s * 0.08, s * 0.32, s * 0.16, s * 0.07, pen);
            Ell(ctx, Darken(body, 0.35), s * 0.36 - kick, 0, s * 0.05, s * 0.08);
        }
        Ell(ctx, body, 0, -s * 0.02, s * 0.27, s * 0.27, pen);
        // Leaf
        var leaf = new StreamGeometry();
        using (var g = leaf.Open())
        {
            g.BeginFigure(new Point(0, -s * 0.27), true);
            g.QuadraticBezierTo(new Point(s * 0.2, -s * 0.5 + Math.Sin(pose.Time * 4) * s * 0.03), new Point(s * 0.24, -s * 0.36));
            g.QuadraticBezierTo(new Point(s * 0.1, -s * 0.28), new Point(0, -s * 0.27));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(Lighten(body, 0.2)), pen, leaf);
        Eyes(ctx, 0, -s * 0.06, s * 0.09, pose.Facing, blink: Blink(pose.Time, 3));
    }

    private static void DrawMortar(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        RRect(ctx, Darken(body, 0.1), -s * 0.34, -s * 0.06, s * 0.68, s * 0.34, s * 0.12, pen);
        double tilt = Math.Cos(pose.Facing) * 0.35;
        using (ctx.PushTransform(Matrix.CreateRotation(tilt) * Matrix.CreateTranslation(0, -s * 0.08)))
        {
            RRect(ctx, Color.Parse("#5A4A6B"), -s * 0.17, -s * 0.3, s * 0.34, s * 0.34, s * 0.08, pen);
            Ell(ctx, Color.Parse("#2B2236"), 0, -s * 0.3, s * 0.17, s * 0.07, pen);
        }
        Eyes(ctx, 0, s * 0.1, s * 0.08, pose.Facing, angry: true, blink: Blink(pose.Time, 4));
        // Charging fuse light
        Ell(ctx, Mix(Color.Parse("#888888"), Color.Parse("#FFD93D"), pose.Charge), s * 0.26, -s * 0.02, s * 0.04, s * 0.04);
    }

    private static void DrawZapper(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(-s * 0.3, s * 0.26), true);
            g.LineTo(new Point(-s * 0.15, -s * 0.3));
            g.LineTo(new Point(s * 0.15, -s * 0.3));
            g.LineTo(new Point(s * 0.3, s * 0.26));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(body), pen, geo);
        // Coils
        for (int i = 0; i < 3; i++)
        {
            double y = -s * 0.18 + i * s * 0.12;
            ctx.DrawLine(Pen(Lighten(body, 0.5), s * 0.04), new Point(-s * 0.18 - i * s * 0.03, y), new Point(s * 0.18 + i * s * 0.03, y));
        }
        // Orb glows as it charges
        double glow = pose.Charge;
        var orb = Mix(Color.Parse("#9FB8D9"), Color.Parse("#E8F7FF"), glow);
        if (glow > 0.95)
            Ell(ctx, Color.FromArgb((byte)(70 + 40 * Math.Sin(pose.Time * 10)), 130, 200, 255), 0, -s * 0.42, s * 0.22, s * 0.22);
        Ell(ctx, orb, 0, -s * 0.42, s * 0.13, s * 0.13, Pen(Darken(body, 0.3), s * 0.03));
        Eyes(ctx, 0, s * 0.05, s * 0.08, pose.Facing, blink: Blink(pose.Time, 5));
    }

    private static void DrawGoo(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        double jiggle = Math.Sin(pose.Time * 3) * 0.04;
        Ell(ctx, body, 0, s * 0.02, s * 0.33 * (1 + jiggle), s * 0.28 * (1 - jiggle), pen);
        // Drips
        for (int i = -1; i <= 1; i++)
        {
            double len = s * (0.08 + 0.05 * Math.Sin(pose.Time * 2 + i * 2));
            RRect(ctx, body, i * s * 0.15 - s * 0.04, s * 0.18, s * 0.08, len + s * 0.06, s * 0.04);
        }
        // Bubbles rising
        for (int i = 0; i < 3; i++)
        {
            double t = (pose.Time * 0.6 + i / 3.0) % 1;
            Ell(ctx, Lighten(body, 0.5), (i - 1) * s * 0.12, -s * 0.1 - t * s * 0.35, s * 0.04 * (1 - t) + s * 0.01, s * 0.04 * (1 - t) + s * 0.01);
        }
        Ell(ctx, Lighten(body, 0.4), -s * 0.12, -s * 0.12, s * 0.07, s * 0.04);
        Eyes(ctx, 0, 0, s * 0.09, pose.Facing, blink: Blink(pose.Time, 6));
    }

    private static void DrawWall(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        RRect(ctx, body, -s * 0.38, -s * 0.2, s * 0.76, s * 0.46, s * 0.14, pen);
        RRect(ctx, Lighten(body, 0.35), -s * 0.3, -s * 0.15, s * 0.6, s * 0.08, s * 0.04);
        // Cracks when hurt
        if (pose.HpFraction < 0.6)
        {
            var crack = Pen(Darken(body, 0.5), s * 0.025);
            ctx.DrawLine(crack, new Point(-s * 0.1, -s * 0.2), new Point(-s * 0.02, -s * 0.05));
            ctx.DrawLine(crack, new Point(-s * 0.02, -s * 0.05), new Point(-s * 0.12, s * 0.08));
        }
        if (pose.HpFraction < 0.3)
            ctx.DrawLine(Pen(Darken(body, 0.5), s * 0.025), new Point(s * 0.2, s * 0.26), new Point(s * 0.12, s * 0.05));
    }

    // ---------------------------------------------------------------- units

    /// <summary>Draws a unit standing (or hopping) at ground point <paramref name="g"/>.</summary>
    public static void DrawUnit(DrawingContext ctx, UnitType type, Point g, double s, Color owner, in UnitPose pose)
    {
        var def = Catalog.Units[type];
        double r = def.Radius * s * 1.25;
        var body = Mix(C(def.Color), Colors.White, pose.Flash * 0.8);
        if (pose.Slowed)
            body = Mix(body, Color.Parse("#C77DFF"), 0.45);
        var pen = Pen(Darken(C(def.Color), 0.5), Math.Max(1, s * 0.03));
        double look = pose.MoveAngle;

        switch (type)
        {
            case UnitType.Bopper:
            {
                double hop = Math.Abs(Math.Sin(pose.Phase + pose.Time * 7)) * (pose.Moving ? 1 : 0.35);
                double h = hop * s * 0.2;
                double squash = 1 - (1 - hop) * (1 - hop) * 0.25;
                Ell(ctx, Shadow, g.X, g.Y, r * (1 - hop * 0.3), r * 0.35);
                double sy = squash, sx = 2 - squash;
                Ell(ctx, body, g.X, g.Y - h - r * sy, r * sx, r * sy, pen);
                Ell(ctx, owner, g.X, g.Y - h - r * sy * 2 + r * 0.1, r * 0.3, r * 0.3, Pen(Colors.White, s * 0.02));
                Eyes(ctx, g.X, g.Y - h - r * sy * 1.05, r * 0.34, look, angry: pose.Attacking);
                break;
            }
            case UnitType.Brute:
            {
                double hop = Math.Abs(Math.Sin(pose.Phase + pose.Time * 4)) * (pose.Moving ? 1 : 0.2);
                double h = hop * s * 0.06;
                double swing = pose.Attacking ? Math.Sin(pose.Time * 9) * 0.15 : 0;
                Ell(ctx, Shadow, g.X, g.Y, r * 1.1, r * 0.4);
                using (ctx.PushTransform(Matrix.CreateTranslation(-g.X, -g.Y) * Matrix.CreateRotation(swing) * Matrix.CreateTranslation(g.X, g.Y)))
                {
                    RRect(ctx, body, g.X - r, g.Y - h - r * 1.8, r * 2, r * 1.8, r * 0.6, pen);
                    // Helmet
                    var helm = new StreamGeometry();
                    using (var gg = helm.Open())
                    {
                        gg.BeginFigure(new Point(g.X - r * 1.05, g.Y - h - r * 1.25), true);
                        gg.ArcTo(new Point(g.X + r * 1.05, g.Y - h - r * 1.25), new Size(r * 1.05, r * 0.85), 0, false, SweepDirection.Clockwise);
                        gg.EndFigure(true);
                    }
                    ctx.DrawGeometry(Brush(owner), Pen(Darken(owner, 0.4), s * 0.03), helm);
                    Eyes(ctx, g.X, g.Y - h - r * 0.95, r * 0.3, look, angry: true);
                }
                break;
            }
            case UnitType.Zoomer:
            {
                double hop = Math.Abs(Math.Sin(pose.Phase + pose.Time * 12)) * (pose.Moving ? 1 : 0.3);
                double h = hop * s * 0.08;
                double dx = Math.Cos(look), dy = Math.Sin(look);
                Ell(ctx, Shadow, g.X, g.Y, r, r * 0.35);
                if (pose.Moving)
                {
                    var streak = Pen(Color.FromArgb(120, 255, 255, 255), s * 0.03);
                    for (int i = -1; i <= 1; i++)
                    {
                        double ox = -dy * i * r * 0.5, oy = dx * i * r * 0.5;
                        ctx.DrawLine(streak, new Point(g.X - dx * r * 1.3 + ox, g.Y - r - h - dy * r * 1.3 + oy),
                            new Point(g.X - dx * r * 2.4 + ox, g.Y - r - h - dy * r * 2.4 + oy));
                    }
                }
                double stretch = pose.Moving ? 1.3 : 1;
                using (ctx.PushTransform(Matrix.CreateTranslation(-g.X, -(g.Y - r - h)) * Matrix.CreateRotation(look)
                                         * Matrix.CreateTranslation(g.X, g.Y - r - h)))
                {
                    Ell(ctx, body, g.X, g.Y - r - h, r * stretch, r / stretch * 1.05, pen);
                    // Scarf tail flapping behind
                    ctx.DrawLine(Pen(owner, s * 0.05), new Point(g.X - r * 0.6, g.Y - r - h),
                        new Point(g.X - r * 1.6, g.Y - r - h + Math.Sin(pose.Time * 20 + pose.Phase) * r * 0.4));
                }
                Eyes(ctx, g.X + dx * r * 0.3, g.Y - r - h - r * 0.15, r * 0.3, look, spacing: 1.0);
                break;
            }
            case UnitType.Floaty:
            {
                double bob = Math.Sin(pose.Phase + pose.Time * 2.5) * s * 0.05;
                double alt = s * 0.75 + bob;
                Ell(ctx, Color.FromArgb(36, 40, 20, 60), g.X, g.Y, r * 0.8, r * 0.28);
                double bx = g.X, by = g.Y - alt;
                // Basket and strings
                var str = Pen(Color.FromArgb(160, 60, 40, 80), s * 0.015);
                ctx.DrawLine(str, new Point(bx - r * 0.5, by + r * 0.6), new Point(bx - r * 0.25, by + r * 1.25));
                ctx.DrawLine(str, new Point(bx + r * 0.5, by + r * 0.6), new Point(bx + r * 0.25, by + r * 1.25));
                RRect(ctx, owner, bx - r * 0.3, by + r * 1.2, r * 0.6, r * 0.4, r * 0.1, Pen(Darken(owner, 0.4), s * 0.02));
                Ell(ctx, body, bx, by, r * 1.05, r * 1.15, pen);
                Ell(ctx, Lighten(body, 0.6), bx - r * 0.4, by - r * 0.45, r * 0.25, r * 0.35);
                Eyes(ctx, bx, by, r * 0.3, look);
                break;
            }
            case UnitType.Kaboomer:
            {
                double waddle = Math.Sin(pose.Phase + pose.Time * 6) * (pose.Moving ? 0.22 : 0.05);
                Ell(ctx, Shadow, g.X, g.Y, r, r * 0.35);
                using (ctx.PushTransform(Matrix.CreateTranslation(-g.X, -g.Y) * Matrix.CreateRotation(waddle) * Matrix.CreateTranslation(g.X, g.Y)))
                {
                    double cy = g.Y - r;
                    // Fuse with a flickering spark
                    ctx.DrawLine(Pen(Color.Parse("#A58B6F"), s * 0.03), new Point(g.X + r * 0.3, cy - r * 0.85), new Point(g.X + r * 0.6, cy - r * 1.4));
                    double flick = 0.7 + 0.3 * Math.Sin(pose.Time * 30 + pose.Phase);
                    Ell(ctx, Color.Parse("#FFB703"), g.X + r * 0.6, cy - r * 1.4, r * 0.28 * flick, r * 0.28 * flick);
                    Ell(ctx, Color.Parse("#FFF3B0"), g.X + r * 0.6, cy - r * 1.4, r * 0.12, r * 0.12);
                    Ell(ctx, body, g.X, cy, r, r, pen);
                    RRect(ctx, owner, g.X - r * 0.95, cy + r * 0.15, r * 1.9, r * 0.28, r * 0.1);
                    Ell(ctx, Color.FromArgb(90, 255, 255, 255), g.X - r * 0.4, cy - r * 0.45, r * 0.25, r * 0.18);
                    Eyes(ctx, g.X, cy - r * 0.2, r * 0.3, look, angry: true);
                }
                break;
            }
        }
    }

    /// <summary>Height above ground of a unit's body center, for health bars and hit effects.</summary>
    public static double BodyHeight(UnitType type, double s) =>
        type == UnitType.Floaty ? s * 0.75 : Catalog.Units[type].Radius * s * 1.25 * 1.2;
}
