namespace BouncyBattles.Core;

/// <summary>
/// A computer opponent. It sees the same public information a human does
/// (everyone's bases and armies) and acts only through commands. It builds
/// towers that counter whatever has been attacking it, and builds armies that
/// counter the towers of whoever it attacks.
/// </summary>
/// <remarks>
/// Income is split into two wallets, one for the base and one for armies, so
/// the AI never sinks everything into towers or everything into attacks.
/// </remarks>
public sealed class AiController : IPlayerController
{
    private readonly Difficulty _difficulty;
    private readonly Rng _rng;
    private readonly int _thinkTicks;
    private readonly double _attackInterval;
    private readonly int _desiredMines;
    private readonly double _baseShare;
    private readonly double _smartness;
    private long _nextThinkTick;
    private long _nextAttackTick;
    private double _baseWallet;
    private double _armyWallet;
    private double _lastEarned;

    public AiController(int playerId, Difficulty difficulty, ulong seed)
    {
        PlayerId = playerId;
        _difficulty = difficulty;
        _rng = new Rng(seed);
        (_thinkTicks, _attackInterval, _desiredMines, _baseShare, _smartness) = difficulty switch
        {
            Difficulty.Easy => (36, 60.0, 2, 0.6, 0.35),
            Difficulty.Hard => (10, 28.0, 4, 0.45, 0.95),
            _ => (20, 40.0, 3, 0.5, 0.7),
        };
        _nextThinkTick = _rng.Next(0, _thinkTicks);
        _baseWallet = Catalog.StartingGold;
    }

    public int PlayerId { get; }

    public void Update(Match match)
    {
        if (match.Tick < _nextThinkTick)
            return;
        _nextThinkTick = match.Tick + _thinkTicks;

        var me = match.GetPlayer(PlayerId);
        if (_nextAttackTick == 0)
            _nextAttackTick = match.PeaceTicks + (long)(_rng.Range(0, 15) * Catalog.TickRate);

        FillWallets(match, me);
        ManageBase(match, me);
        TryUpgradeShips(match, me);
        TryAttack(match, me);
    }

    /// <summary>
    /// Faster ships give rivals less time to react. Buys the next level from the army wallet,
    /// at most every three minutes; easy AIs stop at sailships.
    /// </summary>
    private void TryUpgradeShips(Match match, Player me)
    {
        int maxLevel = _difficulty == Difficulty.Easy ? 1 : Catalog.Ships.Count - 1;
        if (me.ShipLevel >= maxLevel || match.Time < 180 * (me.ShipLevel + 1))
            return;
        int cost = Catalog.Ships[me.ShipLevel + 1].Cost;
        if (_armyWallet < cost)
            return;
        match.Enqueue(new UpgradeShipsCommand(PlayerId));
        _armyWallet -= cost;
    }

    private void FillWallets(Match match, Player me)
    {
        double earned = me.GoldEarned - _lastEarned;
        _lastEarned = me.GoldEarned;
        // During peace most income goes to the base; the rest saves up for the first wave.
        double share = match.InPeace ? (1 + _baseShare) / 2 : _baseShare;
        // With every tower slot used, only upgrades are left to buy, so lean on the army.
        if (me.TowerCount >= Catalog.MaxTowers)
            share *= 0.5;
        _baseWallet += earned * share;
        _armyWallet += earned * (1 - share);

        // Refunds and sales can push real gold above the wallets; losses can push it below.
        double total = _baseWallet + _armyWallet;
        if (total > me.Gold && total > 0)
        {
            _baseWallet *= me.Gold / total;
            _armyWallet *= me.Gold / total;
        }
        else if (total < me.Gold)
        {
            _baseWallet += me.Gold - total;
        }
    }

    /// <summary>Builds at most one thing per think.</summary>
    private void ManageBase(Match match, Player me)
    {
        bool underAttack = me.Base.Units.Count > 0 || match.Armies.Any(a => a.TargetId == PlayerId && a.ArriveTick - match.Tick < 15 * Catalog.TickRate);
        // In a pinch the base may borrow from the army wallet.
        double budget = _baseWallet + (underAttack ? _armyWallet * 0.6 : 0);

        int mines = me.CountOf(BuildingType.GoldMine);
        int wantMines = Math.Min(Catalog.Buildings[BuildingType.GoldMine].MaxCount, _desiredMines + (int)(match.Time / 150));
        int towers = me.Base.Buildings.Values.Count(b => b.Def.IsDefense);

        BuildingType choice;
        if (mines < wantMines && (mines == 0 || towers >= mines) && !underAttack)
            choice = BuildingType.GoldMine;
        else if (_difficulty != Difficulty.Easy && towers >= 4 && me.CountOf(BuildingType.Wall) < Math.Min(18, towers * 1.5) && _rng.NextDouble() < 0.35)
            choice = BuildingType.Wall;
        else if (towers < Catalog.MaxTowers)
            choice = PickTower(match, me);
        else if (PickUpgrade(match, me) is { } upgrade)
        {
            // Base is full: make the towers that counter our attackers stronger.
            int upCost = Catalog.UpgradeCost(upgrade.Type, upgrade.Level);
            if (budget < upCost)
                return;
            match.Enqueue(new UpgradeBuildingCommand(PlayerId, upgrade.Hex));
            double fromBaseWallet = Math.Min(upCost, _baseWallet);
            _baseWallet -= fromBaseWallet;
            _armyWallet -= upCost - fromBaseWallet;
            return;
        }
        else
        {
            // Base is full and maxed out: what the base wallet can't use goes to the army.
            if (_baseWallet > 150)
            {
                _armyWallet += _baseWallet - 150;
                _baseWallet = 150;
            }
            return;
        }

        int cost = me.CostOf(choice);
        if (budget < cost || !TryPlace(match, me, choice))
            return;

        double fromBase = Math.Min(cost, _baseWallet);
        _baseWallet -= fromBase;
        _armyWallet -= cost - fromBase;
    }

