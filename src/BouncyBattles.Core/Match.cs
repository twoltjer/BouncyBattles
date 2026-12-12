namespace BouncyBattles.Core;

public enum Difficulty
{
    Easy,
    Normal,
    Hard,
}

public sealed class MatchSettings
{
    public int AiOpponents { get; init; } = 3;
    public Difficulty Difficulty { get; init; } = Difficulty.Normal;
    public ulong Seed { get; init; } = 12345;
    public string HumanName { get; init; } = "You";
    /// <summary>Let an AI play the human's seat too (demo and tests).</summary>
    public bool HumanIsAi { get; init; }
}

/// <summary>
/// The whole game: every player's base, the armies between them, and a fixed
/// 20 Hz tick. Deterministic for a given seed and command log.
/// </summary>
public sealed class Match
{
    private static readonly string[] AiNames =
    [
        "Baron Boing", "Duchess Jiggle", "Captain Wobble", "Lady Sproing", "Sir Squish",
        "Count Bouncealot", "Madame Gloop",
    ];

    private static readonly uint[] PlayerColors =
    [
        0xFF3A86FF, 0xFFFF006E, 0xFFFB5607, 0xFF8338EC, 0xFF06D6A0, 0xFFFFBE0B, 0xFFEF476F, 0xFF118AB2,
    ];

    private readonly List<Player> _players = [];
    private readonly List<GameCommand> _pending = [];
    private readonly List<(long Tick, GameCommand Command)> _commandLog = [];
    private readonly List<GameEvent> _events = [];
    private readonly List<IPlayerController> _controllers = [];
    private int _nextId = 1;

    public Match(MatchSettings settings)
    {
        Settings = settings;
        Rng = new Rng(settings.Seed);
        int count = Math.Clamp(settings.AiOpponents, 1, AiNames.Length) + 1;
        var positions = PlaceOnWorldMap(count);
        var names = AiNames.OrderBy(_ => Rng.NextULong()).ToList();

        for (int i = 0; i < count; i++)
        {
            var player = new Player
            {
                Id = i,
                Name = i == 0 ? settings.HumanName : names[i - 1],
                Color = PlayerColors[i % PlayerColors.Length],
                Kind = i == 0 && !settings.HumanIsAi ? PlayerKind.Human : PlayerKind.Ai,
                WorldPos = positions[i],
                Gold = Catalog.StartingGold,
            };
            AddBuilding(player, BuildingType.Hq, Hex.Origin);
            _players.Add(player);
        }

        foreach (var p in _players.Where(p => p.Kind == PlayerKind.Ai))
            _controllers.Add(new AiController(p.Id, settings.Difficulty, settings.Seed * 31 + (ulong)p.Id));
    }

    public MatchSettings Settings { get; }
    public Rng Rng { get; }
    public long Tick { get; private set; }
    public double Time => Tick * Catalog.Dt;
    public IReadOnlyList<Player> Players => _players;
    public List<Army> Armies { get; } = [];
    public bool IsOver { get; private set; }
    public int? WinnerId { get; private set; }
    public IReadOnlyList<(long Tick, GameCommand Command)> CommandLog => _commandLog;

    public long PeaceTicks => (long)(Catalog.PeaceSeconds * Catalog.TickRate);
    public bool InPeace => Tick < PeaceTicks;
    public double PeaceSecondsLeft => Math.Max(0, (PeaceTicks - Tick) * Catalog.Dt);
    public double IncomeMultiplier => Catalog.IncomeMultiplier(Time);

    public Player Human => _players[0];

    public Player GetPlayer(int id) => _players[id];

    public double WorldDistance(int a, int b) => Vec2.Distance(_players[a].WorldPos, _players[b].WorldPos);

    /// <summary>The slowest unit sets the pace of an army.</summary>
    public static double ArmySpeed(IReadOnlyDictionary<UnitType, int> units) =>
        units.Where(kv => kv.Value > 0).Select(kv => Catalog.Units[kv.Key].Speed).DefaultIfEmpty(1.4).Min();

