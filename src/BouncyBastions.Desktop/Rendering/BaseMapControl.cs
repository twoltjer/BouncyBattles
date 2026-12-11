using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BouncyBastions.Core;
using static BouncyBastions.Desktop.Rendering.Gfx;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>Draws one player's hex base and the fight inside it, and reports clicks on hexes.</summary>
public sealed class BaseMapControl : Control
{
    private const double ViewRadius = 7.8;
    private static readonly double HexCorner = 1 / Math.Sqrt(3);

    private static readonly Color[] TileColors = [Color.Parse("#BFEAB0"), Color.Parse("#B2E3A3"), Color.Parse("#C9F0BB")];
    private static readonly Color FieldColor = Color.Parse("#E8F5D6");
    private static readonly Color PathColor = Color.Parse("#F3E3C3");
    private static readonly Color Danger = Color.Parse("#FF3B3B");
    private static readonly Color Planned = Color.Parse("#FF5D8F");

    private readonly Dictionary<int, double> _lastAngles = [];
    private StreamGeometry? _hexGeo;
    private double _hexGeoScale;
    private Hex? _hover;

    public GameSession? Session { get; set; }
    public int ViewedPlayerId { get; set; }
    public BuildingType? PlacementType { get; set; }
    public Hex? SelectedHex { get; set; }
    /// <summary>The side the local player's next army would enter this base from, if this base is their target.</summary>
    public int? PlannedSide { get; set; }

    /// <summary>Raised on a click inside the base; the bool is true for a right click.</summary>
    public event Action<Hex, bool>? HexClicked;

    public BaseMapControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    private double Scale => Math.Max(4, Math.Min(Bounds.Width, Bounds.Height) / (2 * ViewRadius));

    private Point Center
    {
        get
        {
            var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
            if (Session is null)
                return c;
            double shake = Session.Fx.Shake(ViewedPlayerId) * Scale * 0.25;
            double t = Session.VisualTime;
            return new Point(c.X + Math.Sin(t * 53) * shake, c.Y + Math.Cos(t * 47) * shake);
        }
    }

    private Point ToScreen(Vec2 v)
    {
        var c = Center;
        double s = Scale;
        return new Point(c.X + v.X * s, c.Y + v.Y * s);
    }

    private Vec2 ToWorld(Point p)
    {
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        return new Vec2((p.X - c.X) / Scale, (p.Y - c.Y) / Scale);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var hex = Hex.FromWorld(ToWorld(e.GetPosition(this)));
        _hover = BaseState.InBounds(hex) ? hex : null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var hex = Hex.FromWorld(ToWorld(point.Position));
        HexClicked?.Invoke(hex, point.Properties.IsRightButtonPressed);
        e.Handled = true;
    }

    private StreamGeometry HexGeometry(double s)
    {
        if (_hexGeo != null && Math.Abs(_hexGeoScale - s) < 0.01)
            return _hexGeo;
        var geo = new StreamGeometry();
        double r = s * HexCorner * 0.95;
        using (var g = geo.Open())
        {
            for (int i = 0; i < 6; i++)
            {
                double ang = Math.PI / 180 * (60 * i - 30);
                var p = new Point(r * Math.Cos(ang), r * Math.Sin(ang));
                if (i == 0)
                    g.BeginFigure(p, true);
                else
                    g.LineTo(p);
            }
            g.EndFigure(true);
        }
        _hexGeo = geo;
        _hexGeoScale = s;
        return geo;
    }

    public static double LastRenderMs;

