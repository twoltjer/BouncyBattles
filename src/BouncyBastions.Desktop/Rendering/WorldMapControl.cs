using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BouncyBastions.Core;
using static BouncyBastions.Desktop.Rendering.Gfx;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>
/// The overworld: every player's island, the travel time between them, and
/// the armies marching across.
/// </summary>
public sealed class WorldMapControl : Control
{
    private const double IslandRadius = 6.5;
    private static readonly Color Sea = Color.Parse("#8FD6F2");
    private static readonly Color SeaDeep = Color.Parse("#6CC3E8");
    private static readonly Color Sand = Color.Parse("#F7E2B5");
    private static readonly Color Grass = Color.Parse("#9EDC8A");
    private static readonly Color Accent = Color.Parse("#FF5D8F");

    private int? _hover;

    public GameSession? Session { get; set; }
    public int? SelectedTargetId { get; set; }
    public IReadOnlyDictionary<UnitType, int>? Draft { get; set; }
    /// <summary>The side of the selected target the next army would enter from.</summary>
    public int? SelectedSide { get; set; }

    /// <summary>Raised when a player's island is clicked; the bool is true for a double click.</summary>
    public event Action<int, bool>? PlayerClicked;

    public WorldMapControl()
    {
        ClipToBounds = true;
    }

    private double Scale => Math.Max(1, Math.Min((Bounds.Width - 60) / WorldMap.Width, (Bounds.Height - 60) / WorldMap.Height));

    private Point ToScreen(Vec2 w)
    {
        double s = Scale;
        double ox = (Bounds.Width - WorldMap.Width * s) / 2, oy = (Bounds.Height - WorldMap.Height * s) / 2;
        return new Point(ox + w.X * s, oy + w.Y * s);
    }

    private int? HitTest(Point p)
    {
        if (Session is null)
            return null;
        foreach (var player in Session.Match.Players)
        {
            var c = ToScreen(player.WorldPos);
            if (Math.Abs(p.X - c.X) < IslandRadius * Scale && Math.Abs(p.Y - c.Y) < IslandRadius * Scale * 0.8)
                return player.Id;
        }
        return null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _hover = HitTest(e.GetPosition(this));
        Cursor = _hover != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (HitTest(e.GetPosition(this)) is int id)
            PlayerClicked?.Invoke(id, e.ClickCount >= 2);
        e.Handled = true;
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brush(Sea), new Rect(Bounds.Size));
        if (Session is null)
            return;

        var match = Session.Match;
        double s = Scale;
        double now = Session.VisualTime;
        var me = Session.Me;

        DrawWaves(ctx, now);

        // Routes between every pair of islands
        var players = match.Players;
        var faint = DashedPen(WithAlpha(Colors.White, 0.45), Math.Max(1.5, s * 0.25), 2, 3);
        for (int i = 0; i < players.Count; i++)
            for (int j = i + 1; j < players.Count; j++)
            {
                if (!players[i].Alive || !players[j].Alive || i == me.Id || j == me.Id)
                    continue;
                ctx.DrawLine(faint, ToScreen(players[i].WorldPos), ToScreen(players[j].WorldPos));
            }

        // Routes from me, labelled with travel time for the army being drafted
        var draft = Draft is { } d && d.Values.Sum() > 0 ? d : new Dictionary<UnitType, int> { [UnitType.Bopper] = 1 };
        foreach (var p in players)
        {
            if (p.Id == me.Id || !p.Alive || !me.Alive)
                continue;
            bool selected = SelectedTargetId == p.Id;
            var a = ToScreen(me.WorldPos);
            var b = ToScreen(p.WorldPos);
            var pen = DashedPen(WithAlpha(selected ? Accent : Colors.White, selected ? 1 : 0.9), Math.Max(2, s * (selected ? 0.55 : 0.35)), 1.5, 2);
            ctx.DrawLine(pen, a, b);
            double secs = match.TravelSeconds(me.Id, p.Id, draft, selected ? SelectedSide : null);
            var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            DrawPill(ctx, $"{secs:0}s", mid, Math.Max(11, s * 1.5), selected ? Accent : Color.Parse("#3D2C4E"), Colors.White);
        }

        foreach (var p in players)
            DrawIsland(ctx, p, s, now, match);

        if (SelectedTargetId is int target && SelectedSide is int side)
        {
            var c = ToScreen(players[target].WorldPos);
            DrawSideArrow(ctx, new Point(c.X, c.Y + Math.Sin(now * 1.6 + target) * s * 0.15), IslandRadius * s, side, now);
        }