    private void TryAttack(Match match, Player me)
    {
        if (match.InPeace || match.Tick < _nextAttackTick)
            return;

        double threshold = Math.Min(900, 110 + match.Time * 0.8);
        if (_armyWallet < threshold)
            return;

        var target = PickTarget(match, me);
        if (target == null)
            return;

        // Trickling small armies into a big, upgraded base just feeds it bounty; save up instead.
        if (_armyWallet < target.DefenseValue * 0.7 * _smartness)
            return;

        var army = ComposeArmy(target, Math.Min(_armyWallet, me.Gold));
        if (army.Count == 0)
            return;

        match.Enqueue(new SendArmyCommand(PlayerId, target.Id, army));
        _armyWallet -= Match.ArmyCost(army);
        _nextAttackTick = match.Tick + (long)(_attackInterval * _rng.Range(0.75, 1.25) * Catalog.TickRate);
    }


    /// <summary>Threat by unit type: what has hit us, plus what's on the way (counted double).</summary>
    private Dictionary<UnitType, double> Threat(Match match, Player me)
    {
        var threat = new Dictionary<UnitType, double>(me.ThreatsSeen);
        foreach (var a in match.Armies.Where(a => a.TargetId == PlayerId))
            foreach (var (t, n) in a.Units)
                threat[t] = threat.GetValueOrDefault(t) + 2 * n * Catalog.Units[t].Cost;
        foreach (var u in me.Base.Units)
            threat[u.Type] = threat.GetValueOrDefault(u.Type) + u.Def.Cost;
        return threat;
    }

    /// <summary>How well a tower type answers the threats we face.</summary>
    private double CounterScore(BuildingType tower, Dictionary<UnitType, double> threat)
    {
        double total = threat.Values.Sum() + 1;
        double score = 0;
        foreach (var rule in Catalog.GoodAgainst(tower))
            score += 3 * threat.GetValueOrDefault(rule.Unit) / total * _smartness;
        foreach (var rule in Catalog.CountersOf(tower))
            score -= 1.5 * threat.GetValueOrDefault(rule.Unit) / total * _smartness;
        return score;
    }

    /// <summary>The tower most worth upgrading: one that counters our attackers, lowest level first.</summary>
    private Building? PickUpgrade(Match match, Player me)
    {
        var threat = Threat(match, me);
        return me.Base.Buildings.Values
            .Where(b => Catalog.CanUpgrade(b.Type) && b.Level < Catalog.MaxLevel)
            .OrderByDescending(b => CounterScore(b.Type, threat) - b.Level * 0.5 + _rng.Range(0, 0.3))
            .FirstOrDefault();
    }

    private BuildingType PickTower(Match match, Player me)
    {
        var threat = Threat(match, me);
        var options = new[] { BuildingType.PeaShooter, BuildingType.Mortar, BuildingType.Zapper, BuildingType.GooTower };
        BuildingType best = BuildingType.PeaShooter;
        double bestScore = double.MinValue;
        foreach (var tower in options)
        {
            double score = (tower == BuildingType.PeaShooter ? 1.0 : 0.6) + CounterScore(tower, threat);
            // Goo does no damage; don't stack too many of it.
            if (tower == BuildingType.GooTower && me.CountOf(BuildingType.GooTower) * 2 >= me.Base.Buildings.Count / 3)
                score -= 1;
            score += _rng.Range(0, 0.6);
            if (score > bestScore)
            {
                bestScore = score;
                best = tower;
            }
        }
        return best;
    }

    /// <summary>Direction (base-space) that attacks most likely come from.</summary>
    private Vec2 ThreatDirection(Match match, Player me)
    {
        var sum = Vec2.Zero;
        foreach (var p in match.Players)
        {
            if (p.Id == PlayerId || !p.Alive)
                continue;
            var d = p.WorldPos - me.WorldPos;
            sum += d.Normalized() * (30 / Math.Max(10, d.Length));
        }
        foreach (var a in match.Armies.Where(a => a.TargetId == PlayerId))
            sum += (match.GetPlayer(a.OwnerId).WorldPos - me.WorldPos).Normalized() * 2;
        return sum.Normalized();
    }

