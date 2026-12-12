using System.Diagnostics;
using System.Text.Json;

namespace BouncyBattles.Desktop.Audio;

/// <summary>Volume and mute choices, saved between runs in the user's app data folder.</summary>
public sealed class AudioSettings
{
    /// <summary>0 to 1.</summary>
    public double MusicVolume { get; set; } = 0.5;
    /// <summary>0 to 1.</summary>
    public double EffectsVolume { get; set; } = 0.8;
    public bool MusicMuted { get; set; }
    public bool EffectsMuted { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BouncyBattles", "audio.json");

    public static AudioSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AudioSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e)
        {
            Trace.WriteLine($"Couldn't read audio settings: {e.Message}");
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e)
        {
            Trace.WriteLine($"Couldn't save audio settings: {e.Message}");
        }
    }
}
