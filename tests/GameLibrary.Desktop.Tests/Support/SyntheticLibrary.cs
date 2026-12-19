using System.Net;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using GameLibrary.Integrations.Steam;

namespace GameLibrary.Desktop.Tests.Support;

/// <summary>One game in the synthetic Steam account. Every title is invented.</summary>
internal sealed record SyntheticGame(int AppId, string Title, int Minutes, int? DaysSincePlayed, (int Unlocked, int Total)? Achievements, bool HasCover = true);

/// <summary>
/// A believable library for UI tests and screenshots: a Steam account with varied play histories, covers
/// served from memory instead of the network, and a clock that stands still.
/// </summary>
internal static class SyntheticLibrary
{
    public const string SteamId = "76561190000000042";

    public static readonly DateTimeOffset Now = new(2026, 12, 11, 19, 30, 0, TimeSpan.Zero);

    public static readonly IReadOnlyList<SyntheticGame> Steam =
    [
        new(9001, "Lanterns of Vael", 2310, 3, (31, 48)),
        new(9002, "Saltmarsh Requiem", 0, null, (0, 40)),
        new(9003, "Kestrel Run", 845, 12, (12, 30)),
        new(9004, "The Glass Cartographer", 4120, 410, (52, 52)),
        new(9005, "Hollowmere", 60, 700, (2, 35)),
        new(9006, "Ironbloom Tactics", 12890, 1, null),
        new(9007, "Ninefold Path", 0, null, null),
        new(9008, "Driftwood & Dynamo", 380, 95, (8, 24)),
        new(9009, "Cinder Accord", 1720, 200, (40, 50)),
        new(9010, "Starling Protocol", 0, null, (0, 22)),
        new(9011, "Murmur Station", 95, 1200, null, HasCover: false),
        new(9012, "Quiet Harbour Lights", 520, 40, (5, 12)),
        new(9013, "Paper Kingdoms", 3300, 20, null),
        new(9014, "Vesper Unbound", 0, null, null),
        new(9015, "Vesper Unbound: Definitive Edition", 640, 300, (10, 45)),
        new(9016, "Thornwick", 30, 900, null),
        new(9017, "Echoes of Amaranth", 2100, 60, (60, 70)),
        new(9018, "Brasslight", 0, null, null, HasCover: false),
        new(9019, "Pale Meridian II", 1500, 500, (20, 40)),
        new(9020, "Pale Meridian", 2800, 1500, (38, 38)),
        new(9021, "Oxide Drift Playtest", 15, 400, null),
        new(9022, "Rook & Ruin", 0, null, null),
        new(9023, "Sunken Choir", 210, 25, (5, 30)),
        new(9024, "Wayfarer's Almanac", 0, null, null),
        new(9025, "Gloamwood", 4400, 7, (70, 90)),
        new(9026, "Cobalt Wake", 0, null, null, HasCover: false),
        new(9027, "Lumen Forge", 75, 160, null),
        new(9028, "Ashen Verses", 990, 75, (14, 20)),
    ];

    /// <summary>Player tags for some of the Steam games, strongest first; the rest stay undescribed, as real games do.</summary>
    public static readonly IReadOnlyDictionary<int, string[]> Tags = new Dictionary<int, string[]>
    {
        [9001] = ["Puzzle", "Atmospheric", "Exploration", "Relaxing"],
        [9003] = ["Action", "Roguelite", "Fast-Paced", "Difficult"],
        [9004] = ["Puzzle", "Story Rich", "Short", "Relaxing"],
        [9006] = ["Strategy", "Turn-Based Tactics", "Tactical", "Difficult"],
        [9009] = ["Souls-like", "Action RPG", "Difficult", "Dark Fantasy"],
        [9012] = ["Cozy", "Farming Sim", "Relaxing", "Life Sim"],
        [9013] = ["Strategy", "City Builder", "Sandbox", "Management"],
        [9017] = ["RPG", "Open World", "Story Rich", "Exploration"],
        [9025] = ["Survival", "Crafting", "Open World", "Base Building"],
        [9028] = ["Visual Novel", "Story Rich", "Short", "Relaxing"],
    };

