using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameLibrary.Domain;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Charts;
using GameLibrary.Desktop.Features.Home;
using GameLibrary.Desktop.Features.Backlog;
using GameLibrary.Desktop.Features.Connections;
using GameLibrary.Desktop.Features.Identity;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Features.Settings;
using GameLibrary.Desktop.Features.Tags;
using GameLibrary.Desktop.Features.Tonight;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;

namespace GameLibrary.Desktop.Shell;

/// <summary>
/// The window: a quiet sidebar, the current page, and above them the layers every page shares
/// (background activity, notifications, dialogs). While the library opens, a calm splash stands in.
/// </summary>
internal sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly CelebrationLayer _celebration;
    private readonly DecisionLayer _decisions = new();
    private readonly PointerInk _ink = new();
    private readonly Announcer _announcer = new();

    public MainWindow(ShellViewModel shell)
    {
        _shell = shell;
        DataContext = shell;
        using var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://GameLibrary/Design/Library.png"));
        Icon = new WindowIcon(icon);
        Title = shell.IsSandbox ? "Game Library (sandbox)" : "Game Library";
        WindowFit.Apply(this);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        DataTemplates.Add(new FuncDataTemplate<TonightViewModel>((_, _) => new TonightPage()));
        DataTemplates.Add(new FuncDataTemplate<LibraryViewModel>((_, _) => new LibraryPage()));
        DataTemplates.Add(new FuncDataTemplate<BacklogViewModel>((_, _) => new BacklogPage()));
        DataTemplates.Add(new FuncDataTemplate<HomeViewModel>((_, _) => new HomePage()));
        DataTemplates.Add(new FuncDataTemplate<ChartsViewModel>((_, _) => new ChartsPage()));
        DataTemplates.Add(new FuncDataTemplate<DuplicatesViewModel>((_, _) => new DuplicatesPage()));
        DataTemplates.Add(new FuncDataTemplate<ConnectionsViewModel>((_, _) => new ConnectionsPage()));
        DataTemplates.Add(new FuncDataTemplate<TagsViewModel>((_, _) => new TagsPage()));
        DataTemplates.Add(new FuncDataTemplate<SettingsViewModel>((_, _) => new SettingsPage()));

        var pages = new TransitioningContentControl().Named("Page").Bound(ContentControl.ContentProperty, Bindings.Of((ShellViewModel vm) => vm.CurrentPage));
        var last = 0;
        int Direction()
        {
            var now = shell.Navigation.ToList().FindIndex(item => item.IsSelected);
            var direction = now < last ? -1 : 1;
            last = now;
            return direction;
        }
        void Transition() => pages.PageTransition = Motion.IsEnabled ? new PageArrival(Direction) : null;
        Transition();
        Motion.Changed += Transition;

        var content = new DockPanel
        {
            Children =
            {
                new ActivityBar(shell.Notifications).Dock(Avalonia.Controls.Dock.Top).Bound(DataContextProperty, Bindings.Of((ShellViewModel vm) => vm.Activity)),
                pages,
            },
        };

        var main = Ui.Columns("236,*", Sidebar(shell), content).VisibleWhen((ShellViewModel vm) => vm.IsReady);

        var dialogs = new DialogLayer().Bound(DataContextProperty, Bindings.Of((ShellViewModel vm) => vm.Dialogs));

        _celebration = new CelebrationLayer().Named("Celebration");
        var ink = _ink.Named("Ink");
        Content = new Panel { Children = { Splash(), main, new FlightLayer().Named("Flights"), _decisions, _celebration, dialogs, ink, new SparkLayer().Named("Sparks"), _announcer } };

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = shell.UndoCommand });
        for (var index = 0; index < shell.Navigation.Count; index++)
            KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D0 + (shell.Navigation[index].Shortcut[^1] - '0'), KeyModifiers.Control), Command = shell.NavigateCommand, CommandParameter = shell.Navigation[index].Page });

        shell.Notifications.Shown += Announce;
        CoverView.AccentDiscovered += RememberAccent;
        Closed += (_, _) =>
        {
            shell.Notifications.Shown -= Announce;
            CoverView.AccentDiscovered -= RememberAccent;
            Motion.Changed -= Transition;
        };
        AddHandler(PointerMovedEvent, (_, e) => ink.Move(e.GetPosition(this), e.Source as Visual), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            var at = e.GetPosition(this);
            var right = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
            ink.Press(at, right, e.Source as Visual);
            if (!right) _celebration.Spin(at);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // Background work waits until the window is up and idle, so opening never feels slower for it.
        void Start()
        {
            if (!_shell.IsReady)
                return;
            _shell.Workspace!.Finished += Celebrate;
            _shell.Workspace.Reached += Reach;
            _shell.Workspace.Marked += Mark;
            _shell.Workspace.Changing += _decisions.Compare;
            _shell.Workspace.Merging += Anticipate;
            _shell.Workspace.MergeFailed += _decisions.Forget;
            _shell.Workspace.Undone += Rewind;
            _shell.Workspace.NothingToUndo += NothingToUndo;
            Closed += (_, _) =>
            {
                _shell.Workspace.Changing -= _decisions.Compare;
                _shell.Workspace.Merging -= Anticipate;
                _shell.Workspace.MergeFailed -= _decisions.Forget;
                _shell.Workspace.Finished -= Celebrate;
                _shell.Workspace.Reached -= Reach;
                _shell.Workspace.Marked -= Mark;
                _shell.Workspace.Undone -= Rewind;
                _shell.Workspace.NothingToUndo -= NothingToUndo;
            };
            Dispatcher.UIThread.Post(_shell.StartBackgroundWork, DispatcherPriority.ApplicationIdle);
        }

        _shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShellViewModel.CurrentPage)) _decisions.LeavePage();
            if (args.PropertyName == nameof(ShellViewModel.IsReady))
                Start();
        };
        Start();
    }

    private void Anticipate(GameId source, GameId target) => _decisions.Anticipate(_shell.Workspace!.View, source, target);

    private void Announce(ToastViewModel toast) => _announcer.Say(toast.Message, urgent: toast.Kind == ToastKind.Error);

    /// <summary>Time runs back: rings close in on the middle of the window as the change is taken back.</summary>
    private void Rewind()
    {
        Sound.Play(Design.Cue.Rewind);
        _ink.Rewind(new Point(Bounds.Width / 2, Bounds.Height / 2));
    }

    /// <summary>Asked to undo with nothing left: the hint that promised it shakes its head and blushes.</summary>
    private void NothingToUndo()
    {
        Sound.Play(Design.Cue.Refuse);
        _announcer.Say("Nothing left to undo");
        if (this.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(text => text.Name == "UndoHint") is not { } hint) return;
        Refuse.Shake(hint, 1.2);
        hint.Foreground = Palette.Brush(Palette.Danger);
        DispatcherTimer.RunOnce(() => hint.ClearValue(TextBlock.ForegroundProperty), TimeSpan.FromMilliseconds(700));
    }

    /// <summary>Marks a finish on the game's own cover when it is on screen, and otherwise in the middle of the window.</summary>
    private void Celebrate(IReadOnlyList<Domain.GameId> games) => Reach(games, Domain.LifecycleState.Done);

    /// <summary>Marks a game reaching a state on its own cover when it is on screen, and otherwise in the middle of the window.</summary>
    private void Reach(IReadOnlyList<Domain.GameId> games, Domain.LifecycleState state)
    {
        if (Moment.For(state) is not { } kind) return;
        var cover = games.Count == 1
            ? this.GetVisualDescendants().OfType<CoverView>().FirstOrDefault(view => view.Name == "DetailCover" && view.IsEffectivelyVisible)
            : null;
        var centre = cover?.TranslatePoint(cover.Bounds.WithX(0).WithY(0).Center, _celebration) is { } at && at.Y > 60
            ? at
            : _celebration.Bounds.Center;
        var accent = _shell.Workspace!.View.Find(games[0])?.Artwork?.AccentArgb is { } argb ? Color.FromUInt32(argb) : Palette.Accent;
        var one = games.Count == 1;
        var words = state switch
        {
            Domain.LifecycleState.Done => one ? "Finished!" : $"{games.Count:N0} games finished!",
            Domain.LifecycleState.Playing => one ? "Let's play!" : $"{games.Count:N0} games started",
            Domain.LifecycleState.Paused => one ? "Paused" : $"{games.Count:N0} games paused",
            Domain.LifecycleState.Abandoned => one ? "Set aside, with thanks" : $"{games.Count:N0} games set aside",
            _ => one ? "Endless" : $"{games.Count:N0} endless games",
        };
        _celebration.Play(centre, new Moment(kind, words, accent));
    }

    /// <summary>A moment that belongs to no single cover plays in the middle of the window.</summary>
    private void Mark(Moment moment) => _celebration.Play(_celebration.Bounds.Center, moment);

    private void RememberAccent(Domain.GameId game, Color accent)
    {
        if (_shell.Services is { } services)
            _ = Task.Run(() => services.Artwork.RememberAccentAsync(game, accent.ToUInt32()));
    }

    private static Panel Splash()
    {
        var mark = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = Radius.Large,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Palette.AccentHover, 0), new GradientStop(Color.Parse("#4F46E5"), 1) },
            },
            Child = Icons.Glyph(Icons.Library, 26, Palette.Brush(Colors.White)).Also(icon => { icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center; }),
            HorizontalAlignment = HorizontalAlignment.Center,
            BoxShadow = Shadows.Lifted,
        };

        var loading = Ui.Column(Space.M,
            Ui.Text("Opening your library…", "heading").Also(text => text.HorizontalAlignment = HorizontalAlignment.Center),
            new ProgressBar { IsIndeterminate = true, Width = 180, HorizontalAlignment = HorizontalAlignment.Center })
            .VisibleWhen((ShellViewModel vm) => vm.IsLoading);

        var failed = Ui.Column(Space.S,
            Ui.Text("The library could not be opened", "heading").Also(text => text.HorizontalAlignment = HorizontalAlignment.Center),
            Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, Bindings.Of((ShellViewModel vm) => vm.StartupError))
                .Also(text => { text.MaxWidth = 520; text.TextAlignment = TextAlignment.Center; }),
            Ui.Text("Nothing was changed. Any backup made before an upgrade is in the backups folder beside the library.", "caption", "wrap")
                .Also(text => { text.MaxWidth = 520; text.TextAlignment = TextAlignment.Center; }))
            .Named("StartupError")
            .VisibleWhen((ShellViewModel vm) => vm.HasStartupError);

        var column = Ui.Column(Space.XL, mark, loading, failed);
        column.HorizontalAlignment = HorizontalAlignment.Center;
        column.VerticalAlignment = VerticalAlignment.Center;
        return new Panel { Children = { column } }.HiddenWhen((ShellViewModel vm) => vm.IsReady);
    }

    private static Border Sidebar(ShellViewModel shell)
    {
        var brand = Ui.Row(Space.M,
            new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = Radius.Small,
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Palette.AccentHover, 0), new GradientStop(Color.Parse("#4F46E5"), 1) },
                },
                Child = Icons.Glyph(Icons.Library, 15, Palette.Brush(Colors.White)).Also(icon => { icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center; }),
            },
            Ui.Column(0,
                Ui.Text("Game Library", "heading"),
                Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, Bindings.Of((ShellViewModel vm) => vm.LibrarySummary))));
        brand.Margin = new Thickness(Space.S, 0, 0, Space.XL);

        var navigation = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = 2 }),
            ItemTemplate = Ui.Template<NavItemViewModel>(item => NavButton(item)),
        }.Named("Navigation").Bound(ItemsControl.ItemsSourceProperty, Bindings.Of((ShellViewModel vm) => vm.Navigation));

        var sandbox = new Border
        {
            Background = Palette.Brush(Palette.Warning, 0.12),
            CornerRadius = Radius.Small,
            Padding = new Thickness(Space.M, Space.S),
            Child = Ui.Column(2,
                Ui.Text("Sandbox", "caption", "strong").Also(text => text.Foreground = Palette.Brush(Palette.Warning)),
                Ui.Text("A test library. Your own library is untouched.", "caption", "wrap")),
        }.VisibleWhen((ShellViewModel vm) => vm.IsSandbox);

        var undo = Ui.Text("Ctrl+Z undoes the last change", "caption", "faint").Named("UndoHint").Also(text => text.Margin = new Thickness(Space.S, 0));

        return new Border
        {
            Background = Palette.Brush(Palette.Ink),
            BorderBrush = Palette.Brush(Palette.Divider),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(Space.M, Space.XL, Space.M, Space.L),
            Child = new DockPanel
            {
                Children =
                {
                    brand.Dock(Avalonia.Controls.Dock.Top),
                    Ui.Column(Space.M, sandbox, undo).Dock(Avalonia.Controls.Dock.Bottom),
                    new Panel { Children = { navigation, new NavigationMarker(shell.Navigation, navigation) } },
                },
            },
        };
    }

    private static ToggleButton NavButton(NavItemViewModel item)
    {
        var badge = new Border
        {
            Background = Palette.Brush(Palette.Accent),
            CornerRadius = Radius.Pill,
            Padding = new Thickness(7, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text(null, "caption", "strong").Also(text => text.Foreground = Palette.Brush(Palette.AccentText))
                .Bound(TextBlock.TextProperty, Bindings.Of((NavItemViewModel nav) => nav.Badge, count => count.ToString(System.Globalization.CultureInfo.CurrentCulture)))
                .HopsWith(TextBlock.TextProperty),
        }.VisibleWhen((NavItemViewModel nav) => nav.HasBadge);

        var button = new ToggleButton
        {
            Content = Ui.Columns("Auto,*,Auto",
                Icons.Glyph(item.Icon, 16).Also(icon => icon.Margin = new Thickness(0, 0, Space.M, 0)),
                Ui.Text(item.Label).Also(text => text.VerticalAlignment = VerticalAlignment.Center),
                badge),
        }.Styled("nav").Named($"Nav{item.Page}").Tip($"{item.Label}  ({item.Shortcut})")
         .Bound(ToggleButton.IsCheckedProperty, Bindings.Of((NavItemViewModel nav) => nav.IsSelected));

        // The shell owns which page is current; a click asks it to navigate rather than toggling locally.
        button.Click += (_, _) =>
        {
            button.IsChecked = item.IsSelected;
            if (TopLevel.GetTopLevel(button)?.DataContext is ShellViewModel shell)
                shell.NavigateCommand.Execute(item.Page);
        };
        return button;
    }

    internal static Border Toast(ToastViewModel toast)
    {
        var color = toast.Kind switch
        {
            ToastKind.Error => Palette.Danger,
            ToastKind.Success => Palette.Positive,
            _ => Palette.Accent,
        };
        var icon = toast.Kind switch
        {
            ToastKind.Error => Icons.Warning,
            ToastKind.Success => Icons.Check,
            _ => Icons.Info,
        };

        var row = Ui.Columns("Auto,*,Auto,Auto",
            Icons.Glyph(icon, 16, Palette.Brush(color)).Also(glyph => { glyph.VerticalAlignment = VerticalAlignment.Top; glyph.Margin = new Thickness(0, 1, Space.M, 0); }),
            Ui.Text(toast.Message, "body", "wrap").Also(text => text.VerticalAlignment = VerticalAlignment.Center),
            Ui.Button(Icons.Undo, "Undo", toast.UndoCommand, classes: ["subtle", "small"]).Also(button => { button.Margin = new Thickness(Space.M, 0, 0, 0); button.VerticalAlignment = VerticalAlignment.Center; }).VisibleWhen((ToastViewModel item) => item.CanUndo),
            Ui.IconButton(Icons.Close, "Dismiss", toast.DismissCommand, classes: "ghost").Also(button => { button.Margin = new Thickness(Space.XS, -4, -6, -4); button.VerticalAlignment = VerticalAlignment.Top; }));

        return new Border
        {
            Background = Palette.Brush(Palette.Overlay),
            BorderBrush = Palette.Brush(Palette.Hairline),
            BorderThickness = new Thickness(1),
            CornerRadius = Radius.Medium,
            BoxShadow = Shadows.Lifted,
            Padding = new Thickness(Space.L, Space.M),
            Child = row,
        }.ArrivesFrom(new Vector(0, -10)).Also(border =>
        {
            // A failure lands, then shakes its head once, so it never reads as one more piece of good news.
            if (toast.Kind == ToastKind.Error)
                border.Loaded += (_, _) =>
                {
                    if (toast.TakeFresh())
                        Avalonia.Threading.DispatcherTimer.RunOnce(() => Refuse.Shake(row, 1.3), TimeSpan.FromMilliseconds(170));
                };
        });
    }
}