    /// <summary>
    /// Travel time to the target: the sender's ship crossing plus part of the march, longer
    /// when the army swings around to a side other than the direct one.
    /// </summary>
    public double TravelSeconds(int from, int to, IReadOnlyDictionary<UnitType, int> units, int? side = null)
    {
        int steps = side is int s ? SideSteps(s, DirectSide(from, to)) : 0;
        double march = Catalog.MarchShare * Catalog.TravelSeconds(WorldDistance(from, to), ArmySpeed(units));
        return (_players[from].Ships.CrossingSeconds + march) * (1 + Catalog.FlankDelayPerStep * steps);
    }

    /// <summary>Unit vector from a base's center toward one of its six sides.</summary>
    public static Vec2 SideDirection(int side) => Hex.Origin.Neighbor(side).ToWorld().Normalized();

    /// <summary>How many sides apart two sides are (0-3).</summary>
    public static int SideSteps(int a, int b)
    {
        int d = ((a - b) % 6 + 6) % 6;
        return Math.Min(d, 6 - d);
    }

    /// <summary>The side of <paramref name="to"/>'s base that faces <paramref name="from"/> on the world map.</summary>
    public int DirectSide(int from, int to)
    {
        var dir = _players[from].WorldPos - _players[to].WorldPos;
        int best = 0;
        double bestDot = double.NegativeInfinity;
        for (int i = 0; i < 6; i++)
        {
            var sd = SideDirection(i);
            double dot = sd.X * dir.X + sd.Y * dir.Y;
            if (dot > bestDot)
            {
                bestDot = dot;
                best = i;
            }
        }
        return best;
    }

    public void Enqueue(GameCommand command) => _pending.Add(command);

    public List<GameEvent> DrainEvents()
    {
        var copy = _events.ToList();
        _events.Clear();
        return copy;
    }

    private void Emit(GameEvent e)
    {
        // Nobody drained for a long time (headless run): keep memory bounded.
        if (_events.Count > 20000)
            _events.RemoveRange(0, 10000);
        _events.Add(e);
    }

    private int NextId() => _nextId++;

    // ------------------------------------------------------------------ commands

    /// <summary>Returns null when the command is legal right now, else a short reason.</summary>
    public string? Validate(GameCommand command)
    {
        if (IsOver)
            return "The game is over";
        if (command.PlayerId < 0 || command.PlayerId >= _players.Count)
            return "Unknown player";
        var player = _players[command.PlayerId];
        if (!player.Alive)
            return "You've been knocked out";

        switch (command)
        {
            case PlaceBuildingCommand place:
            {
                if (place.Type == BuildingType.Hq)
                    return "You only get one castle";
                if (!BaseState.InBounds(place.Hex))
                    return "Out of bounds";
                if (player.Base.Buildings.ContainsKey(place.Hex))
                    return "Something's already there";
                var def = Catalog.Buildings[place.Type];
                if (player.CountOf(place.Type) >= def.MaxCount)
                    return $"Max {def.MaxCount} {def.Name}s";
                if (def.IsDefense && player.TowerCount >= Catalog.MaxTowers)
                    return $"Tower limit reached ({Catalog.MaxTowers})";
                if (player.Gold < player.CostOf(place.Type))
                    return "Not enough gold";
                return null;
            }
            case UpgradeBuildingCommand up:
            {
                if (!player.Base.Buildings.TryGetValue(up.Hex, out var b))
                    return "Nothing to upgrade";
                if (!Catalog.CanUpgrade(b.Type))
                    return "Only towers can be upgraded";
                if (b.Level >= Catalog.MaxLevel)
                    return "Already fully upgraded";
                if (player.Gold < Catalog.UpgradeCost(b.Type, b.Level))
                    return "Not enough gold";
                return null;
            }
            case UpgradeShipsCommand:
            {
                if (player.ShipLevel >= Catalog.Ships.Count - 1)
                    return "You already have the fastest ships";
                if (player.Gold < Catalog.Ships[player.ShipLevel + 1].Cost)
                    return "Not enough gold";
                return null;
            }
            case SellBuildingCommand sell:
            {
                if (!player.Base.Buildings.TryGetValue(sell.Hex, out var b))
                    return "Nothing to sell";
                if (b.Type == BuildingType.Hq)
                    return "Can't sell your castle!";
                return null;
            }
            case SendArmyCommand send:
            {
                if (InPeace)
                    return $"Peace time! {PeaceSecondsLeft:0}s left";
                if (send.TargetId == send.PlayerId)
                    return "Can't attack yourself";
                if (send.TargetId < 0 || send.TargetId >= _players.Count || !_players[send.TargetId].Alive)
                    return "Pick a target that's still in the game";
                if (send.Side is < 0 or > 5)
                    return "Pick a side to attack from";
                int count = send.Units.Values.Sum();
                if (count <= 0 || send.Units.Values.Any(v => v < 0))
                    return "Add some units first";
                if (count > Catalog.MaxArmySize)
                    return $"Max {Catalog.MaxArmySize} units per army";
                if (player.Gold < ArmyCost(send.Units))
                    return "Not enough gold";
                return null;
            }
            default:
                return "Unknown command";
        }
    }

