using BouncyBastions.Core;
using BouncyBastions.Desktop.Rendering;

namespace BouncyBastions.Desktop;

/// <summary>
/// Runs a match in real time: steps the fixed 20 Hz simulation from frame
/// times, tracks the render interpolation factor, and feeds events to the
/// effects system.
/// </summary>
public sealed class GameSession
{
    private double _accumulator;

    public GameSession(Match match)
    {
        Match = match;
    }

    public Match Match { get; }
    public FxSystem Fx { get; } = new();
    public double Speed { get; set; } = 1;
    public bool Paused { get; set; }

    /// <summary>The seat this client plays. Fixed at 0 for now; a networked game would assign it.</summary>
    public int LocalPlayerId => 0;
    public Player Me => Match.GetPlayer(LocalPlayerId);

    /// <summary>Fraction of a tick elapsed since the last step, for smooth drawing.</summary>
    public double Alpha => Math.Clamp(_accumulator / Catalog.Dt, 0, 1);

    /// <summary>Animation clock in seconds: follows game speed and stops when paused.</summary>
    public double VisualTime { get; private set; }

    /// <summary>Advances by a frame's worth of real time and returns the events that happened.</summary>
    public List<GameEvent> Advance(double realSeconds)
    {
        realSeconds = Math.Clamp(realSeconds, 0, 0.1);
        var events = new List<GameEvent>();
        if (!Paused)
        {
            double scaled = realSeconds * Speed;
            VisualTime += scaled;
            _accumulator += scaled;
            int steps = 0;
            while (_accumulator >= Catalog.Dt && steps < 12)
            {
                Match.Step();
                _accumulator -= Catalog.Dt;
                steps++;
            }
            if (steps == 12)
                _accumulator = 0;
            events = Match.DrainEvents();
        }

        Fx.Update(VisualTime);
        foreach (var e in events)
            Fx.Handle(e, Match);
        return events;
    }

    /// <summary>Checks and queues a command from the local player. Returns a reason when it's refused.</summary>
    public string? Issue(GameCommand command)
    {
        var reason = Match.Validate(command);
        if (reason == null)
            Match.Enqueue(command);
        return reason;
    }
}
