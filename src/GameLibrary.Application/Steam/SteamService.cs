using GameLibrary.Application.Activity;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Steam;

/// <summary>What the interface needs to know about the Steam link without ever seeing the key.</summary>
public sealed record SteamStatus(SteamConnection? Connection, bool HasSavedKey, SyncRun? LastSync)
{
    public bool IsConnected => Connection is not null && HasSavedKey;
}

/// <summary>
/// Connects a Steam account and keeps the local library in step with it. Syncing runs as a background
/// activity: owned games, then achievement progress for games whose playtime changed, then lifecycle inference.
/// </summary>
public sealed class SteamService(
    ISteamApiFactory apis,
    ISecretVault vault,
    IConnectionStore connections,
    IOwnershipStore ownership,
    CurationService curation,
    LibraryState library,
    ActivityCenter activity,
    TimeProvider time)
{
    public const string SyncKind = "steam-sync";
    private const int AchievementConcurrency = 4;

    public async Task<SteamStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var connection = await connections.GetSteamAsync(cancellationToken).ConfigureAwait(false);
        var key = await vault.GetAsync(SteamConnection.KeyReference, cancellationToken).ConfigureAwait(false);
        var last = await connections.LastSyncAsync(Platforms.Steam, cancellationToken).ConfigureAwait(false);
        return new SteamStatus(connection, !string.IsNullOrEmpty(key), last);
    }

    /// <summary>
    /// Links an account. A new key is stored only after Steam accepts the profile lookup, so a mistyped key
    /// is never saved as though it worked. Leave <paramref name="apiKey"/> empty to keep the saved key.
    /// </summary>
    public async Task<SteamConnection> ConnectAsync(string profile, string? apiKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(profile)) throw new ArgumentException("Enter your Steam profile URL or SteamID64.", nameof(profile));
        var key = string.IsNullOrWhiteSpace(apiKey)
            ? await vault.GetAsync(SteamConnection.KeyReference, cancellationToken).ConfigureAwait(false)
            : apiKey.Trim();
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Paste your Steam Web API key to connect for the first time.", nameof(apiKey));

        var steamId = await apis.Create(key).ResolveProfileAsync(profile.Trim(), cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(apiKey)) await vault.StoreAsync(SteamConnection.KeyReference, key, cancellationToken).ConfigureAwait(false);
        var connection = new SteamConnection(steamId, profile.Trim(), time.GetUtcNow());
        await connections.SaveSteamAsync(connection, cancellationToken).ConfigureAwait(false);
        return connection;
    }

    public Task<ActivityStatus> SyncAsync() => activity.Start(SyncKind, "Syncing your Steam library", SyncAsync);

    /// <summary>
    /// Unlinks Steam, optionally forgetting the key and deleting everything Steam reported. A sync already under way
    /// could save games it is still waiting for, so it is stopped before anything is deleted. The link goes first, so
    /// no new sync can start meanwhile.
    /// </summary>
    public async Task DisconnectAsync(bool removeKey, bool removeData, CancellationToken cancellationToken = default)
    {
        if (removeKey) await vault.RemoveAsync(SteamConnection.KeyReference, cancellationToken).ConfigureAwait(false);
        await connections.SaveSteamAsync(null, cancellationToken).ConfigureAwait(false);
        await activity.StopAsync(SyncKind).ConfigureAwait(false);
        if (removeData) await ownership.DeletePlatformDataAsync(Platforms.Steam, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> SyncAsync(IActivityProgress progress)
    {
        var token = progress.Cancellation;
        var started = time.GetUtcNow();
        var connection = await connections.GetSteamAsync(token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Steam is not connected yet. Connect it under Connections.");
        var key = await vault.GetAsync(SteamConnection.KeyReference, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No Steam API key is saved. Paste it under Connections.");
        var api = apis.Create(key);
        var reconciledAny = false;

        try
        {
            progress.Phase("Reading your Steam library");
            var observation = await api.GetOwnedGamesAsync(connection.SteamId, token).ConfigureAwait(false);

            progress.Phase($"Reconciling {observation.Copies.Count} games");
            var reconciled = await ownership.ReconcileAsync(observation, token).ConfigureAwait(false);
            reconciledAny = true;
            await library.RefreshAsync(token).ConfigureAwait(false);

            var achievements = await RefreshAchievementsAsync(api, connection.SteamId, progress).ConfigureAwait(false);

            progress.Phase("Updating lifecycle status from activity");
            var lifecycle = await curation.ApplyInferredLifecyclesAsync(token).ConfigureAwait(false);

            var summary = $"{reconciled.Summary} {achievements} {lifecycle.Description}";
            await connections.RecordSyncAsync(new SyncRun(Platforms.Steam, started, time.GetUtcNow(), ConnectionHealth.Healthy, summary), CancellationToken.None).ConfigureAwait(false);
            return summary;
        }
        catch (SteamKeyRejectedException)
        {
            var message = "Steam rejected the saved API key. It may have been revoked or mistyped. " +
                (reconciledAny ? "Your games were updated, but achievements were not; paste a new key under Connections." : "Your library is unchanged; paste a new key under Connections.");
            await connections.RecordSyncAsync(new SyncRun(Platforms.Steam, started, time.GetUtcNow(), ConnectionHealth.Failing, message), CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException(message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var message = reconciledAny
                ? $"Sync stopped partway: {exception.Message} Your games were updated; the rest will be retried on the next sync."
                : $"Sync stopped: {exception.Message} Your library is unchanged.";
            await connections.RecordSyncAsync(new SyncRun(Platforms.Steam, started, time.GetUtcNow(), ConnectionHealth.Failing, message), CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException(message, exception);
        }
    }

    private async Task<string> RefreshAchievementsAsync(ISteamApi api, string steamId, IActivityProgress progress)
    {
        var pending = await ownership.CopiesNeedingAchievementCheckAsync(Platforms.Steam, progress.Cancellation).ConfigureAwait(false);
        if (pending.Count == 0) return "Achievement progress is current.";

        progress.Phase("Reading achievement progress", pending.Count);
        var titles = library.Current.Entries.SelectMany(entry => entry.Copies).ToDictionary(copy => copy.Key, copy => copy.Title);
        var unavailable = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = AchievementConcurrency, CancellationToken = progress.Cancellation };
        await Parallel.ForEachAsync(pending, options, async (copy, token) =>
        {
            try
            {
                var achievements = await api.GetAchievementsAsync(steamId, copy.ProductId, token).ConfigureAwait(false);
                await ownership.SetAchievementsAsync(copy, achievements, time.GetUtcNow(), token).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                // One unavailable game must not stop the rest; it is retried on the next sync.
                Interlocked.Increment(ref unavailable);
            }

            progress.Advance(titles.GetValueOrDefault(copy));
        }).ConfigureAwait(false);

        await library.RefreshAsync(progress.Cancellation).ConfigureAwait(false);
        var read = pending.Count - unavailable;
        return unavailable == 0
            ? $"Read achievement progress for {read} games."
            : $"Read achievement progress for {read} games; {unavailable} were unavailable and will be retried.";
    }
}