    public static int ArmyCost(IReadOnlyDictionary<UnitType, int> units) =>
        units.Sum(kv => Catalog.Units[kv.Key].Cost * Math.Max(0, kv.Value));

    private void Apply(GameCommand command)
    {
        var reason = Validate(command);
        if (reason != null)
        {
            Emit(new CommandRejectedEvent(Tick, command, reason));
            return;
        }

        _commandLog.Add((Tick, command));
        var player = _players[command.PlayerId];

        switch (command)
        {
            case PlaceBuildingCommand place:
            {
                int cost = player.CostOf(place.Type);
                player.Gold -= cost;
                var b = AddBuilding(player, place.Type, place.Hex);
                b.Invested = cost;
                Emit(new BuildingPlacedEvent(Tick, player.Id, b.Id, b.Type, b.Hex));
                break;
            }

            case UpgradeBuildingCommand up:
            {
                var b = player.Base.Buildings[up.Hex];
                int cost = Catalog.UpgradeCost(b.Type, b.Level);
                player.Gold -= cost;
                double health = b.Hp / b.Def.MaxHp;
                b.Level++;
                b.Hp = health * b.Def.MaxHp;
                b.Invested += cost;
                Emit(new BuildingUpgradedEvent(Tick, player.Id, b.Id, b.Type, b.Hex, b.Level));
                break;
            }

            case UpgradeShipsCommand:
            {
                player.ShipLevel++;
                player.Gold -= player.Ships.Cost;
                Emit(new ShipsUpgradedEvent(Tick, player.Id, player.ShipLevel));
                break;
            }

            case SellBuildingCommand sell:
            {
                var sold = player.Base.Buildings[sell.Hex];
                int refund = (int)(sold.Invested * Catalog.SellRefund * sold.Hp / sold.Def.MaxHp);
                player.Gold += refund;
                player.Base.Buildings.Remove(sell.Hex);
                player.Base.Version++;
                Emit(new BuildingSoldEvent(Tick, player.Id, sold.Type, sold.Hex, refund));
                break;
            }

            case SendArmyCommand send:
            {
                var units = send.Units.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
                player.Gold -= ArmyCost(units);
                int side = send.Side ?? DirectSide(player.Id, send.TargetId);
                double seconds = TravelSeconds(player.Id, send.TargetId, units, side);
                var army = new Army
                {
                    Id = NextId(),
                    OwnerId = player.Id,
                    TargetId = send.TargetId,
                    Units = units,
                    DepartTick = Tick,
                    ArriveTick = Tick + Math.Max(1, (long)Math.Round(seconds * Catalog.TickRate)),
                    Side = side,
                    ShipLevel = player.ShipLevel,
                };
                player.UnitsSent += army.Count;
                Armies.Add(army);
                Emit(new ArmyLaunchedEvent(Tick, army));
                break;
            }
        }
    }

