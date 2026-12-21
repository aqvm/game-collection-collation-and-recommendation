using GameLibrary.Domain;

namespace GameLibrary.Application.Ports;

/// <summary>One platform's report of the copies an account owns, exactly as observed.</summary>
public sealed record OwnershipObservation(
    string Platform,
    string AccountId,
    IReadOnlyList<ObservedCopy> Copies,
    DateTimeOffset ObservedAt,
    string RawPayload);

public sealed record ObservedCopy(string ProductId, string Title, int PlaytimeMinutes, DateTimeOffset? LastPlayedAt);

public sealed record ReconcileResult(int Added, int Updated, int Unchanged, int NoLongerReported)
{
    public string Summary => $"{Added} added, {Updated} updated, {Unchanged} unchanged" +
        (NoLongerReported > 0 ? $", {NoLongerReported} no longer reported" : string.Empty) + ".";
}

/// <summary>
/// A copy entered by the person. For <see cref="Note"/>: null keeps any existing note, an empty string
/// clears it, and any other text replaces it.
/// </summary>
public sealed record ManualCopyEntry(
    string Title,
    string Platform,
    string? ProductId,
    OwnershipNature Ownership,
    int? PlaytimeMinutes,
    string? PlaytimeSource,
    LifecycleState State,
    bool Excluded,
    string? Note = null);

public enum ImportAction { Create, Update, Reject }

/// <summary>What importing one record would do, or why it cannot.</summary>
public sealed record ImportOutcome(int Record, string Title, ImportAction Action, string Message);

public sealed record ImportResult(int Created, int Updated);

public enum ConnectionHealth { Healthy, Failing }

/// <summary>The person's Steam account link. The API key lives in the vault under <see cref="KeyReference"/>.</summary>
public sealed record SteamConnection(string SteamId, string ProfileInput, DateTimeOffset ConnectedAt)
{
    public const string KeyReference = "GameLibrary.Steam.WebApiKey";
}

public sealed record SyncRun(string Platform, DateTimeOffset StartedAt, DateTimeOffset CompletedAt, ConnectionHealth Health, string Summary);

public enum MotionPreference { System, Reduced, Full }

public enum JuiceLevel { Reduced, Standard, Unrestrained, Deranged }

public enum HoverTune
{
    Canon, Toccata, ClairDeLune, Elise, MountainKing, Nachtmusik, Off,
    OdeToJoy, Jupiter, Fifth, Spring, Morning, Largo, CanCan, Danube, Turkish, Lullaby,
    Bridal, SwanLake, Habanera, Forty, Tell, JoyWorld, Jingle, Carol, Deck, Silent,
    Greensleeves, Grace, Auld, Saints, Scarborough, Korobeiniki, Frere, Birthday, Cucaracha, Wellerman,
}

public sealed record AppSettings(MotionPreference Motion, JuiceLevel Juice = JuiceLevel.Standard, bool Sound = true, int Volume = 28, HoverTune Tune = HoverTune.Canon, bool RandomizeTune = true, bool CrashReports = false)
{
    public static AppSettings Default { get; } = new(MotionPreference.System);
}
