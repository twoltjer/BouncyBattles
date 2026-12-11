using Avalonia;
using Avalonia.Media;
using BouncyBattles.Core;
using static BouncyBattles.Desktop.Rendering.Gfx;

namespace BouncyBattles.Desktop.Rendering;

/// <summary>
/// Purely visual effects: damage numbers, poofs, rings, zap beams and screen
/// shake. It turns simulation events into short-lived particles and never
/// feeds anything back into the match.
/// </summary>
public sealed class FxSystem
{
    private sealed class Particle
    {
        public int BaseId;
        public Vec2 Pos, Vel;
        public double Z, Vz;
        public Color Color;
        public double Size, Start, Life;
        public bool Bounces;
    }

    private sealed record FloatText(int BaseId, Vec2 Pos, string Text, Color Color, double Start, double Size, double Life);
    private sealed record Ring(int BaseId, Vec2 Pos, double R0, double R1, Color Color, double Start, double Life, double Thickness);
    private sealed record Beam(int BaseId, Vec2 From, Vec2 To, Color Color, double Start, double Life, Vec2[] Points);

    /// <summary>Per-building animation timestamps, keyed by building id.</summary>
    public sealed class BuildingAnim
    {
        public double PopStart = double.NegativeInfinity;
        public double HitStart = double.NegativeInfinity;
        public double FireStart = double.NegativeInfinity;
    }

    private readonly List<Particle> _particles = [];
    private readonly List<FloatText> _texts = [];
    private readonly List<Ring> _rings = [];
    private readonly List<Beam> _beams = [];
    private readonly Dictionary<int, double> _shake = [];
    private readonly Dictionary<int, BuildingAnim> _buildings = [];
    private readonly Dictionary<int, double> _unitHits = [];
    private readonly Random _rand = new();
    private double _lastUpdate;

    public double Now { get; private set; }

    public BuildingAnim Anim(int buildingId)
    {
        if (!_buildings.TryGetValue(buildingId, out var a))
        {
            a = new BuildingAnim();
            _buildings[buildingId] = a;
        }
        return a;
    }

    public double UnitFlash(int unitId) =>
        _unitHits.TryGetValue(unitId, out var t) ? Math.Max(0, 1 - (Now - t) / 0.15) : 0;

    public double Shake(int baseId) => _shake.GetValueOrDefault(baseId);

    public void AddShake(int baseId, double amount) =>
        _shake[baseId] = Math.Min(1.2, _shake.GetValueOrDefault(baseId) + amount);

    private double R(double a, double b) => a + _rand.NextDouble() * (b - a);

    public void Poof(int baseId, Vec2 pos, Color color, int count, double speed, double size, bool bounce = true)
    {
        for (int i = 0; i < count && _particles.Count < 1500; i++)
        {
            double ang = R(0, Math.PI * 2);
            double sp = R(0.3, 1) * speed;
            _particles.Add(new Particle
            {
                BaseId = baseId, Pos = pos, Vel = Vec2.FromAngle(ang) * sp,
                Z = R(0.05, 0.3), Vz = R(1.5, 4.0) * speed * 0.6, Color = color,
                Size = size * R(0.6, 1.3), Start = Now, Life = R(0.5, 1.1), Bounces = bounce,
            });
        }
    }

    public void Text(int baseId, Vec2 pos, string text, Color color, double size = 16, double life = 0.9)
    {
        if (_texts.Count < 300)
            _texts.Add(new FloatText(baseId, pos + new Vec2(R(-0.15, 0.15), 0), text, color, Now, size, life));
    }

    public void AddRing(int baseId, Vec2 pos, double r0, double r1, Color color, double life, double thickness = 4) =>
        _rings.Add(new Ring(baseId, pos, r0, r1, color, Now, life, thickness));

