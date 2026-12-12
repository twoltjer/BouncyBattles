using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BouncyBattles.Core;
using static BouncyBattles.Desktop.Rendering.Gfx;

namespace BouncyBattles.Desktop.Rendering;

/// <summary>Draws one player's hex base and the fight inside it, and reports clicks on hexes.</summary>
public sealed class BaseMapControl : Control
{
    // World units that must fit on each side of the center: the whole island, docks included.
    private const double ViewHalfWidth = 9.8;
    private const double ViewHalfHeight = 8.7;
    private static readonly double HexCorner = 1 / Math.Sqrt(3);

    private static readonly Color TileColor = Color.Parse("#C2EBB2");
    private static readonly Color Grass = Color.Parse("#A3DB8F");
    private static readonly Color Sand = Color.Parse("#F7E2B5");
    private static readonly Color WetSand = Color.Parse("#E9CF98");
    private static readonly Color Shallows = Color.Parse("#B4E6F6");
    private static readonly Color Sea = Color.Parse("#8FD6F2");
    private static readonly Color Wood = Color.Parse("#B98A5E");
    private static readonly Color WoodDark = Color.Parse("#8A6243");
    private static readonly Color DeadTint = Color.Parse("#C8C2CC");

    // Island outline radii (world units, measured to the middle of each flat side) for each layer.
    private const double GrassApothem = 6.25;
    private const double BeachApothem = 7.75;
    private const double WetApothem = 7.95;
    private const double ShallowsApothem = 8.7;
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
    /// <summary>Clicking one of your buildings sells it; the hovered one shows what it would pay.</summary>
    public bool SellMode { get; set; }
    /// <summary>The side the local player's next army would enter this base from, if this base is their target.</summary>
    public int? PlannedSide { get; set; }

    /// <summary>Raised on a click inside the base; the bool is true for a right click.</summary>
    public event Action<Hex, bool>? HexClicked;

    public BaseMapControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    private double Scale => Math.Max(4, Math.Min(Bounds.Width / (2 * ViewHalfWidth), Bounds.Height / (2 * ViewHalfHeight)));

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
        ctx.FillRectangle(Brush(Sea), new Rect(Bounds.Size));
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

        // Hex tiles: every buildable hex looks the same.
        var hexGeo = HexGeometry(s);
        var tile = owner.Alive ? TileColor : Mix(TileColor, DeadTint, 0.7);
        var tileBrush = Brush(tile);
        var tilePen = Pen(Lighten(tile, 0.35), Math.Max(1, s * 0.03));
        foreach (var h in Hex.Spiral(Catalog.BaseRadius))
        {
            var c = ToScreen(h.ToWorld());
            using (ctx.PushTransform(Matrix.CreateTranslation(c.X, c.Y)))
                ctx.DrawGeometry(tileBrush, tilePen, hexGeo);
        }

        // Selection and placement previews
        if (SelectedHex is Hex sel && bs.Buildings.TryGetValue(sel, out var selected))
        {
            DrawRange(ctx, selected.Pos, selected.Def, s, Color.Parse("#4D96FF"));
            using (ctx.PushTransform(Matrix.CreateTranslation(ToScreen(selected.Pos).X, ToScreen(selected.Pos).Y)))
                ctx.DrawGeometry(null, Pen(Color.Parse("#4D96FF"), s * 0.07), hexGeo);
        }

        var selling = SellTarget(bs, mine);
        if (mine && SellMode)
        {
            if (selling != null)
            {
                var hc = ToScreen(selling.Pos);
                using (ctx.PushTransform(Matrix.CreateTranslation(hc.X, hc.Y)))
                    ctx.DrawGeometry(Brush(WithAlpha(Danger, 0.35)), Pen(Danger, s * 0.06), hexGeo);
            }
        }
        else if (mine && PlacementType is BuildingType placing && _hover is Hex hov)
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
            var pose = PoseFor(b, bs, now, fx, match.Tick);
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
        if (selling != null)
        {
            var top = ToScreen(selling.Pos);
            DrawPill(ctx, $"Sell +${selling.SellValue}", new Point(top.X, top.Y - s * 1.1), Math.Max(11, s * 0.3), WithAlpha(Danger, 0.92), Colors.White);
        }

