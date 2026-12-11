using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;

namespace BouncyBastions.Desktop.Views;

/// <summary>
/// Development aid for <c>--demo --screenshot DIR</c>: fast-forwards an AI-only
/// match, saves screenshots of the interesting moments, then quits.
/// </summary>
internal sealed class ScreenshotDirector(GameView view, string dir)
{
    private int _stage;
    private double _stageStart;
    private int _lastReport = -1;

    public void OnFrame(double clock)
    {
        var session = view.Session;
        var match = session.Match;
        if (_stage == 0)
        {
            Directory.CreateDirectory(dir);
            session.Speed = 8;
            Next(clock);
        }

        double inStage = clock - _stageStart;
        if ((int)clock / 5 != _lastReport)
        {
            _lastReport = (int)clock / 5;
            Console.WriteLine($"t={clock:0}s stage {_stage} match {match.Time:0}s fps {view.Fps:0} {(view.IsWorldShown ? "world" : "base")} units {match.Players.Sum(p => p.Base.Units.Count)} sim {view.SimMs:0.0}ms hud {view.HudMs:0.0}ms render {Rendering.BaseMapControl.LastRenderMs:0.0}ms");
        }
        switch (_stage)
        {
            case 1 when match.Time > 30:
                view.ShowBase(session.LocalPlayerId);
                Next(clock);
                break;
            case 2 when inStage > 0.6:
                Capture(view, "1-base-peace.png");
                Next(clock);
                break;
            case 3 when match.Time > 120:
                view.ShowWorld();
                Next(clock);
                break;
            case 4 when inStage > 0.6:
                Capture(view, "2-world.png");
                Next(clock);
                break;
            case 5:
                var busy = match.Players.Where(p => p.Alive).OrderByDescending(p => p.Base.Units.Count).First();
                if (busy.Base.Units.Count >= 10)
                {
                    view.ShowBase(busy.Id);
                    session.Speed = 1;
                    Next(clock);
                }
                break;
            case 6 when inStage > 1.5:
                Capture(view, "3-battle.png");
                session.Speed = 30;
                Next(clock);
                break;
            case 7 when match.Time > 660:
                view.ShowWorld();
                session.Speed = 1;
                Next(clock);
                break;
            case 8 when inStage > 0.6:
                Capture(view, "4-world-late.png");
                session.Speed = 30;
                Next(clock);
                break;
            case 9 when match.IsOver:
                session.Speed = 1;
                Next(clock);
                break;
            case 10 when inStage > 1.5:
                Capture(view, "5-game-over.png");
                Console.WriteLine($"Screenshots done at match time {match.Time:0}s");
                Quit();
                break;
        }

        if (clock > 300)
        {
            Console.WriteLine($"Screenshot run timed out in stage {_stage} at match time {match.Time:0}s");
            Quit();
        }
    }

    private void Next(double clock)
    {
        _stage++;
        _stageStart = clock;
    }

    private void Capture(Control target, string name)
    {
        var root = TopLevel.GetTopLevel(target) ?? (Visual)target;
        var size = new PixelSize((int)root.Bounds.Width, (int)root.Bounds.Height);
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(root);
        bitmap.Save(Path.Combine(dir, name));
    }

    public static void CaptureWindow(Window window, string path)
    {
        var size = new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height);
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path);
    }

    public static void Quit()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }
}