    /// <summary>Turns a simulation event into effects.</summary>
    public void Handle(GameEvent e, Match match)
    {
        switch (e)
        {
            case BuildingPlacedEvent p:
                Anim(p.BuildingId).PopStart = Now;
                Poof(p.BaseId, p.Hex.ToWorld() + new Vec2(0, 0.25), Color.Parse("#E9DCC9"), 10, 1.2, 0.07);
                break;

            case BuildingUpgradedEvent up:
                Anim(up.BuildingId).PopStart = Now;
                Poof(up.BaseId, up.Hex.ToWorld() + new Vec2(0, 0.1), Color.Parse("#FFD93D"), 14, 1.8, 0.06);
                AddRing(up.BaseId, up.Hex.ToWorld(), 0.1, 0.9, Color.Parse("#FFD93D"), 0.45, 5);
                Text(up.BaseId, up.Hex.ToWorld(), $"Lv {up.Level}!", Color.Parse("#FFB703"), 18);
                break;

            case BuildingSoldEvent sold:
                Poof(sold.BaseId, sold.Hex.ToWorld(), Color.Parse("#FFD93D"), 12, 1.5, 0.06);
                Text(sold.BaseId, sold.Hex.ToWorld(), $"+{sold.Refund}", Color.Parse("#FFB703"), 18);
                break;

            case BuildingDamagedEvent d:
                Anim(d.BuildingId).HitStart = Now;
                if (match.GetPlayer(d.BaseId).Base.FindBuilding(d.BuildingId) is { Type: BuildingType.Hq })
                    AddShake(d.BaseId, 0.12);
                break;

            case BuildingDestroyedEvent d:
            {
                var pos = d.Hex.ToWorld();
                var color = C(Catalog.Buildings[d.Type].Color);
                Poof(d.BaseId, pos, color, 26, 2.6, 0.1);
                Poof(d.BaseId, pos, Color.Parse("#D8CFC4"), 16, 1.6, 0.13);
                AddRing(d.BaseId, pos, 0.1, 1.2, Colors.White, 0.4, 6);
                AddShake(d.BaseId, d.Type == BuildingType.Hq ? 1.2 : 0.35);
                if (d.Loot > 0)
                    Text(d.BaseId, pos, $"+{d.Loot} loot", Color.Parse("#FFB703"), 18, 1.3);
                break;
            }

            case UnitDamagedEvent d:
                _unitHits[d.UnitId] = Now;
                Text(d.BaseId, d.Pos, ((int)Math.Round(d.Amount)).ToString(), d.Amount <= 2 ? Color.Parse("#B8B8C8") : Colors.White, d.Amount >= 50 ? 20 : 14, 0.7);
                break;

            case UnitKilledEvent k:
                Poof(k.BaseId, k.Pos, C(Catalog.Units[k.Type].Color), 12, 1.8, 0.07);
                AddRing(k.BaseId, k.Pos, 0.05, 0.45, Colors.White, 0.25, 3);
                _unitHits.Remove(k.UnitId);
                break;

            case TowerFiredEvent f:
                Anim(f.BuildingId).FireStart = Now;
                if (f.Type == BuildingType.Zapper)
                {
                    var pts = new Vec2[7];
                    for (int i = 0; i < pts.Length; i++)
                    {
                        double t = i / (double)(pts.Length - 1);
                        var p = Vec2.Lerp(f.From + new Vec2(0, -0.76), f.To, t);
                        if (i > 0 && i < pts.Length - 1)
                            p += new Vec2(R(-0.15, 0.15), R(-0.15, 0.15));
                        pts[i] = p;
                    }
                    _beams.Add(new Beam(f.BaseId, f.From, f.To, Color.Parse("#8FD3FF"), Now, 0.22, pts));
                    Poof(f.BaseId, f.To, Color.Parse("#CFF0FF"), 6, 1.5, 0.05);
                }
                break;

            case SplashEvent s:
                if (s.Big)
                {
                    AddRing(s.BaseId, s.Pos, 0.2, s.Radius + 0.4, Color.Parse("#FFB703"), 0.45, 8);
                    Poof(s.BaseId, s.Pos, Color.Parse("#FF6B35"), 24, 2.8, 0.11);
                    Poof(s.BaseId, s.Pos, Color.Parse("#4A4A4A"), 14, 1.6, 0.14);
                    AddShake(s.BaseId, 0.5);
                }
                else
                {
                    AddRing(s.BaseId, s.Pos, 0.1, s.Radius, Color.Parse("#FF8C69"), 0.35, 5);
                    Poof(s.BaseId, s.Pos, Color.Parse("#C9B79C"), 10, 1.4, 0.08);
                    AddShake(s.BaseId, 0.08);
                }
                break;

            case GooPulseEvent g:
                AddRing(g.BaseId, g.Pos, 0.3, g.Radius, Color.FromArgb(200, 199, 125, 255), 0.6, 6);
                break;
        }
    }

