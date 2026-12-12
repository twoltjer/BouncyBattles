using BouncyBattles.Core;

namespace BouncyBattles.Core.Tests;

public class HexTests
{
    [Fact]
    public void Spiral_CountsHexesInRadius()
    {
        Assert.Equal(1 + 3 * 6 * 7, Hex.Spiral(6).Count());
        Assert.Equal(Hex.Spiral(6).Count(), Hex.Spiral(6).Distinct().Count());
    }

    [Fact]
    public void Ring_HasSixKHexesAtDistanceK()
    {
        var ring = Hex.Ring(3).ToList();
        Assert.Equal(18, ring.Count);
        Assert.All(ring, h => Assert.Equal(3, h.Length));
    }

    [Fact]
    public void Neighbors_AreOneUnitApartInWorldSpace()
    {
        var h = new Hex(2, -1);
        foreach (var n in h.Neighbors())
            Assert.Equal(1.0, Vec2.Distance(h.ToWorld(), n.ToWorld()), 6);
    }

    [Fact]
    public void FromWorld_RoundTrips()
    {
        foreach (var h in Hex.Spiral(5))
            Assert.Equal(h, Hex.FromWorld(h.ToWorld() + new Vec2(0.1, -0.1)));
    }
}

public class CatalogTests
{
    [Fact]
    public void EveryUnitIsCounteredByAtLeastTwoBuildings()
    {
        foreach (var u in Catalog.Trainable)
            Assert.True(Catalog.CountersOf(u).Count() >= 2, $"{u} has too few counters");
    }

    [Fact]
    public void EveryBuildableIsCounteredByAtLeastTwoUnits()
    {
        foreach (var b in Catalog.Buildable)
            Assert.True(Catalog.CountersOf(b).Count() >= 2, $"{b} has too few counters");
    }
}

public class PathTests
{
    [Fact]
    public void Path_GoesAroundAShortWall()
    {
        var bs = new BaseState();
        bs.Buildings[new Hex(1, 0)] = new Building { Id = 1, Type = BuildingType.Wall, Hex = new Hex(1, 0), Hp = 420 };
        var path = bs.FindPath(new Hex(0, 0), new Hex(2, 0));
        Assert.Equal(new Hex(2, 0), path[^1]);
        Assert.DoesNotContain(new Hex(1, 0), path);
    }

    [Fact]
    public void Path_ChewsThroughWhenFullyWalledIn()
    {
        var bs = new BaseState();
        int id = 1;
        foreach (var h in Hex.Ring(1))
            bs.Buildings[h] = new Building { Id = id++, Type = BuildingType.Wall, Hex = h, Hp = 420 };
        var path = bs.FindPath(new Hex(4, 0), Hex.Origin);
        Assert.Equal(Hex.Origin, path[^1]);
        Assert.Contains(path, h => bs.Buildings.ContainsKey(h));
    }
}

public class MatchTests
{
    private static Match RunToEnd(ulong seed, Difficulty difficulty, int maxMinutes = 40)
    {
        var match = new Match(new MatchSettings { Seed = seed, AiOpponents = 3, Difficulty = difficulty, HumanIsAi = true });
        long maxTicks = (long)(maxMinutes * 60 * Catalog.TickRate);
        while (!match.IsOver && match.Tick < maxTicks)
            match.Step();
        return match;
    }

    [Theory]
    [InlineData(1UL, Difficulty.Normal)]
    [InlineData(7UL, Difficulty.Hard)]
    [InlineData(42UL, Difficulty.Easy)]
    public void AiOnlyMatch_FinishesWithAWinner(ulong seed, Difficulty difficulty)
    {
        var match = RunToEnd(seed, difficulty);
        Assert.True(match.IsOver, $"Match still running after {match.Time / 60:0.0} min");
        Assert.NotNull(match.WinnerId);
    }