    private Building AddBuilding(Player player, BuildingType type, Hex hex)
    {
        var def = Catalog.Buildings[type];
        var b = new Building { Id = NextId(), Type = type, Hex = hex, Hp = def.MaxHp, BuiltTick = Tick, CooldownLeft = 0.5 };
        player.Base.Buildings[hex] = b;
        player.Base.Version++;
        return b;
    }

    // ---------------------------------------------------------------- simulation

    /// <summary>Advances the match by one tick (1/20 s).</summary>
    public void Step()
    {
        if (IsOver)
            return;

        foreach (var c in _controllers)
            if (_players[c.PlayerId].Alive)
                c.Update(this);

        var pending = _pending.ToList();
        _pending.Clear();
        foreach (var cmd in pending)
            Apply(cmd);

        const double dt = Catalog.Dt;

        double multiplier = IncomeMultiplier;
        if (multiplier > Catalog.IncomeMultiplier(Time - dt))
            Emit(new GoldRushEvent(Tick, multiplier));

        foreach (var p in _players)
        {
            if (!p.Alive)
                continue;
            double income = p.Income * multiplier * dt;
            p.Gold += income;
            p.GoldEarned += income;
        }

        UpdateArmies();

        foreach (var p in _players)
            StepBase(p, dt);

        Tick++;
    }

    private void UpdateArmies()
    {
        for (int i = Armies.Count - 1; i >= 0; i--)
        {
            var army = Armies[i];
            if (Tick < army.ArriveTick)
                continue;

            Armies.RemoveAt(i);
            var target = _players[army.TargetId];
            if (!target.Alive)
            {
                // Nobody home: the army walks back and its owner gets the gold back.
                int refund = army.Value;
                if (_players[army.OwnerId].Alive)
                    _players[army.OwnerId].Gold += refund;
                Emit(new ArmyReturnedEvent(Tick, army, refund));
                continue;
            }

            SpawnArmy(army, target);
            Emit(new ArmyArrivedEvent(Tick, army));
        }
    }

    /// <summary>Units enter the target base from the side the attacker picked.</summary>
    private void SpawnArmy(Army army, Player target)
    {
        var dir = SideDirection(army.Side);
        var side = new Vec2(-dir.Y, dir.X);
        var center = dir * (Catalog.BaseRadius + 0.8);

        foreach (var (type, count) in army.Units)
        {
            target.ThreatsSeen[type] = target.ThreatsSeen.GetValueOrDefault(type) + count * Catalog.Units[type].Cost;
            for (int n = 0; n < count; n++)
            {
                var pos = center + side * Rng.Range(-1.9, 1.9) + dir * Rng.Range(0, 0.8);
                var def = Catalog.Units[type];
                target.Base.Units.Add(new Unit
                {
                    Id = NextId(),
                    Type = type,
                    OwnerId = army.OwnerId,
                    Pos = pos,
                    PrevPos = pos,
                    Hp = def.MaxHp,
                    AttackCooldown = Rng.Range(0, 0.4),
                    Jitter = new Vec2(Rng.Range(-0.22, 0.22), Rng.Range(-0.22, 0.22)),
                    SpawnTick = Tick,
                });
            }
        }
    }

    private void StepBase(Player owner, double dt)
    {
        var bs = owner.Base;

        foreach (var u in bs.Units)
            u.PrevPos = u.Pos;
        foreach (var pr in bs.Projectiles)
            pr.PrevPos = pr.Pos;

        if (owner.Alive)
        {
            foreach (var b in bs.Buildings.Values)
                if (b.IsHealing(Tick))
                    b.Hp = Math.Min(b.Def.MaxHp, b.Hp + b.Def.MaxHp * Catalog.HealPerSecond * dt);
            StepTowers(owner, dt);
        }
        StepProjectiles(owner, dt);
        StepUnits(owner, dt);

        bs.Units.RemoveAll(u => !u.Alive);
        bs.Projectiles.RemoveAll(p => p.Done);
    }