    private bool TryPlace(Match match, Player me, BuildingType type)
    {
        var threatDir = ThreatDirection(match, me);
        Hex? best = null;
        double bestScore = double.MinValue;

        foreach (var hex in Hex.Spiral(Catalog.BaseRadius))
        {
            if (me.Base.Buildings.ContainsKey(hex))
                continue;
            var pos = hex.ToWorld();
            int ring = hex.Length;
            double facing = pos.Length < 1e-6 ? 0 : (pos.Normalized().X * threatDir.X + pos.Normalized().Y * threatDir.Y);
            double score = type switch
            {
                // Mines sit close to the castle, away from the enemy side.
                BuildingType.GoldMine => -Math.Abs(ring - 1.5) * 2 - facing * 1.5,
                // Walls go out front.
                BuildingType.Wall => -Math.Abs(ring - 4) * 2 + facing * 3,
                // Mortars can't shoot close, so they sit further back.
                BuildingType.Mortar => -Math.Abs(ring - 1.5) * 1.5 + facing,
                _ => -Math.Abs(ring - 2.5) * 1.5 + facing * 2,
            };

            // Spread towers out rather than clumping them.
            foreach (var n in hex.Neighbors())
                if (me.Base.Buildings.TryGetValue(n, out var nb) && nb.Type == type && type != BuildingType.Wall)
                    score -= 1.2;

            score += _rng.Range(0, 1.0);
            if (score > bestScore)
            {
                bestScore = score;
                best = hex;
            }
        }

        if (best is not Hex h)
            return false;
        var cmd = new PlaceBuildingCommand(PlayerId, type, h);
        if (match.Validate(cmd) != null)
            return false;
        match.Enqueue(cmd);
        return true;
    }

    private Player? PickTarget(Match match, Player me)
    {
        Player? best = null;
        double bestScore = double.MinValue;
        foreach (var p in match.Players)
        {
            if (p.Id == PlayerId || !p.Alive)
                continue;
            double travel = Catalog.TravelSeconds(match.WorldDistance(PlayerId, p.Id), 1.2);
            double hqHealth = p.Hq is { } hq ? hq.Hp / hq.Def.MaxHp : 1;
            // Rich, lightly defended bases are the juiciest targets.
            double score = -travel * 0.6 + p.Income * 0.6 * _smartness - p.DefenseValue * 0.02 * _smartness - hqHealth * 15 * _smartness;
            // Pay back whoever has been hitting us.
            if (match.Armies.Any(a => a.OwnerId == p.Id && a.TargetId == PlayerId))
                score += 8;
            // Leave a base that others are already marching on, so rivals don't all pile on one player.
            score -= 5 * match.Armies.Count(a => a.OwnerId != PlayerId && a.TargetId == p.Id);
            score += _rng.Range(0, 8);
            if (score > bestScore)
            {
                bestScore = score;
                best = p;
            }
        }
        return best;
    }

    private Dictionary<UnitType, int> ComposeArmy(Player target, double budget)
    {
        var towers = target.Base.Buildings.Values.GroupBy(b => b.Type).ToDictionary(g => g.Key, g => g.Sum(b => b.Invested) / 100.0);
        var scores = new Dictionary<UnitType, double>();
        foreach (var unit in Catalog.Trainable)
        {
            double s = 1;
            foreach (var rule in Catalog.GoodAgainst(unit))
                s += 1.2 * towers.GetValueOrDefault(rule.Building) * _smartness;
            foreach (var rule in Catalog.CountersOf(unit))
                s -= 0.9 * towers.GetValueOrDefault(rule.Building) * _smartness;
            s += _rng.Range(0, 2.5);
            scores[unit] = s;
        }

        var picks = scores.OrderByDescending(kv => kv.Value).Take(2).Select(kv => kv.Key).ToList();
        var army = new Dictionary<UnitType, int>();
        double[] shares = [0.6, 0.4];
        double left = budget;
        for (int i = 0; i < picks.Count; i++)
        {
            int cost = Catalog.Units[picks[i]].Cost;
            int n = (int)(budget * shares[i] / cost);
            if (n > 0)
            {
                army[picks[i]] = n;
                left -= n * cost;
            }
        }

        // Spend the change on boppers.
        int boppers = (int)(left / Catalog.Units[UnitType.Bopper].Cost);
        if (boppers > 0)
            army[UnitType.Bopper] = army.GetValueOrDefault(UnitType.Bopper) + boppers;

        // Respect the army cap.
        while (army.Values.Sum() > Catalog.MaxArmySize)
        {
            var biggest = army.OrderByDescending(kv => kv.Value).First().Key;
            army[biggest]--;
        }
        return army;
    }
}