    public void Update(double now)
    {
        double dt = Math.Clamp(now - _lastUpdate, 0, 0.1);
        _lastUpdate = now;
        Now = now;

        foreach (var p in _particles)
        {
            p.Pos += p.Vel * dt;
            p.Vel *= Math.Pow(0.3, dt);
            p.Vz -= 14 * dt;
            p.Z += p.Vz * dt;
            if (p.Z < 0)
            {
                p.Z = 0;
                p.Vz = p.Bounces ? -p.Vz * 0.45 : 0;
            }
        }
        _particles.RemoveAll(p => now - p.Start > p.Life);
        _texts.RemoveAll(t => now - t.Start > t.Life);
        _rings.RemoveAll(r => now - r.Start > r.Life);
        _beams.RemoveAll(b => now - b.Start > b.Life);

        foreach (var key in _shake.Keys.ToList())
        {
            _shake[key] *= Math.Pow(0.02, dt);
            if (_shake[key] < 0.01)
                _shake.Remove(key);
        }

        if (_unitHits.Count > 2000)
            _unitHits.Clear();
    }

    /// <summary>Effects drawn under units: ground rings.</summary>
    public void DrawGround(DrawingContext ctx, int baseId, Func<Vec2, Point> toScreen, double s)
    {
        foreach (var r in _rings)
        {
            if (r.BaseId != baseId)
                continue;
            double t = (Now - r.Start) / r.Life;
            double radius = (r.R0 + (r.R1 - r.R0) * EaseOutCubic(t)) * s;
            var c = toScreen(r.Pos);
            ctx.DrawEllipse(null, Pen(WithAlpha(r.Color, (1 - t) * r.Color.A / 255.0), r.Thickness * (1 - t * 0.5)), c, radius, radius * 0.92);
        }
    }

    /// <summary>Effects drawn over everything: particles, beams and numbers.</summary>
    public void DrawOver(DrawingContext ctx, int baseId, Func<Vec2, Point> toScreen, double s)
    {
        foreach (var b in _beams)
        {
            if (b.BaseId != baseId)
                continue;
            double t = (Now - b.Start) / b.Life;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(toScreen(b.Points[0]), false);
                for (int i = 1; i < b.Points.Length; i++)
                    g.LineTo(toScreen(b.Points[i]));
                g.EndFigure(false);
            }
            ctx.DrawGeometry(null, Pen(WithAlpha(b.Color, 0.6 * (1 - t)), s * 0.16), geo);
            ctx.DrawGeometry(null, Pen(WithAlpha(Colors.White, 1 - t), s * 0.05), geo);
        }

        foreach (var p in _particles)
        {
            if (p.BaseId != baseId)
                continue;
            double t = (Now - p.Start) / p.Life;
            var c = toScreen(p.Pos);
            double size = p.Size * s * (1 - t * 0.6);
            ctx.DrawEllipse(Brush(WithAlpha(p.Color, Math.Min(1, 2 * (1 - t)))), null, new Point(c.X, c.Y - p.Z * s), size, size);
        }

        foreach (var ft in _texts)
        {
            if (ft.BaseId != baseId)
                continue;
            double t = (Now - ft.Start) / ft.Life;
            var c = toScreen(ft.Pos);
            double rise = EaseOutBack(Math.Min(1, t * 2.5)) * s * 0.55 + t * s * 0.25;
            double pop = t < 0.15 ? 0.6 + 2.7 * t : 1;
            var color = WithAlpha(ft.Color, Math.Min(1, (1 - t) * 3));
            DrawCenteredText(ctx, ft.Text, new Point(c.X, c.Y - s * 0.35 - rise), ft.Size * pop, color,
                WithAlpha(Ink, Math.Min(1, (1 - t) * 3)));
        }
    }
}
