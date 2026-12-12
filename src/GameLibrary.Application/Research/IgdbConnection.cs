using GameLibrary.Application.Activity;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Research;

/// <summary>
/// The person's own Twitch developer credentials for IGDB. Both halves live in the operating system's vault,
/// never in the database or a log.
/// </summary>
public sealed record IgdbCredentials(string ClientId, string ClientSecret)
{
    public const string ClientIdReference = "GameLibrary.Igdb.ClientId";
    public const string SecretReference = "GameLibrary.Igdb.ClientSecret";

    public static async Task<IgdbCredentials?> LoadAsync(ISecretVault vault, CancellationToken cancellationToken)
    {
        var id = await vault.GetAsync(ClientIdReference, cancellationToken).ConfigureAwait(false);
        var secret = await vault.GetAsync(SecretReference, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ? null : new IgdbCredentials(id, secret);
    }

    /// <summary>Never print the secret, even by accident.</summary>
    public override string ToString() => $"IgdbCredentials {{ ClientId = {ClientId} }}";
}

/// <summary>What the interface may know about the IGDB link: whether it exists, and a hint of which app it uses.</summary>
public sealed record IgdbStatus(bool IsConnected, string? ClientIdHint, int GamesDescribed);

/// <summary>Raised when Twitch rejects a client ID and secret.</summary>
public sealed class IgdbCredentialsRejectedException : Exception
{
    public IgdbCredentialsRejectedException() : base("Twitch rejected that client ID and secret.") { }

    public IgdbCredentialsRejectedException(string message) : base(message) { }

    public IgdbCredentialsRejectedException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Connects IGDB with the person's own credentials. Credentials are saved only after Twitch accepts them, and
/// disconnecting deletes what IGDB told us, as the Twitch developer agreement asks.
/// </summary>
public sealed class IgdbConnection(
    ISecretVault vault,
    IResearchStore store,
    LibraryState library,
    ActivityCenter activity,
    Func<IgdbCredentials, CancellationToken, Task> verify)
{
    public async Task<IgdbStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var credentials = await IgdbCredentials.LoadAsync(vault, cancellationToken).ConfigureAwait(false);
        var described = library.Current.Entries.Count(entry => entry.Evidence.Any(item => item.Source == EvidenceSource.Igdb));
        return new IgdbStatus(credentials is not null, credentials is null ? null : Hint(credentials.ClientId), described);
    }

    public async Task ConnectAsync(string clientId, string clientSecret, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("Paste the client ID of your Twitch application.", nameof(clientId));
        if (string.IsNullOrWhiteSpace(clientSecret)) throw new ArgumentException("Paste the client secret of your Twitch application.", nameof(clientSecret));
        var credentials = new IgdbCredentials(clientId.Trim(), clientSecret.Trim());

        await verify(credentials, cancellationToken).ConfigureAwait(false);
        await vault.StoreAsync(IgdbCredentials.ClientIdReference, credentials.ClientId, cancellationToken).ConfigureAwait(false);
        await vault.StoreAsync(IgdbCredentials.SecretReference, credentials.ClientSecret, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Research already under way could save an answer it is still waiting for, so it is stopped before anything is
    /// deleted. The credentials go first, so research started meanwhile leaves IGDB out.
    /// </summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await vault.RemoveAsync(IgdbCredentials.ClientIdReference, cancellationToken).ConfigureAwait(false);
        await vault.RemoveAsync(IgdbCredentials.SecretReference, cancellationToken).ConfigureAwait(false);
        await activity.StopAsync(ResearchService.Kind).ConfigureAwait(false);
        await store.DeleteResearchAsync(EvidenceSource.Igdb, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Hint(string clientId) => clientId.Length <= 4 ? clientId : $"…{clientId[^4..]}";
}