        foreach (var army in match.Armies)
            DrawArmy(ctx, army, s, now, match);

        if (match.InPeace)
            DrawPill(ctx, $"Peace time: build up! Attacks open in {match.PeaceSecondsLeft:0}s", new Point(Bounds.Width / 2, 26), 15,
                Color.Parse("#3D2C4E"), Colors.White);
    }

    private void DrawWaves(DrawingContext ctx, double now)
    {
        var pen = Pen(WithAlpha(Colors.White, 0.25), 2);
        double step = 46;
        for (double y = 20; y < Bounds.Height; y += step)
            for (double x = ((y / step) % 2) * 40; x < Bounds.Width; x += 90)
            {
                double ox = Math.Sin(now * 0.8 + y * 0.05 + x * 0.01) * 8;
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(x + ox, y), false);
                    g.QuadraticBezierTo(new Point(x + ox + 8, y - 6), new Point(x + ox + 16, y));
                    g.QuadraticBezierTo(new Point(x + ox + 24, y + 6), new Point(x + ox + 32, y));
                    g.EndFigure(false);
                }
                ctx.DrawGeometry(null, pen, geo);
            }
    }

    private void DrawIsland(DrawingContext ctx, Player p, double s, double now, Match match)
    {
        var c = ToScreen(p.WorldPos);
        double r = IslandRadius * s;
        bool hovered = _hover == p.Id;
        bool selected = SelectedTargetId == p.Id;
        bool isMe = p.Id == Session!.LocalPlayerId;
        double bob = Math.Sin(now * 1.6 + p.Id) * s * 0.15;
        c = new Point(c.X, c.Y + bob);

        // Highlight rings
        if (selected)
        {
            double pulse = 1 + 0.06 * Math.Sin(now * 6);
            ctx.DrawEllipse(Brush(WithAlpha(Accent, 0.18)), Pen(Accent, Math.Max(3, s * 0.5)), c, r * 1.25 * pulse, r * 0.95 * pulse);
        }
        else if (hovered)
        {
            ctx.DrawEllipse(null, Pen(WithAlpha(Colors.White, 0.9), Math.Max(2, s * 0.35)), c, r * 1.2, r * 0.92);
        }

        // Incoming attack warning around my island
        bool underThreat = match.Armies.Any(a => a.TargetId == p.Id) || p.Base.Units.Count > 0;
        if (isMe && underThreat)
        {
            double pulse = 0.5 + 0.5 * Math.Sin(now * 8);
            ctx.DrawEllipse(null, Pen(WithAlpha(Color.Parse("#FF3B3B"), 0.4 + 0.5 * pulse), Math.Max(3, s * 0.45)), c, r * 1.32, r * 1.02);
        }

        var grass = p.Alive ? Grass : Color.Parse("#C9C3CF");
        var sand = p.Alive ? Sand : Color.Parse("#E4E0E8");
        ctx.DrawEllipse(Brush(SeaDeep), null, new Point(c.X, c.Y + r * 0.18), r * 1.08, r * 0.78);
        ctx.DrawEllipse(Brush(sand), null, c, r * 1.05, r * 0.78);
        ctx.DrawEllipse(Brush(grass), null, new Point(c.X, c.Y - r * 0.06), r * 0.88, r * 0.62);
        // Little bushes
        for (int i = 0; i < 3; i++)
        {
            double ang = p.Id * 1.3 + i * 2.1;
            var bp = new Point(c.X + Math.Cos(ang) * r * 0.6, c.Y - r * 0.06 + Math.Sin(ang) * r * 0.38);
            ctx.DrawEllipse(Brush(Darken(grass, 0.12)), null, bp, r * 0.12, r * 0.09);
        }

        // Owner color ring and castle
        ctx.DrawEllipse(null, Pen(C(p.Color), Math.Max(2, s * 0.4)), new Point(c.X, c.Y - r * 0.06), r * 0.88, r * 0.62);
        if (p.Alive)
        {
            var pose = new BuildingPose { Time = now + p.Id, Facing = Math.PI / 2, ScaleY = 1 + 0.03 * Math.Sin(now * 3 + p.Id) };
            Sprites.DrawBuilding(ctx, BuildingType.Hq, new Point(c.X, c.Y + r * 0.22), r * 0.9, C(p.Color), pose);
        }
        else
        {
            DrawCenteredText(ctx, "KO", new Point(c.X, c.Y - r * 0.1), r * 0.6, Color.Parse("#8C7F99"), Colors.White);
        }

        // Name, HQ health and a summary of defenses
        string name = isMe ? $"{p.Name} (you)" : p.Name;
        DrawPill(ctx, name, new Point(c.X, c.Y + r * 0.95), Math.Max(11, s * 1.45), C(p.Color), Colors.White);
        if (p.Alive && p.Hq is { } hq)
        {
            double w = r * 1.2, h = Math.Max(5, s * 0.55);
            var rect = new Rect(c.X - w / 2, c.Y + r * 1.28, w, h);
            ctx.DrawRectangle(Brush(Color.FromArgb(150, 61, 44, 78)), null, rect.Inflate(2), h, h);
            ctx.DrawRectangle(Brush(Color.Parse("#3DBE6C")), null, new Rect(rect.X, rect.Y, w * hq.Hp / hq.Def.MaxHp, h), h / 2, h / 2);
            DrawCenteredText(ctx, $"{p.TowerCount} towers · {p.CountOf(BuildingType.GoldMine)} mines", new Point(c.X, rect.Bottom + Math.Max(9, s * 1.1)),
                Math.Max(10, s * 1.05), Color.Parse("#3D2C4E"), WithAlpha(Colors.White, 0.85));
        }
    }

    /// <summary>An arrow on the island's rim, pointing in, at the side the next army will enter from.</summary>
    private static void DrawSideArrow(DrawingContext ctx, Point c, double r, int side, double now)
    {
        var d = Match.SideDirection(side);
        double bob = 0.08 * r * Math.Sin(now * 6);
        // The island is an ellipse, so squash the vertical offset to match.
        var tip = new Point(c.X + d.X * (r * 1.15 + bob), c.Y + d.Y * (r * 0.9 + bob));
        var outward = new Vector(d.X, d.Y);
        var normal = new Vector(-d.Y, d.X);
        double length = r * 0.8, headLength = r * 0.36, headHalf = r * 0.24, shaftHalf = r * 0.09;
        Point At(double along, double across) => tip + outward * along + normal * across;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(At(headLength, headHalf));
            g.LineTo(At(headLength, shaftHalf));
            g.LineTo(At(length, shaftHalf));
            g.LineTo(At(length, -shaftHalf));
            g.LineTo(At(headLength, -shaftHalf));
            g.LineTo(At(headLength, -headHalf));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(Accent), Pen(Colors.White, Math.Max(2, r * 0.06)), geo);
    }

    private void DrawArmy(DrawingContext ctx, Army army, double s, double now, Match match)
    {
        var from = match.GetPlayer(army.OwnerId);
        var to = match.GetPlayer(army.TargetId);
        double t = army.Progress(match.Tick + Session!.Alpha);
        var a = ToScreen(from.WorldPos);
        var b = ToScreen(to.WorldPos);
        var pos = new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        var color = C(from.Color);
        bool incoming = army.TargetId == Session.LocalPlayerId;
        bool mine = army.OwnerId == Session.LocalPlayerId;

        if (incoming)
        {
            double pulse = 0.5 + 0.5 * Math.Sin(now * 9);
            ctx.DrawEllipse(Brush(WithAlpha(Color.Parse("#FF3B3B"), 0.2 + 0.2 * pulse)), Pen(Color.Parse("#FF3B3B"), 2.5), pos, s * 3.2, s * 2.6);
        }

        // A little marching crowd: one blob per few units.
        int blobs = Math.Clamp((int)Math.Ceiling(army.Count / 4.0), 1, 7);
        for (int i = 0; i < blobs; i++)
        {
            double ang = i * 2.4;
            double rr = i == 0 ? 0 : s * (0.9 + 0.3 * (i % 3));
            var bp = new Point(pos.X + Math.Cos(ang) * rr, pos.Y + Math.Sin(ang) * rr * 0.6);
            double hop = Math.Abs(Math.Sin(now * 8 + i * 1.3 + army.Id));
            Sprites.DrawBlob(ctx, bp, s * 0.9, color, hop);
        }

        double secs = Math.Max(0, (army.ArriveTick - match.Tick) * Catalog.Dt);
        string label = $"{army.Count} · {secs:0}s";
        if (incoming)
            label = $"! {label}";
        DrawPill(ctx, label, new Point(pos.X, pos.Y - s * 4.2), Math.Max(10, s * 1.2),
            incoming ? Color.Parse("#FF3B3B") : mine ? Color.Parse("#3D2C4E") : WithAlpha(color, 0.9), Colors.White);
    }
}
