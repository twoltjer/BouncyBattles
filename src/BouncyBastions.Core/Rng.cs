namespace BouncyBastions.Core;

/// <summary>
/// Small deterministic PRNG (xorshift64*). The simulation uses only this, never
/// System.Random, so a match replays identically from its seed and command log.
/// </summary>
public sealed class Rng
{
    private ulong _state;

    public Rng(ulong seed)
    {
        _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
    }

    public ulong NextULong()
    {
        _state ^= _state >> 12;
        _state ^= _state << 25;
        _state ^= _state >> 27;
        return _state * 0x2545F4914F6CDD1DUL;
    }

    /// <summary>Uniform double in [0, 1).</summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Uniform int in [min, max).</summary>
    public int Next(int min, int max) => max <= min ? min : min + (int)(NextULong() % (ulong)(max - min));

    public double Range(double min, double max) => min + NextDouble() * (max - min);
}
