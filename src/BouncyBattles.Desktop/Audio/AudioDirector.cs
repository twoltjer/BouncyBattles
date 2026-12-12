using System.Diagnostics;
using BouncyBattles.Core;

namespace BouncyBattles.Desktop.Audio;

/// <summary>
/// Decides what to play: turns game events into sound effects, keeps busy fights from
/// stacking dozens of copies of one sound, and applies the player's volume settings.
/// </summary>
public sealed class AudioDirector : IDisposable
{
    /// <param name="MeanDb">Measured mean loudness of the file, used to even out the recordings.</param>
    /// <param name="PeakDb">Measured peak of the file; evening out never pushes it past full scale.</param>
    /// <param name="Volume">How loud this sound should be next to the others, 0 to 1.</param>
    /// <param name="MinGap">Seconds before the same sound may play again.</param>
    /// <param name="Jitter">Random pitch change, so repeats don't sound identical.</param>
    private sealed record SoundDef(double MeanDb, double PeakDb, double Volume, double MinGap = 0.03, double Jitter = 0.03);

    /// <summary>Mean loudness the recordings are evened out to.</summary>
    private const double TargetDb = -12;

    private static readonly Dictionary<Sound, SoundDef> Defs = new()
    {
        [Sound.Place] = new(-22.7, -11.3, 0.8, Jitter: 0.08),
        [Sound.Upgrade] = new(-7.6, -3.2, 0.8),
        [Sound.Sell] = new(-16.3, -10.4, 0.8),
        [Sound.Loot] = new(-12.7, -5.4, 0.7, MinGap: 0.4),
        [Sound.PeaShot] = new(-7.7, -3.1, 0.3, MinGap: 0.07, Jitter: 0.1),
        [Sound.MortarShot] = new(-20.8, -2.6, 0.6, MinGap: 0.1, Jitter: 0.06),
        [Sound.Zap] = new(-19.5, -3.9, 0.6, MinGap: 0.1, Jitter: 0.06),
        [Sound.Goo] = new(-13.9, -3.5, 0.35, MinGap: 0.25, Jitter: 0.08),
        [Sound.Splash] = new(-14.2, 0.0, 0.6, MinGap: 0.08, Jitter: 0.08),
        [Sound.BigBoom] = new(-15.0, -5.3, 0.9, MinGap: 0.1, Jitter: 0.06),
        [Sound.UnitHit] = new(-12.1, -5.0, 0.3, MinGap: 0.06, Jitter: 0.12),
        [Sound.UnitPop] = new(-15.5, -4.4, 0.5, MinGap: 0.05, Jitter: 0.12),
        [Sound.BuildingDestroyed] = new(-13.7, -2.0, 0.9, MinGap: 0.1, Jitter: 0.05),
        [Sound.CastleHit] = new(-19.0, -6.0, 0.8, MinGap: 1.2),
        [Sound.Sail] = new(-17.6, -3.6, 0.8),
        [Sound.Warning] = new(-11.7, -4.4, 0.9, MinGap: 0.5, Jitter: 0),
        [Sound.Landing] = new(-16.9, -4.3, 0.9, MinGap: 0.5, Jitter: 0),
        [Sound.Ships] = new(-9.2, -3.4, 0.8),
        [Sound.GoldRush] = new(-15.2, -7.7, 0.9, Jitter: 0),
        [Sound.Win] = new(-14.4, -6.0, 1.0, Jitter: 0),
        [Sound.Lose] = new(-14.2, -5.0, 1.0, Jitter: 0),
        [Sound.Error] = new(-12.8, -5.4, 0.6, MinGap: 0.15, Jitter: 0),
        [Sound.Click] = new(-13.5, -7.4, 0.5, MinGap: 0.05),
    };

    private readonly IAudioBackend _backend;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<Sound, double> _lastPlayed = [];
    private readonly Random _rng = new();
    private MusicTrack _music;

    public AudioDirector(IAudioBackend backend, AudioSettings settings)
    {
        _backend = backend;
        Settings = settings;
        ApplySettings();
    }

    /// <summary>Plays nothing; for tests and machines without audio.</summary>
    public static AudioDirector Silent() => new(new SilentAudioBackend(), new AudioSettings());

