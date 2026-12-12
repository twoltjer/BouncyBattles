using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using BouncyBattles.Core;
using BouncyBattles.Desktop.Audio;
using BouncyBattles.Desktop.Rendering;

namespace BouncyBattles.Desktop.Views;

public partial class GameView : UserControl
{
    private static readonly Color Danger = Color.Parse("#FF4D6D");
    private static readonly Color Good = Color.Parse("#3DBE6C");
    private static readonly Color Info = Color.Parse("#4D96FF");
    private static readonly Color GoldColor = Color.Parse("#FFB703");
    private static readonly Color InkColor = Color.Parse("#3D2C4E");

    private readonly GameSession _session;
    private readonly ScreenshotDirector? _screenshots;
    private readonly Dictionary<BuildingType, Button> _buildCards = [];
    private readonly Dictionary<BuildingType, TextBlock> _buildCosts = [];
    private readonly Dictionary<BuildingType, TextBlock> _buildCounts = [];
    private readonly Dictionary<UnitType, TextBlock> _armyCounts = [];
    private readonly Dictionary<UnitType, int> _draft = [];
    private readonly List<(Border Toast, double Born)> _toasts = [];

    private TopLevel? _top;
    private TimeSpan? _lastFrame;
    private double _clock;
    private bool _showWorld;
    private int _viewedId;
    private BuildingType? _placement;
    /// <summary>While on, clicking one of your buildings sells it.</summary>
    private bool _sellMode;
    private Hex? _selectedHex;
    private int? _targetId;
    /// <summary>Side picked for the next attack; null means the side facing us.</summary>
    private int? _side;
    private readonly Button[] _sideButtons = new Button[6];
    private SpriteIcon? _sideCastle;
    private SpriteIcon? _shipIcon;
    private double _shownGold;
    private double _coinBounceStart = double.NegativeInfinity;
    private double _gameOverShownAt = double.NegativeInfinity;
    private bool _hqWarned;
    private bool _shiftHeld;
    private bool _showFps;
    private int _frames;
    private double _fpsWindowStart;
    private readonly AudioDirector _audio;
    private readonly OptionsPanel _options;
    /// <summary>Battle music keeps playing until this clock time, so it doesn't flicker between tracks.</summary>
    private double _battleMusicUntil = double.NegativeInfinity;

    internal double Fps { get; private set; }
    internal double SimMs { get; private set; }
    internal double HudMs { get; private set; }

    /// <summary>For the XAML previewer.</summary>
    public GameView()
        : this(new GameSession(new Match(new MatchSettings())))
    {
    }

    public GameView(GameSession session, string? screenshotDir = null, AudioDirector? audio = null)
    {
        _session = session;
        _audio = audio ?? AudioDirector.Silent();
        InitializeComponent();

        _options = new OptionsPanel(_audio);
        _options.ResumeRequested += CloseOptions;
        _options.QuitRequested += () =>
        {
            _options.Save();
            ExitRequested?.Invoke();
        };
        OptionsOverlay.Child = _options;

        WorldMap.Session = session;
        BaseMap.Session = session;
        _viewedId = session.LocalPlayerId;
        _shownGold = session.Me.Gold;

        BuildCards();
        BuildArmyRows();
        BuildSidePicker();
        _shipIcon = new SpriteIcon { Ship = 0, Owner = Gfx.C(session.Me.Color) };
        ShipIconHost.Child = _shipIcon;
        WireButtons();

        WorldMap.PlayerClicked += OnPlayerClicked;
        BaseMap.HexClicked += OnHexClicked;

        if (screenshotDir != null)
            _screenshots = new ScreenshotDirector(this, screenshotDir);

        ShowBase(session.LocalPlayerId);
        Toast("Peace time! Build mines and towers before the attacks begin.", Info);
    }

    public event Action? ExitRequested;

    internal GameSession Session => _session;
    internal bool IsWorldShown => _showWorld;

