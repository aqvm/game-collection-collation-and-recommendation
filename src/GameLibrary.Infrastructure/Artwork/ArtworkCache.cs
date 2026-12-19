using System.Security.Cryptography;
using System.Text;
using GameLibrary.Application.Ports;

namespace GameLibrary.Infrastructure.Artwork;

/// <summary>
/// A bounded disk cache for cover images. Files are named by the SHA-256 of their source, written to a unique
/// temporary file and moved into place, so a cancelled or failed download never leaves a partial image.
/// When the cache exceeds its budget, the least recently used images are removed first.
/// </summary>
public sealed class ArtworkCache : IArtworkCache
{
    private const long EntryLimit = 8 * 1024 * 1024;
    private readonly string _directory;
    private readonly long _capacity;
    private readonly HttpClient _client;
    private readonly Lock _gate = new();

    // Covers already found this session. Asking again must cost nothing: every page asks for every cover each
    // time the library changes, and a disk check per cover there is a visible hitch.
    private readonly Dictionary<string, string> _known = new(StringComparer.Ordinal);

    public ArtworkCache(string directory, HttpClient client, long capacity = 256 * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _directory = directory;
        _client = client;
        _capacity = capacity;
        Directory.CreateDirectory(directory);
    }

    public long SizeInBytes
    {
        get { lock (_gate) return Images().Sum(file => file.Length); }
    }

    public static string KeyFor(Uri source) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.AbsoluteUri)));

    public async Task<string> CacheAsync(Uri source, CancellationToken cancellationToken)
    {
        if (source.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("Cover art must be fetched over HTTPS.", nameof(source));
        var key = KeyFor(source);
        if (PathFor(key) is not null) return key;

        var destination = FileFor(key);
        var temporary = $"{destination}.{Guid.NewGuid():N}.partial";
        try
        {
            using var response = await _client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var limit = Math.Min(_capacity, EntryLimit);
            if (response.Content.Headers.ContentLength > limit) throw new IOException("The image is larger than the cache allows.");

            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = File.Create(temporary))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > limit) throw new IOException("The image is larger than the cache allows.");
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                if (total == 0) throw new IOException("The image was empty.");
            }

            lock (_gate)
            {
                File.Move(temporary, destination, overwrite: true);
                Trim();
            }

            return key;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public string? PathFor(string cacheKey)
    {
        if (cacheKey.Length != 64 || !cacheKey.All(char.IsAsciiHexDigit)) return null;
        var path = FileFor(cacheKey);
        lock (_gate)
        {
            if (_known.TryGetValue(cacheKey, out var known)) return known;
            if (!File.Exists(path)) return null;
            // Marked as used once a session, which is all the least-recently-used trim needs.
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            _known[cacheKey] = path;
            return path;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _known.Clear();
            foreach (var file in Images()) file.Delete();
        }
    }

    private string FileFor(string key) => Path.Combine(_directory, key + ".img");

    private FileInfo[] Images() => new DirectoryInfo(_directory).GetFiles("*.img");

    private void Trim()
    {
        var files = Images().OrderBy(file => file.LastAccessTimeUtc).ToList();
        var total = files.Sum(file => file.Length);
        foreach (var file in files.TakeWhile(_ => total > _capacity))
        {
            total -= file.Length;
            _known.Remove(Path.GetFileNameWithoutExtension(file.Name));
            file.Delete();
        }
    }
}
