using Avalonia.Controls;
using Avalonia.Threading;
using BouncyBattles.Core;
using BouncyBattles.Desktop.Audio;
using BouncyBattles.Desktop.Views;

namespace BouncyBattles.Desktop;

public partial class MainWindow : Window
{
    /// <summary>One for the whole app, so music carries on between the menu and a match.</summary>
    private readonly AudioDirector _audio;

    public MainWindow()
    {
        InitializeComponent();

        var options = Program.Options;
        // Screenshot runs are unattended; keep them quiet.
        _audio = options.ScreenshotDir != null ? AudioDirector.Silent() : AudioDirector.ForDesktop(AudioSettings.Load());
        Closed += (_, _) => _audio.Dispose();

        if (options.Demo)
            StartGame(new MatchSettings
            {
                Seed = options.Seed ?? (ulong)Environment.TickCount64,
                AiOpponents = 4,
                HumanIsAi = true,
                HumanName = "Demo Bot",
            });
        else
            ShowMenu();

        if (options.ScreenshotDir is { } dir && !options.Demo)
        {
            // Development aid: capture the menu and quit.
            DispatcherTimer.RunOnce(() =>
            {
                Directory.CreateDirectory(dir);
                ScreenshotDirector.CaptureWindow(this, Path.Combine(dir, "0-menu.png"));
                ScreenshotDirector.Quit();
            }, TimeSpan.FromSeconds(2));
        }
    }

    public void ShowMenu()
    {
        var menu = new MenuView();
        menu.StartRequested += StartGame;
        Host.Content = menu;
        _audio.SetMusic(MusicTrack.Menu);
    }

    public void StartGame(MatchSettings settings)
    {
        _audio.Play(Sound.Click);
        var view = new GameView(new GameSession(new Match(settings)), Program.Options.ScreenshotDir, _audio);
        view.ExitRequested += ShowMenu;
        Host.Content = view;
    }
}
