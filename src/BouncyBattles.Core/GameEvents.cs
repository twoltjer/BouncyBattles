namespace BouncyBattles.Core;

/// <summary>
/// Things that happened during a tick. The simulation never reads these; the UI
/// drains them to drive sounds, particles and toasts.
/// </summary>
public abstract record GameEvent(long Tick);

/// <summary>An event that happened inside one player's base.</summary>
public abstract record BaseEvent(long Tick, int BaseId) : GameEvent(Tick);

public sealed record BuildingPlacedEvent(long Tick, int BaseId, int BuildingId, BuildingType Type, Hex Hex) : BaseEvent(Tick, BaseId);

public sealed record BuildingUpgradedEvent(long Tick, int BaseId, int BuildingId, BuildingType Type, Hex Hex, int Level) : BaseEvent(Tick, BaseId);

public sealed record BuildingSoldEvent(long Tick, int BaseId, BuildingType Type, Hex Hex, int Refund) : BaseEvent(Tick, BaseId);

public sealed record BuildingDamagedEvent(long Tick, int BaseId, int BuildingId, double Amount) : BaseEvent(Tick, BaseId);

public sealed record BuildingDestroyedEvent(long Tick, int BaseId, int BuildingId, BuildingType Type, Hex Hex, int AttackerId, int Loot) : BaseEvent(Tick, BaseId);

public sealed record UnitDamagedEvent(long Tick, int BaseId, int UnitId, double Amount, Vec2 Pos) : BaseEvent(Tick, BaseId);

public sealed record UnitKilledEvent(long Tick, int BaseId, int UnitId, UnitType Type, int OwnerId, Vec2 Pos) : BaseEvent(Tick, BaseId);

public sealed record UnitAttackEvent(long Tick, int BaseId, int UnitId, int BuildingId) : BaseEvent(Tick, BaseId);

public sealed record TowerFiredEvent(long Tick, int BaseId, int BuildingId, BuildingType Type, Vec2 From, Vec2 To) : BaseEvent(Tick, BaseId);

public sealed record SplashEvent(long Tick, int BaseId, Vec2 Pos, double Radius, bool Big) : BaseEvent(Tick, BaseId);

public sealed record GooPulseEvent(long Tick, int BaseId, int BuildingId, Vec2 Pos, double Radius) : BaseEvent(Tick, BaseId);

public sealed record ArmyLaunchedEvent(long Tick, Army Army) : GameEvent(Tick);

public sealed record ArmyArrivedEvent(long Tick, Army Army) : GameEvent(Tick);

public sealed record ArmyReturnedEvent(long Tick, Army Army, int Refund) : GameEvent(Tick);

public sealed record ShipsUpgradedEvent(long Tick, int PlayerId, int Level) : GameEvent(Tick);

public sealed record PlayerEliminatedEvent(long Tick, int PlayerId, int ByPlayerId) : GameEvent(Tick);

public sealed record GoldRushEvent(long Tick, double Multiplier) : GameEvent(Tick);

public sealed record GameOverEvent(long Tick, int? WinnerId) : GameEvent(Tick);

public sealed record CommandRejectedEvent(long Tick, GameCommand Command, string Reason) : GameEvent(Tick);