    private void StepTowers(Player owner, double dt)
    {
        var bs = owner.Base;
        foreach (var b in bs.Buildings.Values.ToList())
        {
            var def = b.Def;
            if (!def.CanAttack || !b.Alive)
                continue;

            b.CooldownLeft -= dt;
            if (b.CooldownLeft > 0)
                continue;

            var pos = b.Pos;
            if (b.Type == BuildingType.GooTower)
            {
                bool any = false;
                foreach (var u in bs.Units)
                {
                    if (u.Flying || !u.Alive || Vec2.Distance(u.Pos, pos) > def.Range)
                        continue;
                    u.SlowTimer = def.SlowDuration;
                    u.SlowFactor = def.SlowFactor;
                    any = true;
                }

                if (any)
                {
                    b.CooldownLeft = def.Cooldown;
                    Emit(new GooPulseEvent(Tick, owner.Id, b.Id, pos, def.Range));
                }

                continue;
            }

            Unit? target = null;
            double best = double.MaxValue;
            foreach (var u in bs.Units)
            {
                if (!u.Alive || (u.Flying ? !def.HitsAir : !def.HitsGround))
                    continue;
                double d = Vec2.Distance(u.Pos, pos);
                if (d > def.Range || d < def.MinRange)
                    continue;
                // Prefer the unit closest to the castle, then the closest to the tower.
                double score = u.Pos.Length * 0.5 + d;
                if (score < best)
                {
                    best = score;
                    target = u;
                }
            }

            if (target == null)
                continue;

            b.CooldownLeft = def.Cooldown;
            var aim = target.Pos - pos;
            b.Facing = Math.Atan2(aim.Y, aim.X);
            Emit(new TowerFiredEvent(Tick, owner.Id, b.Id, b.Type, pos, target.Pos));

            switch (b.Type)
            {
                case BuildingType.Zapper:
                    DamageUnit(owner, target, def.Damage, true);
                    break;

                case BuildingType.Mortar:
                {
                    // Lob at where the target is now; fast units will be gone when it lands.
                    double dist = Vec2.Distance(pos, target.Pos);
                    bs.Projectiles.Add(new Projectile
                    {
                        Id = NextId(), Kind = ProjectileKind.Shell, SourceBuildingId = b.Id,
                        Start = pos, Pos = pos, PrevPos = pos, TargetPos = target.Pos,
                        Damage = def.Damage, SplashRadius = def.SplashRadius,
                        Duration = 0.75 + dist * 0.12,
                    });
                    break;
                }

                default:
                    bs.Projectiles.Add(new Projectile
                    {
                        Id = NextId(),
                        Kind = b.Type == BuildingType.Hq ? ProjectileKind.CastleBolt : ProjectileKind.Pea,
                        SourceBuildingId = b.Id,
                        Start = pos, Pos = pos, PrevPos = pos, TargetPos = target.Pos,
                        TargetUnitId = target.Id, Speed = 11, Damage = def.Damage, PiercesArmor = def.PiercesArmor,
                    });
                    break;
            }
        }
    }

    private void StepProjectiles(Player owner, double dt)
    {
        var bs = owner.Base;
        foreach (var p in bs.Projectiles)
        {
            if (p.Done)
                continue;
            p.Elapsed += dt;

            if (p.Kind == ProjectileKind.Shell)
            {
                double t = Math.Min(1, p.Elapsed / p.Duration);
                p.Pos = Vec2.Lerp(p.Start, p.TargetPos, t);
                if (t < 1)
                    continue;

                p.Done = true;
                Emit(new SplashEvent(Tick, owner.Id, p.TargetPos, p.SplashRadius, false));
                foreach (var u in bs.Units)
                    if (u.Alive && !u.Flying && Vec2.Distance(u.Pos, p.TargetPos) <= p.SplashRadius + u.Def.Radius)
                        DamageUnit(owner, u, p.Damage, p.PiercesArmor);
                continue;
            }

            var target = p.TargetUnitId is int id ? bs.FindUnit(id) : null;
            if (target is { Alive: true })
                p.TargetPos = target.Pos;

            var to = p.TargetPos - p.Pos;
            double step = p.Speed * dt;
            if (to.Length <= step + 0.05)
            {
                p.Pos = p.TargetPos;
                p.Done = true;
                if (target is { Alive: true })
                    DamageUnit(owner, target, p.Damage, p.PiercesArmor);
            }
            else
            {
                p.Pos += to.Normalized() * step;
            }
        }
    }

