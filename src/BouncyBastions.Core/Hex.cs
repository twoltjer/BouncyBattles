namespace BouncyBastions.Core;

/// <summary>
/// A 2D point or vector in base-map space. One unit is the distance between the
/// centers of two neighboring hexes.
/// </summary>
public readonly record struct Vec2(double X, double Y)
{
    public static readonly Vec2 Zero = new(0, 0);

    public double Length => Math.Sqrt(X * X + Y * Y);
    public double LengthSquared => X * X + Y * Y;

    public Vec2 Normalized()
    {
        var len = Length;
        return len < 1e-9 ? Zero : new Vec2(X / len, Y / len);
    }

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static Vec2 operator *(double s, Vec2 a) => new(a.X * s, a.Y * s);
    public static Vec2 operator /(Vec2 a, double s) => new(a.X / s, a.Y / s);

    public static double Distance(Vec2 a, Vec2 b) => (a - b).Length;

    public static Vec2 Lerp(Vec2 a, Vec2 b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    public static Vec2 FromAngle(double radians) => new(Math.Cos(radians), Math.Sin(radians));
}

/// <summary>
/// Axial coordinate of a pointy-top hex.
/// </summary>
public readonly record struct Hex(int Q, int R)
{
    public int S => -Q - R;

    public static readonly Hex Origin = new(0, 0);

    private static readonly Hex[] Directions =
    [
        new(1, 0), new(1, -1), new(0, -1),
        new(-1, 0), new(-1, 1), new(0, 1),
    ];

    public static Hex operator +(Hex a, Hex b) => new(a.Q + b.Q, a.R + b.R);
    public static Hex operator -(Hex a, Hex b) => new(a.Q - b.Q, a.R - b.R);

    public int Length => (Math.Abs(Q) + Math.Abs(R) + Math.Abs(S)) / 2;

    public static int Distance(Hex a, Hex b) => (a - b).Length;

    public Hex Neighbor(int direction) => this + Directions[((direction % 6) + 6) % 6];

    public IEnumerable<Hex> Neighbors()
    {
        foreach (var d in Directions)
            yield return this + d;
    }

    /// <summary>Center of this hex in base-map space (neighbor centers are 1 apart).</summary>
    public Vec2 ToWorld() => new(Q + R * 0.5, R * Math.Sqrt(3) / 2);

    public static Hex FromWorld(Vec2 p)
    {
        double r = p.Y * 2 / Math.Sqrt(3);
        double q = p.X - r * 0.5;
        return Round(q, r);
    }

    public static Hex Round(double q, double r)
    {
        double s = -q - r;
        int rq = (int)Math.Round(q);
        int rr = (int)Math.Round(r);
        int rs = (int)Math.Round(s);
        double dq = Math.Abs(rq - q);
        double dr = Math.Abs(rr - r);
        double ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds)
            rq = -rr - rs;
        else if (dr > ds)
            rr = -rq - rs;
        return new Hex(rq, rr);
    }

    /// <summary>All hexes within <paramref name="radius"/> of the origin, center first.</summary>
    public static IEnumerable<Hex> Spiral(int radius)
    {
        yield return Origin;
        for (int k = 1; k <= radius; k++)
            foreach (var h in Ring(k))
                yield return h;
    }

    public static IEnumerable<Hex> Ring(int radius)
    {
        if (radius == 0)
        {
            yield return Origin;
            yield break;
        }

        var h = new Hex(-radius, radius); // start at direction 4 scaled
        for (int side = 0; side < 6; side++)
            for (int step = 0; step < radius; step++)
            {
                yield return h;
                h = h.Neighbor(side);
            }
    }

    public override string ToString() => $"({Q},{R})";
}
