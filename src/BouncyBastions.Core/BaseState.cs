namespace BouncyBastions.Core;

/// <summary>
/// One player's hex base: its buildings plus any attacking units and
/// projectiles currently inside it.
/// </summary>
public sealed class BaseState
{
    public Dictionary<Hex, Building> Buildings { get; } = [];
    public List<Unit> Units { get; } = [];
    public List<Projectile> Projectiles { get; } = [];

    /// <summary>Bumped whenever a building appears or disappears, so units know to re-path.</summary>
    public long Version { get; set; }

    public static bool InBounds(Hex h) => h.Length <= Catalog.BaseRadius;

    public Building? FindBuilding(int id)
    {
        foreach (var b in Buildings.Values)
            if (b.Id == id)
                return b;
        return null;
    }

    public Unit? FindUnit(int id)
    {
        foreach (var u in Units)
            if (u.Id == id)
                return u;
        return null;
    }

    /// <summary>Hexes units may walk through: the base plus a margin they enter from.</summary>
    private const int WalkRadius = Catalog.BaseRadius + 3;

    /// <summary>
    /// A* from <paramref name="start"/> to <paramref name="goal"/>. Buildings other than
    /// the goal are passable at a cost that grows with their hit points, so a unit
    /// walks around a wall when the detour is short and chews through it when not.
    /// Returns the hexes after <paramref name="start"/>, ending at <paramref name="goal"/>.
    /// </summary>
    public List<Hex> FindPath(Hex start, Hex goal)
    {
        var open = new PriorityQueue<Hex, double>();
        var cameFrom = new Dictionary<Hex, Hex>();
        var cost = new Dictionary<Hex, double> { [start] = 0 };
        open.Enqueue(start, Hex.Distance(start, goal));

        while (open.TryDequeue(out var current, out _))
        {
            if (current == goal)
                break;

            foreach (var next in current.Neighbors())
            {
                if (next.Length > WalkRadius)
                    continue;

                double step = 1;
                if (next != goal && Buildings.TryGetValue(next, out var b))
                    step += 1.5 + b.Hp / 60.0;

                double newCost = cost[current] + step;
                if (cost.TryGetValue(next, out var old) && old <= newCost)
                    continue;

                cost[next] = newCost;
                cameFrom[next] = current;
                open.Enqueue(next, newCost + Hex.Distance(next, goal));
            }
        }

        var path = new List<Hex>();
        if (!cameFrom.ContainsKey(goal))
            return path;

        for (var h = goal; h != start; h = cameFrom[h])
            path.Add(h);
        path.Reverse();
        return path;
    }
}