        if (!owner.Alive)
        {
            var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
            DrawCenteredText(ctx, "KNOCKED OUT!", c, s * 1.1, Color.Parse("#FF5D8F"), Colors.White);
        }

        CleanupAngles(bs);
    }

    /// <summary>In sell mode, the hovered building of yours that can be sold.</summary>
    private Building? SellTarget(BaseState bs, bool mine) =>
        mine && SellMode && _hover is Hex h && bs.Buildings.TryGetValue(h, out var b) && b.Type != BuildingType.Hq ? b : null;

    /// <summary>A warning pill at the side each incoming army will enter from, and one for the side you plan to attack.</summary>
    private void DrawEntryLabels(DrawingContext ctx, Player owner, double s)
    {
        var match = Session!.Match;
        double size = Math.Max(10, s * 0.26);
        for (int side = 0; side < 6; side++)
        {
            var armies = match.Armies
                .Where(a => a.TargetId == owner.Id && a.Side == side)
                .OrderBy(a => a.ArriveTick)
                .ToList();
            bool planned = PlannedSide == side;
            int rows = armies.Count + (planned ? 1 : 0);
            if (rows == 0)
                continue;

            var anchor = ToScreen(Match.SideDirection(side) * (Catalog.BaseRadius + 1.2));
            double margin = s * 2.4;
            double step = size * 2.8;
            double y = Math.Clamp(anchor.Y - step * (rows - 1) / 2, 90, Bounds.Height - 70 - step * (rows - 1));
            double x = Math.Clamp(anchor.X, margin, Bounds.Width - margin);
            if (planned)
            {
                DrawPill(ctx, "You attack here", new Point(x, y), size, WithAlpha(Planned, 0.92), Colors.White);
                y += step;
            }
            foreach (var army in armies)
            {
                DrawIncomingPill(ctx, army, new Point(x, y), size);
                y += step;
            }
        }
    }

    /// <summary>Who is coming, how soon, and an icon with a count for each unit type in the army.</summary>
    private void DrawIncomingPill(DrawingContext ctx, Army army, Point center, double size)
    {
        var match = Session!.Match;
        var attacker = match.GetPlayer(army.OwnerId);
        double secs = Math.Max(0, (army.ArriveTick - match.Tick) * Catalog.Dt);
        var head = Text($"{attacker.Name} · {secs:0}s", size, Colors.White);
        var parts = Catalog.Trainable
            .Where(t => army.Units.GetValueOrDefault(t) > 0)
            .Select(t => (Type: t, Count: Text($"×{army.Units[t]}", size, Colors.White)))
            .ToList();

        double icon = size * 2.1, gap = size * 0.75;
        double w = size * 1.1 + head.Width + parts.Sum(p => gap + icon + size * 0.15 + p.Count.Width);
        double h = Math.Max(head.Height, icon) + size * 0.35;
        // Keep the whole pill on screen; it can be wider than the label margin allows for.
        double cx = Math.Clamp(center.X, w / 2 + 8, Math.Max(w / 2 + 8, Bounds.Width - w / 2 - 8));
        var rect = new Rect(cx - w / 2, center.Y - h / 2, w, h);
        ctx.DrawRectangle(Brush(WithAlpha(Danger, 0.92)), null, rect, h / 2, h / 2);

        double x = rect.X + size * 0.55;
        ctx.DrawText(head, new Point(x, center.Y - head.Height / 2));
        x += head.Width;
        var owner = C(attacker.Color);
        var backdrop = Brush(WithAlpha(Colors.White, 0.9));
        foreach (var (type, count) in parts)
        {
            x += gap;
            ctx.DrawEllipse(backdrop, null, new Point(x + icon / 2, center.Y), icon * 0.5, icon * 0.46);
            Sprites.DrawUnitIcon(ctx, type, new Rect(x + icon * 0.1, center.Y - icon * 0.42, icon * 0.8, icon * 0.8), owner);
            x += icon + size * 0.15;
            ctx.DrawText(count, new Point(x, center.Y - count.Height / 2));
            x += count.Width;
        }
    }

    /// <summary>
    /// The base is an island: sea with waves, shallows, a sandy beach with a dock at each of the
    /// six landing points, and grass under the buildable hexes.
    /// </summary>
    private void DrawGround(DrawingContext ctx, Player owner, double s)
    {
        var match = Session!.Match;
        double now = Session.VisualTime;
        var center = ToScreen(Vec2.Zero);
        Color Tint(Color c) => owner.Alive ? c : Mix(c, DeadTint, 0.6);

        DrawWaves(ctx, now);

        using (ctx.PushTransform(Matrix.CreateTranslation(center.X, center.Y)))
        {
            // Shallows and a foam line that breathes in and out
            double swell = 1 + 0.012 * Math.Sin(now * 1.4);
            ctx.DrawGeometry(Brush(Shallows), null, IslandShape(owner.Id, ShallowsApothem * swell, s));
            ctx.DrawGeometry(null, Pen(WithAlpha(Colors.White, 0.7), Math.Max(2, s * 0.08)), IslandShape(owner.Id, (WetApothem + 0.25) * swell, s));

            // Docks reach from the beach into the water at the six landing points.
            for (int side = 0; side < 6; side++)
                DrawDock(ctx, Match.SideDirection(side), s, owner.Alive);

            ctx.DrawGeometry(Brush(Tint(WetSand)), null, IslandShape(owner.Id, WetApothem, s));
            ctx.DrawGeometry(Brush(Tint(Sand)), null, IslandShape(owner.Id, BeachApothem, s));
            ctx.DrawGeometry(Brush(Tint(Grass)), Pen(Tint(Darken(Grass, 0.12)), Math.Max(1.5, s * 0.05)), IslandShape(owner.Id, GrassApothem, s));
        }

        // Landing points: highlighted when an army is on its way, or when you plan to land there.
        for (int side = 0; side < 6; side++)
        {
            var p = ToScreen(Match.SideDirection(side) * (Catalog.BaseRadius + 1.2));
            var incoming = match.Armies.Where(a => a.TargetId == owner.Id && a.Side == side).ToList();
            if (incoming.Count > 0)
            {
                double pulse = 0.5 + 0.5 * Math.Sin(now * 7);
                ctx.DrawEllipse(Brush(WithAlpha(C(match.GetPlayer(incoming[0].OwnerId).Color), 0.25 + 0.15 * pulse)), DashedPen(WithAlpha(Danger, 0.8), Math.Max(2, s * 0.07), 2, 1.5), p, s * 1.6, s * 1.4);
            }
            if (PlannedSide == side)
                ctx.DrawEllipse(Brush(WithAlpha(Planned, 0.2)), DashedPen(Planned, Math.Max(2, s * 0.07), 2, 1.5), p, s * 1.6, s * 1.4);
        }
    }

    private readonly Dictionary<(int Owner, double Apothem, double Scale), StreamGeometry> _islandShapes = [];

    /// <summary>
    /// A rounded hexagon, centered on the origin in screen units, with its corners on the six landing
    /// sides. Each owner's coast gets a slightly different wobble.
    /// </summary>
    private StreamGeometry IslandShape(int owner, double apothem, double s)
    {
        var key = (owner, Math.Round(apothem, 3), Math.Round(s, 2));
        if (_islandShapes.TryGetValue(key, out var cached))
            return cached;
        if (_islandShapes.Count > 64)
            _islandShapes.Clear();

        const int points = 120;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i < points; i++)
            {
                double ang = 2 * Math.PI * i / points;
                // Angle from the middle of the nearest flat side (flats sit between the corners at 0, 60, ... degrees).
                double fromFlat = (ang % (Math.PI / 3)) - Math.PI / 6;
                double r = apothem / Math.Pow(Math.Cos(fromFlat), 0.6);
                // The grass hugs the buildable hexes; the coast further out can wander more.
                double wander = apothem > GrassApothem ? 1 : 0.4;
                r *= 1 + wander * (0.03 * Math.Sin(3 * ang + owner * 1.7) + 0.02 * Math.Sin(5 * ang + owner * 2.9) + 0.012 * Math.Sin(11 * ang + owner));
                var p = new Point(Math.Cos(ang) * r * s, Math.Sin(ang) * r * s);
                if (i == 0)
                    g.BeginFigure(p, true);
                else
                    g.LineTo(p);
            }
            g.EndFigure(true);
        }
        _islandShapes[key] = geo;
        return geo;
    }

    /// <summary>A short wooden pier from the beach out into the water, in island-centered screen units.</summary>
    private static void DrawDock(DrawingContext ctx, Vec2 dir, double s, bool alive)
    {
        var along = new Vector(dir.X, dir.Y);
        var across = new Vector(-dir.Y, dir.X);
        double start = (BeachApothem / Math.Pow(Math.Cos(Math.PI / 6), 0.6) - 0.6) * s;
        double end = start + 1.5 * s;
        double half = 0.28 * s;
        var wood = alive ? Wood : Mix(Wood, DeadTint, 0.6);
        var dark = alive ? WoodDark : Mix(WoodDark, DeadTint, 0.6);

        Point At(double a, double b) => new(along.X * a + across.X * b, along.Y * a + across.Y * b);

        // Posts at the far end
        foreach (double side in new[] { -1.0, 1.0 })
            ctx.DrawEllipse(Brush(dark), null, At(end - 0.1 * s, side * half * 0.9) + new Vector(0, 0.12 * s), 0.11 * s, 0.07 * s);

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(At(start, half), true);
            g.LineTo(At(end, half));
            g.LineTo(At(end, -half));
            g.LineTo(At(start, -half));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Brush(wood), Pen(dark, Math.Max(1.5, s * 0.04)), geo);

        // Plank seams
        var seam = Pen(WithAlpha(dark, 0.6), Math.Max(1, s * 0.02));
        for (double d = start + 0.3 * s; d < end - 0.05 * s; d += 0.3 * s)
            ctx.DrawLine(seam, At(d, half), At(d, -half));
    }

    /// <summary>The same drifting wave marks as the world map, drawn as one geometry.</summary>
    private void DrawWaves(DrawingContext ctx, double now)
    {
        const double step = 46;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (double y = 20; y < Bounds.Height; y += step)
                for (double x = ((y / step) % 2) * 40; x < Bounds.Width; x += 90)
                {
                    double ox = Math.Sin(now * 0.8 + y * 0.05 + x * 0.01) * 8;
                    g.BeginFigure(new Point(x + ox, y), false);
                    g.QuadraticBezierTo(new Point(x + ox + 8, y - 6), new Point(x + ox + 16, y));
                    g.QuadraticBezierTo(new Point(x + ox + 24, y + 6), new Point(x + ox + 32, y));
                    g.EndFigure(false);
                }
        }
        ctx.DrawGeometry(null, Pen(WithAlpha(Colors.White, 0.25), 2), geo);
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

    private static BuildingPose PoseFor(Building b, BaseState bs, double now, FxSystem fx, long tick)
    {
        var anim = fx.Anim(b.Id);
        var pose = new BuildingPose
        {
            Time = now + b.Id * 0.37, Facing = b.Facing, HpFraction = b.Hp / b.Def.MaxHp,
            Connections = ConnectionMask(bs, b.Hex, b.Type), Healing = b.IsHealing(tick), Level = b.Level,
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
        if (pose.Healing)
            DrawHealSparkles(ctx, c, s, pose.Time, Sprites.TopHeight(b.Type, s));
    }

    private static readonly Color HealGreen = Color.Parse("#4CD964");

    /// <summary>Little green pluses drifting up while a building heals.</summary>
    private static void DrawHealSparkles(DrawingContext ctx, Point c, double s, double time, double top)
    {
        for (int i = 0; i < 3; i++)
        {
            double phase = (time * 0.7 + i / 3.0) % 1;
            double alpha = Math.Sin(phase * Math.PI);
            var p = new Point(c.X + (i - 1) * s * 0.2 + Math.Sin(time * 2 + i) * s * 0.04, c.Y - top * 0.3 - phase * top * 0.8);
            double r = s * 0.085;
            ctx.DrawEllipse(Brush(WithAlpha(Colors.White, alpha * 0.55)), null, p, r * 1.3, r * 1.3);
            var pen = Pen(WithAlpha(HealGreen, alpha), Math.Max(2, s * 0.05));
            ctx.DrawLine(pen, new Point(p.X - r, p.Y), new Point(p.X + r, p.Y));
            ctx.DrawLine(pen, new Point(p.X, p.Y - r), new Point(p.X, p.Y + r));
        }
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
