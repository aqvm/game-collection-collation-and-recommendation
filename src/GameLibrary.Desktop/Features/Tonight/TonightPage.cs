using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Tonight;

/// <summary>
/// The mood first, with no hint of a game. Committing to it brings a face-down card, and then the one game and
/// everything behind it. The view model decides what is shown; this page decides how it arrives and leaves.
/// </summary>
internal sealed class TonightPage : View<TonightViewModel>
{
    private const double AnswerWidth = 600;
    private const double MoodWidth = 720;
    private const double Depth = 1100;

    /// <summary>The space above the cover inside the answer, so the hidden card can lie exactly where the cover will be.</summary>
    private const double BackRowHeight = 36;

    private static readonly TimeSpan LeaveFor = TimeSpan.FromSeconds(0.34);
    private static readonly TimeSpan FirstBuildUp = TimeSpan.FromSeconds(1.7);
    private static readonly TimeSpan NextBuildUp = TimeSpan.FromSeconds(1.1);
    private static readonly TimeSpan StillBuildUp = TimeSpan.FromSeconds(0.8);
    private static readonly TimeSpan ArriveFor = TimeSpan.FromSeconds(1.2);

    /// <summary>A second click meant to skip must not land on an answer that appeared under it.</summary>
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(0.4);

    private readonly Timeline _timeline;
    private readonly NightSky _sky = new();
    private readonly Border _seal = new()
    {
        Name = "TonightSeal",
        Background = Palette.Brush(Palette.Ink, 0.86),
        BorderBrush = Palette.Brush(Palette.Positive),
        BorderThickness = new Thickness(3),
        Padding = new Thickness(16, 7),
        CornerRadius = Radius.Medium,
        Child = Ui.Row(Space.S, Icons.Glyph(Icons.Check, 22, Palette.Brush(Palette.Positive)), Ui.Text("TONIGHT", "strong", "positive")),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(18),
        IsVisible = false,
        IsHitTestVisible = false,
    };
    private readonly HiddenCard _card = new() { Name = "HiddenCard" };
    private readonly Panel _waiting;
    private readonly ScrollViewer _answer;
    private readonly ContentControl _pick;
    private readonly Control[] _rest;
    private readonly HashSet<Key> _held = [];
    private Control? _cover;
    private Control? _chrome;
    private Control? _title;
    private TonightViewModel? _watched;
    private TopLevel? _top;
    private TonightStage _shown;

