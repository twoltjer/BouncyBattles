using Avalonia.Controls;
using BouncyBastions.Core;

namespace BouncyBastions.Desktop.Views;

public partial class MenuView : UserControl
{
    private int _rivals = 3;
    private Difficulty _difficulty = Difficulty.Normal;

    public MenuView()
    {
        InitializeComponent();

        BuildToggleRow(RivalButtons, [2, 3, 4, 5], v => v.ToString(), () => _rivals, v => _rivals = v);
        BuildToggleRow(DifficultyButtons, [Difficulty.Easy, Difficulty.Normal, Difficulty.Hard], v => v.ToString(), () => _difficulty, v => _difficulty = v);

        PlayButton.Click += (_, _) => StartRequested?.Invoke(new MatchSettings
        {
            AiOpponents = _rivals,
            Difficulty = _difficulty,
            Seed = (ulong)Environment.TickCount64,
            HumanName = string.IsNullOrWhiteSpace(NameBox.Text) ? "You" : NameBox.Text.Trim(),
        });
    }

    public event Action<MatchSettings>? StartRequested;

    private static void BuildToggleRow<T>(StackPanel panel, T[] values, Func<T, string> label, Func<T> get, Action<T> set)
    {
        var buttons = new List<(Button Button, T Value)>();
        void Refresh()
        {
            foreach (var (b, v) in buttons)
                b.Classes.Set("on", EqualityComparer<T>.Default.Equals(v, get()));
        }

        foreach (var value in values)
        {
            var button = new Button { Content = label(value), FontSize = 16, MinWidth = 70 };
            button.Classes.Add("pill");
            button.Click += (_, _) =>
            {
                set(value);
                Refresh();
            };
            buttons.Add((button, value));
            panel.Children.Add(button);
        }
        Refresh();
    }
}
