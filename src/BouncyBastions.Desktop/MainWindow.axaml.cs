using Avalonia.Controls;
using Avalonia.Threading;
using BouncyBastions.Core;
using BouncyBastions.Desktop.Views;

namespace BouncyBastions.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var options = Program.Options;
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
    }

    public void StartGame(MatchSettings settings)
    {
        var view = new GameView(new GameSession(new Match(settings)), Program.Options.ScreenshotDir);
        view.ExitRequested += ShowMenu;
        Host.Content = view;
    }
}