    [Fact]
    public void SameSeed_PlaysOutIdentically()
    {
        var a = RunToEnd(99, Difficulty.Normal, 12);
        var b = RunToEnd(99, Difficulty.Normal, 12);
        Assert.Equal(a.Tick, b.Tick);
        Assert.Equal(a.WinnerId, b.WinnerId);
        Assert.Equal(a.CommandLog.Count, b.CommandLog.Count);
        Assert.Equal(a.Players.Select(p => p.Gold), b.Players.Select(p => p.Gold));
    }

    [Fact]
    public void CannotAttackDuringPeace()
    {
        var match = new Match(new MatchSettings { Seed = 3 });
        var cmd = new SendArmyCommand(0, 1, new Dictionary<UnitType, int> { [UnitType.Bopper] = 1 });
        Assert.NotNull(match.Validate(cmd));
    }

    [Fact]
    public void PlacingABuilding_SpendsGold()
    {
        var match = new Match(new MatchSettings { Seed = 3 });
        double before = match.Human.Gold;
        match.Enqueue(new PlaceBuildingCommand(0, BuildingType.PeaShooter, new Hex(1, 0)));
        match.Step();
        Assert.True(match.Human.Base.Buildings.ContainsKey(new Hex(1, 0)));
        Assert.True(match.Human.Gold < before);
    }

    [Fact]
    public void DamagedBuildings_HealAfterAQuietSpell_ButTheCastleDoesNot()
    {
        var match = new Match(new MatchSettings { Seed = 3, AiOpponents = 1 });
        match.Enqueue(new PlaceBuildingCommand(0, BuildingType.PeaShooter, new Hex(2, 0)));
        match.Step();
        var pea = match.Human.Base.Buildings[new Hex(2, 0)];
        var hq = match.Human.Hq!;
        pea.Hp = 100;
        hq.Hp = 1000;
        pea.LastDamagedTick = hq.LastDamagedTick = match.Tick;

        for (int i = 0; i < (int)((Catalog.HealDelaySeconds - 1) * Catalog.TickRate); i++)
            match.Step();
        Assert.Equal(100, pea.Hp);

        for (int i = 0; i < (int)(3 * Catalog.TickRate); i++)
            match.Step();
        Assert.True(pea.Hp > 100);
        Assert.Equal(1000, hq.Hp);
    }

    [Fact]
    public void Upgrading_ATower_RaisesItsLevelUpToTheMax()
    {
        var match = new Match(new MatchSettings { Seed = 3 });
        match.Human.Gold = 1000;
        var hex = new Hex(2, 0);
        match.Enqueue(new PlaceBuildingCommand(0, BuildingType.PeaShooter, hex));
        match.Step();
        var pea = match.Human.Base.Buildings[hex];
        double baseCooldown = pea.Def.Cooldown;

        match.Enqueue(new UpgradeBuildingCommand(0, hex));
        match.Enqueue(new UpgradeBuildingCommand(0, hex));
        match.Step();

        Assert.Equal(Catalog.MaxLevel, pea.Level);
        Assert.True(pea.Def.Cooldown < baseCooldown);
        Assert.Equal(pea.Def.MaxHp, pea.Hp);
        Assert.Equal(60 + 60 + 90, pea.Invested);
        Assert.NotNull(match.Validate(new UpgradeBuildingCommand(0, hex)));
        Assert.NotNull(match.Validate(new UpgradeBuildingCommand(0, Hex.Origin)));
    }

    [Fact]
    public void EachGoldMine_CostsMoreThanTheLast()
    {
        var match = new Match(new MatchSettings { Seed = 3 });
        match.Human.Gold = 1000;
        var paid = new List<double>();
        foreach (var hex in Hex.Ring(1).Take(3))
        {
            double before = match.Human.Gold;
            match.Enqueue(new PlaceBuildingCommand(0, BuildingType.GoldMine, hex));
            match.Step();
            paid.Add(before + match.Human.Income * Catalog.Dt - match.Human.Gold);
        }
        Assert.Equal([75, 100, 125], paid.Select(p => Math.Round(p)).ToList());
    }

