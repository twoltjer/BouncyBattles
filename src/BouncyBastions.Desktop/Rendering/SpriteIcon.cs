using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BouncyBastions.Core;

namespace BouncyBastions.Desktop.Rendering;

/// <summary>A small picture of a building or unit, for cards and tooltips.</summary>
public sealed class SpriteIcon : Control
{
    public BuildingType? Building { get; init; }
    public UnitType? Unit { get; init; }
    public Color Owner { get; init; } = Color.Parse("#3A86FF");

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (Building is BuildingType b)
        {
            double s = h * 1.05;
            double cy = b == BuildingType.Hq ? h * 0.66 : h * 0.58;
            if (b == BuildingType.Hq)
                s = h * 0.85;
            Sprites.DrawBuilding(ctx, b, new Point(w / 2, cy), s, Owner, new BuildingPose { Facing = 0.4 });
        }
        else if (Unit is UnitType u)
        {
            double radius = Catalog.Units[u].Radius;
            double s = u == UnitType.Floaty ? h / 1.45 : h * 0.62 / (2.5 * radius);
            Sprites.DrawUnit(ctx, u, new Point(w / 2, h * 0.92), s, Owner, new UnitPose { MoveAngle = 0.3, Phase = Math.PI / 2 });
        }
    }
}