    private void DamageUnit(Player baseOwner, Unit u, double damage, bool pierce)
    {
        if (!u.Alive)
            return;
        double dealt = pierce ? damage : Math.Max(1, damage - u.Def.Armor);
        u.Hp -= dealt;
        Emit(new UnitDamagedEvent(Tick, baseOwner.Id, u.Id, dealt, u.Pos));
        if (u.Hp > 0)
            return;

        u.Hp = 0;
        if (baseOwner.Alive)
        {
            double bounty = u.Def.Cost * Catalog.BountyShare;
            baseOwner.Gold += bounty;
            baseOwner.GoldEarned += bounty;
        }
        Emit(new UnitKilledEvent(Tick, baseOwner.Id, u.Id, u.Type, u.OwnerId, u.Pos));
    }

    private void StepUnits(Player owner, double dt)
    {
        var bs = owner.Base;
        foreach (var u in bs.Units.ToList())
        {
            if (!u.Alive)
                continue;
            if (!owner.Alive)
            {
                // The base fell; its attackers celebrate by vanishing.
                u.Hp = 0;
                continue;
            }

            u.AttackCooldown -= dt;
            if (u.SlowTimer > 0)
                u.SlowTimer -= dt;

            var target = u.TargetId is int tid ? bs.FindBuilding(tid) : null;
            if (target == null)
            {
                target = ChooseTarget(bs, u);
                u.TargetId = target?.Id;
                u.PathVersion = -1;
            }

            if (target == null)
                continue;

            double speed = u.Def.Speed * (u.Slowed ? 1 - u.SlowFactor : 1);
            u.IsAttacking = false;

            // In reach of the target: hit it.
            if (Vec2.Distance(u.Pos, target.Pos) <= u.Def.AttackRange + 0.45)
            {
                UnitAttack(owner, u, target);
                continue;
            }

            if (u.Flying)
            {
                MoveToward(u, target.Pos, speed * dt);
                continue;
            }

            if (u.PathVersion != bs.Version)
            {
                u.Path = bs.FindPath(Hex.FromWorld(u.Pos), target.Hex);
                u.PathIndex = 0;
                u.PathVersion = bs.Version;
            }

            if (u.PathIndex >= u.Path.Count)
            {
                MoveToward(u, target.Pos, speed * dt);
                continue;
            }

            var next = u.Path[u.PathIndex];
            if (next != target.Hex && bs.Buildings.TryGetValue(next, out var blocker))
            {
                // Something is in the way: knock it down.
                if (Vec2.Distance(u.Pos, blocker.Pos) <= u.Def.AttackRange + 0.45)
                    UnitAttack(owner, u, blocker);
                else
                    MoveToward(u, blocker.Pos, speed * dt);
                continue;
            }

            var waypoint = next.ToWorld() + u.Jitter;
            if (MoveToward(u, waypoint, speed * dt))
                u.PathIndex++;
        }
    }

    /// <summary>Moves toward a point; returns true once there.</summary>
    private static bool MoveToward(Unit u, Vec2 point, double step)
    {
        var to = point - u.Pos;
        double len = to.Length;
        if (len <= step)
        {
            u.Pos = point;
            return true;
        }
        u.Pos += to / len * step;
        return false;
    }