    /// <summary>OpenAL if it can open a device, else silent.</summary>
    public static AudioDirector ForDesktop(AudioSettings settings) =>
        new(OpenAlAudioBackend.TryCreate() ?? new SilentAudioBackend(), settings);

    public AudioSettings Settings { get; }

    /// <summary>Sliders are linear; loudness isn't, so square them for an even feel.</summary>
    private static float Curve(double volume) => (float)(volume * volume);

    public void ApplySettings() => _backend.SetMusicGain(Settings.MusicMuted ? 0 : Curve(Settings.MusicVolume));

    public void SetMusic(MusicTrack track)
    {
        if (track == _music)
            return;
        _music = track;
        _backend.SetMusic(track);
    }

    public void Play(Sound sound, double volume = 1)
    {
        if (Settings.EffectsMuted || Settings.EffectsVolume <= 0)
            return;
        var def = Defs[sound];
        double now = _clock.Elapsed.TotalSeconds;
        if (_lastPlayed.TryGetValue(sound, out double last) && now - last < def.MinGap)
            return;
        _lastPlayed[sound] = now;

        double evenOut = Math.Min(TargetDb - def.MeanDb, -1 - def.PeakDb);
        double gain = Math.Pow(10, evenOut / 20) * def.Volume * volume * Curve(Settings.EffectsVolume);
        double pitch = 1 + (_rng.NextDouble() * 2 - 1) * def.Jitter;
        _backend.Play(sound, (float)gain, (float)pitch);
    }

    /// <summary>
    /// Plays the sound for a game event. Fighting in a base is only heard while that base is
    /// on screen (<paramref name="viewedBaseId"/>); news about the local player always is.
    /// </summary>
    public void Handle(GameEvent e, Match match, int me, int? viewedBaseId)
    {
        bool Seen(int baseId) => baseId == viewedBaseId;

        switch (e)
        {
            case BuildingPlacedEvent p when p.BaseId == me:
                Play(Sound.Place);
                break;
            case BuildingUpgradedEvent u when u.BaseId == me:
                Play(Sound.Upgrade);
                break;
            case BuildingSoldEvent s when s.BaseId == me:
                Play(Sound.Sell);
                break;
            case TowerFiredEvent t when Seen(t.BaseId):
                Play(t.Type switch
                {
                    BuildingType.Mortar => Sound.MortarShot,
                    BuildingType.Zapper => Sound.Zap,
                    _ => Sound.PeaShot,
                });
                break;
            case GooPulseEvent g when Seen(g.BaseId):
                Play(Sound.Goo);
                break;
            case SplashEvent s when Seen(s.BaseId):
                Play(s.Big ? Sound.BigBoom : Sound.Splash);
                break;
            case UnitDamagedEvent u when Seen(u.BaseId):
                Play(Sound.UnitHit);
                break;
            case UnitKilledEvent u when Seen(u.BaseId):
                Play(Sound.UnitPop);
                break;
            case BuildingDestroyedEvent d when Seen(d.BaseId):
                Play(Sound.BuildingDestroyed);
                break;
            case BuildingDamagedEvent d when d.BaseId == me && match.GetPlayer(me).Hq?.Id == d.BuildingId:
                Play(Sound.CastleHit);
                break;
            case ArmyLaunchedEvent a when a.Army.OwnerId == me:
                Play(Sound.Sail);
                break;
            case ArmyLaunchedEvent a when a.Army.TargetId == me:
                Play(Sound.Warning);
                break;
            case ArmyArrivedEvent a when a.Army.TargetId == me:
                Play(Sound.Landing);
                break;
            case ShipsUpgradedEvent s when s.PlayerId == me:
                Play(Sound.Ships);
                break;
            case GoldRushEvent:
                Play(Sound.GoldRush);
                break;
            case PlayerEliminatedEvent p when p.PlayerId == me:
                Play(Sound.Lose);
                break;
            case GameOverEvent over when over.WinnerId == me:
                Play(Sound.Win);
                break;
            case CommandRejectedEvent r when r.Command.PlayerId == me:
                Play(Sound.Error);
                break;
        }
    }

    public void Dispose() => _backend.Dispose();
}
