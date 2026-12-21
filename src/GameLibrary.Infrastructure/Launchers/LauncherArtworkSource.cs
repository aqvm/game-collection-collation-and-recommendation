using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Infrastructure.Launchers;

/// <summary>
/// The art the Epic and GOG launchers name for their games. Their files are read only while the library holds an
/// Epic or GOG game without a cover.
/// </summary>
public sealed class LauncherArtworkSource(Func<Task<IReadOnlyList<LauncherSource>>> read) : IArtworkSource
{
    private Dictionary<(string Platform, string Id), Uri> _byId = [];
    private Dictionary<(string Platform, string Title), Uri> _byTitle = [];

    public async Task PrepareAsync(IReadOnlyList<PlatformCopy> missing, CancellationToken cancellationToken)
    {
        if (!missing.Any(copy => copy.Platform is LauncherReader.Epic or LauncherReader.Gog)) return;
        var sources = await Task.Run(read, cancellationToken).ConfigureAwait(false);
        var byId = new Dictionary<(string, string), Uri>();
        var byTitle = new Dictionary<(string, string), Uri>();
        foreach (var game in sources.SelectMany(source => source.Games))
        {
            if (game.Cover is not { } cover) continue;
            byId.TryAdd((game.Platform, game.ProductId.ToUpperInvariant()), cover);
            byTitle.TryAdd((game.Platform, LauncherReader.Plain(game.Title)), cover);
        }

        (_byId, _byTitle) = (byId, byTitle);
    }

    // A game entered by hand has no launcher ID, so its title on the same store stands in.
    public Uri? Locate(PlatformCopy copy)
        => _byId.GetValueOrDefault((copy.Platform, copy.Key.ProductId.ToUpperInvariant()))
           ?? _byTitle.GetValueOrDefault((copy.Platform, LauncherReader.Plain(copy.Title)));
}