    private static Building? ChooseTarget(BaseState bs, Unit u)
    {
        bool Preferred(Building b) => u.Def.Preference switch
        {
            TargetPreference.Defenses => b.Def.IsDefense,
            TargetPreference.Economy => b.Type == BuildingType.GoldMine,
            TargetPreference.Hq => b.Type == BuildingType.Hq,
            TargetPreference.WallsAndDefenses => b.Type == BuildingType.Wall || b.Def.IsDefense,
            _ => true,
        };

        Building? best = null, fallback = null;
        double bestD = double.MaxValue, fallbackD = double.MaxValue;
        foreach (var b in bs.Buildings.Values)
        {
            double d = Vec2.Distance(u.Pos, b.Pos);
            if (Preferred(b) && d < bestD)
            {
                best = b;
                bestD = d;
            }
            if (d < fallbackD)
            {
                fallback = b;
                fallbackD = d;
            }
        }
        return best ?? fallback;
    }

    private void UnitAttack(Player owner, Unit u, Building b)
    {
        u.IsAttacking = true;
        if (u.AttackCooldown > 0)
            return;
        u.AttackCooldown = u.Def.Cooldown;
        Emit(new UnitAttackEvent(Tick, owner.Id, u.Id, b.Id));

        if (u.Def.ExplodeRadius > 0)
        {
            // Kaboom: the building hit takes the full blast, the six hexes around it
            // take the splash, and the bomb is spent.
            Emit(new SplashEvent(Tick, owner.Id, b.Pos, u.Def.ExplodeRadius, true));
            var center = b.Hex;
            DamageBuilding(owner, b, u.Def.Damage, u.OwnerId);
            foreach (var n in center.Neighbors())
                if (owner.Base.Buildings.TryGetValue(n, out var hit))
                    DamageBuilding(owner, hit, u.Def.SplashDamage, u.OwnerId);
            u.Hp = 0;
            return;
        }

        DamageBuilding(owner, b, u.Def.Damage, u.OwnerId);
    }

    private void DamageBuilding(Player owner, Building b, double damage, int attackerId)
    {
        if (!b.Alive || !owner.Alive)
            return;
        b.Hp -= damage;
        b.LastDamagedTick = Tick;
        Emit(new BuildingDamagedEvent(Tick, owner.Id, b.Id, damage));
        if (b.Hp > 0)
            return;

        b.Hp = 0;
        owner.Base.Buildings.Remove(b.Hex);
        owner.Base.Version++;
        var attacker = _players[attackerId];
        int loot = (int)(b.Invested * Catalog.LootShare);
        if (b.Type == BuildingType.Hq)
            loot = (int)Catalog.HqBounty + (int)(owner.Gold * 0.5);
        if (attacker.Alive)
        {
            attacker.Gold += loot;
            attacker.GoldEarned += loot;
        }
        attacker.BuildingsDestroyed++;
        Emit(new BuildingDestroyedEvent(Tick, owner.Id, b.Id, b.Type, b.Hex, attackerId, loot));

        if (b.Type == BuildingType.Hq)
            Eliminate(owner, attackerId);
    }

    private void Eliminate(Player player, int byId)
    {
        player.Alive = false;
        player.EliminatedTick = Tick;
        player.Gold = 0;
        player.Base.Buildings.Clear();
        player.Base.Projectiles.Clear();
        player.Base.Version++;
        Emit(new PlayerEliminatedEvent(Tick, player.Id, byId));

        var alive = _players.Where(p => p.Alive).ToList();
        if (alive.Count <= 1)
        {
            IsOver = true;
            WinnerId = alive.Count == 1 ? alive[0].Id : null;
            Emit(new GameOverEvent(Tick, WinnerId));
        }
    }

    // ------------------------------------------------------------------- setup

    private List<Vec2> PlaceOnWorldMap(int count)
    {
        // Rejection-sample spread-out spots, relaxing the spacing if it gets crowded.
        var result = new List<Vec2>();
        double minDist = 30;
        int attempts = 0;
        while (result.Count < count)
        {
            var p = new Vec2(Rng.Range(10, WorldMap.Width - 10), Rng.Range(9, WorldMap.Height - 9));
            if (result.All(q => Vec2.Distance(p, q) >= minDist))
                result.Add(p);
            if (++attempts % 200 == 0)
                minDist *= 0.9;
        }
        return result;
    }
}
