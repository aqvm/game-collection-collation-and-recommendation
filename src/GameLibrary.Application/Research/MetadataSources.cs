using GameLibrary.Domain;

namespace GameLibrary.Application.Research;

/// <summary>One game to research, with the copies whose platform identifiers a source can look up.</summary>
public sealed record ResearchSubject(GameId GameId, string Title, IReadOnlyList<PlatformCopy> Copies);

/// <summary>
/// A source of evidence about games. Each source decides which games it can describe, asks about many at once
/// where it can, and keeps to its own provider's limits. A source that knows nothing about a game returns no
/// evidence for it rather than failing.
/// </summary>
public interface IMetadataSource
{
    EvidenceSource Source { get; }

    /// <summary>The most games one request should cover.</summary>
    int BatchSize { get; }

    /// <summary>True when this source can look the game up, usually because it has a matching platform identifier.</summary>
    bool CanDescribe(ResearchSubject subject);

    Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken);

    /// <summary>
    /// False while the source cannot be asked at all, such as before its credentials are entered. Its games are
    /// then left alone rather than recorded as unknown to it, so they are asked as soon as it is ready.
    /// </summary>
    ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);
}

/// <summary>
/// Raised when a provider refuses the app outright, such as for rejected credentials. The source is set aside for
/// the rest of the round without marking any game, and the message is shown to the person.
/// </summary>
public sealed class SourceRefusedException : Exception
{
    public SourceRefusedException() : base("The source refused the request.") { }

    public SourceRefusedException(string message) : base(message) { }

    public SourceRefusedException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Raised when a provider asks the app to slow down; the research queue waits, then continues.</summary>
public sealed class SourceBusyException : Exception
{
    public SourceBusyException() : base("The source asked us to slow down.") { }

    public SourceBusyException(string message) : base(message) { }

    public SourceBusyException(string message, Exception innerException) : base(message, innerException) { }

    public SourceBusyException(TimeSpan retryAfter) : base($"The source asked us to wait {retryAfter.TotalSeconds:F0} seconds.") => RetryAfter = retryAfter;

    public TimeSpan RetryAfter { get; } = TimeSpan.FromMinutes(1);
}
