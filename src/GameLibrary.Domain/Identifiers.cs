namespace GameLibrary.Domain;

/// <summary>Identifies one canonical game: the library's own idea of "a game", independent of any store.</summary>
public readonly record struct GameId(Guid Value)
{
    public static GameId New() => new(Guid.NewGuid());

    public static GameId Parse(string value) => new(Guid.Parse(value));

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Identifies one platform copy: a product on a platform. A platform's product ID is the most
/// trustworthy identity fact the library has, so it is the copy's natural key.
/// </summary>
public readonly record struct CopyKey(string Platform, string ProductId)
{
    public override string ToString() => $"{Platform}:{ProductId}";
}

/// <summary>Well-known platform names. Manual sources may use any other name.</summary>
public static class Platforms
{
    public const string Steam = "Steam";
}
