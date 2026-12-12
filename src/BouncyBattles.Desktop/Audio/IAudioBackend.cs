namespace BouncyBattles.Desktop.Audio;

/// <summary>Sound effects. Each has an OGG file of the same name, lowercased, in Assets/Audio/Sfx.</summary>
public enum Sound
{
    Place,
    Upgrade,
    Sell,
    Loot,
    PeaShot,
    MortarShot,
    Zap,
    Goo,
    Splash,
    BigBoom,
    UnitHit,
    UnitPop,
    BuildingDestroyed,
    CastleHit,
    Sail,
    Warning,
    Landing,
    Ships,
    GoldRush,
    Win,
    Lose,
    Error,
    Click,
}

/// <summary>Music loops. Each has an OGG file of the same name, lowercased, in Assets/Audio/Music.</summary>
public enum MusicTrack
{
    None,
    Menu,
    Calm,
    Battle,
}

/// <summary>
/// Plays sounds and music on one platform. The desktop uses OpenAL; a browser build would
/// implement this with the Web Audio API. Calls must be cheap and never block the UI thread.
/// </summary>
public interface IAudioBackend : IDisposable
{
    /// <param name="gain">Linear gain; may exceed 1 for quiet recordings.</param>
    /// <param name="pitch">Playback rate, 1 for normal.</param>
    void Play(Sound sound, float gain, float pitch);

    /// <summary>Fades out the current track and fades in <paramref name="track"/>, looping it.</summary>
    void SetMusic(MusicTrack track);

    void SetMusicGain(float gain);
}

/// <summary>Used when there is no audio device, and in tests.</summary>
public sealed class SilentAudioBackend : IAudioBackend
{
    public void Play(Sound sound, float gain, float pitch) { }
    public void SetMusic(MusicTrack track) { }
    public void SetMusicGain(float gain) { }
    public void Dispose() { }
}