    /// <summary>Games owned elsewhere, entered by hand.</summary>
    public static readonly IReadOnlyList<ManualCopyEntry> Manual =
    [
        new("Kestrel Run", "GOG", null, OwnershipNature.Owned, 120, "Entered by hand", LifecycleState.Unknown, false),
        new("Moth & Meridian", "Nintendo Switch", null, OwnershipNature.Owned, 600, "Entered by hand", LifecycleState.Done, false, "Finished on the train, spring 2025."),
        new("Tidewater", "Physical", null, OwnershipNature.Owned, null, null, LifecycleState.Unplayed, false),
    ];

    public static Uri CoverFor(int appId) => new SteamArtworkSource().Locate(new PlatformCopy(
        new CopyKey(Platforms.Steam, appId.ToString(System.Globalization.CultureInfo.InvariantCulture)), GameId.New(), string.Empty, OwnershipNature.Owned, CopyOrigin.Observed, 0, "Steam", Now))!;

    /// <summary>Draws a cover for each game that has one. Must run on the interface thread.</summary>
    public static IReadOnlyDictionary<Uri, byte[]> DrawCovers()
    {
        var covers = new Dictionary<Uri, byte[]>();
        foreach (var game in Steam.Where(game => game.HasCover))
            covers[CoverFor(game.AppId)] = Draw(game.Title);
        return covers;
    }

    /// <summary>An abstract poster: a gradient, a few soft shapes, and the title set in bold.</summary>
    private static byte[] Draw(string title)
    {
        var hash = 2166136261u;
        foreach (var character in title)
            hash = unchecked((hash ^ character) * 16777619);
        var hue = hash % 360;
        var size = new PixelSize(460, 215);

        using var bitmap = new RenderTargetBitmap(size);
        using (var context = bitmap.CreateDrawingContext())
        {
            var bounds = new Rect(0, 0, size.Width, size.Height);
            context.FillRectangle(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(HsvColor.ToRgb(hue, 0.7, 0.55), 0),
                    new GradientStop(HsvColor.ToRgb((hue + 40) % 360, 0.8, 0.18), 1),
                },
            }, bounds);

            for (var index = 0; index < 4; index++)
            {
                var radius = 40 + (hash >> (index * 5) & 63);
                var x = (hash >> (index * 3)) % 460;
                var y = (hash >> (index * 4 + 1)) % 215;
                context.DrawEllipse(new SolidColorBrush(HsvColor.ToRgb((hue + 180 + index * 25) % 360, 0.5, 0.9), 0.18), null, new Point(x, y), radius, radius);
            }

            var text = new FormattedText(title.ToUpperInvariant(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Inter", FontStyle.Normal, FontWeight.Black), 30, Brushes.White)
            {
                MaxTextWidth = 400,
                TextAlignment = TextAlignment.Left,
            };
            context.DrawText(text, new Point(30, size.Height - text.Height - 26));
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }
}

/// <summary>Serves cover images from memory and refuses every other request, so tests never touch the network.</summary>
internal sealed class OfflineNetwork(IReadOnlyDictionary<Uri, byte[]> covers) : HttpMessageHandler
{
    public int Requests { get; private set; }

