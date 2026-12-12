using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BouncyBattles.Core;

namespace BouncyBattles.Desktop.Rendering;

/// <summary>A small picture of a building, unit or ship, for cards and tooltips.</summary>
public sealed class SpriteIcon : Control
{
    /// <summary>Hex directions 0 and 3: a straight wall running left to right.</summary>
    private const int StraightWall = (1 << 0) | (1 << 3);

    private int? _ship;

    public BuildingType? Building { get; init; }
    public UnitType? Unit { get; init; }
    public Color Owner { get; init; } = Color.Parse("#3A86FF");

    /// <summary>A ship level from <see cref="Catalog.Ships"/>; changes when the player upgrades.</summary>
    public int? Ship
    {
        get => _ship;
        set
        {
            if (_ship == value)
                return;
            _ship = value;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (Building is BuildingType b)
        {
            // Fit the sprite's full height (stone base plus top) into the icon.
            double s = Math.Min(h / (Sprites.TopHeight(b, 1) + 0.2), w / (b == BuildingType.Wall ? 1.4 : 1.0));
            var ground = new Point(w / 2, h - s * 0.14);
            var pose = new BuildingPose { Facing = 0.5, Connections = b == BuildingType.Wall ? StraightWall : 0 };
            Sprites.DrawBuilding(ctx, b, ground, s, Owner, pose);
        }
        else if (Unit is UnitType u)
        {
            Sprites.DrawUnitIcon(ctx, u, new Rect(0, 0, w, h), Owner);
        }
        else if (Ship is int level)
        {
            // Hull plus mast or funnel smoke is about 1.1 lengths tall.
            double length = Math.Min(w * 0.8, h / 1.1);
            Sprites.DrawShip(ctx, level, new Point(w / 2 + length * 0.05, h - length * 0.2), length, Owner, 0.3);
        }
    }
}
