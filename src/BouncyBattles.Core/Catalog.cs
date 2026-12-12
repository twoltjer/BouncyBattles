namespace BouncyBattles.Core;

public enum BuildingType
{
    Hq,
    GoldMine,
    PeaShooter,
    Mortar,
    Zapper,
    GooTower,
    Wall,
}

public enum UnitType
{
    Bopper,
    Brute,
    Zoomer,
    Floaty,
    Kaboomer,
}

/// <summary>What a unit walks toward when it picks a new target.</summary>
public enum TargetPreference
{
    /// <summary>The closest building of any kind.</summary>
    Nearest,
    /// <summary>The closest defensive tower, then anything.</summary>
    Defenses,
    /// <summary>The closest gold mine, then anything.</summary>
    Economy,
    /// <summary>The HQ.</summary>
    Hq,
    /// <summary>The closest wall or tower, then anything.</summary>
    WallsAndDefenses,
}

public sealed record BuildingDef(
    BuildingType Type,
    string Name,
    string Blurb,
    int Cost,
    double MaxHp,
    double Range,
    double MinRange,
    double Damage,
    double Cooldown,
    double SplashRadius,
    bool HitsGround,
    bool HitsAir,
    bool PiercesArmor,
    double Income,
    double SlowFactor,
    double SlowDuration,
    int MaxCount,
    uint Color)
{
    public bool IsDefense => Type is BuildingType.PeaShooter or BuildingType.Mortar or BuildingType.Zapper or BuildingType.GooTower;
    public bool CanAttack => Damage > 0 || SlowFactor > 0;
}

public sealed record UnitDef(
    UnitType Type,
    string Name,
    string Blurb,
    int Cost,
    double MaxHp,
    double Armor,
    double Speed,
    double Damage,
    double Cooldown,
    double AttackRange,
    bool Flying,
    TargetPreference Preference,
    double ExplodeRadius,
    double Radius,
    uint Color,
    /// <summary>For units that explode: damage to the six buildings around the one hit, which takes <see cref="Damage"/>.</summary>
    double SplashDamage = 0);

/// <summary>
/// Static game data. Every building and unit is countered by at least two
/// things on the other side; <see cref="Counters"/> lists those pairs so the UI
/// and the AI read from one table.
/// </summary>
public static class Catalog
{
    public const int BaseRadius = 6;
    public const double TickRate = 20;
    public const double Dt = 1.0 / TickRate;
    public const double PeaceSeconds = 45;
    public const double StartingGold = 175;
    /// <summary>Share of a destroyed building's cost paid to the attacker.</summary>
    public const double LootShare = 0.5;
    /// <summary>Share of a killed unit's cost paid to the defender.</summary>
    public const double BountyShare = 0.15;
    public const double HqBounty = 250;
    public const double SellRefund = 0.5;
    public const int MaxArmySize = 100;
    /// <summary>Extra travel time per hex side an army swings around from the direct side; the far side costs +50%.</summary>
    public const double FlankDelayPerStep = 1.0 / 6;
    /// <summary>Total defensive towers (pea, mortar, zapper, goo) a base may hold.</summary>
    public const int MaxTowers = 14;
    /// <summary>Gold Rush: after this many seconds income starts climbing, so late games escalate.</summary>
    public const double GoldRushStart = 600;
    public const double GoldRushStep = 180;
    public const double GoldRushBonus = 0.5;

    /// <summary>Income multiplier at a given match time.</summary>
    public static double IncomeMultiplier(double seconds) =>
        seconds < GoldRushStart ? 1 : 1 + GoldRushBonus * (1 + Math.Floor((seconds - GoldRushStart) / GoldRushStep));
    /// <summary>Towers start at level 1 and can be upgraded up to this level.</summary>
    public const int MaxLevel = 3;

    public static bool CanUpgrade(BuildingType type) => Buildings[type].IsDefense;

    /// <summary>Gold to take a tower from <paramref name="level"/> to the next level: its price, then 1.5 times its price.</summary>
    public static int UpgradeCost(BuildingType type, int level) => level switch
    {
        1 => Buildings[type].Cost,
        2 => Buildings[type].Cost * 3 / 2,
        _ => 0,
    };

    /// <summary>What the next level adds, for tooltips.</summary>
    public static string UpgradeBlurb(BuildingType type) => type switch
    {
        BuildingType.PeaShooter => "Fires much faster.",
        BuildingType.Mortar => "Bigger, harder-hitting shells.",
        BuildingType.Zapper => "Even bigger zaps that reach further.",
        BuildingType.GooTower => "Stickier goo that lasts longer and spreads wider.",
        _ => "",
    };

    private static readonly Dictionary<(BuildingType, int), (BuildingDef Base, BuildingDef Leveled)> LevelCache = [];

