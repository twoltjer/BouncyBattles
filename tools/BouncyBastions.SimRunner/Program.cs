// Headless AI-only matches for balance tuning.
// Usage: SimRunner [seed | firstSeed-lastSeed] [difficulty] [opponents] [minutes]
// A seed range runs each match quietly and prints one summary line per match.
using BouncyBastions.Core;

string seedArg = args.Length > 0 ? args[0] : "1";
var difficulty = args.Length > 1 ? Enum.Parse<Difficulty>(args[1], true) : Difficulty.Normal;
int opponents = args.Length > 2 ? int.Parse(args[2]) : 3;
double minutes = args.Length > 3 ? double.Parse(args[3]) : 40;

if (seedArg.Contains('-'))
{
    var parts = seedArg.Split('-');
    ulong first = ulong.Parse(parts[0]), last = ulong.Parse(parts[1]);
    var lengths = new List<double>();
    for (ulong s = first; s <= last; s++)
    {
        var (match, armies, kills, destroyed) = Run(s, verbose: false);
        string result = match.IsOver ? $"winner {match.GetPlayer(match.WinnerId ?? 0).Name,-18}" : "NO WINNER         ";
        Console.WriteLine($"seed {s,3}: {result} at {match.Time / 60,5:0.0} min, armies {armies,3}, kills {kills,5}, destroyed {destroyed,4}, "
            + "elims " + string.Join(" ", match.Players.Where(p => p.EliminatedTick != null).Select(p => $"{p.EliminatedTick / Catalog.TickRate / 60:0.0}")));
        if (match.IsOver)
            lengths.Add(match.Time / 60);
    }
    Console.WriteLine($"finished {lengths.Count}/{last - first + 1}, mean {(lengths.Count > 0 ? lengths.Average() : 0):0.0} min");
    return;
}

{
    var (match, _, _, _) = Run(ulong.Parse(seedArg), verbose: true);
    Console.WriteLine(match.IsOver
        ? $"Winner: {match.GetPlayer(match.WinnerId ?? 0).Name} after {match.Time / 60:0.0} min"
        : $"No winner after {match.Time / 60:0.0} min");
}

(Match match, int armies, int kills, int destroyed) Run(ulong seed, bool verbose)
{
    var match = new Match(new MatchSettings { Seed = seed, Difficulty = difficulty, AiOpponents = opponents, HumanIsAi = true });
    long maxTicks = (long)(minutes * 60 * Catalog.TickRate);
    long reportEvery = (long)(120 * Catalog.TickRate);
    int armies = 0, kills = 0, destroyed = 0;

    while (!match.IsOver && match.Tick < maxTicks)
    {
        match.Step();
        foreach (var e in match.DrainEvents())
        {
            switch (e)
            {
                case ArmyLaunchedEvent a:
                    armies++;
                    if (verbose)
                        Console.WriteLine($"  {match.Time,6:0}s  {match.GetPlayer(a.Army.OwnerId).Name} -> {match.GetPlayer(a.Army.TargetId).Name}: "
                            + string.Join(", ", a.Army.Units.Select(kv => $"{kv.Value} {kv.Key}")));
                    break;
                case UnitKilledEvent:
                    kills++;
                    break;
                case BuildingDestroyedEvent:
                    destroyed++;
                    break;
                case PlayerEliminatedEvent pe when verbose:
                    Console.WriteLine($"  {match.Time,6:0}s  ** {match.GetPlayer(pe.PlayerId).Name} eliminated by {match.GetPlayer(pe.ByPlayerId).Name}");
                    break;
            }
        }

        if (verbose && match.Tick % reportEvery == 0)
        {
            Console.WriteLine($"--- {match.Time / 60:0} min: armies {armies}, unit kills {kills}, buildings destroyed {destroyed}");
            foreach (var p in match.Players.Where(p => p.Alive))
            {
                var counts = string.Join(" ", p.Base.Buildings.Values.GroupBy(b => b.Type).Select(g => $"{g.Key}:{g.Count()}"));
                Console.WriteLine($"   {p.Name,-18} gold {p.Gold,6:0} inc {p.Income,4:0.0} def {p.DefenseValue,5:0} hq {p.Hq?.Hp,5:0}  {counts}");
            }
        }
    }

    return (match, armies, kills, destroyed);
}
