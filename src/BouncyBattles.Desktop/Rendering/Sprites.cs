using Avalonia;
using Avalonia.Media;
using BouncyBattles.Core;
using static BouncyBattles.Desktop.Rendering.Gfx;

namespace BouncyBattles.Desktop.Rendering;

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
    /// <summary>
    /// Bit i is set when the neighbor in hex direction i is a wall or tower;
    /// masonry draws a rampart toward each one.
    /// </summary>
    public int Connections;
    /// <summary>Patching itself up after a quiet spell; draws rising sparkles.</summary>
    public bool Healing;
    /// <summary>Tower level: each level above 1 makes the top chunkier and adds a gold pip.</summary>
    public int Level = 1;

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
/// All game art is drawn with vector shapes: round, chunky toy pieces.
/// Coordinates are in pixels; <c>s</c> is the pixel length of one hex step.
/// Walls and towers share one stone masonry style and join up with
/// ramparts, so a line of them reads as one fortification.
/// </summary>
public static class Sprites
{
    private static readonly Color Shadow = Color.FromArgb(48, 40, 20, 60);
    private static readonly Color Ink = Color.Parse("#3D2C4E");

    // Masonry shared by walls, tower plinths and the castle.
    private static readonly Color StoneTop = Color.Parse("#F2E8D5");
    private static readonly Color StoneSide = Color.Parse("#D3C2A6");
    private static readonly Color StoneEdge = Color.Parse("#8E7B60");

    /// <summary>Height of walls and plinths, in hex steps.</summary>
    public const double MasonryHeight = 0.24;
    private const double WallThickness = 0.3;
    private const double PlinthRadius = 0.31;
    private const double CastleRadius = 0.43;

    private static readonly Vec2[] HexDirections = Enumerable.Range(0, 6).Select(i => Hex.Origin.Neighbor(i).ToWorld()).ToArray();

    /// <summary>Walls, towers and the castle join up with ramparts.</summary>
    public static bool Connects(BuildingType type) => type != BuildingType.GoldMine;

    private static void Ell(DrawingContext ctx, Color fill, double x, double y, double rx, double ry, IPen? pen = null) =>
        ctx.DrawEllipse(Brush(fill), pen, new Point(x, y), rx, ry);

    private static void RRect(DrawingContext ctx, Color fill, double x, double y, double w, double h, double r, IPen? pen = null) =>
        ctx.DrawRectangle(Brush(fill), pen, new Rect(x, y, w, h), r, r);

    private static StreamGeometry Poly(params Point[] pts)
    {
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(pts[0], true);
        for (int i = 1; i < pts.Length; i++)
            g.LineTo(pts[i]);
        g.EndFigure(true);
        return geo;
    }

    // ------------------------------------------------------------ masonry

    /// <summary>One building's share of the stonework.</summary>
    public readonly record struct MasonryPiece(Point Center, int Connections, double Plinth, double Flash, bool IsWall, double HpFraction);

    /// <summary>The stone base under a building, or null for buildings that sit on the grass.</summary>
    public static MasonryPiece? MasonryFor(BuildingType type, Point c, in BuildingPose pose) => type switch
    {
        BuildingType.GoldMine => null,
        BuildingType.Wall => new MasonryPiece(c, pose.Connections, 0, pose.Flash, true, pose.HpFraction),
        BuildingType.Hq => new MasonryPiece(c, pose.Connections, CastleRadius, 0, false, 1),
        _ => new MasonryPiece(c, pose.Connections, PlinthRadius, 0, false, 1),
    };

    private sealed class MasonryShape
    {
        public required MasonryPiece Piece;
        public readonly List<(Point A, Point B)> Segments = [];
        public readonly List<Point[]> Wedges = [];
        public readonly List<(Point A, Point B)> Open = [];
    }

    private static StreamGeometry HexOutline(Point c, double r) =>
        Poly(Enumerable.Range(0, 6).Select(i => new Point(c.X + r * Math.Cos(Math.PI / 3 * i - Math.PI / 6), c.Y + r * Math.Sin(Math.PI / 3 * i - Math.PI / 6))).ToArray());

    private static MasonryShape Shape(MasonryPiece piece, double s)
    {
        var c = piece.Center;
        var shape = new MasonryShape { Piece = piece };
        var edgeMid = new Point[6];
        for (int i = 0; i < 6; i++)
        {
            var d = HexDirections[i];
            edgeMid[i] = new Point(c.X + d.X * s * 0.5, c.Y + d.Y * s * 0.5);
            if ((piece.Connections & (1 << i)) != 0)
                shape.Segments.Add((c, edgeMid[i]));
        }

        // Neighbors in directions i and i+1 also touch each other. When both are
        // connected, fill the triangle between them so clumps read as one platform.
        int inWedge = 0;
        for (int i = 0; i < 6; i++)
        {
            int j = (i + 1) % 6;
            if ((piece.Connections & (1 << i)) == 0 || (piece.Connections & (1 << j)) == 0)
                continue;
            shape.Wedges.Add([c, edgeMid[i], edgeMid[j]]);
            inWedge |= (1 << i) | (1 << j);
        }

        // Only free-standing ramparts get stone joints and a shine; platforms stay plain.
        for (int i = 0; i < 6; i++)
            if ((piece.Connections & (1 << i)) != 0 && (inWedge & (1 << i)) == 0)
                shape.Open.Add((c, edgeMid[i]));

        if (piece.IsWall && shape.Segments.Count == 0)
        {
            var lonely = (new Point(c.X - s * 0.3, c.Y), new Point(c.X + s * 0.3, c.Y));
            shape.Segments.Add(lonely);
            shape.Open.Add(lonely);
        }
        if (piece.Plinth <= 0)
            shape.Segments.Add((c, new Point(c.X + 0.01, c.Y))); // round pillar at the hub
        return shape;
    }