    /// <summary>
    /// A tower's stats at a level. Each level doubles down on what the tower is already
    /// good at, and adds 20% max HP.
    /// </summary>
    public static BuildingDef Leveled(BuildingType type, int level)
    {
        var def = Buildings[type];
        if (level <= 1)
            return def;
        lock (LevelCache)
        {
            if (LevelCache.TryGetValue((type, level), out var hit) && ReferenceEquals(hit.Base, def))
                return hit.Leveled;
            int i = Math.Min(level, MaxLevel) - 2; // 0 for level 2, 1 for level 3
            var leveled = def with { MaxHp = def.MaxHp * (1 + 0.2 * (i + 1)) };
            leveled = type switch
            {
                BuildingType.PeaShooter => leveled with { Cooldown = def.Cooldown * (i == 0 ? 0.75 : 0.55), Damage = def.Damage * (i == 0 ? 1.05 : 1.1) },
                BuildingType.Mortar => leveled with { Damage = def.Damage * (i == 0 ? 1.25 : 1.5), SplashRadius = def.SplashRadius * (i == 0 ? 1.15 : 1.3), Range = def.Range + 0.5 * i },
                BuildingType.Zapper => leveled with { Damage = def.Damage * (i == 0 ? 1.35 : 1.7), Range = def.Range + 0.25 * (i + 1) },
                BuildingType.GooTower => leveled with { SlowFactor = Math.Min(0.8, def.SlowFactor + 0.04 * (i + 1)), SlowDuration = def.SlowDuration * (i == 0 ? 1.25 : 1.5), Range = def.Range + 0.25 * (i + 1) },
                _ => leveled,
            };
            LevelCache[(type, level)] = (def, leveled);
            return leveled;
        }
    }

    /// <summary>Buildings other than the castle start healing this long after their last hit.</summary>
    public const double HealDelaySeconds = 8;
    /// <summary>Share of max HP a healing building gets back per second.</summary>
    public const double HealPerSecond = 0.03;

    /// <summary>Each gold mine costs this much more than the one before.</summary>
    public const int MineCostStep = 25;

    /// <summary>Price of one more <paramref name="type"/> for a player who already owns <paramref name="owned"/>.</summary>
    public static int BuildCost(BuildingType type, int owned) =>
        Buildings[type].Cost + (type == BuildingType.GoldMine ? MineCostStep * owned : 0);

    /// <summary>World-map distance an army of speed 1 covers per second.</summary>
    public const double WorldTravelScale = 1.6;

    /// <summary>
    /// Armies cross the sea by ship. Every player starts with rowboats and can buy faster
    /// ships, which cut the flat crossing time of each army they send.
    /// </summary>
    public static readonly IReadOnlyList<ShipDef> Ships =
    [
        new("Rowboats", CrossingSeconds: 45, Cost: 0),
        new("Sailships", CrossingSeconds: 35, Cost: 200),
        new("Steamships", CrossingSeconds: 25, Cost: 400),
    ];

    /// <summary>Share of the march time (distance over unit speed) added to the crossing, so faster units still arrive sooner.</summary>
    public const double MarchShare = 0.5;