    public override void Render(DrawingContext ctx)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        RenderCore(ctx);
        LastRenderMs = sw.Elapsed.TotalMilliseconds;
    }

    private void RenderCore(DrawingContext ctx)
    {
        ctx.FillRectangle(Brush(FieldColor), new Rect(Bounds.Size));
        if (Session is null)
            return;

        var match = Session.Match;
        var owner = match.GetPlayer(ViewedPlayerId);
        var bs = owner.Base;
        double s = Scale;
        double now = Session.VisualTime;
        double alpha = Session.Alpha;
        var fx = Session.Fx;
        bool mine = ViewedPlayerId == Session.LocalPlayerId;

        DrawGround(ctx, owner, s);

        // Hex tiles
        var hexGeo = HexGeometry(s);
        foreach (var h in Hex.Spiral(Catalog.BaseRadius))
        {
            var c = ToScreen(h.ToWorld());
            var color = TileColors[(((h.Q * 7 + h.R * 13 + h.Q * h.R) % 3) + 3) % 3];
            if (!owner.Alive)
                color = Mix(color, Color.Parse("#C8C2CC"), 0.7);
            using (ctx.PushTransform(Matrix.CreateTranslation(c.X, c.Y)))
                ctx.DrawGeometry(Brush(color), Pen(Lighten(color, 0.35), Math.Max(1, s * 0.03)), hexGeo);
        }

        // Selection and placement previews
        if (SelectedHex is Hex sel && bs.Buildings.TryGetValue(sel, out var selected))
        {
            DrawRange(ctx, selected.Pos, selected.Def, s, Color.Parse("#4D96FF"));
            using (ctx.PushTransform(Matrix.CreateTranslation(ToScreen(selected.Pos).X, ToScreen(selected.Pos).Y)))
                ctx.DrawGeometry(null, Pen(Color.Parse("#4D96FF"), s * 0.07), hexGeo);
        }

        if (mine && PlacementType is BuildingType placing && _hover is Hex hov)
        {
            bool ok = match.Validate(new PlaceBuildingCommand(Session.LocalPlayerId, placing, hov)) == null;
            var tint = ok ? Color.Parse("#3DBE6C") : Color.Parse("#FF5D5D");
            var hc = ToScreen(hov.ToWorld());
            using (ctx.PushTransform(Matrix.CreateTranslation(hc.X, hc.Y)))
                ctx.DrawGeometry(Brush(WithAlpha(tint, 0.35)), Pen(tint, s * 0.06), hexGeo);
            DrawRange(ctx, hov.ToWorld(), Catalog.Buildings[placing], s, tint);
        }
        else if (_hover is Hex hv && bs.Buildings.ContainsKey(hv) && SelectedHex != hv)
        {
            var hc = ToScreen(hv.ToWorld());
            using (ctx.PushTransform(Matrix.CreateTranslation(hc.X, hc.Y)))
                ctx.DrawGeometry(null, Pen(WithAlpha(Colors.White, 0.8), s * 0.05), hexGeo);
            DrawRange(ctx, bs.Buildings[hv].Pos, bs.Buildings[hv].Def, s, Colors.White);
        }

        fx.DrawGround(ctx, ViewedPlayerId, ToScreen, s);

        // The base's stonework goes down first as one piece, so connected walls
        // and tower plinths merge without seams.
        var poses = new Dictionary<int, BuildingPose>();
        var masonry = new List<Sprites.MasonryPiece>();
        foreach (var b in bs.Buildings.Values)
        {
            var pose = PoseFor(b, bs, now, fx);
            poses[b.Id] = pose;
            if (Sprites.MasonryFor(b.Type, ToScreen(b.Pos), pose) is { } piece)
                masonry.Add(piece);
        }
        Sprites.DrawMasonry(ctx, masonry, s, C(owner.Color));

        // Buildings and ground units, back to front.
        var drawables = new List<(double Y, int Kind, object Item)>();
        foreach (var b in bs.Buildings.Values)
            drawables.Add((b.Pos.Y, 0, b));
        foreach (var u in bs.Units)
            drawables.Add((u.Flying ? 1000 + u.Pos.Y : Vec2.Lerp(u.PrevPos, u.Pos, alpha).Y, 1, u));
        drawables.Sort((a, b) => a.Y.CompareTo(b.Y));

        var ownerColor = C(owner.Color);
        foreach (var (_, kind, item) in drawables)
        {
            if (kind == 0)
                DrawBuildingAt(ctx, (Building)item, s, ownerColor, poses[((Building)item).Id]);
            else
                DrawUnitAt(ctx, (Unit)item, s, now, alpha, match, fx);
        }

        // Ghost of the building being placed
        if (mine && PlacementType is BuildingType ghost && _hover is Hex gh && !bs.Buildings.ContainsKey(gh))
        {
            using (ctx.PushOpacity(0.6))
            {
                var pose = new BuildingPose
                {
                    Time = now, ScaleX = 1 + Math.Sin(now * 6) * 0.04, ScaleY = 1 - Math.Sin(now * 6) * 0.04,
                    Connections = ConnectionMask(bs, gh, ghost),
                };
                Sprites.DrawBuilding(ctx, ghost, ToScreen(gh.ToWorld()), s, ownerColor, pose);
            }
        }

        DrawProjectiles(ctx, bs, s, alpha);
        fx.DrawOver(ctx, ViewedPlayerId, ToScreen, s);
        DrawEntryLabels(ctx, owner, s);

        if (!owner.Alive)
        {
            var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
            DrawCenteredText(ctx, "KNOCKED OUT!", c, s * 1.1, Color.Parse("#FF5D8F"), Colors.White);
        }

        CleanupAngles(bs);
    }

    /// <summary>A warning pill at the side each incoming army will enter from, and one for the side you plan to attack.</summary>
    private void DrawEntryLabels(DrawingContext ctx, Player owner, double s)
    {
        var match = Session!.Match;
        double size = Math.Max(10, s * 0.26);
        for (int side = 0; side < 6; side++)
        {
            var labels = match.Armies
                .Where(a => a.TargetId == owner.Id && a.Side == side)
                .OrderBy(a => a.ArriveTick)
                .Select(a => ($"{match.GetPlayer(a.OwnerId).Name}: {a.Count} in {Math.Max(0, (a.ArriveTick - match.Tick) * Catalog.Dt):0}s", Danger))
                .ToList();
            if (PlannedSide == side)
                labels.Insert(0, ("You attack here", Planned));
            if (labels.Count == 0)
                continue;

            var anchor = ToScreen(Match.SideDirection(side) * (Catalog.BaseRadius + 1.2));
            double margin = s * 2.4;
            double step = size * 2.1;
            double y = Math.Clamp(anchor.Y - step * (labels.Count - 1) / 2, 90, Bounds.Height - 70 - step * (labels.Count - 1));
            double x = Math.Clamp(anchor.X, margin, Bounds.Width - margin);
            foreach (var (text, color) in labels)
            {
                DrawPill(ctx, text, new Point(x, y), size, WithAlpha(color, 0.92), Colors.White);
                y += step;
            }
        }
    }

    private void DrawGround(DrawingContext ctx, Player owner, double s)
    {
        // Soft dirt patches on the six sides attackers can march in from.
        var center = ToScreen(Vec2.Zero);
        var match = Session!.Match;
        double now = Session.VisualTime;
        for (int side = 0; side < 6; side++)
        {
            var p = ToScreen(Match.SideDirection(side) * (Catalog.BaseRadius + 1.2));
            ctx.DrawEllipse(Brush(WithAlpha(PathColor, 0.75)), null, p, s * 1.6, s * 1.4);

            // Incoming armies tint the patch they will enter through.
            var incoming = match.Armies.Where(a => a.TargetId == owner.Id && a.Side == side).ToList();
            if (incoming.Count > 0)
            {
                double pulse = 0.5 + 0.5 * Math.Sin(now * 7);
                ctx.DrawEllipse(Brush(WithAlpha(C(match.GetPlayer(incoming[0].OwnerId).Color), 0.25 + 0.15 * pulse)), DashedPen(WithAlpha(Danger, 0.8), Math.Max(2, s * 0.07), 2, 1.5), p, s * 1.6, s * 1.4);
            }
            if (PlannedSide == side)
                ctx.DrawEllipse(Brush(WithAlpha(Planned, 0.2)), DashedPen(Planned, Math.Max(2, s * 0.07), 2, 1.5), p, s * 1.6, s * 1.4);
        }
        double radius = (Catalog.BaseRadius + 0.6) * s;
        ctx.DrawEllipse(Brush(Color.Parse("#D5EDC2")), null, center, radius, radius * 0.95);
    }

    /// <summary>Which neighbors a wall or tower at <paramref name="hex"/> joins up with.</summary>
    private static int ConnectionMask(BaseState bs, Hex hex, BuildingType type)
    {
        if (!Sprites.Connects(type))
            return 0;
        int mask = 0;
        for (int i = 0; i < 6; i++)
            if (bs.Buildings.TryGetValue(hex.Neighbor(i), out var n) && Sprites.Connects(n.Type))
                mask |= 1 << i;
        return mask;
    }

    private void DrawRange(DrawingContext ctx, Vec2 pos, BuildingDef def, double s, Color color)
    {
        if (def.Range <= 0)
            return;
        var c = ToScreen(pos);
        ctx.DrawEllipse(Brush(WithAlpha(color, 0.12)), Pen(WithAlpha(color, 0.7), Math.Max(1.5, s * 0.04)), c, def.Range * s, def.Range * s);
        if (def.MinRange > 0)
            ctx.DrawEllipse(Brush(WithAlpha(Color.Parse("#FF5D5D"), 0.12)), Pen(WithAlpha(Color.Parse("#FF5D5D"), 0.5), Math.Max(1, s * 0.03)),
                c, def.MinRange * s, def.MinRange * s);
    }

    private static BuildingPose PoseFor(Building b, BaseState bs, double now, FxSystem fx)
    {
        var anim = fx.Anim(b.Id);
        var pose = new BuildingPose
        {
            Time = now + b.Id * 0.37, Facing = b.Facing, HpFraction = b.Hp / b.Def.MaxHp,
            Connections = ConnectionMask(bs, b.Hex, b.Type),
        };

        double pop = now - anim.PopStart;
        double popScale = pop < 0.7 ? EaseOutElastic(pop / 0.7) : 1;
        double breathe = 1 + 0.025 * Math.Sin(now * 2.4 + b.Id);
        double fire = Wobble(now - anim.FireStart, 22, 9) * 0.14;
        double hit = now - anim.HitStart;

        pose.ScaleX = popScale * (2 - breathe) * (1 + fire);
        pose.ScaleY = popScale * breathe * (1 - fire);
        pose.Flash = Math.Max(0, 1 - hit / 0.12);
        pose.Rotation = Wobble(hit, 28, 10) * 0.07;
        pose.Charge = b.Def.Cooldown > 0 ? Math.Clamp(1 - b.CooldownLeft / b.Def.Cooldown, 0, 1) : 1;
        return pose;
    }

    private void DrawBuildingAt(DrawingContext ctx, Building b, double s, Color ownerColor, in BuildingPose pose)
    {
        var c = ToScreen(b.Pos);
        Sprites.DrawBuilding(ctx, b.Type, c, s, ownerColor, pose, withMasonry: false);

        if (b.Hp < b.Def.MaxHp)
            DrawHpBar(ctx, new Point(c.X, c.Y - Sprites.TopHeight(b.Type, s)), s * 0.6, b.Hp / b.Def.MaxHp, s);
    }

    private void DrawUnitAt(DrawingContext ctx, Unit u, double s, double now, double alpha, Match match, FxSystem fx)
    {
        var pos = Vec2.Lerp(u.PrevPos, u.Pos, alpha);
        var delta = u.Pos - u.PrevPos;
        bool moving = delta.LengthSquared > 1e-6;
        double angle = _lastAngles.GetValueOrDefault(u.Id, 0);
        if (moving)
        {
            angle = Math.Atan2(delta.Y, delta.X);
            _lastAngles[u.Id] = angle;
        }
        else if (u.TargetId is int tid && match.GetPlayer(ViewedPlayerId).Base.FindBuilding(tid) is { } target)
        {
            var to = target.Pos - pos;
            angle = Math.Atan2(to.Y, to.X);
        }

        // Pop in when the unit arrives.
        double age = (match.Tick - u.SpawnTick) * Catalog.Dt;
        var g = ToScreen(pos);
        var pose = new UnitPose
        {
            Time = now, Phase = u.Id * 1.7, MoveAngle = angle, Moving = moving,
            Attacking = u.IsAttacking, Slowed = u.Slowed, Flash = fx.UnitFlash(u.Id),
        };

        if (age < 0.5)
        {
            double k = Math.Max(0.05, EaseOutElastic(age / 0.5));
            using (ctx.PushTransform(Matrix.CreateTranslation(-g.X, -g.Y) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(g.X, g.Y)))
                Sprites.DrawUnit(ctx, u.Type, g, s, C(match.GetPlayer(u.OwnerId).Color), pose);
        }
        else
        {
            Sprites.DrawUnit(ctx, u.Type, g, s, C(match.GetPlayer(u.OwnerId).Color), pose);
        }

        if (u.Hp < u.Def.MaxHp)
            DrawHpBar(ctx, new Point(g.X, g.Y - Sprites.BodyHeight(u.Type, s) - u.Def.Radius * s * 1.6), s * 0.35, u.Hp / u.Def.MaxHp, s * 0.7);
    }

    private static void DrawHpBar(DrawingContext ctx, Point center, double width, double fraction, double s)
    {
        double h = Math.Max(3, s * 0.07);
        var rect = new Rect(center.X - width / 2, center.Y - h / 2, width, h);
        ctx.DrawRectangle(Brush(Color.FromArgb(160, 61, 44, 78)), null, rect.Inflate(1.5), h, h);
        var color = fraction > 0.5 ? Color.Parse("#3DBE6C") : fraction > 0.25 ? Color.Parse("#FFB703") : Color.Parse("#FF5D5D");
        ctx.DrawRectangle(Brush(color), null, new Rect(rect.X, rect.Y, width * Math.Clamp(fraction, 0, 1), h), h / 2, h / 2);
    }

    private void DrawProjectiles(DrawingContext ctx, BaseState bs, double s, double alpha)
    {
        foreach (var p in bs.Projectiles)
        {
            var pos = Vec2.Lerp(p.PrevPos, p.Pos, alpha);
            var c = ToScreen(pos);
            switch (p.Kind)
            {
                case ProjectileKind.Shell:
                {
                    double t = Math.Clamp((p.Elapsed + alpha * Catalog.Dt) / p.Duration, 0, 1);
                    double height = 4 * t * (1 - t) * s * 1.8;
                    ctx.DrawEllipse(Brush(Color.FromArgb(50, 40, 20, 60)), null, c, s * 0.1, s * 0.05);
                    ctx.DrawEllipse(Brush(Color.Parse("#4A3F55")), Pen(Colors.White, s * 0.02), new Point(c.X, c.Y - height - s * 0.3), s * 0.11, s * 0.11);
                    break;
                }
                case ProjectileKind.CastleBolt:
                    ctx.DrawEllipse(Brush(Color.Parse("#FFB347")), Pen(Colors.White, s * 0.02), new Point(c.X, c.Y - s * 0.55), s * 0.08, s * 0.08);
                    break;
                default:
                    ctx.DrawEllipse(Brush(Color.Parse("#7BE36F")), Pen(Color.Parse("#2E8B3A"), s * 0.02), new Point(c.X, c.Y - s * 0.4), s * 0.065, s * 0.065);
                    break;
            }
        }
    }

    private void CleanupAngles(BaseState bs)
    {
        if (_lastAngles.Count < 600)
            return;
        var alive = bs.Units.Select(u => u.Id).ToHashSet();
        foreach (var id in _lastAngles.Keys.Where(id => !alive.Contains(id)).ToList())
            _lastAngles.Remove(id);
    }
}
