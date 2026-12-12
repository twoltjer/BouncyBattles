namespace BouncyBattles.Core;

/// <summary>
/// Every change a player makes goes through a command. The match applies queued
/// commands at the start of the next tick and logs them with that tick, so a
/// networked game can later exchange only commands (lockstep) instead of state.
/// </summary>
public abstract record GameCommand(int PlayerId);

public sealed record PlaceBuildingCommand(int PlayerId, BuildingType Type, Hex Hex) : GameCommand(PlayerId);

public sealed record SellBuildingCommand(int PlayerId, Hex Hex) : GameCommand(PlayerId);

public sealed record UpgradeBuildingCommand(int PlayerId, Hex Hex) : GameCommand(PlayerId);

/// <summary>Buys the next level of <see cref="Catalog.Ships"/>.</summary>
public sealed record UpgradeShipsCommand(int PlayerId) : GameCommand(PlayerId);

/// <summary>
/// <paramref name="Side"/> is the side of the target base the army enters from, as a hex
/// direction index (0-5, see <see cref="Hex.Neighbor"/>). Null takes the side facing the attacker.
/// </summary>
public sealed record SendArmyCommand(int PlayerId, int TargetId, IReadOnlyDictionary<UnitType, int> Units, int? Side = null) : GameCommand(PlayerId);

/// <summary>Something that issues commands for one player: an AI now, a remote peer later.</summary>
public interface IPlayerController
{
    int PlayerId { get; }

    /// <summary>Called once per tick, before queued commands are applied.</summary>
    void Update(Match match);
}