    public static readonly IReadOnlyDictionary<BuildingType, BuildingDef> Buildings = new Dictionary<BuildingType, BuildingDef>
    {
        [BuildingType.Hq] = new(BuildingType.Hq, "Castle", "Your heart. Lose it and you're out! Plinks nearby foes.",
            Cost: 0, MaxHp: 1600, Range: 3.0, MinRange: 0, Damage: 14, Cooldown: 1.0, SplashRadius: 0,
            HitsGround: true, HitsAir: true, PiercesArmor: false, Income: 3.0, SlowFactor: 0, SlowDuration: 0,
            MaxCount: 1, Color: 0xFFFFB347),
        [BuildingType.GoldMine] = new(BuildingType.GoldMine, "Gold Mine", "+1.5 gold/s. Each one costs 25 more than the last. Zoomers love to raid these.",
            Cost: 75, MaxHp: 260, Range: 0, MinRange: 0, Damage: 0, Cooldown: 0, SplashRadius: 0,
            HitsGround: false, HitsAir: false, PiercesArmor: false, Income: 1.5, SlowFactor: 0, SlowDuration: 0,
            MaxCount: 6, Color: 0xFFFFD93D),
        [BuildingType.PeaShooter] = new(BuildingType.PeaShooter, "Pea Shooter", "Rapid little peas. Hits air and ground. Bounces off armor.",
            Cost: 60, MaxHp: 320, Range: 3.5, MinRange: 0, Damage: 10, Cooldown: 0.33, SplashRadius: 0,
            HitsGround: true, HitsAir: true, PiercesArmor: false, Income: 0, SlowFactor: 0, SlowDuration: 0,
            MaxCount: 99, Color: 0xFF6BCB77),
        [BuildingType.Mortar] = new(BuildingType.Mortar, "Boom Mortar", "Lobs slow shells that splash crowds. Ground only; can't hit close up.",
            Cost: 100, MaxHp: 420, Range: 4.5, MinRange: 1.5, Damage: 26, Cooldown: 4.0, SplashRadius: 0.85,
            HitsGround: true, HitsAir: false, PiercesArmor: false, Income: 0, SlowFactor: 0, SlowDuration: 0,
            MaxCount: 99, Color: 0xFFFF6B6B),
        [BuildingType.Zapper] = new(BuildingType.Zapper, "Zapper", "Big armor-piercing zap. Hits air and ground. Slow to recharge.",
            Cost: 130, MaxHp: 360, Range: 3.5, MinRange: 0, Damage: 240, Cooldown: 2.4, SplashRadius: 0,
            HitsGround: true, HitsAir: true, PiercesArmor: true, Income: 0, SlowFactor: 0, SlowDuration: 0,
            MaxCount: 99, Color: 0xFF4D96FF),
        [BuildingType.GooTower] = new(BuildingType.GooTower, "Goo Tower", "Pulses sticky goo that slows ground units. Does no damage.",
            Cost: 50, MaxHp: 300, Range: 2.5, MinRange: 0, Damage: 0, Cooldown: 1.0, SplashRadius: 0,
            HitsGround: true, HitsAir: false, PiercesArmor: false, Income: 0, SlowFactor: 0.66, SlowDuration: 1.6,
            MaxCount: 99, Color: 0xFFC77DFF),
        [BuildingType.Wall] = new(BuildingType.Wall, "Bouncy Wall", "Cheap and squishy. Ground units must chew through it.",
            Cost: 10, MaxHp: 250, Range: 0, MinRange: 0, Damage: 0, Cooldown: 0, SplashRadius: 0,
            HitsGround: false, HitsAir: false, PiercesArmor: false, Income: 0, SlowFactor: 0, SlowDuration: 0,
            MaxCount: 24, Color: 0xFFB0A8B9),
    };

    public static readonly IReadOnlyDictionary<UnitType, UnitDef> Units = new Dictionary<UnitType, UnitDef>
    {
        [UnitType.Bopper] = new(UnitType.Bopper, "Bopper", "Cheap hoppy swarm. Bonks whatever is closest.",
            Cost: 10, MaxHp: 40, Armor: 0, Speed: 1.4, Damage: 6.5, Cooldown: 0.8, AttackRange: 0.65,
            Flying: false, Preference: TargetPreference.Nearest, ExplodeRadius: 0, Radius: 0.16, Color: 0xFFFF8FAB),
        [UnitType.Brute] = new(UnitType.Brute, "Brute", "Slow armored chonk. Heads for defenses.",
            Cost: 45, MaxHp: 260, Armor: 5, Speed: 0.8, Damage: 19, Cooldown: 1.5, AttackRange: 0.75,
            Flying: false, Preference: TargetPreference.Defenses, ExplodeRadius: 0, Radius: 0.28, Color: 0xFF8D6E63),
        [UnitType.Zoomer] = new(UnitType.Zoomer, "Zoomer", "Super fast raider. Goes straight for gold mines.",
            Cost: 20, MaxHp: 40, Armor: 0, Speed: 2.6, Damage: 28, Cooldown: 0.7, AttackRange: 0.65,
            Flying: false, Preference: TargetPreference.Economy, ExplodeRadius: 0, Radius: 0.15, Color: 0xFF00C2A8),
        [UnitType.Floaty] = new(UnitType.Floaty, "Floaty", "Balloon bomber. Drifts over walls straight to the castle.",
            Cost: 40, MaxHp: 250, Armor: 1, Speed: 1.0, Damage: 32, Cooldown: 2.0, AttackRange: 0.5,
            Flying: true, Preference: TargetPreference.Hq, ExplodeRadius: 0, Radius: 0.24, Color: 0xFF5BC0EB),
        [UnitType.Kaboomer] = new(UnitType.Kaboomer, "Kaboomer", "Waddling bomb. The boom wrecks the wall or tower it hits and dents the six around it.",
            Cost: 35, MaxHp: 220, Armor: 0, Speed: 0.9, Damage: 370, Cooldown: 0, AttackRange: 0.6,
            Flying: false, Preference: TargetPreference.WallsAndDefenses, ExplodeRadius: 1.5, Radius: 0.2, Color: 0xFF2D2D2D,
            SplashDamage: 130),
    };

