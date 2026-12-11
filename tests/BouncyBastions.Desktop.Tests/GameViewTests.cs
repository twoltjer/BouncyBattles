using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BouncyBastions.Core;
using BouncyBastions.Desktop;
using BouncyBastions.Desktop.Views;

[assembly: AvaloniaTestApplication(typeof(BouncyBastions.Desktop.Tests.TestAppBuilder))]
// The renderer caches typefaces and text statically, as the real app runs one platform for its lifetime.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]

namespace BouncyBastions.Desktop.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class GameViewTests
{
    private static (GameSession Session, GameView View, Window Window) Open(MatchSettings settings)
    {
        var session = new GameSession(new Match(settings));
        var view = new GameView(session);
        var window = new Window { Content = view, Width = 1400, Height = 860 };
        window.Show();
        return (session, view, window);
    }

    private static void Run(GameSession session, GameView view, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.05)
            session.Advance(0.05);
        view.UpdateHud();
    }

    [AvaloniaFact]
    public void HumanCanBuildThenSendAnArmy()
    {
        var (session, view, window) = Open(new MatchSettings { Seed = 11, AiOpponents = 2 });

        view.SelectBuild(BuildingType.PeaShooter);
        view.OnHexClicked(new Hex(1, 0), right: false);
        Run(session, view, 0.2);
        Assert.Equal(BuildingType.PeaShooter, session.Me.Base.Buildings[new Hex(1, 0)].Type);
        Assert.NotNull(window.CaptureRenderedFrame());

        // Clicking an existing building selects it instead of building on top.
        view.SelectBuild(BuildingType.PeaShooter);
        view.OnHexClicked(new Hex(1, 0), right: true);
        view.OnHexClicked(new Hex(1, 0), right: false);
        Run(session, view, 0.2);
        Assert.Equal(2, session.Me.Base.Buildings.Count);

        while (session.Match.InPeace)
            session.Advance(0.1);
        session.Me.Gold = 500;

        view.Adjust(UnitType.Bopper, 5);
        view.Adjust(UnitType.Brute, 1);
        view.OnPlayerClicked(1, doubleClick: false);
        view.SendArmy();
        Run(session, view, 0.2);
        var army = Assert.Single(session.Match.Armies, a => a.OwnerId == session.LocalPlayerId);
        Assert.Equal(6, army.Count);
        Assert.Equal(1, army.TargetId);

        view.ShowWorld();
        Assert.NotNull(window.CaptureRenderedFrame());
        view.ShowBase(1);
        Run(session, view, (army.ArriveTick - session.Match.Tick) * Catalog.Dt + 2);
        Assert.NotNull(window.CaptureRenderedFrame());
    }

    [AvaloniaFact]
    public void WholeAiMatchRendersWithoutErrors()
    {
        var (session, view, window) = Open(new MatchSettings { Seed = 21, AiOpponents = 3, HumanIsAi = true });
        session.Speed = 1;
        int frame = 0;
        while (!session.Match.IsOver && session.Match.Time < 40 * 60)
        {
            session.Advance(0.1);
            if (++frame % 150 != 0)
                continue;
            // Alternate views and look at whichever base has the most going on.
            var busiest = session.Match.Players.OrderByDescending(p => p.Base.Units.Count).First();
            if (frame % 300 == 0)
                view.ShowWorld();
            else
                view.ShowBase(busiest.Id);
            view.UpdateHud();
            Assert.NotNull(window.CaptureRenderedFrame());
        }
        Assert.True(session.Match.IsOver);
        Assert.NotNull(window.CaptureRenderedFrame());
    }
}