    // ------------------------------------------------------------- lifecycle

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top != null)
        {
            _top.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            _top.AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
            _top.RequestAnimationFrame(OnFrame);
        }
        Focus();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _top?.RemoveHandler(KeyDownEvent, OnKeyDown);
        _top?.RemoveHandler(KeyUpEvent, OnKeyUp);
        _top = null;
    }

    private void OnFrame(TimeSpan time)
    {
        if (_top is null)
            return;

        double dt = _lastFrame is { } last ? (time - last).TotalSeconds : 0;
        _lastFrame = time;
        _clock += dt;

        _frames++;
        if (_clock - _fpsWindowStart >= 1)
        {
            Fps = _frames / (_clock - _fpsWindowStart);
            _frames = 0;
            _fpsWindowStart = _clock;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var e in _session.Advance(dt))
            HandleEvent(e);
        SimMs = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        UpdateHud();
        UpdateMusic();
        AnimateToasts();
        HudMs = sw.Elapsed.TotalMilliseconds;
        if (_showWorld)
            WorldMap.InvalidateVisual();
        else
            BaseMap.InvalidateVisual();

        _screenshots?.OnFrame(_clock);
        _top?.RequestAnimationFrame(OnFrame);
    }

    // ----------------------------------------------------------------- views

    internal void ShowWorld()
    {
        _showWorld = true;
        _placement = null;
        _sellMode = false;
        WorldMap.IsVisible = true;
        BaseMap.IsVisible = false;
    }

    internal void ShowBase(int playerId)
    {
        _showWorld = false;
        if (playerId != _viewedId)
            _selectedHex = null;
        _viewedId = playerId;
        if (playerId != _session.LocalPlayerId)
        {
            _placement = null;
            _sellMode = false;
        }
        BaseMap.ViewedPlayerId = playerId;
        WorldMap.IsVisible = false;
        BaseMap.IsVisible = true;
    }

    // ----------------------------------------------------------------- input

    private void OnKeyUp(object? sender, KeyEventArgs e) => _shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        _shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift;
        if (e.Source is TextBox)
            return;

        // While Options is open, only Esc (to close it) does anything.
        if (OptionsOverlay.IsVisible)
        {
            if (e.Key == Key.Escape)
            {
                CloseOptions();
                e.Handled = true;
            }
            return;
        }

        int digit = e.Key - Key.D1;
        if (digit is >= 0 and < 6)
        {
            SelectBuild(Catalog.Buildable[digit]);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                // Cancel whatever is in progress first; with nothing to cancel, open Options.
                if (_placement != null || _sellMode || _selectedHex != null)
                {
                    _placement = null;
                    _sellMode = false;
                    _selectedHex = null;
                }
                else
                {
                    OpenOptions();
                }
                e.Handled = true;
                break;
            case Key.S:
                ToggleSellMode();
                e.Handled = true;
                break;
            case Key.Tab:
                if (_showWorld)
                    ShowBase(_session.LocalPlayerId);
                else
                    ShowWorld();
                e.Handled = true;
                break;
            case Key.F3:
                _showFps = !_showFps;
                e.Handled = true;
                break;
            case Key.U:
                UpgradeSelected();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Toggles placing <paramref name="type"/>; refuses when a limit means no more can be built.</summary>
    internal void SelectBuild(BuildingType type)
    {
        if (_placement != type && _session.Me.BuildLimitReason(type) is { } limit)
        {
            Refuse(limit);
            return;
        }
        _placement = _placement == type ? null : type;
        _sellMode = false;
        _selectedHex = null;
        _audio.Play(Sound.Click);
        if (_placement != null && (_showWorld || _viewedId != _session.LocalPlayerId))
            ShowBase(_session.LocalPlayerId);
    }

    /// <summary>Turns sell mode on or off. Turning it on cancels placing and shows your base.</summary>
    internal void ToggleSellMode()
    {
        _sellMode = !_sellMode;
        _audio.Play(Sound.Click);
        if (!_sellMode)
            return;
        _placement = null;
        _selectedHex = null;
        if (_showWorld || _viewedId != _session.LocalPlayerId)
            ShowBase(_session.LocalPlayerId);
    }

    internal void OnHexClicked(Hex hex, bool right)
    {
        if (right)
        {
            _placement = null;
            _sellMode = false;
            _selectedHex = null;
            return;
        }

        bool mine = _viewedId == _session.LocalPlayerId;
        if (mine && _sellMode)
        {
            if (_session.Me.Base.Buildings.ContainsKey(hex))
            {
                var reason = _session.Issue(new SellBuildingCommand(_session.LocalPlayerId, hex));
                if (reason != null)
                    Refuse(reason);
            }
            return;
        }

        if (mine && _placement is BuildingType type)
        {
            var reason = _session.Issue(new PlaceBuildingCommand(_session.LocalPlayerId, type, hex));
            if (reason != null)
                Refuse(reason);
            else if (_session.Me.Gold - _session.Me.CostOf(type) < Catalog.BuildCost(type, _session.Me.CountOf(type) + 1))
                _placement = null; // Can't afford another; drop out of build mode.
            return;
        }

        var bs = _session.Match.GetPlayer(_viewedId).Base;
        _selectedHex = bs.Buildings.ContainsKey(hex) ? hex : null;
    }

    internal void OnPlayerClicked(int id, bool doubleClick)
    {
        if (doubleClick)
        {
            ShowBase(id);
            return;
        }
        if (id == _session.LocalPlayerId)
            return;
        if (!_session.Match.GetPlayer(id).Alive)
            return;
        SetTarget(_targetId == id ? null : id);
    }

    private void SetTarget(int? id)
    {
        if (id != _targetId)
            _side = null;
        _targetId = id;
    }

    /// <summary>The side the next army enters the target from: the picked one, else the one facing us.</summary>
    private int? EffectiveSide => _targetId is int t ? _side ?? _session.Match.DirectSide(_session.LocalPlayerId, t) : null;

    internal void PickSide(int side) => _side = side;

    private void WireButtons()
    {
        WorldTab.Click += (_, _) => ShowWorld();
        BaseTab.Click += (_, _) => ShowBase(_session.LocalPlayerId);
        MenuButton.Click += (_, _) => OpenOptions();
        BackToMenuButton.Click += (_, _) => ExitRequested?.Invoke();
        KeepWatchingButton.Click += (_, _) => GameOverOverlay.IsVisible = false;
        AttackViewedButton.Click += (_, _) =>
        {
            SetTarget(_viewedId);
            Toast($"Targeting {_session.Match.GetPlayer(_viewedId).Name}", Info);
        };
        ClearArmyButton.Click += (_, _) => _draft.Clear();
        SendButton.Click += (_, _) => SendArmy();
        ShipUpgradeButton.Click += (_, _) => UpgradeShips();
        UpgradeButton.Click += (_, _) => UpgradeSelected();
        SellButton.Click += (_, _) =>
        {
            if (_selectedHex is Hex h)
            {
                var reason = _session.Issue(new SellBuildingCommand(_session.LocalPlayerId, h));
                if (reason != null)
                    Refuse(reason);
                _selectedHex = null;
            }
        };
    }

    internal void UpgradeSelected()
    {
        if (_selectedHex is not Hex h || _viewedId != _session.LocalPlayerId || _showWorld)
            return;
        var reason = _session.Issue(new UpgradeBuildingCommand(_session.LocalPlayerId, h));
        if (reason != null)
            Refuse(reason);
    }

    /// <summary>Shows Options over the game. The match keeps running: a multiplayer game can't pause.</summary>
    internal void OpenOptions()
    {
        _placement = null;
        _sellMode = false;
        OptionsOverlay.IsVisible = true;
        _audio.Play(Sound.Click);
    }

    internal void CloseOptions()
    {
        OptionsOverlay.IsVisible = false;
        _options.Save();
        _audio.Play(Sound.Click);
    }

    /// <summary>Tells the player why something they tried didn't happen.</summary>
    private void Refuse(string reason)
    {
        Toast(reason, Danger);
        _audio.Play(Sound.Error);
    }

    /// <summary>Calm music while building; battle music while the base is under attack or about to be.</summary>
    private void UpdateMusic()
    {
        var match = _session.Match;
        var me = _session.Me;
        bool threatened = me.Alive && (me.Base.Units.Count > 0
            || match.Armies.Any(a => a.TargetId == me.Id && a.ArriveTick - match.Tick < 8 * Catalog.TickRate));
        if (threatened)
            _battleMusicUntil = _clock + 6;
        _audio.SetMusic(match.IsOver ? MusicTrack.None : _clock < _battleMusicUntil ? MusicTrack.Battle : MusicTrack.Calm);
    }

    internal void UpgradeShips()
    {
        var reason = _session.Issue(new UpgradeShipsCommand(_session.LocalPlayerId));
        if (reason != null)
            Refuse(reason);
    }

    internal void SendArmy()
    {
        if (_targetId is not int target)
        {
            Refuse("Pick a target on the World map first");
            ShowWorld();
            return;
        }
        var reason = _session.Issue(new SendArmyCommand(_session.LocalPlayerId, target, new Dictionary<UnitType, int>(_draft), EffectiveSide));
        if (reason != null)
        {
            Refuse(reason);
            return;
        }
        _draft.Clear();
    }

    // ------------------------------------------------------------ side panel

    private void BuildCards()
    {
        for (int i = 0; i < Catalog.Buildable.Count; i++)
        {
            var type = Catalog.Buildable[i];
            var def = Catalog.Buildings[type];
            var cost = new TextBlock { Text = $"${def.Cost}", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(GoldColor) };
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var icon = new SpriteIcon { Building = type, Width = 44, Height = 44, Owner = Rendering.Gfx.C(_session.Me.Color) };
            var text = new StackPanel { Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = def.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            var costRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            costRow.Children.Add(cost);
            costRow.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#B0A3BD")), VerticalAlignment = VerticalAlignment.Center });
            text.Children.Add(costRow);
            var count = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold };
            text.Children.Add(count);
            Grid.SetColumn(text, 1);
            content.Children.Add(icon);
            content.Children.Add(text);

            var button = new Button { Content = content, Margin = new Thickness(3) };
            button.Classes.Add("card");
            ToolTip.SetTip(button, BuildingTooltip(type));
            ToolTip.SetShowDelay(button, 250);
            ToolTip.SetShowOnDisabled(button, true);
            button.Click += (_, _) => SelectBuild(type);
            _buildCards[type] = button;
            _buildCosts[type] = cost;
            _buildCounts[type] = count;
            BuildGrid.Children.Add(button);
        }
    }

    private void BuildArmyRows()
    {
        foreach (var type in Catalog.Trainable)
        {
            var def = Catalog.Units[type];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Background = Brushes.Transparent };
            row.Children.Add(new SpriteIcon { Unit = type, Width = 38, Height = 38, Owner = Rendering.Gfx.C(_session.Me.Color) });

            var label = new StackPanel { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock { Text = def.Name, FontSize = 14, FontWeight = FontWeight.SemiBold });
            label.Children.Add(new TextBlock { Text = $"${def.Cost} · speed {def.Speed:0.#}", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#7A6A8A")) });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            var minus = new Button { Content = "–", FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            minus.Classes.Add("pill");
            minus.Click += (_, e) => Adjust(type, -StepFor(e));
            Grid.SetColumn(minus, 2);
            row.Children.Add(minus);

            var count = new TextBlock { Text = "0", FontSize = 16, FontWeight = FontWeight.Bold, MinWidth = 30, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(count, 3);
            row.Children.Add(count);
            _armyCounts[type] = count;

            var plus = new Button { Content = "+", FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            plus.Classes.Add("pill");
            plus.Click += (_, e) => Adjust(type, StepFor(e));
            Grid.SetColumn(plus, 4);
            row.Children.Add(plus);

            ToolTip.SetTip(row, UnitTooltip(type));
            ToolTip.SetShowDelay(row, 250);
            ArmyRows.Children.Add(row);
        }
    }

    /// <summary>Six buttons around the target's castle, one per side of its base, each showing the travel time.</summary>
    private void BuildSidePicker()
    {
        const double buttonW = 50, buttonH = 28;
        double cx = SideCanvas.Width / 2, cy = SideCanvas.Height / 2;
        for (int i = 0; i < 6; i++)
        {
            int side = i;
            var d = Match.SideDirection(side);
            var button = new Button
            {
                Width = buttonW,
                Height = buttonH,
                FontSize = 12,
                Padding = new Thickness(2),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            button.Classes.Add("pill");
            button.Click += (_, _) => PickSide(side);
            Canvas.SetLeft(button, cx + d.X * (cx - buttonW / 2) - buttonW / 2);
            Canvas.SetTop(button, cy + d.Y * (cy - buttonH / 2) / 0.866 - buttonH / 2);
            _sideButtons[i] = button;
            SideCanvas.Children.Add(button);
        }
    }

    /// <summary>The target's castle in the middle of the side picker, in the target's color.</summary>
    private void SetSideCastle(Color color)
    {
        if (_sideCastle?.Owner == color)
            return;
        if (_sideCastle != null)
            SideCanvas.Children.Remove(_sideCastle);
        _sideCastle = new SpriteIcon { Building = BuildingType.Hq, Width = 40, Height = 40, Owner = color, IsHitTestVisible = false };
        Canvas.SetLeft(_sideCastle, SideCanvas.Width / 2 - 20);
        Canvas.SetTop(_sideCastle, SideCanvas.Height / 2 - 22);
        SideCanvas.Children.Add(_sideCastle);
    }

    /// <summary>Shift-click adds or removes five at a time.</summary>
    private int StepFor(RoutedEventArgs e) => _shiftHeld ? 5 : 1;

    internal void Adjust(UnitType type, int delta)
    {
        int n = Math.Max(0, _draft.GetValueOrDefault(type) + delta);
        if (n == 0)
            _draft.Remove(type);
        else
            _draft[type] = n;
    }

    private static Control BuildingTooltip(BuildingType type)
    {
        var def = Catalog.Buildings[type];
        string stats = type switch
        {
            BuildingType.GoldMine => $"+{def.Income} gold/s · {def.MaxHp:0} HP · max {def.MaxCount}",
            BuildingType.Wall => $"{def.MaxHp:0} HP · max {def.MaxCount}",
            BuildingType.GooTower => $"Range {def.Range} · slows {def.SlowFactor:P0} · ground only · {def.MaxHp:0} HP",
            _ => $"Range {def.Range} · {def.Damage:0} dmg / {def.Cooldown}s · {(def.HitsAir ? "air + ground" : "ground only")} · {def.MaxHp:0} HP",
        };
        var good = Catalog.GoodAgainst(type).Select(c => $"{Catalog.Units[c.Unit].Name}: {c.Reason}").ToList();
        var weak = Catalog.CountersOf(type).Select(c => $"{Catalog.Units[c.Unit].Name}: {c.Reason}").ToList();
        return Tooltip(def.Name, def.Blurb, stats, good, weak);
    }

    private static Control UnitTooltip(UnitType type)
    {
        var def = Catalog.Units[type];
        string stats = $"{def.MaxHp:0} HP · armor {def.Armor:0} · speed {def.Speed} · {(def.Flying ? "flies" : "walks")}";
        var good = Catalog.GoodAgainst(type).Select(c => $"{Catalog.Buildings[c.Building].Name}: {c.Reason}").ToList();
        var weak = Catalog.CountersOf(type).Select(c => $"{Catalog.Buildings[c.Building].Name}: {c.Reason}").ToList();
        return Tooltip(def.Name, def.Blurb, stats, good, weak);
    }

    private static Control Tooltip(string name, string blurb, string stats, List<string> good, List<string> weak)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = name, FontSize = 17, FontWeight = FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = blurb, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = stats, FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
        if (good.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = "Strong vs", FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#7BE39A")), Margin = new Thickness(0, 4, 0, 0) });
            foreach (var g in good)
                panel.Children.Add(new TextBlock { Text = "• " + g, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        }
        if (weak.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = "Weak vs", FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#FF8FA3")), Margin = new Thickness(0, 4, 0, 0) });
            foreach (var w in weak)
                panel.Children.Add(new TextBlock { Text = "• " + w, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        }
        return panel;
    }

    // ------------------------------------------------------------------ HUD

    internal void UpdateHud()
    {
        var match = _session.Match;
        var me = _session.Me;

        // Gold counts up smoothly and the coin hops on big gains.
        if (me.Gold - _shownGold > 8)
        {
            _coinBounceStart = _clock;
            _audio.Play(Sound.Loot);
        }
        _shownGold += (me.Gold - _shownGold) * Math.Min(1, 0.25);
        if (Math.Abs(me.Gold - _shownGold) < 1)
            _shownGold = me.Gold;
        SetText(GoldText, ((int)_shownGold).ToString());
        double bounce = Gfx.Wobble(_clock - _coinBounceStart, 20, 6) * 0.35;
        CoinIcon.RenderTransform = new ScaleTransform(1 + bounce, 1 - bounce * 0.6);

        SetText(IncomeText, $"+{me.Income * match.IncomeMultiplier:0.0}/s");
        SetText(TowersText, $"Towers {me.TowerCount}/{Catalog.MaxTowers}");
        SetText(ClockText, $"{(int)match.Time / 60}:{(int)match.Time % 60:00}" + (_showFps ? $"  ({Fps:0} fps)" : ""));

        if (match.InPeace)
        {
            StatusPill.IsVisible = true;
            StatusPill.Background = new SolidColorBrush(Info);
            SetText(StatusText, $"Peace {match.PeaceSecondsLeft:0}s");
        }
        else if (match.IncomeMultiplier > 1)
        {
            StatusPill.IsVisible = true;
            StatusPill.Background = new SolidColorBrush(GoldColor);
            SetText(StatusText, $"Gold Rush x{match.IncomeMultiplier:0.#}");
        }
        else
        {
            StatusPill.IsVisible = false;
        }

        WorldTab.Classes.Set("on", _showWorld);
        BaseTab.Classes.Set("on", !_showWorld && _viewedId == _session.LocalPlayerId);

        foreach (var (type, card) in _buildCards)
        {
            // A type that hit its limit can't be built any more: the card greys out and says so.
            bool full = me.BuildLimitReason(type) != null;
            if (full && _placement == type)
                _placement = null;
            card.IsEnabled = !full;
            card.Classes.Set("selected", _placement == type);

            int cost = me.CostOf(type);
            SetText(_buildCosts[type], full ? "Full" : $"${cost}");
            _buildCosts[type].Foreground = new SolidColorBrush(full ? InkColor : me.Gold >= cost ? GoldColor : Danger);

            var def = Catalog.Buildings[type];
            SetText(_buildCounts[type], def.IsDefense
                ? $"{me.TowerCount}/{Catalog.MaxTowers} towers"
                : $"{me.CountOf(type)}/{def.MaxCount} built");
            _buildCounts[type].Foreground = new SolidColorBrush(full ? Danger : Color.Parse("#7A6A8A"));
        }

        BaseMap.PlacementType = _placement;
        BaseMap.SellMode = _sellMode;
        BaseMap.SelectedHex = _selectedHex;
        WorldMap.SelectedTargetId = _targetId;
        WorldMap.SelectedSide = EffectiveSide;
        WorldMap.Draft = _draft;
        BaseMap.PlannedSide = !_showWorld && _targetId == _viewedId ? EffectiveSide : null;

        UpdateViewingBanner();
        UpdateSelection();
        UpdateArmyPanel();
        UpdateShipPanel();
        UpdateHint();
    }

    private void UpdateShipPanel()
    {
        var me = _session.Me;
        _shipIcon!.Ship = me.ShipLevel;
        SetText(ShipText, $"{me.Ships.Name} · {me.Ships.CrossingSeconds:0}s crossing");
        bool maxed = me.ShipLevel >= Catalog.Ships.Count - 1;
        ShipUpgradeButton.IsVisible = !maxed;
        if (maxed)
        {
            SetText(ShipSubText, "The fastest ships on the sea!");
            return;
        }
        var next = Catalog.Ships[me.ShipLevel + 1];
        SetText(ShipSubText, "Faster ships give your targets less time to get ready.");
        string label = $"Get {next.Name} (-{me.Ships.CrossingSeconds - next.CrossingSeconds:0}s) ${next.Cost}";
        if (ShipUpgradeButton.Content as string != label)
            ShipUpgradeButton.Content = label;
        ShipUpgradeButton.Foreground = new SolidColorBrush(me.Gold >= next.Cost ? InkColor : Danger);
    }

    private void UpdateViewingBanner()
    {
        var match = _session.Match;
        if (_showWorld)
        {
            ViewingBanner.IsVisible = false;
            return;
        }
        var viewed = match.GetPlayer(_viewedId);
        ViewingBanner.IsVisible = true;
        ViewingDot.Fill = new SolidColorBrush(Gfx.C(viewed.Color));
        bool mine = _viewedId == _session.LocalPlayerId;
        SetText(ViewingText, mine ? "Your base" : $"{viewed.Name}'s base");
        AttackViewedButton.IsVisible = !mine && viewed.Alive && _targetId != _viewedId && _session.Me.Alive;
    }

    private void UpdateSelection()
    {
        var bs = _session.Match.GetPlayer(_viewedId).Base;
        if (_showWorld || _selectedHex is not Hex hex || !bs.Buildings.TryGetValue(hex, out var b))
        {
            SelectionCard.IsVisible = false;
            if (_selectedHex is Hex gone && !bs.Buildings.ContainsKey(gone))
                _selectedHex = null;
            return;
        }

        SelectionCard.IsVisible = true;
        SetText(SelectionTitle, b.Def.Name);
        string healing = b.IsHealing(_session.Match.Tick) ? " Healing." : "";
        string level = Catalog.CanUpgrade(b.Type) ? $"Level {b.Level} of {Catalog.MaxLevel}. " : "";
        SetText(SelectionText, $"{level}{b.Hp:0}/{b.Def.MaxHp:0} HP.{healing} {b.Def.Blurb}");
        bool canSell = _viewedId == _session.LocalPlayerId && b.Type != BuildingType.Hq;
        SellButton.IsVisible = canSell;
        if (canSell)
            SellButton.Content = $"Sell +${b.SellValue}";

        bool canUpgrade = canSell && Catalog.CanUpgrade(b.Type) && b.Level < Catalog.MaxLevel;
        UpgradeButton.IsVisible = canUpgrade;
        if (canUpgrade)
        {
            int cost = Catalog.UpgradeCost(b.Type, b.Level);
            UpgradeButton.Content = $"Upgrade ${cost}";
            UpgradeButton.Foreground = new SolidColorBrush(_session.Me.Gold >= cost ? InkColor : Danger);
            ToolTip.SetTip(UpgradeButton, $"Level {b.Level + 1}: {Catalog.UpgradeBlurb(b.Type)} (U)");
        }
    }

    private void UpdateArmyPanel()
    {
        var match = _session.Match;
        foreach (var (type, text) in _armyCounts)
            SetText(text, _draft.GetValueOrDefault(type).ToString());

        int count = _draft.Values.Sum();
        int cost = Match.ArmyCost(_draft);
        SetText(ArmyTotalText, count == 0 ? "No units yet" : $"{count} units · ${cost}");
        ArmyTotalText.Foreground = new SolidColorBrush(cost > _session.Me.Gold ? Danger : InkColor);

        if (_targetId is int t && !match.GetPlayer(t).Alive)
            SetTarget(null);

        string? reason = null;
        if (_targetId is int target && EffectiveSide is int side)
        {
            reason = match.Validate(new SendArmyCommand(_session.LocalPlayerId, target, _draft, side));
            var units = count > 0 ? _draft : new Dictionary<UnitType, int> { [UnitType.Bopper] = 1 };
            double secs = match.TravelSeconds(_session.LocalPlayerId, target, units, side);
            string line = $"Target: {match.GetPlayer(target).Name} · arrives in {secs:0}s";
            SetText(TargetText, reason == null ? line : $"{line}\n{reason}");

            SidePicker.IsVisible = true;
            int direct = match.DirectSide(_session.LocalPlayerId, target);
            SetSideCastle(Gfx.C(match.GetPlayer(target).Color));
            for (int i = 0; i < 6; i++)
            {
                var button = _sideButtons[i];
                string text = $"{match.TravelSeconds(_session.LocalPlayerId, target, units, i):0}s";
                if (button.Content as string != text)
                    button.Content = text;
                button.Classes.Set("on", i == side);
                button.FontWeight = i == direct ? FontWeight.Bold : FontWeight.Normal;
            }
        }
        else
        {
            SetText(TargetText, "Pick a target island on the World map.");
            SidePicker.IsVisible = false;
        }
        SendButton.IsEnabled = _targetId != null && reason == null;
    }

    private void UpdateHint()
    {
        string hint;
        if (_sellMode)
            hint = $"Sell mode: click a building to sell it. S or Esc to stop.";
        else if (!_showWorld && _placement is BuildingType p && _viewedId == _session.LocalPlayerId)
            hint = $"Click a hex to place a {Catalog.Buildings[p].Name} (${_session.Me.CostOf(p)}). Right-click or Esc to cancel.";
        else if (_showWorld)
            hint = "Click an island to target it. Double-click to peek at their base.";
        else if (_viewedId == _session.LocalPlayerId)
            hint = "Pick a building on the right, then click a hex. Click a building to select it.";
        else
            hint = $"Watching {_session.Match.GetPlayer(_viewedId).Name}'s base.";
        SetText(HintText, hint);
    }

    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text)
            block.Text = text;
    }

    // --------------------------------------------------------------- events

    private void HandleEvent(GameEvent e)
    {
        var match = _session.Match;
        int me = _session.LocalPlayerId;
        string Name(int id) => match.GetPlayer(id).Name;

        _audio.Handle(e, match, me, _showWorld ? null : _viewedId);

        switch (e)
        {
            case CommandRejectedEvent r when r.Command.PlayerId == me:
                Toast(r.Reason, Danger);
                break;

            case ArmyLaunchedEvent a when a.Army.TargetId == me:
                Toast($"{Name(a.Army.OwnerId)} sent {a.Army.Count} units at you! {(a.Army.ArriveTick - match.Tick) * Catalog.Dt:0}s away", Danger,
                    () => ShowBase(me));
                break;

            case ArmyLaunchedEvent a when a.Army.OwnerId == me:
                Toast($"Army away! {a.Army.Count} units sailing to {Name(a.Army.TargetId)}", Good);
                break;

            case ArmyArrivedEvent a when a.Army.TargetId == me:
                Toast($"{Name(a.Army.OwnerId)}'s army is at your gates! Click to defend.", Danger, () => ShowBase(me));
                break;

            case ArmyArrivedEvent a when a.Army.OwnerId == me:
            {
                int target = a.Army.TargetId;
                Toast($"Your army reached {Name(target)}. Click to watch!", Info, () => ShowBase(target));
                break;
            }

            case ArmyReturnedEvent a when a.Army.OwnerId == me:
                Toast($"Nobody home! Your army came back with ${a.Refund}", GoldColor);
                break;

            case BuildingDestroyedEvent d when d.AttackerId == me && d.Type == BuildingType.Hq:
                Toast($"You flattened {Name(d.BaseId)}'s castle! +${d.Loot}", GoldColor);
                break;

            case BuildingDamagedEvent d when d.BaseId == me && !_hqWarned:
                if (match.Human.Hq is { } hq && hq.Id == d.BuildingId && hq.Hp < hq.Def.MaxHp * 0.5)
                {
                    _hqWarned = true;
                    Toast("Your castle is below half health!", Danger, () => ShowBase(me));
                }
                break;

            case ShipsUpgradedEvent u:
            {
                var ships = Catalog.Ships[u.Level];
                if (u.PlayerId == me)
                    Toast($"{ships.Name} ready! Your armies now cross in {ships.CrossingSeconds:0}s", Good);
                else
                    Toast($"{Name(u.PlayerId)} got {ships.Name}. Their attacks will land sooner!", Info);
                break;
            }

            case GoldRushEvent g:
                Toast($"GOLD RUSH! Income is now x{g.Multiplier:0.#}", GoldColor);
                break;

            case PlayerEliminatedEvent p:
                if (p.PlayerId == me)
                    ShowGameOver("Knocked out!", $"{Name(p.ByPlayerId)} flattened your castle. You can keep watching the others.");
                else
                    Toast($"{Name(p.PlayerId)} was knocked out by {Name(p.ByPlayerId)}!", Info);
                break;

            case GameOverEvent over:
                if (over.WinnerId == me)
                    ShowGameOver("You win!", "Last castle standing. Bounce on, champion!");
                else
                    ShowGameOver("Game over", over.WinnerId is int w ? $"{Name(w)} is the last castle standing." : "Nobody's left!");
                break;
        }
    }

    private void ShowGameOver(string title, string text)
    {
        GameOverTitle.Text = title;
        GameOverText.Text = text;
        GameOverOverlay.IsVisible = true;
        KeepWatchingButton.IsVisible = !_session.Match.IsOver;
        _gameOverShownAt = _clock;
    }

    /// <summary>Pops a message; with <paramref name="onClick"/> the toast is clickable.</summary>
    internal void Toast(string text, Color color, Action? onClick = null)
    {
        var border = new Border
        {
            Background = new SolidColorBrush(color),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 8),
            MaxWidth = 440,
            HorizontalAlignment = HorizontalAlignment.Right,
            BoxShadow = BoxShadows.Parse("0 3 0 0 #33000000"),
            RenderTransformOrigin = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
        };
        if (onClick != null)
        {
            border.Cursor = new Cursor(StandardCursorType.Hand);
            border.PointerPressed += (_, e) =>
            {
                onClick();
                e.Handled = true;
            };
        }
        else
        {
            border.IsHitTestVisible = false;
        }
        ToastPanel.Children.Add(border);
        _toasts.Add((border, _clock));
        while (_toasts.Count > 6)
        {
            ToastPanel.Children.Remove(_toasts[0].Toast);
            _toasts.RemoveAt(0);
        }
    }

    private void AnimateToasts()
    {
        const double life = 5;
        for (int i = _toasts.Count - 1; i >= 0; i--)
        {
            var (toast, born) = _toasts[i];
            double age = _clock - born;
            if (age > life)
            {
                ToastPanel.Children.Remove(toast);
                _toasts.RemoveAt(i);
                continue;
            }
            double scale = Gfx.EaseOutElastic(Math.Min(1, age / 0.6));
            toast.RenderTransform = new ScaleTransform(Math.Max(0.01, scale), Math.Max(0.01, scale));
            toast.Opacity = age > life - 0.6 ? (life - age) / 0.6 : 1;
        }

        if (GameOverOverlay.IsVisible)
        {
            double t = _clock - _gameOverShownAt;
            double scale = Math.Max(0.01, Gfx.EaseOutElastic(Math.Min(1, t / 0.9)));
            GameOverCard.RenderTransform = new ScaleTransform(scale, scale);
        }
    }
}