    /// <summary>
    /// Each entry reads "<c>Unit</c> is countered by <c>Building</c>" (Defender wins)
    /// or "<c>Building</c> is countered by <c>Unit</c>" (Attacker wins), with the reason.
    /// </summary>
    public static readonly IReadOnlyList<CounterRule> Counters =
    [
        // Units and the buildings that beat them.
        new(UnitType.Bopper, BuildingType.Mortar, CounterWinner.Building, "Splash pops whole swarms"),
        new(UnitType.Bopper, BuildingType.PeaShooter, CounterWinner.Building, "Fast peas mow down cheap blobs"),
        new(UnitType.Brute, BuildingType.Zapper, CounterWinner.Building, "Zaps pierce armor"),
        new(UnitType.Brute, BuildingType.GooTower, CounterWinner.Building, "Slowed brutes sit in the kill zone"),
        new(UnitType.Zoomer, BuildingType.GooTower, CounterWinner.Building, "Goo kills their speed"),
        new(UnitType.Zoomer, BuildingType.PeaShooter, CounterWinner.Building, "Peas track fast targets"),
        new(UnitType.Floaty, BuildingType.PeaShooter, CounterWinner.Building, "Peas hit air"),
        new(UnitType.Floaty, BuildingType.Zapper, CounterWinner.Building, "Zaps hit air hard"),
        new(UnitType.Kaboomer, BuildingType.Mortar, CounterWinner.Building, "Slow waddlers eat shells"),
        new(UnitType.Kaboomer, BuildingType.Zapper, CounterWinner.Building, "Zapped before they arrive"),

        // Buildings and the units that beat them.
        new(UnitType.Brute, BuildingType.PeaShooter, CounterWinner.Unit, "Armor shrugs off peas"),
        new(UnitType.Kaboomer, BuildingType.PeaShooter, CounterWinner.Unit, "One boom flattens it"),
        new(UnitType.Floaty, BuildingType.Mortar, CounterWinner.Unit, "Mortars can't hit air"),
        new(UnitType.Zoomer, BuildingType.Mortar, CounterWinner.Unit, "Too fast for slow shells"),
        new(UnitType.Bopper, BuildingType.Zapper, CounterWinner.Unit, "One zap per blob is wasted"),
        new(UnitType.Zoomer, BuildingType.Zapper, CounterWinner.Unit, "Slow recharge vs many fast targets"),
        new(UnitType.Floaty, BuildingType.GooTower, CounterWinner.Unit, "Goo can't reach the sky"),
        new(UnitType.Kaboomer, BuildingType.GooTower, CounterWinner.Unit, "Goo does no damage to stop it"),
        new(UnitType.Kaboomer, BuildingType.Wall, CounterWinner.Unit, "Big boom, no wall"),
        new(UnitType.Floaty, BuildingType.Wall, CounterWinner.Unit, "Floats right over"),
        new(UnitType.Zoomer, BuildingType.GoldMine, CounterWinner.Unit, "Raids mines first"),
        new(UnitType.Bopper, BuildingType.GoldMine, CounterWinner.Unit, "Swarms chew through soft mines"),
    ];

    public static IEnumerable<CounterRule> CountersOf(UnitType unit) =>
        Counters.Where(c => c.Unit == unit && c.Winner == CounterWinner.Building);

    public static IEnumerable<CounterRule> CountersOf(BuildingType building) =>
        Counters.Where(c => c.Building == building && c.Winner == CounterWinner.Unit);

    public static IEnumerable<CounterRule> GoodAgainst(UnitType unit) =>
        Counters.Where(c => c.Unit == unit && c.Winner == CounterWinner.Unit);

    public static IEnumerable<CounterRule> GoodAgainst(BuildingType building) =>
        Counters.Where(c => c.Building == building && c.Winner == CounterWinner.Building);

    /// <summary>Buildings a player may place (everything but the HQ).</summary>
    public static readonly IReadOnlyList<BuildingType> Buildable =
    [
        BuildingType.GoldMine, BuildingType.PeaShooter, BuildingType.Mortar,
        BuildingType.Zapper, BuildingType.GooTower, BuildingType.Wall,
    ];

    public static readonly IReadOnlyList<UnitType> Trainable =
    [
        UnitType.Bopper, UnitType.Zoomer, UnitType.Brute, UnitType.Floaty, UnitType.Kaboomer,
    ];

    /// <summary>Seconds an army moving at <paramref name="speed"/> needs to cover <paramref name="distance"/>.</summary>
    public static double TravelSeconds(double distance, double speed) => distance / (speed * WorldTravelScale);
}

public enum CounterWinner
{
    Unit,
    Building,
}

public sealed record CounterRule(UnitType Unit, BuildingType Building, CounterWinner Winner, string Reason);

/// <param name="Cost">Gold to upgrade to these ships from the level below.</param>
public sealed record ShipDef(string Name, double CrossingSeconds, int Cost);