    public TonightPage()
    {
        _timeline = new Timeline(this);
        _pick = new ContentControl { ContentTemplate = Ui.Template<PickViewModel>(Game), HorizontalContentAlignment = HorizontalAlignment.Stretch }
            .Bound(ContentControl.ContentProperty, B(vm => vm.Pick))
            .Named("TonightPick");
        (_answer, _rest) = Answer();
        _waiting = Waiting();

        var header = Parts.Header("Tonight", Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Summary)));
        var empty = Parts.Empty(Icons.Moon, Ui.Text(null, "muted", "wrap").Named("TonightEmpty").Bound(TextBlock.TextProperty, B(vm => vm.EmptyMessage)))
            .VisibleWhen((TonightViewModel vm) => vm.IsEmpty);

        Content = Ui.Table("*", "Auto,*",
            header.Also(grid => grid.Margin = new Thickness(Space.XXL, Space.XXL, Space.XXL, Space.L)).Cell(row: 0),
            new Panel { Children = { _sky, Mood(), _answer, _waiting, _card, empty } }.Cell(row: 1));
    }

    private static ScrollViewer Mood()
    {
        // Clear is always there, only disabled: if it appeared on the first touch, the sliders would move under the pointer.
        var help = Ui.Columns("*,Auto",
            Ui.Text("Move only what matters. Each end means the most like that among the games you own.", "caption", "wrap")
                .Also(text => text.VerticalAlignment = VerticalAlignment.Center),
            Ui.Button("Clear", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.ClearMoodCommand))
                .Named("ClearMood").Also(button => button.Margin = new Thickness(Space.S, 0, 0, 0))
                .Bound(IsEnabledProperty, B(vm => vm.HasMood)));

        var sliders = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Columns = 2, ColumnSpacing = Space.XXL + Space.L, RowSpacing = Space.M }),
            ItemTemplate = Ui.Template<MoodViewModel>(mood => MoodSlider(mood)),
        }.Named("Moods").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Moods));

        var commit = Ui.Button(Ui.Row(Space.S, Icons.Glyph(Icons.Sparkle, 18), Ui.Text(null).Bound(TextBlock.TextProperty, B(vm => vm.CommitLabel)).Also(text => text.FontSize = TypeScale.Heading)), classes: ["primary"])
            .Bound(Button.CommandProperty, B(vm => vm.CommitCommand))
            .Named("CommitMood");
        commit.Padding = new Thickness(Space.XXL, Space.M + 2);
        commit.MinWidth = 220;
        commit.HorizontalContentAlignment = HorizontalAlignment.Center;
        commit.HorizontalAlignment = HorizontalAlignment.Center;
        commit.Margin = new Thickness(0, Space.S);
        commit.Bound(Avalonia.Automation.AutomationProperties.NameProperty, B(vm => vm.CommitLabel));

        var past = Parts.Section("Earlier answers", new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
            ItemTemplate = Ui.Template<PastPick>(item => Ui.Columns("*,Auto", Ui.Text(item.Title, "strong", "trim"), Ui.Text(item.Outcome, "caption"))),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.PastPicks))).VisibleWhen((TonightViewModel vm) => vm.HasPastPicks);

        var column = Ui.Column(Space.L, Ui.Text("What are you in the mood for?", "title", "wrap"), help, sliders, commit, past);
        column.MaxWidth = MoodWidth;
        column.Margin = new Thickness(Space.XXL, Space.L, Space.XXL, Space.XXL);
        return Ui.Scroll(column).Named("TonightMood").VisibleWhen((TonightViewModel vm) => vm.IsAsking);
    }

    /// <summary>A slider that looks asleep until it is moved, with a way back to having no preference.</summary>
    private static StackPanel MoodSlider(MoodViewModel mood)
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, Margin = new Thickness(0, -10) }
            .Named($"Mood{mood.Trait}").Labelled($"{mood.Name}: {mood.Low} to {mood.High}")
            .Bound(RangeBase.ValueProperty, Bindings.TwoWay((MoodViewModel vm) => vm.Value))
            .Bound(OpacityProperty, Bindings.Of((MoodViewModel vm) => vm.IsSet, set => set ? 1d : 0.45));

        var clear = Ui.IconButton(Icons.Close, $"No preference for {mood.Name.ToLowerInvariant()}", mood.ClearCommand, classes: "ghost")
            .VisibleWhen((MoodViewModel vm) => vm.IsSet);
        var asleep = Ui.Text("No preference", "caption", "faint").HiddenWhen((MoodViewModel vm) => vm.IsSet);
        asleep.VerticalAlignment = VerticalAlignment.Center;

        return Ui.Column(0,
            Ui.Row(Space.S, Parts.Overline(mood.Name), new Panel { MinHeight = 32, Children = { asleep, clear } }),
            Ui.Columns("*,Auto", Ui.Text(mood.Low, "strong"), Ui.Text(mood.High, "strong")),
            slider);
    }

    /// <summary>What is said while the card lies face down, and the surface that skips the wait when clicked.</summary>
    private Panel Waiting()
    {
        var words = Ui.Column(Space.XS,
            Ui.Text("Choosing your game…", "title").Also(text => text.HorizontalAlignment = HorizontalAlignment.Center),
            Ui.Text("Click or press any key to skip", "caption", "faint").Also(text => text.HorizontalAlignment = HorizontalAlignment.Center));
        words.HorizontalAlignment = HorizontalAlignment.Center;
        words.VerticalAlignment = VerticalAlignment.Top;
        var panel = new Panel { Background = Brushes.Transparent, IsVisible = false, Children = { words } }.Named("TonightWaiting");
        Avalonia.Automation.AutomationProperties.SetLiveSetting(words.Children[0], Avalonia.Automation.AutomationLiveSetting.Polite);
        panel.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            ViewModel?.Arrive();
        };
        panel.SizeChanged += (_, _) =>
        {
            PlaceCard();
            words.Margin = new Thickness(0, _card.Card.Bottom + Space.XXL + Space.XL, 0, 0);
        };
        return panel;
    }

    private (ScrollViewer Scroll, Control[] Others) Answer()
    {
        var back = Ui.Columns("Auto,*",
            Ui.Button(Icons.Undo, "Change my mood", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.ChangeMoodCommand))
                .Named("ChangeMood").Tip("Puts this game away and goes back to the sliders"),
            Ui.Text(null, "caption", "trim").Named("AskedFor").Bound(TextBlock.TextProperty, B(vm => vm.AskedFor))
                .Also(text => { text.VerticalAlignment = VerticalAlignment.Center; text.HorizontalAlignment = HorizontalAlignment.Right; text.Margin = new Thickness(Space.L, 0, 0, 0); }));
        back.Height = BackRowHeight;

        var explanation = Ui.Text(null, "wrap").Named("TonightExplanation").Bound(TextBlock.TextProperty, B(vm => vm.Explanation));
        explanation.FontSize = TypeScale.Heading;

        // Said beside the reasons, never counted among them: missing DLC does not change which game is picked.
        var dlc = Ui.Columns("Auto,*", Icons.Glyph(Icons.Plus, 12, Palette.Brush(Palette.TextMuted)),
                Ui.Text(null, "muted", "wrap").Named("TonightDlc").Bound(TextBlock.TextProperty, B(vm => vm.DlcNote))
                    .Also(text => text.Margin = new Thickness(Space.S, 0, 0, 0)))
            .VisibleWhen((TonightViewModel vm) => vm.HasDlcNote);

        var again = Ui.Card(Ui.Columns("*,Auto",
            Ui.Text(null, "wrap").Bound(TextBlock.TextProperty, B(vm => vm.PickAgainReason)).Also(text => text.VerticalAlignment = VerticalAlignment.Center),
            Ui.Button(Icons.Sparkle, "Pick again", classes: ["subtle"]).Bound(Button.CommandProperty, B(vm => vm.PickAgainCommand))
                .Named("PickAgain").Also(button => { button.Margin = new Thickness(Space.L, 0, 0, 0); button.VerticalAlignment = VerticalAlignment.Center; })))
            .VisibleWhen((TonightViewModel vm) => vm.CanPickAgain);

        var answers = new WrapPanel
        {
            ItemSpacing = Space.S,
            LineSpacing = Space.S,
            Children =
            {
                Ui.Button(Icons.Check, "I'll play this", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.AcceptCommand))
                    .Named("AcceptPick").VisibleWhen((TonightViewModel vm) => vm.CanAccept),
                Ui.Button(Icons.Close, "Not tonight", classes: ["subtle"]).Bound(Button.CommandProperty, B(vm => vm.RejectCommand))
                    .Named("RejectPick").Tip("Set it aside until tomorrow and reveal another"),
                Ui.Button(Icons.Library, "Open in library", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.ShowInLibraryCommand)),
                Ui.Button("Never suggest it", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.NeverCommand))
                    .Named("NeverPick").Tip("It stays in your library. You can allow it again in Settings."),
            },
        };
        var accepted = Ui.Row(Space.S, Icons.Glyph(Icons.Check, 16, Palette.Brush(Palette.Positive)), Ui.Text("This is tonight's game. Enjoy!", "strong"))
            .Named("AcceptedPick").VisibleWhen((TonightViewModel vm) => vm.IsAccepted);

        var reasons = Parts.Section("What counted", Parts.ScoreLines((TonightViewModel vm) => vm.Reasons));
        var scales = Parts.Section("How it plays",
            Ui.Text("If one of these is wrong, correct it. The game stays, and you can pick again if another now fits better.", "caption", "wrap"),
            new ContentControl
            {
                ContentTemplate = Ui.Template<PickViewModel>(game => new ItemsControl
                {
                    ItemsSource = game.Scales,
                    ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.L }),
                    ItemTemplate = Ui.Template<ScaleViewModel>(_ => new ScaleView()),
                }),
            }.Bound(ContentControl.ContentProperty, B(vm => vm.Pick)));

        var column = Ui.Column(Space.L, back, _pick, explanation, dlc, again, accepted, answers, reasons, scales);
        column.MaxWidth = AnswerWidth;
        column.Margin = new Thickness(Space.XXL, 0, Space.XXL, Space.XXL);
        var scroll = Ui.Scroll(column).Named("TonightAnswer");
        // Takes the keyboard when the game arrives: a key pressed a moment too late then presses no button.
        scroll.Focusable = true;
        scroll.FocusAdorner = null;
        scroll.IsVisible = false;
        return (scroll, [explanation, dlc, accepted, answers, again, back, reasons, scales]);
    }

    private Panel Game(PickViewModel game)
    {
        var accent = game.Accent is { } argb ? Color.FromUInt32(argb) : Palette.Accent;
        var surface = new Panel
        {
            Children = { new CoverView { Source = game.CoverPath, Title = game.Title, Accent = game.Accent, CornerRadius = Radius.Medium, MonogramSize = 56, Game = game.Id, BoxShadow = Shadows.Lifted } },
        };
        if (_seal.Parent is Panel previous) previous.Children.Remove(_seal);
        surface.Children.Add(new Glint());
        surface.Children.Add(_seal);
        surface.Children.Add(new Tilt(surface, Radius.Medium).Light);
        _cover = new AspectBox { Child = surface }.Named("TonightCover");
        _title = Ui.Column(Space.XS,
            Ui.Text(game.Title, "display", "wrap").Named("TonightTitle"),
            Ui.Row(Space.M, Parts.State(game.State), Ui.Text(game.Facts, "caption"), Ui.Text(game.Where, "caption", "faint")));
        // Beside the cover rather than around it, so it can appear after the cover has turned.
        _chrome = new Border
        {
            CornerRadius = Radius.Large,
            BorderBrush = Palette.Brush(Palette.Divider),
            BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(80, accent.R, accent.G, accent.B), 0),
                    new GradientStop(Palette.Surface, 0.8),
                },
            },
        };
        return new Panel { Children = { _chrome, Ui.Column(Space.L, _cover, _title).Also(column => column.Margin = new Thickness(Space.XL)) } };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(KeyDownEvent, OnAnyKeyDown, RoutingStrategies.Tunnel);
        _top?.AddHandler(KeyUpEvent, OnAnyKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        _watched = ViewModel;
        if (_watched is not { } vm)
            return;
        vm.PropertyChanged += OnViewModelChanged;
        _shown = vm.Stage;
        _sky.Watch(vm);
        Settle();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Sound.StopReveal();
        _sky.Watch(null);
        _timeline.Stop();
        _top?.RemoveHandler(KeyDownEvent, OnAnyKeyDown);
        _top?.RemoveHandler(KeyUpEvent, OnAnyKeyUp);
        _top = null;
        if (_watched is not { } vm)
            return;
        vm.PropertyChanged -= OnViewModelChanged;
        _watched = null;
        // Leaving during the build-up is a way of skipping it: the game is there on return.
        vm.Arrive();
    }

    private void OnAnyKeyDown(object? sender, KeyEventArgs e)
    {
        // A key held since before, such as the Enter that committed, repeats. That is not asking to skip.
        if (!_held.Add(e.Key) || ViewModel is not { Stage: TonightStage.Choosing } vm)
            return;
        if ((e.KeyModifiers & ~KeyModifiers.Shift) != 0 || e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        e.Handled = true;
        vm.Arrive();
    }

    private void OnAnyKeyUp(object? sender, KeyEventArgs e) => _held.Remove(e.Key);

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TonightViewModel.IsAccepted) && _shown == TonightStage.Revealed)
        {
            _timeline.Stop();
            Settle();
            if (_watched?.IsAccepted == true) Crown();
        }
        if (e.PropertyName != nameof(TonightViewModel.Stage) || _watched is not { } vm || vm.Stage == _shown)
            return;
        var from = _shown;
        _shown = vm.Stage;
        _timeline.Stop();
        switch (_shown)
        {
            case TonightStage.Choosing when from == TonightStage.Revealed && Motion.IsEnabled:
                SendAway();
                break;
            case TonightStage.Choosing:
                BuildUp(from == TonightStage.Revealed ? NextBuildUp : FirstBuildUp);
                break;
            case TonightStage.Revealed when from == TonightStage.Choosing:
                TurnOver();
                break;
            default:
                Settle();
                if (_shown == TonightStage.Mood)
                    Dispatcher.UIThread.Post(() => this.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Name == "CommitMood")?.Focus());
                break;
        }
    }

    /// <summary>Shows the current stage at rest.</summary>
    private void Settle()
    {
        _sky.Bloom = 0;
        _seal.IsVisible = _shown == TonightStage.Revealed && _watched?.IsAccepted == true;
        _seal.RenderTransform = new RotateTransform(-8);
        _answer.IsVisible = _shown == TonightStage.Revealed;
        _waiting.IsVisible = _shown == TonightStage.Choosing;
        _card.IsVisible = _waiting.IsVisible;
        _answer.IsHitTestVisible = true;
        _pick.RenderTransform = null;
        if (_cover is not null)
            _cover.RenderTransform = null;
        foreach (var part in Arriving())
            (part.Opacity, part.RenderTransform) = (1, null);
    }

    /// <summary>Everything but the cover, in the order it arrives.</summary>
    private IEnumerable<Control> Arriving() => new[] { _chrome, _title }.OfType<Control>().Concat(_rest);

    /// <summary>The refused game is thrown off the page before the next card is dealt.</summary>
    private void SendAway()
    {
        Sound.Play(Cue.Paper);
        // It may be refused while still arriving, so whatever was under way is finished first.
        Settle();
        (_answer.IsVisible, _waiting.IsVisible, _card.IsVisible) = (true, false, false);
        _answer.IsHitTestVisible = false;
        _timeline.Play(LeaveFor, elapsed =>
        {
            var gone = elapsed / LeaveFor;
            _pick.RenderTransform = new MatrixTransform(Matrix.CreateScale(1 - 0.74 * gone, 1 - 0.74 * gone) *
                Matrix.CreateRotation(-2.3 * Motion.Energy * gone * gone) * Matrix.CreateTranslation(-1.6 * AnswerWidth * gone * gone, -160 * Math.Sin(Math.PI * gone)));
            foreach (var part in _rest)
                part.Opacity = Math.Max(0, 1 - gone * 2.5);
        }, () => BuildUp(NextBuildUp));
    }

    private void BuildUp(TimeSpan length)
    {
        Sound.Play(Cue.Reveal);
        Settle();
        _answer.Offset = default;
        UpdateLayout();
        PlaceCard();
        // Read every frame, because a cover never shown before gives its colour only once it is loaded.
        void Gather(TimeSpan elapsed) => _card.Gather(elapsed.TotalSeconds, length.TotalSeconds, _watched?.ComingAccent is { } argb ? Color.FromUInt32(argb) : Palette.Accent);
        Gather(TimeSpan.Zero);
        _timeline.Play(Motion.IsEnabled ? length : StillBuildUp, Gather, () => _watched?.Arrive());
    }

    /// <summary>The card turns face up in a burst of light, then the reasons follow one after another.</summary>
    private void TurnOver()
    {
        Sound.StopReveal();
        Sound.Play(Cue.Land);
        Settle();
        _answer.Offset = default;
        UpdateLayout();
        _answer.Focus();
        _answer.IsHitTestVisible = false;
        DispatcherTimer.RunOnce(() => _answer.IsHitTestVisible = true, Guard);
        if (!Motion.IsEnabled)
            return;

        PlaceCard();
        _card.IsVisible = true;
        _timeline.Play(ArriveFor, elapsed =>
        {
            var time = elapsed.TotalSeconds;
            _card.Burst(time, ArriveFor.TotalSeconds * 0.8);
            // It swings past flat and back, as a card snapped onto a table does.
            var angle = -90 * Math.Exp(-7 * time) * Math.Cos(11 * time);
            var size = 1 + 0.1 * Math.Exp(-6 * time);
            if (_cover is not null)
                _cover.RenderTransform = new MatrixTransform(Matrix.CreateScale(size, size) * new Rotate3DTransform(0, angle, 0, 0, 0, 0, Depth).Value);
            var delay = 0.22;
            foreach (var part in Arriving())
            {
                var here = Motion.Ease.Ease(Math.Clamp((time - delay) / 0.36, 0, 1));
                part.Opacity = here;
                part.RenderTransform = part == _chrome ? null : new TranslateTransform(0, 22 * (1 - here));
                delay += 0.07;
            }
        }, Settle);
    }

    /// <summary>The card lies where the cover will be. Both follow from the same few measures.</summary>
    private void Crown()
    {
        Sound.Play(Cue.Accept);
        if (!Motion.IsEnabled) return;
        var landed = false;
        var span = TimeSpan.FromSeconds(Motion.Deranged ? 2.4 : 1.15);
        _answer.Offset = default;
        _timeline.Play(span, elapsed =>
        {
            var t = elapsed / span;
            var rise = Math.Sin(Math.PI * t);
            var size = 1 + rise * 0.09 * Motion.Energy;
            _pick.RenderTransform = new MatrixTransform(Matrix.CreateScale(size, size) *
                Matrix.CreateRotation(Motion.Deranged ? Math.Sin(Math.Tau * t * 2) * rise * 0.21 : 0));
            _sky.Bloom = rise;
            foreach (var part in _rest) part.Opacity = 1 - 0.84 * rise;
            _seal.IsVisible = t >= 0.2;
            var stamp = 1 + 2 * Motion.Energy * Math.Pow(Math.Max(0, 1 - t / 0.43), 2);
            _seal.RenderTransform = new MatrixTransform(Matrix.CreateScale(stamp, stamp) * Matrix.CreateRotation(-0.14));
            if (t < 0.43 || landed) return;
            landed = true;
            Sound.Play(Cue.Pin);
            Tactile.SparkLayer.At(_seal, new Point(64, 20), Tactile.Impact.Grand, Palette.Positive);
            if (Motion.Wild)
                for (var i = 0; i < (Motion.Deranged ? 7 : 3); i++)
                    Tactile.SparkLayer.At(_pick, new Point(_pick.Bounds.Width * (i + 1) / (Motion.Deranged ? 8 : 4), 24 + i % 2 * 205),
                        Tactile.Impact.Grand, HsvColor.ToRgb(i * 47, 0.6, 1));
        }, Settle);
    }

    private void PlaceCard()
    {
        var page = _waiting.Bounds.Width > 0 ? _waiting.Bounds.Width : _card.Bounds.Width;
        var column = Math.Min(AnswerWidth, page - 2 * Space.XXL);
        var width = column - 2 * Space.XL;
        _card.Card = new Rect((page - width) / 2, BackRowHeight + Space.L + Space.XL, width, width / AspectBox.RatioProperty.GetDefaultValue(typeof(AspectBox)));
    }
}
