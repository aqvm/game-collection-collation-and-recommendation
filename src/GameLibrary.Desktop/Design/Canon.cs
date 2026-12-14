namespace GameLibrary.Desktop.Design;

/// <summary>A pointer-paced arrangement of Pachelbel's Canon in D. Pitches are semitones from D4.</summary>
internal static class Canon
{
    private static readonly int[] Ground = [-12, -17, -15, -20, -19, -24, -19, -17];
    private static readonly int[] Violin =
    [
        16, 14, 12, 11, 9, 7, 9, 11,
        12, 11, 9, 7, 5, 4, 5, 2,
        0, 2, 4, 5, 7, 2, 7, 5,
        4, 9, 7, 5, 7, 5, 4, 2,
    ];

    public static int Length => Violin.Length;
    public static int Lead(int beat) => Violin[beat];
    public static int Bass(int beat) => Ground[beat < 16 ? beat % 8 : (beat - 16) / 2];
    public static int? Echo(int beat) => beat switch
    {
        < 8 => null,
        < 16 => Violin[beat - 8],
        _ => Violin[8 + (beat - 16) / 2],
    };
}