    /// <summary>Served for any cover not drawn in advance, for libraries too large to draw.</summary>
    public byte[]? AnyCover { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        return Task.FromResult(request.RequestUri is { } uri && (covers.TryGetValue(uri, out var bytes) || (bytes = AnyCover) is not null)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

/// <summary>Research answered from <see cref="SyntheticLibrary.Tags"/>, so no test ever asks the real Steam store.</summary>
internal sealed class SyntheticResearch : IMetadataSource
{
    public int Requests { get; private set; }

    public EvidenceSource Source => EvidenceSource.SteamTags;

    public int BatchSize => 50;

    public bool CanDescribe(ResearchSubject subject) => subject.Copies.Any(copy => copy.Platform == Platforms.Steam);

    public Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken)
    {
        Requests++;
        IReadOnlyList<GameEvidence> found =
        [
            .. from subject in subjects
               let copy = subject.Copies.First(copy => copy.Platform == Platforms.Steam)
               where SyntheticLibrary.Tags.ContainsKey(int.Parse(copy.Key.ProductId, System.Globalization.CultureInfo.InvariantCulture))
               let tags = SyntheticLibrary.Tags[int.Parse(copy.Key.ProductId, System.Globalization.CultureInfo.InvariantCulture)]
               select new GameEvidence(
                   subject.GameId,
                   Source,
                   SyntheticLibrary.Now.AddDays(-2),
                   [.. tags.Select((tag, index) => new WeightedTag(tag, 1 - index * 0.15))],
                   Reference: $"https://store.steampowered.com/app/{copy.Key.ProductId}/"),
        ];
        return Task.FromResult(found);
    }
}

/// <summary>A Steam account that answers instantly from the synthetic catalogue.</summary>
internal sealed class FakeSteam : ISteamApiFactory, ISteamApi
{
    public string? RejectKey { get; set; }

    /// <summary>Games bought since the account was first synced.</summary>
    public List<ObservedCopy> Bought { get; } = [];

    /// <summary>Titles the store has corrected since, by app.</summary>
    public Dictionary<int, string> Renamed { get; } = [];

    public ISteamApi Create(string apiKey) => apiKey == RejectKey ? new Rejecting() : this;

    public Task<string> ResolveProfileAsync(string profile, CancellationToken cancellationToken) => Task.FromResult(SyntheticLibrary.SteamId);

    public Task<OwnershipObservation> GetOwnedGamesAsync(string steamId, CancellationToken cancellationToken)
        => Task.FromResult(new OwnershipObservation(Platforms.Steam, steamId,
            [.. SyntheticLibrary.Steam.Select(game => new ObservedCopy(
                game.AppId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Renamed.GetValueOrDefault(game.AppId, game.Title),
                game.Minutes,
                game.DaysSincePlayed is { } days ? SyntheticLibrary.Now.AddDays(-days) : null)), .. Bought],
            SyntheticLibrary.Now, "{}"));

    public Task<AchievementProgress?> GetAchievementsAsync(string steamId, string appId, CancellationToken cancellationToken)
    {
        var game = SyntheticLibrary.Steam.SingleOrDefault(game => game.AppId.ToString(System.Globalization.CultureInfo.InvariantCulture) == appId);
        return Task.FromResult(game?.Achievements is { } progress ? new AchievementProgress(progress.Unlocked, progress.Total) : (AchievementProgress?)null);
    }

    private sealed class Rejecting : ISteamApi
    {
        public Task<string> ResolveProfileAsync(string profile, CancellationToken cancellationToken) => throw new SteamKeyRejectedException();

        public Task<OwnershipObservation> GetOwnedGamesAsync(string steamId, CancellationToken cancellationToken) => throw new SteamKeyRejectedException();

        public Task<AchievementProgress?> GetAchievementsAsync(string steamId, string appId, CancellationToken cancellationToken) => throw new SteamKeyRejectedException();
    }
}

internal sealed class FrozenClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Two story packs and a soundtrack for every game asked about.</summary>
internal sealed class SyntheticDlc : Application.Ports.IDlcSource
{
    public Task<IReadOnlyList<Domain.DlcItem>> FetchAsync(string appId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Domain.DlcItem>>(
    [
        new($"{appId}-1", "The Drowned Coast Story Pack", "", false, 999, new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero), false),
        new($"{appId}-2", "Embers Story Pack", "", false, 1499, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), false),
        new($"{appId}-3", "Original Soundtrack", "", true, 499, new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero), false),
    ]);
}
