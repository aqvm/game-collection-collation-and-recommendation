using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Shell;

/// <summary>Read the old geometry just before the new library replaces it. Never hold up the change.</summary>
internal sealed class DecisionLayer : Panel
{
    private readonly Timeline _timeline;
    private readonly Dictionary<GameId, (CoverPicture Picture, Rect Origin)> _banished = [];
    private readonly HashSet<(GameId Source, GameId Target)> _answered = [];
    internal Cue? Playing { get; private set; }

    public DecisionLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _timeline = new Timeline(this);
    }

    /// <summary>Plays a merge as it is asked for, so it is not played again when the saved library arrives.</summary>
    public void Anticipate(LibraryView view, GameId source, GameId target)
    {
        if (view.Find(source) is not { } from || view.Find(target) is not { } into) return;
        _answered.Add((source, target));
        Orbit(from, into, split: false);
    }

    public void Forget(GameId source, GameId target) => _answered.Remove((source, target));

    public void Compare(LibraryView before, LibraryView after)
    {
        var previous = before.Decisions.ToDictionary(d => d.Id);
        var alreadyShown = false;
        foreach (var decision in after.Decisions)
        {
            if (decision.Kind != IdentityDecisionKind.Merge ||
                previous.TryGetValue(decision.Id, out var old) && old.IsReverted == decision.IsReverted) continue;
            if (!decision.IsReverted && _answered.Remove((decision.Source, decision.Target)))
            {
                alreadyShown = true;
                continue;
            }

            var sides = decision.IsReverted ? after : before;
            if (sides.Find(decision.Source) is { } source && sides.Find(decision.Target) is { } target)
                Orbit(source, target, decision.IsReverted);
            return;
        }

        if (alreadyShown) return;

        var crossings = after.Entries.Where(entry => before.Find(entry.Id) is { } oldEntry &&
            oldEntry.Game.IsExcluded != entry.Game.IsExcluded).ToArray();
        if (crossings.Length > 0)
        {
            Clear();
            var exile = crossings[0].Game.IsExcluded;
            var cue = exile ? Cue.Banish : Cue.Return;
            Sound.Play(cue);
            if (!Motion.IsEnabled || TopLevel.GetTopLevel(this) is not { } root) return;
            Playing = cue;
            var actors = Rift.Capture(this, root, crossings, exile, _banished);
            foreach (var actor in actors) Children.Add(actor);
            var length = TimeSpan.FromSeconds(Motion.Deranged ? 1.45 : 0.96);
            _timeline.Play(length, elapsed =>
            {
                for (var i = 0; i < actors.Count; i++)
                    actors[i].DrawAt((elapsed / length - i * 0.025) / (1 - i * 0.025));
            }, Clear);
            return;
        }

        // Each kind of backlog change has its own answer, and the first kind found speaks for the rest.
        var changes = after.Entries.Select(entry => (Entry: entry, Kind: before.Find(entry.Id) is { } was ? KindOf(was, entry) : null))
            .Where(change => change.Kind is not null).ToArray();
        if (changes.Length == 0) return;
        var kind = changes[0].Kind!.Value;
        Backlog([.. changes.Where(change => change.Kind == kind).Take(18).Select(change => change.Entry)], kind);
    }

    public void LeavePage()
    {
        if (Playing is Cue.Banish or Cue.Return) Clear();
        _banished.Clear();
    }

    private void Clear()
    {
        _timeline.Stop();
        Children.Clear();
        Playing = null;
    }

    private static void Place(Control control, Point center, double angle = 0, double size = 1)
        => control.RenderTransform = new MatrixTransform(Matrix.CreateScale(size, size) * Matrix.CreateRotation(angle)
            * Matrix.CreateTranslation(center.X - control.Width / 2, center.Y - control.Height / 2));

    private Border Card(LibraryEntry game, string badges, double width)
    {
        var art = new CoverView
        {
            Title = game.Title,
            Accent = game.Artwork?.AccentArgb,
            CornerRadius = Radius.Medium,
            Source = (TopLevel.GetTopLevel(this) as MainWindow)?.DataContext is ShellViewModel { Services: { } services }
                ? services.Artwork.PathFor(game) : null,
        };
        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = width,
            Height = width * 0.48,
            BoxShadow = Shadows.Lifted,
            CornerRadius = Radius.Medium,
            Child = new Panel
            {
                Children =
                {
                    art,
                    new Border
                    {
                        Background = Palette.Brush(Palette.Ink, 0.9), Padding = new Thickness(6, 3),
                        VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = Radius.Small,
                        Child = Ui.Text(badges, "caption", "strong", "trim"),
                    },
                },
            },
        };
        Children.Add(card);
        return card;
    }

    private void Orbit(LibraryEntry source, LibraryEntry target, bool split)
    {
        Clear();
        var cue = split ? Cue.Split : Cue.Fuse;
        Sound.Play(cue);
        if (!Motion.IsEnabled) return;
        Playing = cue;
        var width = Math.Min(240, Bounds.Width * 0.26);
        var a = Card(source, Presentation.Platforms(source), width);
        var b = Card(target, Presentation.Platforms(target), width);
        var both = Card(target, string.Join("  ·  ", new[] { Presentation.Platforms(target), Presentation.Platforms(source) }.Distinct()), width);
        var duration = TimeSpan.FromSeconds(Motion.Deranged ? 2.2 : 1.15);
        var burst = false;
        _timeline.Play(duration, elapsed =>
        {
            var t = elapsed / duration;
            var progress = split ? 1 - t : t;
            var turn = Motion.Ease.Ease(Math.Clamp(progress / 0.68, 0, 1));
            var angle = turn * Math.Tau * (Motion.Deranged ? 3 : 1);
            var offset = new Vector(Math.Cos(angle), Math.Sin(angle) * 0.7) * width * 0.71 * (1 - Math.Pow(turn, 4));
            var fade = Math.Clamp((1 - t) * 5, 0, 1);
            var fused = Math.Clamp((progress - 0.44) * 9, 0, 1);
            a.Opacity = b.Opacity = fade * (1 - fused);
            both.Opacity = fade * fused;
            Place(a, Bounds.Center - offset, 0.13 * Math.Sin(angle));
            Place(b, Bounds.Center + offset, -0.13 * Math.Sin(angle));
            Place(both, Bounds.Center, 0, 1 + 0.23 * Math.Sin(fused * Math.PI));
            if (burst || t < 0.5) return;
            burst = true;
            Sound.Play(split ? Cue.Row : Cue.Land);
            SparkLayer.At(this, Bounds.Center, Impact.Grand, Palette.AccentHover);
        }, Clear);
    }

    internal enum BacklogChange { Pin, Remove, Unpin, Restore }

    private static BacklogChange? KindOf(LibraryEntry was, LibraryEntry now) =>
        now.Backlog.IsRemoved && !was.Backlog.IsRemoved ? BacklogChange.Remove
        : !now.Backlog.IsRemoved && was.Backlog.IsRemoved ? BacklogChange.Restore
        : now.Backlog.PinnedPosition != null && was.Backlog.PinnedPosition == null ? BacklogChange.Pin
        : now.Backlog.PinnedPosition == null && was.Backlog.PinnedPosition != null ? BacklogChange.Unpin
        : null;

    /// <summary>What the last backlog moment was, for tests.</summary>
    internal BacklogChange? LastBacklog { get; private set; }

    private void Backlog(LibraryEntry[] changes, BacklogChange kind)
    {
        Clear();
        LastBacklog = kind;
        if (kind is BacklogChange.Unpin or BacklogChange.Restore)
        {
            Undo(changes, kind);
            return;
        }
        var remove = kind == BacklogChange.Remove;
        Sound.Play(remove ? Cue.Paper : Motion.IsEnabled ? Cue.Pick : Cue.Pin);
        if (!Motion.IsEnabled || TopLevel.GetTopLevel(this) is not { } top) return;
        var covers = top.GetVisualDescendants().OfType<CoverView>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0).ToArray();
        var actors = new List<(Control Control, Point Point, GameId Game)>();
        foreach (var game in changes)
        {
            var cover = covers.FirstOrDefault(c => c.Game == game.Id && c.TranslatePoint(default, this) is { } p && Bounds.Contains(p));
            var at = cover?.TranslatePoint(new Point(cover.Bounds.Width / 2, cover.Bounds.Height / 2), this);
            if (at is null && actors.Count > 0) continue;
            var center = at ?? Bounds.Center;
            if (remove)
            {
                actors.Add((Card(game, game.Title, Math.Clamp(cover?.Bounds.Width ?? 200, 124, 280)), center, game.Id));
                continue;
            }
            var pin = Icons.Glyph(Icons.Pin, 38, Palette.Brush(Palette.AccentHover));
            pin.Width = pin.Height = 38;
            pin.HorizontalAlignment = HorizontalAlignment.Left;
            pin.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(pin);
            actors.Add((pin, center, game.Id));
        }
        Playing = remove ? Cue.Paper : Cue.Pin;
        var length = TimeSpan.FromMilliseconds(Motion.Deranged ? 1180 : 610);
        var locks = new Dictionary<GameId, CoverView>();
        var hit = false;
        _timeline.Play(length, elapsed =>
        {
            var t = elapsed / length;
            // Rows are rebuilt after the saved change and keep gliding while the pin descends.
            // Resolve by game identity, preferring the moving row over a duplicate hero cover.
            CoverView[]? live = null;
            foreach (var (control, origin, id) in actors)
            {
                var center = origin;
                if (!remove)
                {
                    if (!locks.TryGetValue(id, out var target) || !target.IsAttachedToVisualTree() || !target.IsEffectivelyVisible || target.Game != id)
                    {
                        live ??= top.GetVisualDescendants().OfType<CoverView>()
                            .Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Game.HasValue)
                            .OrderByDescending(c => c.FindAncestorOfType<ListBoxItem>() != null).ToArray();
                        target = live.FirstOrDefault(c => c.Game == id);
                        if (target != null && elapsed > TimeSpan.Zero) locks[id] = target;
                    }
                    if (target?.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), this) is not { } at ||
                        !Bounds.Contains(at) || (target.FindAncestorOfType<ListBox>() is { } list &&
                        (this.TranslatePoint(at, list) is not { } local || !new Rect(list.Bounds.Size).Contains(local))))
                    {
                        control.Opacity = 0;
                        continue;
                    }
                    center = at;
                }
                control.Opacity = Math.Min(1, (1 - t) * 3);
                if (remove)
                    Place(control, center + new Vector(-t * t * Bounds.Width, t * t * 240), -t * Motion.Energy);
                else
                {
                    var drop = Math.Pow(Math.Max(0, 1 - t * 3), 2);
                    Place(control, center - new Vector(0, drop * 105), drop * Motion.Energy, 1 + drop * Motion.Energy);
                    if (!hit && t >= 0.33)
                    {
                        Sound.Play(Cue.Pin);
                        SparkLayer.At(this, center, Impact.Grand, Palette.AccentHover);
                    }
                }
            }
            hit |= t >= 0.33;
        }, Clear);
    }

    /// <summary>
    /// The reverse of pinning and removing. A pin is pulled out of its cover with a pop and drops away; a game
    /// restored to the backlog lifts off where it was and sails back up into the deck, the other way from removal.
    /// </summary>
    private void Undo(LibraryEntry[] changes, BacklogChange kind)
    {
        var restore = kind == BacklogChange.Restore;
        Sound.Play(restore ? Cue.Deal : Cue.Snap);
        if (!Motion.IsEnabled || TopLevel.GetTopLevel(this) is not { } top) return;
        var covers = top.GetVisualDescendants().OfType<CoverView>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0).ToArray();
        var actors = new List<(Control Control, Point From, double Spin)>();
        var random = new Random(changes.Length * 7919 + changes[0].Title.Length);
        foreach (var game in changes)
        {
            var cover = covers.FirstOrDefault(c => c.Game == game.Id && c.TranslatePoint(default, this) is { } p && Bounds.Contains(p));
            if (cover?.TranslatePoint(new Point(cover.Bounds.Width / 2, cover.Bounds.Height / 2), this) is not { } at)
            {
                if (actors.Count > 0) continue;
                at = Bounds.Center;
            }
            Control actor;
            if (restore)
                actor = Card(game, game.Title, Math.Clamp(cover?.Bounds.Width ?? 200, 124, 280));
            else
            {
                var pin = Icons.Glyph(Icons.Pin, 38, Palette.Brush(Palette.AccentHover));
                pin.Width = pin.Height = 38;
                pin.HorizontalAlignment = HorizontalAlignment.Left;
                pin.VerticalAlignment = VerticalAlignment.Top;
                Children.Add(pin);
                actor = pin;
                SparkLayer.At(this, at, Impact.Firm, Palette.AccentHover);
            }
            actors.Add((actor, at, (random.NextDouble() < 0.5 ? -1 : 1) * (2 + random.NextDouble() * 2)));
        }
        Playing = restore ? Cue.Deal : Cue.Snap;
        var length = TimeSpan.FromMilliseconds(Motion.Deranged ? 1100 : 640);
        var landed = false;
        _timeline.Play(length, elapsed =>
        {
            var t = elapsed / length;
            foreach (var (control, from, spin) in actors)
            {
                if (restore)
                {
                    // Lifts a little first, then sails up and to the right, back into the deck.
                    var lift = Math.Sin(Math.Min(1, t * 4) * Math.PI / 2) * 18;
                    var away = Math.Pow(Math.Max(0, t - 0.18) / 0.82, 2);
                    control.Opacity = Math.Min(1, (1 - t) * 3);
                    Place(control, from + new Vector(away * Bounds.Width * 0.6, -lift - away * (from.Y + 120)), away * 0.4 * Motion.Energy, 1 + 0.08 * Math.Sin(Math.PI * Math.Min(1, t * 2)));
                }
                else
                {
                    // Popped up out of the cover, then falling away with a turn.
                    var x = spin * 26 * t;
                    var y = -150 * t + 520 * t * t;
                    control.Opacity = Math.Min(1, (1 - t) * 2.5);
                    Place(control, from + new Vector(x, y), spin * t * Motion.Energy, 1 + 0.3 * Math.Sin(Math.PI * Math.Min(1, t * 3)));
                }
            }
            if (landed || t < 0.3) return;
            landed = true;
            if (restore)
            {
                Sound.Play(Cue.Land);
                foreach (var (_, from, _) in actors.Take(3))
                    SparkLayer.At(this, from, Impact.Soft, Palette.Positive);
            }
            else Sound.Play(Cue.Paper);
        }, Clear);
    }
}