    [Fact]
    public void ArmyArrives_AndFightsAtTheTargetBase()
    {
        var match = new Match(new MatchSettings { Seed = 5, AiOpponents = 1 });
        while (match.InPeace)
            match.Step();
        match.Human.Gold = 1000;
        match.Enqueue(new SendArmyCommand(0, 1, new Dictionary<UnitType, int> { [UnitType.Bopper] = 10 }));
        match.Step();
        Assert.Single(match.Armies, a => a.OwnerId == 0);
        var army = match.Armies.First(a => a.OwnerId == 0);
        while (match.Tick <= army.ArriveTick)
            match.Step();
        Assert.Contains(match.GetPlayer(1).Base.Units, u => u.OwnerId == 0);
    }

    [Fact]
    public void FlankingArmy_TakesLongerAndEntersFromThePickedSide()
    {
        var match = new Match(new MatchSettings { Seed = 5, AiOpponents = 1 });
        while (match.InPeace)
            match.Step();
        match.Human.Gold = 1000;
        var units = new Dictionary<UnitType, int> { [UnitType.Bopper] = 10 };
        int direct = match.DirectSide(0, 1);
        int far = (direct + 3) % 6;
        Assert.Equal(match.TravelSeconds(0, 1, units) * 1.5, match.TravelSeconds(0, 1, units, far), 6);
        Assert.Equal(match.TravelSeconds(0, 1, units), match.TravelSeconds(0, 1, units, direct), 6);

        match.Enqueue(new SendArmyCommand(0, 1, units, far));
        match.Step();
        var army = match.Armies.First(a => a.OwnerId == 0);
        Assert.Equal(far, army.Side);
        while (match.Tick <= army.ArriveTick)
            match.Step();

        var dir = Match.SideDirection(far);
        Assert.All(match.GetPlayer(1).Base.Units.Where(u => u.OwnerId == 0), u => Assert.True(u.Pos.X * dir.X + u.Pos.Y * dir.Y > Catalog.BaseRadius - 1));
    }

    [Fact]
    public void FasterShips_CostGoldAndCutTheCrossing()
    {
        var match = new Match(new MatchSettings { Seed = 5, AiOpponents = 1 });
        var units = new Dictionary<UnitType, int> { [UnitType.Bopper] = 1 };
        double rowing = match.TravelSeconds(0, 1, units);
        Assert.True(rowing >= Catalog.Ships[0].CrossingSeconds);

        match.Human.Gold = Catalog.Ships[1].Cost;
        match.Enqueue(new UpgradeShipsCommand(0));
        match.Step();
        Assert.Equal(1, match.Human.ShipLevel);
        Assert.True(match.Human.Gold < Catalog.Ships[1].Cost);
        double crossingCut = Catalog.Ships[0].CrossingSeconds - Catalog.Ships[1].CrossingSeconds;
        Assert.Equal(rowing - crossingCut, match.TravelSeconds(0, 1, units), 6);

        match.Human.Gold = 0;
        Assert.Equal("Not enough gold", match.Validate(new UpgradeShipsCommand(0)));
        match.Human.Gold = 10_000;
        match.Enqueue(new UpgradeShipsCommand(0));
        match.Step();
        Assert.NotNull(match.Validate(new UpgradeShipsCommand(0)));
    }

    [Fact]
    public void SendArmy_RejectsAnUnknownSide()
    {
        var match = new Match(new MatchSettings { Seed = 5, AiOpponents = 1 });
        while (match.InPeace)
            match.Step();
        match.Human.Gold = 1000;
        Assert.NotNull(match.Validate(new SendArmyCommand(0, 1, new Dictionary<UnitType, int> { [UnitType.Bopper] = 1 }, 6)));
    }
}
