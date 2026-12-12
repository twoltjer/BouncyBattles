namespace BouncyBattles.Core;

public sealed class Building
{
    public required int Id { get; init; }
    public required BuildingType Type { get; init; }
    public required Hex Hex { get; init; }
    public double Hp { get; set; }
    public double CooldownLeft { get; set; }
    public long BuiltTick { get; init; }
    /// <summary>Angle (radians) the tower last aimed at, for drawing.</summary>
    public double Facing { get; set; } = -Math.PI / 2;
    public long LastDamagedTick { get; set; }
    /// <summary>1 when built; towers can be upgraded up to <see cref="Catalog.MaxLevel"/>.</summary>
    public int Level { get; set; } = 1;
    /// <summary>Gold spent on this building, upgrades included. Selling refunds and destroying loots a share of it.</summary>
    public int Invested { get; set; }

    /// <summary>Stats at the building's current level.</summary>
    public BuildingDef Def => Catalog.Leveled(Type, Level);
    public Vec2 Pos => Hex.ToWorld();
    public bool Alive => Hp > 0;

    /// <summary>Gold its owner gets back for selling it: a share of what was spent, less for a damaged building.</summary>
    public int SellValue => (int)(Invested * Catalog.SellRefund * Hp / Def.MaxHp);

    /// <summary>Damaged, but left alone long enough to patch itself up. The castle never heals.</summary>
    public bool IsHealing(long tick) =>
        Type != BuildingType.Hq && Alive && Hp < Def.MaxHp && (tick - LastDamagedTick) * Catalog.Dt >= Catalog.HealDelaySeconds;
}

public sealed class Unit
{
    public required int Id { get; init; }
    public required UnitType Type { get; init; }
    public required int OwnerId { get; init; }
    public Vec2 Pos { get; set; }
    /// <summary>Position at the start of the last tick, for render interpolation.</summary>
    public Vec2 PrevPos { get; set; }
    public double Hp { get; set; }
    public double AttackCooldown { get; set; }
    public double SlowTimer { get; set; }
    public double SlowFactor { get; set; }
    public int? TargetId { get; set; }
    public List<Hex> Path { get; set; } = [];
    public int PathIndex { get; set; }
    public long PathVersion { get; set; } = -1;
    /// <summary>Small fixed offset so a crowd doesn't walk in a single file.</summary>
    public Vec2 Jitter { get; init; }
    public bool IsAttacking { get; set; }
    public long SpawnTick { get; init; }

    public UnitDef Def => Catalog.Units[Type];
    public bool Alive => Hp > 0;
    public bool Flying => Def.Flying;
    public bool Slowed => SlowTimer > 0;
}

public enum ProjectileKind
{
    Pea,
    Shell,
    CastleBolt,
}

public sealed class Projectile
{
    public required int Id { get; init; }
    public required ProjectileKind Kind { get; init; }
    public required int SourceBuildingId { get; init; }
    public Vec2 Start { get; init; }
    public Vec2 Pos { get; set; }
    public Vec2 PrevPos { get; set; }
    public Vec2 TargetPos { get; set; }
    public int? TargetUnitId { get; init; }
    public double Speed { get; init; }
    public double Damage { get; init; }
    public bool PiercesArmor { get; init; }
    public double SplashRadius { get; init; }
    public double Elapsed { get; set; }
    /// <summary>Fixed flight time for lobbed shells; 0 for homing shots.</summary>
    public double Duration { get; init; }
    public bool Done { get; set; }
}

/// <summary>A group of units travelling across the world map.</summary>
public sealed class Army
{
    public required int Id { get; init; }
    public required int OwnerId { get; init; }
    public required int TargetId { get; init; }
    public required IReadOnlyDictionary<UnitType, int> Units { get; init; }
    public required long DepartTick { get; init; }
    public required long ArriveTick { get; init; }
    /// <summary>Side of the target base the army enters from (hex direction index 0-5).</summary>
    public required int Side { get; init; }
    /// <summary>The owner's ship level when the army set sail.</summary>
    public int ShipLevel { get; init; }

    public int Count => Units.Values.Sum();
    public int Value => Units.Sum(kv => Catalog.Units[kv.Key].Cost * kv.Value);

    public double Progress(double tick) =>
        Math.Clamp((tick - DepartTick) / Math.Max(1, ArriveTick - DepartTick), 0, 1);
}