    /// <summary>
    /// Draws the stonework of a whole base: ramparts toward connected neighbors and
    /// round plinths under towers. Each pass covers every piece before the next pass
    /// starts (outlines, sides, trim, tops), so joints between pieces don't show.
    /// </summary>
    public static void DrawMasonry(DrawingContext ctx, IReadOnlyList<MasonryPiece> pieces, double s, Color owner)
    {
        if (pieces.Count == 0)
            return;
        double h = MasonryHeight * s;
        double w = WallThickness * s;
        double edge = Math.Max(1, s * 0.035);
        var shapes = pieces.OrderBy(p => p.Center.Y).Select(p => Shape(p, s)).ToList();

        foreach (var shape in shapes)
            Ell(ctx, Shadow, shape.Piece.Center.X, shape.Piece.Center.Y + s * 0.1, s * 0.42, s * 0.17);

        void Layer(MasonryShape shape, Color color, double grow, double yOffset)
        {
            var c = shape.Piece.Center;
            var pen = Pen(color, w + grow * 2);
            foreach (var (a, b) in shape.Segments)
                ctx.DrawLine(pen, new Point(a.X, a.Y + yOffset), new Point(b.X, b.Y + yOffset));
            foreach (var tri in shape.Wedges)
                ctx.DrawGeometry(Brush(color), pen,
                    Poly(new Point(tri[0].X, tri[0].Y + yOffset), new Point(tri[1].X, tri[1].Y + yOffset), new Point(tri[2].X, tri[2].Y + yOffset)));
            if (shape.Piece.Plinth > 0)
            {
                double rx = shape.Piece.Plinth * s;
                Ell(ctx, color, c.X, c.Y + yOffset, rx + grow, rx * 0.62 + grow);
            }
        }

        Color Tint(MasonryShape shape, Color color) => Mix(color, Colors.White, shape.Piece.Flash * 0.8);

        // Outline, then the stone sides, stepping up from the ground.
        const int steps = 5;
        for (int k = 0; k <= steps; k++)
            foreach (var shape in shapes)
                Layer(shape, StoneEdge, edge, -h * k / steps);
        for (int k = 0; k <= steps; k++)
            foreach (var shape in shapes)
                Layer(shape, Tint(shape, StoneSide), 0, -h * k / steps);

        // Owner trim just under the top face, then the top face.
        foreach (var shape in shapes)
            Layer(shape, owner, 0, -h * 0.72);
        foreach (var shape in shapes)
            Layer(shape, Tint(shape, StoneTop), 0, -h);

        var joint = Pen(WithAlpha(StoneEdge, 0.35), Math.Max(1, s * 0.02));
        var shine = Pen(WithAlpha(Colors.White, 0.55), Math.Max(1, w * 0.18));
        foreach (var shape in shapes)
        {
            foreach (var (a, b) in shape.Open)
            {
                double len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                if (len >= s * 0.2)
                {
                    var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2 + w * 0.5 - h * 0.3);
                    ctx.DrawLine(joint, new Point(mid.X, mid.Y - h * 0.25), new Point(mid.X, mid.Y + h * 0.15));
                }
                ctx.DrawLine(shine, new Point(a.X, a.Y - h - w * 0.18), new Point(b.X, b.Y - h - w * 0.18));
            }

            var c = shape.Piece.Center;
            if (shape.Piece.Plinth > 0)
            {
                double rx = shape.Piece.Plinth * s;
                ctx.DrawEllipse(null, Pen(WithAlpha(Colors.White, 0.55), Math.Max(1, s * 0.03)), new Point(c.X, c.Y - h - rx * 0.07), rx * 0.78, rx * 0.43);
            }
            if (shape.Piece.IsWall)
            {
                // A faint flagstone per wall tile keeps each one readable inside a platform.
                if (shape.Wedges.Count > 0)
                    ctx.DrawGeometry(null, Pen(WithAlpha(StoneEdge, 0.22), Math.Max(1, s * 0.02)), HexOutline(new Point(c.X, c.Y - h), s * 0.27));
                DrawWallDamage(ctx, c, s, shape.Piece.HpFraction);
            }
        }
    }

    // ------------------------------------------------------------ buildings

    /// <summary>
    /// Draws a building at ground point <paramref name="c"/>. With <paramref name="withMasonry"/>
    /// false only the part on top is drawn, for callers that draw a whole base's stonework
    /// at once with <see cref="DrawMasonry"/>.
    /// </summary>
    public static void DrawBuilding(DrawingContext ctx, BuildingType type, Point c, double s, Color owner, in BuildingPose pose, bool withMasonry = true)
    {
        if (type == BuildingType.GoldMine)
        {
            Ell(ctx, Shadow, c.X, c.Y + s * 0.12, s * 0.42, s * 0.16);
            using (ctx.PushTransform(Anchor(c, pose)))
                DrawMine(ctx, s, owner, pose);
            return;
        }

        if (withMasonry && MasonryFor(type, c, pose) is { } piece)
            DrawMasonry(ctx, [piece], s, owner);
        if (type == BuildingType.Wall)
            return;

        // The part on top bounces; the stonework stays put. Upgraded tops are chunkier.
        var top = new Point(c.X, c.Y - MasonryHeight * s);
        double grow = 1 + 0.08 * (pose.Level - 1);
        using (ctx.PushTransform(Matrix.CreateScale(grow, grow) * Anchor(top, pose)))
        {
            var def = Catalog.Buildings[type];
            var body = Mix(C(def.Color), Colors.White, pose.Flash * 0.85);
            var pen = Pen(Darken(C(def.Color), 0.45), Math.Max(1, s * 0.03));
            switch (type)
            {
                case BuildingType.Hq: DrawCastle(ctx, s, body, pen, owner, pose); break;
                case BuildingType.PeaShooter: DrawPea(ctx, s, body, pen, pose); break;
                case BuildingType.Mortar: DrawMortar(ctx, s, body, pen, pose); break;
                case BuildingType.Zapper: DrawZapper(ctx, s, body, pen, pose); break;
                case BuildingType.GooTower: DrawGoo(ctx, s, body, pen, pose); break;
            }
        }

        if (pose.Level > 1)
            DrawLevelPips(ctx, c, s, pose.Level);
    }

    private static readonly Color PipGold = Color.Parse("#FFC83D");

    /// <summary>One gold diamond per level above 1, on the front of the plinth.</summary>
    private static void DrawLevelPips(DrawingContext ctx, Point c, double s, int level)
    {
        int n = level - 1;
        double r = s * 0.1;
        double y = c.Y - MasonryHeight * s * 0.3 + s * 0.08;
        var pen = Pen(Ink, Math.Max(1.2, s * 0.03));
        for (int i = 0; i < n; i++)
        {
            double x = c.X + (i - (n - 1) / 2.0) * r * 2.1;
            ctx.DrawGeometry(Brush(PipGold), pen, Poly(new Point(x, y - r), new Point(x + r * 0.8, y), new Point(x, y + r), new Point(x - r * 0.8, y)));
            ctx.DrawEllipse(Brush(WithAlpha(Colors.White, 0.8)), null, new Point(x - r * 0.2, y - r * 0.3), r * 0.18, r * 0.18);
        }
    }

    /// <summary>Squash, stretch and wobble around a ground point, which becomes the local origin.</summary>
    private static Matrix Anchor(Point p, in BuildingPose pose) =>
        Matrix.CreateScale(pose.ScaleX, pose.ScaleY) * Matrix.CreateRotation(pose.Rotation) * Matrix.CreateTranslation(p.X, p.Y);

    /// <summary>Screen direction of an aim angle, flattened to match the ground's tilt.</summary>
    private static (double X, double Y) Aim(double facing) => (Math.Cos(facing), Math.Sin(facing) * 0.6);

    private static void DrawWallDamage(DrawingContext ctx, Point c, double s, double hp)
    {
        if (hp >= 0.6)
            return;
        double y = c.Y - MasonryHeight * s;
        var crack = Pen(StoneEdge, Math.Max(1, s * 0.025));
        ctx.DrawLine(crack, new Point(c.X - s * 0.08, y - s * 0.06), new Point(c.X - s * 0.01, y + s * 0.01));
        ctx.DrawLine(crack, new Point(c.X - s * 0.01, y + s * 0.01), new Point(c.X - s * 0.07, y + s * 0.1));
        if (hp < 0.3)
        {
            ctx.DrawLine(crack, new Point(c.X + s * 0.1, y - s * 0.04), new Point(c.X + s * 0.04, y + s * 0.08));
            Ell(ctx, StoneSide, c.X + s * 0.2, c.Y + s * 0.05, s * 0.05, s * 0.035, crack);
        }
    }

    private static void DrawCastle(DrawingContext ctx, double s, Color body, IPen pen, Color owner, in BuildingPose pose)
    {
        var dark = Darken(body, 0.12);
        // Side towers
        foreach (int side in new[] { -1, 1 })
        {
            double x = side * s * 0.27;
            RRect(ctx, dark, x - s * 0.1, -s * 0.62, s * 0.2, s * 0.62, s * 0.05, pen);
            // Pointy roof in the owner's color
            ctx.DrawGeometry(Brush(owner), Pen(Darken(owner, 0.35), s * 0.025),
                Poly(new Point(x - s * 0.13, -s * 0.6), new Point(x, -s * 0.84), new Point(x + s * 0.13, -s * 0.6)));
            RRect(ctx, Color.Parse("#5A3E2B"), x - s * 0.03, -s * 0.46, s * 0.06, s * 0.1, s * 0.03);
        }

        // Keep
        RRect(ctx, body, -s * 0.2, -s * 0.5, s * 0.4, s * 0.5, s * 0.06, pen);
        for (int i = -1; i <= 1; i++)
            RRect(ctx, body, i * s * 0.13 - s * 0.05, -s * 0.58, s * 0.1, s * 0.1, s * 0.025, pen);
        // Arched door with planks
        var door = new StreamGeometry();
        using (var g = door.Open())
        {
            g.BeginFigure(new Point(-s * 0.09, 0), true);
            g.LineTo(new Point(-s * 0.09, -s * 0.15));
            g.ArcTo(new Point(s * 0.09, -s * 0.15), new Size(s * 0.09, s * 0.09), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(s * 0.09, 0));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(Color.Parse("#7A4E2D")), Pen(Color.Parse("#4E301B"), s * 0.02), door);
        ctx.DrawLine(Pen(Color.Parse("#4E301B"), s * 0.015), new Point(0, 0), new Point(0, -s * 0.22));
        // Window
        RRect(ctx, Color.Parse("#5A3E2B"), -s * 0.04, -s * 0.4, s * 0.08, s * 0.1, s * 0.04);

        // Flag on the keep
        double wave = Math.Sin(pose.Time * 5) * s * 0.04;
        ctx.DrawLine(Pen(Ink, s * 0.025), new Point(0, -s * 0.58), new Point(0, -s * 0.92));
        var flag = new StreamGeometry();
        using (var g = flag.Open())
        {
            g.BeginFigure(new Point(0, -s * 0.92), true);
            g.QuadraticBezierTo(new Point(s * 0.14, -s * 0.92 + wave), new Point(s * 0.28, -s * 0.85));
            g.QuadraticBezierTo(new Point(s * 0.14, -s * 0.78 - wave), new Point(0, -s * 0.76));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(owner), Pen(Darken(owner, 0.4), s * 0.02), flag);
    }

    private static void DrawMine(DrawingContext ctx, double s, Color owner, in BuildingPose pose)
    {
        var rock = Mix(Color.Parse("#A88B6E"), Colors.White, pose.Flash * 0.8);
        var rockPen = Pen(Color.Parse("#6D5440"), Math.Max(1, s * 0.03));
        // Rocky mound
        var mound = new StreamGeometry();
        using (var g = mound.Open())
        {
            g.BeginFigure(new Point(-s * 0.42, s * 0.1), true);
            g.CubicBezierTo(new Point(-s * 0.4, -s * 0.3), new Point(-s * 0.15, -s * 0.42), new Point(s * 0.05, -s * 0.36));
            g.CubicBezierTo(new Point(s * 0.3, -s * 0.36), new Point(s * 0.44, -s * 0.15), new Point(s * 0.42, s * 0.1));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(rock), rockPen, mound);
        Ell(ctx, Lighten(rock, 0.25), -s * 0.15, -s * 0.24, s * 0.1, s * 0.05);

        // Timber-framed entrance
        var tunnel = new StreamGeometry();
        using (var g = tunnel.Open())
        {
            g.BeginFigure(new Point(-s * 0.13, s * 0.1), true);
            g.LineTo(new Point(-s * 0.13, -s * 0.08));
            g.ArcTo(new Point(s * 0.13, -s * 0.08), new Size(s * 0.13, s * 0.12), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(s * 0.13, s * 0.1));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(Color.Parse("#3B2A20")), null, tunnel);
        var beam = Pen(Color.Parse("#8B5A2B"), Math.Max(1.5, s * 0.05));
        ctx.DrawLine(beam, new Point(-s * 0.14, s * 0.1), new Point(-s * 0.14, -s * 0.12));
        ctx.DrawLine(beam, new Point(s * 0.14, s * 0.1), new Point(s * 0.14, -s * 0.12));
        ctx.DrawLine(beam, new Point(-s * 0.18, -s * 0.13), new Point(s * 0.18, -s * 0.13));

        // Gold pile spilling out, with a sparkle
        var gold = Color.Parse("#FFD93D");
        var goldPen = Pen(Color.Parse("#C99700"), Math.Max(1, s * 0.02));
        Ell(ctx, gold, s * 0.24, s * 0.06, s * 0.09, s * 0.06, goldPen);
        Ell(ctx, gold, s * 0.32, s * 0.02, s * 0.07, s * 0.05, goldPen);
        Ell(ctx, gold, s * 0.27, -s * 0.03, s * 0.06, s * 0.045, goldPen);
        double tw = Math.Max(0, Math.Sin(pose.Time * 3.1 + 1));
        if (tw > 0.2)
        {
            double r = s * 0.08 * tw;
            var sp = Pen(Colors.White, Math.Max(1, s * 0.022));
            ctx.DrawLine(sp, new Point(s * 0.28 - r, -s * 0.06), new Point(s * 0.28 + r, -s * 0.06));
            ctx.DrawLine(sp, new Point(s * 0.28, -s * 0.06 - r), new Point(s * 0.28, -s * 0.06 + r));
        }

        // Owner's claim flag stuck in the top
        ctx.DrawLine(Pen(Ink, Math.Max(1, s * 0.02)), new Point(-s * 0.05, -s * 0.36), new Point(-s * 0.05, -s * 0.6));
        ctx.DrawGeometry(Brush(owner), null,
            Poly(new Point(-s * 0.05, -s * 0.6), new Point(s * 0.12, -s * 0.54 + Math.Sin(pose.Time * 4) * s * 0.02), new Point(-s * 0.05, -s * 0.48)));
    }

    private static void DrawPea(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        var (ax, ay) = Aim(pose.Facing);
        double kick = (1 - pose.Charge) * s * 0.05;
        var pivot = new Point(0, -s * 0.16);
        var muzzle = new Point(pivot.X + ax * (s * 0.32 - kick), pivot.Y + ay * (s * 0.32 - kick));
        var barrelColor = Darken(body, 0.25);

        void Barrel()
        {
            ctx.DrawLine(Pen(Darken(body, 0.55), s * 0.15), pivot, muzzle);
            ctx.DrawLine(Pen(barrelColor, s * 0.11), pivot, muzzle);
            Ell(ctx, Darken(body, 0.55), muzzle.X, muzzle.Y, s * 0.06, s * 0.06);
            Ell(ctx, Color.Parse("#1F3D22"), muzzle.X, muzzle.Y, s * 0.035, s * 0.035);
        }

        bool behind = ay < 0;
        if (behind)
            Barrel();
        // Pod
        Ell(ctx, body, 0, -s * 0.16, s * 0.21, s * 0.19, pen);
        Ell(ctx, Darken(body, 0.12), 0, -s * 0.05, s * 0.17, s * 0.06);
        Ell(ctx, Lighten(body, 0.45), -s * 0.07, -s * 0.24, s * 0.06, s * 0.04);
        // Leaf sprout on top
        var leaf = new StreamGeometry();
        double sway = Math.Sin(pose.Time * 4) * s * 0.025;
        using (var g = leaf.Open())
        {
            g.BeginFigure(new Point(0, -s * 0.34), true);
            g.QuadraticBezierTo(new Point(s * 0.17 + sway, -s * 0.52), new Point(s * 0.2 + sway, -s * 0.4));
            g.QuadraticBezierTo(new Point(s * 0.09, -s * 0.34), new Point(0, -s * 0.34));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(Lighten(body, 0.2)), pen, leaf);
        if (!behind)
            Barrel();
    }

    private static void DrawMortar(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        // Squat drum
        var side = Darken(body, 0.18);
        RRect(ctx, side, -s * 0.22, -s * 0.18, s * 0.44, s * 0.18, s * 0.03, pen);
        Ell(ctx, side, 0, 0, s * 0.22, s * 0.08, pen);
        RRect(ctx, side, -s * 0.215, -s * 0.18, s * 0.43, s * 0.17, 0);
        Ell(ctx, body, 0, -s * 0.18, s * 0.22, s * 0.09, pen);
        // Rivets
        for (int i = -2; i <= 2; i++)
            Ell(ctx, Lighten(body, 0.4), i * s * 0.08, -s * 0.07, s * 0.018, s * 0.018);

        // Stubby barrel leaning toward the target
        var (ax, ay) = Aim(pose.Facing);
        double recoil = (1 - pose.Charge) * s * 0.06;
        var mouth = new Point(ax * s * 0.1, -s * 0.42 + ay * s * 0.06 + recoil);
        var tube = Color.Parse("#5A4A6B");
        ctx.DrawLine(Pen(Darken(tube, 0.4), s * 0.22), new Point(0, -s * 0.2), mouth);
        ctx.DrawLine(Pen(tube, s * 0.18), new Point(0, -s * 0.2), mouth);
        Ell(ctx, tube, mouth.X, mouth.Y, s * 0.12, s * 0.07, Pen(Darken(tube, 0.4), s * 0.025));
        Ell(ctx, Color.Parse("#241B2E"), mouth.X, mouth.Y, s * 0.085, s * 0.045);
        // Fuse light shows when it's ready
        Ell(ctx, Mix(Color.Parse("#888888"), Color.Parse("#FFD93D"), pose.Charge), s * 0.17, -s * 0.24, s * 0.035, s * 0.035);
    }

    private static void DrawZapper(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        ctx.DrawGeometry(Brush(body), pen,
            Poly(new Point(-s * 0.13, 0), new Point(-s * 0.06, -s * 0.44), new Point(s * 0.06, -s * 0.44), new Point(s * 0.13, 0)));
        ctx.DrawLine(Pen(WithAlpha(Colors.White, 0.4), s * 0.025), new Point(-s * 0.07, -s * 0.05), new Point(-s * 0.035, -s * 0.4));
        // Copper coils
        var coil = Pen(Color.Parse("#E39B5B"), Math.Max(1, s * 0.035));
        for (int i = 0; i < 4; i++)
        {
            double y = -s * 0.1 - i * s * 0.09;
            double half = s * (0.12 - i * 0.016);
            ctx.DrawEllipse(null, coil, new Point(0, y), half, s * 0.03);
        }

        // Orb glows as it charges and crackles when full
        double glow = pose.Charge;
        var orbCenter = new Point(0, -s * 0.52);
        if (glow > 0.95)
        {
            Ell(ctx, Color.FromArgb((byte)(70 + 40 * Math.Sin(pose.Time * 10)), 130, 200, 255), orbCenter.X, orbCenter.Y, s * 0.2, s * 0.2);
            var arc = Pen(Color.Parse("#CFF0FF"), Math.Max(1, s * 0.02));
            for (int i = 0; i < 2; i++)
            {
                double a = pose.Time * 7 + i * Math.PI;
                var p1 = new Point(orbCenter.X + Math.Cos(a) * s * 0.11, orbCenter.Y + Math.Sin(a) * s * 0.11);
                var p2 = new Point(orbCenter.X + Math.Cos(a + 0.4) * s * 0.19, orbCenter.Y + Math.Sin(a + 0.4) * s * 0.19);
                var p3 = new Point(orbCenter.X + Math.Cos(a + 0.1) * s * 0.25, orbCenter.Y + Math.Sin(a + 0.1) * s * 0.25);
                ctx.DrawLine(arc, p1, p2);
                ctx.DrawLine(arc, p2, p3);
            }
        }
        var orb = Mix(Color.Parse("#9FB8D9"), Color.Parse("#E8F7FF"), glow);
        Ell(ctx, orb, orbCenter.X, orbCenter.Y, s * 0.12, s * 0.12, Pen(Darken(body, 0.3), s * 0.025));
        Ell(ctx, Colors.White, orbCenter.X - s * 0.04, orbCenter.Y - s * 0.04, s * 0.035, s * 0.03);
    }

    private static void DrawGoo(DrawingContext ctx, double s, Color body, IPen pen, in BuildingPose pose)
    {
        var pot = Color.Parse("#5B4A73");
        var potPen = Pen(Color.Parse("#3A2D4D"), Math.Max(1, s * 0.03));
        // Cauldron bowl
        var bowl = new StreamGeometry();
        using (var g = bowl.Open())
        {
            g.BeginFigure(new Point(-s * 0.23, -s * 0.26), true);
            g.CubicBezierTo(new Point(-s * 0.25, -s * 0.02), new Point(-s * 0.12, 0), new Point(0, 0));
            g.CubicBezierTo(new Point(s * 0.12, 0), new Point(s * 0.25, -s * 0.02), new Point(s * 0.23, -s * 0.26));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(pot), potPen, bowl);
        Ell(ctx, Lighten(pot, 0.25), -s * 0.12, -s * 0.13, s * 0.03, s * 0.07);

        // Goo surface, heaving gently
        double heave = Math.Sin(pose.Time * 3) * s * 0.015;
        Ell(ctx, body, 0, -s * 0.27 - heave, s * 0.23, s * 0.09, pen);
        Ell(ctx, Lighten(body, 0.35), -s * 0.06, -s * 0.29 - heave, s * 0.1, s * 0.035);
        // Drips over the rim
        for (int i = -1; i <= 1; i += 2)
        {
            double len = s * (0.06 + 0.04 * Math.Sin(pose.Time * 2 + i * 2));
            RRect(ctx, body, i * s * 0.17 - s * 0.03, -s * 0.28, s * 0.06, len + s * 0.06, s * 0.03);
        }
        // Bubbles rising and popping
        for (int i = 0; i < 3; i++)
        {
            double t = (pose.Time * 0.7 + i / 3.0) % 1;
            double r = s * 0.035 * (1 - t) + s * 0.01;
            Ell(ctx, Lighten(body, 0.5), (i - 1) * s * 0.09, -s * 0.3 - t * s * 0.3, r, r);
        }
    }

    // ---------------------------------------------------------------- ships

    private static readonly Color Wood = Color.Parse("#B98A5E");
    private static readonly Color WoodDark = Color.Parse("#8A6243");
    private static readonly Color Canvas = Color.Parse("#FFF6E6");

    /// <summary>
    /// A boat carrying an army, one look per <see cref="Catalog.Ships"/> level: a rowboat with
    /// oars, a sailship, or a steamship with a puffing funnel. <paramref name="center"/> is the
    /// middle of the waterline and <paramref name="length"/> the hull length in pixels.
    /// </summary>
    public static void DrawShip(DrawingContext ctx, int level, Point center, double length, Color owner, double time, bool facingLeft = false, double rock = 0)
    {
        double L = length;
        var m = Matrix.CreateScale(facingLeft ? -1 : 1, 1) * Matrix.CreateRotation(rock) * Matrix.CreateTranslation(center.X, center.Y);
        using var _ = ctx.PushTransform(m);
        var woodPen = Pen(WoodDark, Math.Max(1, L * 0.035));
        var ownerDark = Darken(owner, 0.35);

        // Foam and a wake trailing behind the stern
        Ell(ctx, WithAlpha(Colors.White, 0.55), 0, L * 0.12, L * 0.62, L * 0.09);
        var wake = Pen(WithAlpha(Colors.White, 0.6), Math.Max(1, L * 0.035));
        double ripple = (time * 1.5) % 1;
        ctx.DrawLine(wake, new Point(-L * 0.5, L * 0.1), new Point(-L * (0.8 + 0.25 * ripple), L * (0.03 - 0.04 * ripple)));
        ctx.DrawLine(wake, new Point(-L * 0.5, L * 0.14), new Point(-L * (0.8 + 0.25 * ripple), L * (0.22 + 0.04 * ripple)));

        // Crew and rigging go behind the hull, so the hull hides their lower half.
        switch (level)
        {
            case 0:
            {
                for (int i = 0; i < 2; i++)
                {
                    double hop = Math.Abs(Math.Sin(time * 5 + i * 1.7)) * 0.5;
                    DrawBlob(ctx, new Point(L * (i == 0 ? -0.18 : 0.14), -L * 0.08), L * 0.13, owner, hop);
                }
                break;
            }
            case 1:
            {
                // Mast, a puffed-out sail and a flag on top
                ctx.DrawLine(Pen(WoodDark, Math.Max(1.5, L * 0.045)), new Point(0, -L * 0.1), new Point(0, -L * 0.9));
                double puff = Math.Sin(time * 2.2) * L * 0.03;
                var sail = new StreamGeometry();
                using (var g = sail.Open())
                {
                    g.BeginFigure(new Point(L * 0.03, -L * 0.82), true);
                    g.QuadraticBezierTo(new Point(L * 0.42 + puff, -L * 0.55), new Point(L * 0.03, -L * 0.22));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(Brush(Canvas), Pen(Darken(Canvas, 0.25), Math.Max(1, L * 0.025)), sail);
                ctx.DrawLine(Pen(owner, Math.Max(1.5, L * 0.05)), new Point(L * 0.05, -L * 0.52), new Point(L * 0.24 + puff * 0.6, -L * 0.52));
                double wave = Math.Sin(time * 6) * L * 0.04;
                var flag = new StreamGeometry();
                using (var g = flag.Open())
                {
                    g.BeginFigure(new Point(0, -L * 0.9), true);
                    g.LineTo(new Point(-L * 0.22, -L * 0.86 + wave));
                    g.LineTo(new Point(0, -L * 0.8));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(Brush(owner), null, flag);
                DrawBlob(ctx, new Point(-L * 0.3, -L * 0.08), L * 0.12, owner, Math.Abs(Math.Sin(time * 4)) * 0.4);
                break;
            }
            default:
            {
                // Smoke puffs rise from the funnel and drift back past the stern.
                for (int i = 0; i < 3; i++)
                {
                    double t = (time * 0.6 + i / 3.0) % 1;
                    double r = L * (0.07 + 0.1 * t);
                    Ell(ctx, WithAlpha(Color.Parse("#EDE7F2"), 0.9 * (1 - t)), -L * (0.12 + 0.35 * t), -L * (0.66 + 0.35 * t), r, r * 0.85);
                }
                RRect(ctx, owner, -L * 0.2, -L * 0.66, L * 0.15, L * 0.36, L * 0.03, Pen(ownerDark, Math.Max(1, L * 0.025)));
                RRect(ctx, Ink, -L * 0.21, -L * 0.68, L * 0.17, L * 0.07, L * 0.02);
                // Cabin with portholes
                RRect(ctx, Canvas, -L * 0.34, -L * 0.34, L * 0.56, L * 0.26, L * 0.06, Pen(Darken(Canvas, 0.3), Math.Max(1, L * 0.025)));
                for (int i = 0; i < 3; i++)
                    Ell(ctx, Color.Parse("#8FD6F2"), L * (-0.2 + i * 0.15), -L * 0.21, L * 0.04, L * 0.04, Pen(Darken(Canvas, 0.4), Math.Max(1, L * 0.015)));
                break;
            }
        }

        // Hull with a stripe in the owner's color
        var hull = new StreamGeometry();
        using (var g = hull.Open())
        {
            g.BeginFigure(new Point(-L * 0.5, -L * 0.1), true);
            g.LineTo(new Point(L * 0.56, -L * 0.15));
            g.QuadraticBezierTo(new Point(L * 0.5, L * 0.12), new Point(L * 0.28, L * 0.15));
            g.LineTo(new Point(-L * 0.36, L * 0.15));
            g.QuadraticBezierTo(new Point(-L * 0.52, L * 0.12), new Point(-L * 0.5, -L * 0.1));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(Wood), woodPen, hull);
        ctx.DrawLine(Pen(owner, Math.Max(1.5, L * 0.065)), new Point(-L * 0.44, -L * 0.02), new Point(L * 0.47, -L * 0.06));
        ctx.DrawLine(Pen(WithAlpha(Colors.White, 0.35), Math.Max(1, L * 0.03)), new Point(-L * 0.42, -L * 0.08), new Point(L * 0.45, -L * 0.125));

        if (level == 0)
        {
            // Oars dipping in and out of the water
            double a = Math.Sin(time * 5) * 0.45;
            var oarPen = Pen(WoodDark, Math.Max(1.5, L * 0.04));
            for (int i = 0; i < 2; i++)
            {
                double x = L * (i == 0 ? -0.18 : 0.14);
                var grip = new Point(x, -L * 0.06);
                var blade = new Point(x - L * 0.34 * Math.Cos(0.9 + a), -L * 0.06 + L * 0.34 * Math.Sin(0.9 + a));
                ctx.DrawLine(oarPen, grip, blade);
                Ell(ctx, Wood, blade.X, blade.Y, L * 0.06, L * 0.035, woodPen);
            }
        }
    }

    // ---------------------------------------------------------------- units

    /// <summary>A unit standing still, fitted into <paramref name="box"/>, for cards and labels.</summary>
    public static void DrawUnitIcon(DrawingContext ctx, UnitType type, Rect box, Color owner)
    {
        double h = box.Height;
        double s = type == UnitType.Floaty ? h / 1.45 : h * 0.62 / (2.5 * Catalog.Units[type].Radius);
        DrawUnit(ctx, type, new Point(box.Center.X, box.Y + h * 0.92), s, owner, new UnitPose { MoveAngle = 0.3, Phase = Math.PI / 2 });
    }

    /// <summary>A plain hopping gumdrop, used for the crew of ships on the world map.</summary>
    public static void DrawBlob(DrawingContext ctx, Point ground, double r, Color color, double hop)
    {
        Ell(ctx, Shadow, ground.X, ground.Y, r * (1 - hop * 0.3), r * 0.35);
        double h = hop * r * 0.9;
        double squash = 1 - (1 - hop) * (1 - hop) * 0.25;
        Ell(ctx, color, ground.X, ground.Y - h - r * squash, r * (2 - squash), r * squash, Pen(Darken(color, 0.4), Math.Max(1, r * 0.12)));
        Ell(ctx, Lighten(color, 0.55), ground.X - r * 0.35, ground.Y - h - r * squash * 1.4, r * 0.25, r * 0.17);
    }

    /// <summary>Draws a unit standing (or hopping) at ground point <paramref name="g"/>.</summary>
    public static void DrawUnit(DrawingContext ctx, UnitType type, Point g, double s, Color owner, in UnitPose pose)
    {
        var def = Catalog.Units[type];
        double r = def.Radius * s * 1.25;
        var body = Mix(C(def.Color), Colors.White, pose.Flash * 0.8);
        if (pose.Slowed)
            body = Mix(body, Color.Parse("#C77DFF"), 0.45);
        var pen = Pen(Darken(C(def.Color), 0.5), Math.Max(1, s * 0.03));
        var ownerPen = Pen(Darken(owner, 0.4), Math.Max(1, s * 0.02));
        double dx = Math.Cos(pose.MoveAngle), dy = Math.Sin(pose.MoveAngle);

        switch (type)
        {
            case UnitType.Bopper:
            {
                // A jelly gumdrop wearing its owner's cap.
                double hop = Math.Abs(Math.Sin(pose.Phase + pose.Time * 7)) * (pose.Moving ? 1 : 0.35);
                double h = hop * s * 0.2;
                double sy = 1 - (1 - hop) * (1 - hop) * 0.25, sx = 2 - sy;
                double cy = g.Y - h - r * sy;
                Ell(ctx, Shadow, g.X, g.Y, r * (1 - hop * 0.3), r * 0.35);
                Ell(ctx, body, g.X, cy, r * sx, r * sy, pen);
                double lean = dx * r * 0.2;
                var cap = new StreamGeometry();
                using (var gg = cap.Open())
                {
                    gg.BeginFigure(new Point(g.X - r * 0.75 * sx + lean, cy - r * 0.35 * sy), true);
                    gg.ArcTo(new Point(g.X + r * 0.75 * sx + lean, cy - r * 0.35 * sy), new Size(r * 0.75 * sx, r * 0.7 * sy), 0, false, SweepDirection.Clockwise);
                    gg.EndFigure(true);
                }
                ctx.DrawGeometry(Brush(owner), ownerPen, cap);
                Ell(ctx, Lighten(body, 0.6), g.X - r * 0.4, cy + r * 0.05, r * 0.18, r * 0.12);
                break;
            }
            case UnitType.Brute:
            {
                // An armored block hiding behind a big shield in its owner's color.
                double hop = Math.Abs(Math.Sin(pose.Phase + pose.Time * 4)) * (pose.Moving ? 1 : 0.2);
                double h = hop * s * 0.05;
                double swing = pose.Attacking ? Math.Sin(pose.Time * 9) * 0.18 : 0;
                Ell(ctx, Shadow, g.X, g.Y, r * 1.15, r * 0.4);
                using (ctx.PushTransform(Matrix.CreateTranslation(-g.X, -g.Y) * Matrix.CreateRotation(swing) * Matrix.CreateTranslation(g.X, g.Y)))
                {
                    double top = g.Y - h - r * 1.7;
                    RRect(ctx, body, g.X - r, top, r * 2, r * 1.7, r * 0.55, pen);
                    // Armor plates and spikes
                    var plate = Pen(Darken(body, 0.25), Math.Max(1, s * 0.025));
                    ctx.DrawLine(plate, new Point(g.X - r * 0.8, top + r * 0.6), new Point(g.X + r * 0.8, top + r * 0.6));
                    ctx.DrawLine(plate, new Point(g.X - r * 0.8, top + r * 1.1), new Point(g.X + r * 0.8, top + r * 1.1));
                    for (int i = -1; i <= 1; i++)
                        ctx.DrawGeometry(Brush(Color.Parse("#D9D4DE")), plate,
                            Poly(new Point(g.X + i * r * 0.55 - r * 0.15, top + r * 0.08), new Point(g.X + i * r * 0.55, top - r * 0.3), new Point(g.X + i * r * 0.55 + r * 0.15, top + r * 0.08)));
                    // Shield on the side it's heading
                    double sxp = g.X + dx * r * 0.75, syp = g.Y - h - r * 0.8 + Math.Max(0, dy) * r * 0.25;
                    Ell(ctx, owner, sxp, syp, r * 0.62, r * 0.72, ownerPen);
                    Ell(ctx, Lighten(owner, 0.35), sxp, syp, r * 0.35, r * 0.42);
                    Ell(ctx, Color.Parse("#E6E1EA"), sxp, syp, r * 0.13, r * 0.13, ownerPen);
                }
                break;
            }
            case UnitType.Zoomer:
            {
                // A sleek dart with a fin in its owner's color.
                double hop = Math.Abs(Math.Sin(pose.Phase + pose.Time * 12)) * (pose.Moving ? 1 : 0.3);
                double cy = g.Y - r - hop * s * 0.08;
                Ell(ctx, Shadow, g.X, g.Y, r * 1.1, r * 0.35);
                if (pose.Moving)
                {
                    var streak = Pen(Color.FromArgb(130, 255, 255, 255), Math.Max(1, s * 0.03));
                    for (int i = -1; i <= 1; i++)
                    {
                        double ox = -dy * i * r * 0.5, oy = dx * i * r * 0.5;
                        ctx.DrawLine(streak, new Point(g.X - dx * r * 1.4 + ox, cy - dy * r * 1.4 + oy),
                            new Point(g.X - dx * r * 2.6 + ox, cy - dy * r * 2.6 + oy));
                    }
                }
                using (ctx.PushTransform(Matrix.CreateRotation(pose.MoveAngle) * Matrix.CreateTranslation(g.X, cy)))
                {
                    double stretch = pose.Moving ? 1.25 : 1;
                    var dart = new StreamGeometry();
                    using (var gg = dart.Open())
                    {
                        gg.BeginFigure(new Point(r * 1.3 * stretch, 0), true);
                        gg.CubicBezierTo(new Point(r * 0.4, -r * 1.0), new Point(-r * 1.0, -r * 0.9), new Point(-r * 1.0, 0));
                        gg.CubicBezierTo(new Point(-r * 1.0, r * 0.9), new Point(r * 0.4, r * 1.0), new Point(r * 1.3 * stretch, 0));
                        gg.EndFigure(true);
                    }
                    ctx.DrawGeometry(Brush(body), pen, dart);
                    double flap = Math.Sin(pose.Time * 20 + pose.Phase) * r * 0.15;
                    ctx.DrawGeometry(Brush(owner), ownerPen,
                        Poly(new Point(-r * 0.2, 0), new Point(-r * 1.25, -r * 0.75 + flap), new Point(-r * 0.95, 0), new Point(-r * 1.25, r * 0.75 - flap)));
                    Ell(ctx, Lighten(body, 0.6), r * 0.35, -r * 0.35, r * 0.3, r * 0.14);
                }
                break;
            }
            case UnitType.Floaty:
            {
                // A striped balloon carrying a bomb.
                double bob = Math.Sin(pose.Phase + pose.Time * 2.5) * s * 0.05;
                double alt = s * 0.75 + bob;
                Ell(ctx, Color.FromArgb(36, 40, 20, 60), g.X, g.Y, r * 0.8, r * 0.28);
                double bx = g.X, by = g.Y - alt;
                var str = Pen(Color.FromArgb(160, 60, 40, 80), Math.Max(1, s * 0.015));
                ctx.DrawLine(str, new Point(bx - r * 0.55, by + r * 0.7), new Point(bx - r * 0.25, by + r * 1.25));
                ctx.DrawLine(str, new Point(bx + r * 0.55, by + r * 0.7), new Point(bx + r * 0.25, by + r * 1.25));
                RRect(ctx, Color.Parse("#B07D4F"), bx - r * 0.32, by + r * 1.2, r * 0.64, r * 0.38, r * 0.1, Pen(Color.Parse("#6E4A2A"), Math.Max(1, s * 0.02)));
                Ell(ctx, Color.Parse("#2D2D2D"), bx, by + r * 1.75, r * 0.2, r * 0.2);
                Ell(ctx, body, bx, by, r * 1.05, r * 1.15, pen);
                // Owner stripes
                Ell(ctx, owner, bx, by, r * 0.5, r * 1.13);
                Ell(ctx, body, bx, by, r * 0.18, r * 1.1);
                ctx.DrawEllipse(null, pen, new Point(bx, by), r * 1.05, r * 1.15);
                Ell(ctx, WithAlpha(Colors.White, 0.7), bx - r * 0.5, by - r * 0.45, r * 0.18, r * 0.3);
                break;
            }
            case UnitType.Kaboomer:
            {
                // A round bomb on little feet, fuse fizzing.
                double step = Math.Sin(pose.Phase + pose.Time * 9) * (pose.Moving ? 1 : 0.1);
                double waddle = step * 0.18;
                Ell(ctx, Shadow, g.X, g.Y, r, r * 0.35);
                var foot = Color.Parse("#4A3B2E");
                Ell(ctx, foot, g.X - r * 0.4, g.Y - Math.Max(0, step) * r * 0.25, r * 0.28, r * 0.16);
                Ell(ctx, foot, g.X + r * 0.4, g.Y - Math.Max(0, -step) * r * 0.25, r * 0.28, r * 0.16);
                using (ctx.PushTransform(Matrix.CreateTranslation(-g.X, -g.Y) * Matrix.CreateRotation(waddle) * Matrix.CreateTranslation(g.X, g.Y)))
                {
                    double cy = g.Y - r * 1.1;
                    ctx.DrawLine(Pen(Color.Parse("#A58B6F"), Math.Max(1, s * 0.03)), new Point(g.X + r * 0.3, cy - r * 0.85), new Point(g.X + r * 0.6, cy - r * 1.4));
                    double flick = 0.7 + 0.3 * Math.Sin(pose.Time * 30 + pose.Phase);
                    Ell(ctx, Color.Parse("#FFB703"), g.X + r * 0.6, cy - r * 1.4, r * 0.28 * flick, r * 0.28 * flick);
                    Ell(ctx, Color.Parse("#FFF3B0"), g.X + r * 0.6, cy - r * 1.4, r * 0.12, r * 0.12);
                    Ell(ctx, body, g.X, cy, r, r, pen);
                    RRect(ctx, Color.Parse("#5A5A5A"), g.X + r * 0.15, cy - r * 1.02, r * 0.3, r * 0.22, r * 0.06);
                    RRect(ctx, owner, g.X - r * 0.97, cy - r * 0.12, r * 1.94, r * 0.28, r * 0.1);
                    Ell(ctx, Color.FromArgb(110, 255, 255, 255), g.X - r * 0.4, cy - r * 0.45, r * 0.25, r * 0.18);
                }
                break;
            }
        }
    }

    /// <summary>Height above ground of a unit's body center, for health bars and hit effects.</summary>
    public static double BodyHeight(UnitType type, double s) =>
        type == UnitType.Floaty ? s * 0.75 : Catalog.Units[type].Radius * s * 1.25 * 1.2;

    /// <summary>Height of a building's top above its hex center, for health bars.</summary>
    public static double TopHeight(BuildingType type, double s) => type switch
    {
        BuildingType.Hq => s * 1.2,
        BuildingType.Wall => s * 0.45,
        BuildingType.GoldMine => s * 0.6,
        BuildingType.Zapper => s * 0.95,
        _ => s * 0.75,
    };
}
