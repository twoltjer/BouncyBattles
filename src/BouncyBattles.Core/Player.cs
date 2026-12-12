namespace BouncyBattles.Core;

public enum PlayerKind
{
    Human,
    Ai,
}

public sealed class Player
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required uint Color { get; init; }
    public required PlayerKind Kind { get; init; }
    /// <summary>Position on the world map (0..WorldMap.Width, 0..WorldMap.Height).</summary>
    public required Vec2 WorldPos { get; init; }
    public double Gold { get; set; }
    public bool Alive { get; set; } = true;
    public long? EliminatedTick { get; set; }
    public BaseState Base { get; } = new();
    /// <summary>Index into <see cref="Catalog.Ships"/>: the ships this player's armies sail in.</summary>
    public int ShipLevel { get; set; }
    public ShipDef Ships => Catalog.Ships[ShipLevel];

    /// <summary>Total cost of each unit type that has arrived at this base. The AI adapts its defenses to it.</summary>
    public Dictionary<UnitType, double> ThreatsSeen { get; } = [];

    public int BuildingsDestroyed { get; set; }
    public int UnitsSent { get; set; }
    public double GoldEarned { get; set; }

    public double Income => Alive ? Base.Buildings.Values.Sum(b => b.Def.Income) : 0;

    public Building? Hq => Base.Buildings.TryGetValue(Hex.Origin, out var b) && b.Type == BuildingType.Hq ? b : null;

    public int CountOf(BuildingType type) => Base.Buildings.Values.Count(b => b.Type == type);

    /// <summary>What this player pays for one more <paramref name="type"/>.</summary>
    public int CostOf(BuildingType type) => Catalog.BuildCost(type, CountOf(type));

    public int TowerCount => Base.Buildings.Values.Count(b => b.Def.IsDefense);

    /// <summary>Why this player can't build another <paramref name="type"/> at all, or null if a limit doesn't stop it.</summary>
    public string? BuildLimitReason(BuildingType type)
    {
        var def = Catalog.Buildings[type];
        if (CountOf(type) >= def.MaxCount)
            return $"Max {def.MaxCount} {def.Name}s";
        if (def.IsDefense && TowerCount >= Catalog.MaxTowers)
            return $"Tower limit reached ({Catalog.MaxTowers})";
        return null;
    }

    public double DefenseValue => Base.Buildings.Values.Where(b => b.Def.IsDefense).Sum(b => b.Invested * b.Hp / b.Def.MaxHp);
}

public static class WorldMap
{
    public const double Width = 100;
    public const double Height = 62;
}
