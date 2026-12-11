using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BouncyBastions.Core;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>A small picture of a building or unit, for cards and tooltips.</summary>
public sealed class SpriteIcon : Control
{
    /// <summary>Hex directions 0 and 3: a straight wall running left to right.</summary>
    private const int StraightWall = (1 << 0) | (1 << 3);

    public BuildingType? Building { get; init; }
    public UnitType? Unit { get; init; }
    public Color Owner { get; init; } = Color.Parse("#3A86FF");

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
            double radius = Catalog.Units[u].Radius;
            double s = u == UnitType.Floaty ? h / 1.45 : h * 0.62 / (2.5 * radius);
            Sprites.DrawUnit(ctx, u, new Point(w / 2, h * 0.92), s, Owner, new UnitPose { MoveAngle = 0.3, Phase = Math.PI / 2 });
        }
    }
}
