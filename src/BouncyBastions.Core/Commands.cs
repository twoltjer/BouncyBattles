namespace BouncyBastions.Core;

/// <summary>
/// Every change a player makes goes through a command. The match applies queued
/// commands at the start of the next tick and logs them with that tick, so a
/// networked game can later exchange only commands (lockstep) instead of state.
/// </summary>
public abstract record GameCommand(int PlayerId);

public sealed record PlaceBuildingCommand(int PlayerId, BuildingType Type, Hex Hex) : GameCommand(PlayerId);

public sealed record SellBuildingCommand(int PlayerId, Hex Hex) : GameCommand(PlayerId);

public sealed record SendArmyCommand(int PlayerId, int TargetId, IReadOnlyDictionary<UnitType, int> Units) : GameCommand(PlayerId);

/// <summary>Something that issues commands for one player: an AI now, a remote peer later.</summary>
public interface IPlayerController
{
    int PlayerId { get; }

    /// <summary>Called once per tick, before queued commands are applied.</summary>
    void Update(Match match);
}
