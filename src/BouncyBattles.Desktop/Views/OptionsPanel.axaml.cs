using Avalonia.Controls;
using BouncyBattles.Desktop.Audio;

namespace BouncyBattles.Desktop.Views;

/// <summary>Music and sound effect volumes with mute toggles, plus Resume and Quit buttons.</summary>
public partial class OptionsPanel : UserControl
{
    private readonly AudioDirector _audio;

    /// <summary>For the XAML previewer.</summary>
    public OptionsPanel()
        : this(AudioDirector.Silent())
    {
    }

    public OptionsPanel(AudioDirector audio)
    {
        _audio = audio;
        InitializeComponent();

        var settings = audio.Settings;
        MusicSlider.Value = settings.MusicVolume * 100;
        EffectsSlider.Value = settings.EffectsVolume * 100;
        MusicSlider.ValueChanged += (_, e) =>
        {
            settings.MusicVolume = e.NewValue / 100;
            settings.MusicMuted = false;
            Apply();
        };
        EffectsSlider.ValueChanged += (_, e) =>
        {
            settings.EffectsVolume = e.NewValue / 100;
            settings.EffectsMuted = false;
            Apply();
            // Let the player hear the new level.
            _audio.Play(Sound.Click);
        };
        MusicMuteButton.Click += (_, _) =>
        {
            settings.MusicMuted = !settings.MusicMuted;
            Apply();
        };
        EffectsMuteButton.Click += (_, _) =>
        {
            settings.EffectsMuted = !settings.EffectsMuted;
            Apply();
            _audio.Play(Sound.Click);
        };
        ResumeButton.Click += (_, _) => ResumeRequested?.Invoke();
        QuitButton.Click += (_, _) => QuitRequested?.Invoke();
        Apply();
    }

    public event Action? ResumeRequested;
    public event Action? QuitRequested;

    private void Apply()
    {
        var settings = _audio.Settings;
        _audio.ApplySettings();
        SetMuteButton(MusicMuteButton, settings.MusicMuted);
        SetMuteButton(EffectsMuteButton, settings.EffectsMuted);
    }

    private static void SetMuteButton(Button button, bool muted)
    {
        button.Content = muted ? "Muted" : "Mute";
        button.Classes.Set("on", muted);
    }

    /// <summary>Writes the settings to disk; call when the panel closes.</summary>
    public void Save() => _audio.Settings.Save();
}
