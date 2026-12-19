using GameLibrary.Application.Ports;

namespace GameLibrary.Desktop.Design;

/// <summary>Short, pointer-paced arrangements. Each step is one attack, even when it voices a chord.</summary>
internal sealed record Song(HoverTune Id, string Title, Cue Voice, int[] Notes)
{
    public override string ToString() => Title;
    public int Length => Notes.Length;

    // Canon and Clair de lune have harmonies specific to the beat. All other instruments
    // can share a single sample per pitch, including across different pieces.
    public int Sample(int beat) => Voice is Cue.Melody or Cue.Moonlight ? beat : Notes[beat];

    public void Play(int beat)
    {
        if (Length == 0) return;
        var voice = Id == HoverTune.Canon && Motion.Level == JuiceLevel.Deranged ? Cue.Ensemble : Voice;
        Sound.Play(voice, Sample(beat));
    }
}

internal static class Songbook
{
    // Semitones from D4. Repeated pitches are intentional: the hand supplies the rhythm.
    public static IReadOnlyList<Song> Songs { get; } =
    [
        new(HoverTune.Canon, "Canon in D · Pachelbel", Cue.Melody, [.. Enumerable.Range(0, Canon.Length).Select(Canon.Lead)]),
        new(HoverTune.Toccata, "Toccata in D minor · Bach", Cue.Organ,
            [19, 17, 19, 17, 15, 14, 12, 11, 12, 7, 5, 7, 5, 3, 2, 0, -1, 0, -5, -7, -5, -7, -9, -10, -12, -13, -12]),
        new(HoverTune.ClairDeLune, "Clair de lune · Debussy", Cue.Moonlight,
            [6, 18, 15, 15, 13, 15, 13, 13, 11, 13, 11, 15, 11, 18, 11, 10, 11, 10, 10, 8, 10, 8, 13, 8, 6, 8, 6]),
        new(HoverTune.Elise, "Für Elise · Beethoven", Cue.Piano,
            [14, 13, 14, 13, 14, 9, 12, 10, 7, -2, 2, 7, 9, 2, 6, 9, 10, 2, 14, 13, 14, 13, 14, 9, 12, 10, 7]),
        new(HoverTune.MountainKing, "In the Hall of the Mountain King · Grieg", Cue.Pizzicato,
            [-3, -1, 0, 2, 4, 0, 4, 3, -1, 3, 2, -2, 2, -3, -1, 0, 2, 4, 0, 4, 9, 7, 4, 0, 4, 7]),
        new(HoverTune.Nachtmusik, "Eine kleine Nachtmusik · Mozart", Cue.Strings,
            [5, 0, 5, 0, 5, 0, 5, 9, 12, 10, 7, 10, 7, 10, 7, 10, 14, 16, 17, 17, 14, 10, 12, 9, 5]),
        new(HoverTune.OdeToJoy, "Ode to Joy · Beethoven", Cue.Strings,
            [2, 2, 3, 5, 5, 3, 2, 0, -2, -2, 0, 2, 2, 0, 0, 2, 2, 3, 5, 5, 3, 2, 0, -2, -2, 0, 2, 0, -2, -2]),
        new(HoverTune.Jupiter, "Jupiter (Thaxted) · Holst", Cue.Horn,
            [5, 8, 10, 13, 12, 8, 13, 15, 13, 12, 10, 12, 10, 8, 5, 5, 8, 10, 13, 12, 8, 13, 15, 17, 17, 17, 15, 13, 15, 13]),
        new(HoverTune.Fifth, "Symphony No. 5 · Beethoven", Cue.Horn,
            [5, 5, 5, 1, 3, 3, 3, 0]),
        new(HoverTune.Spring, "Spring · Vivaldi", Cue.Strings,
            [2, 6, 6, 6, 4, 2, 9, 9, 7, 6, 6, 6, 4, 2, 9, 9, 7, 6, 7, 9, 7, 6, 2]),
        new(HoverTune.Morning, "Morning Mood · Grieg", Cue.Flute,
            [5, 2, 0, -2, 0, 2, 5, 2, 0, -2, 0, 2, 0, 2, 5, 2, 5, 7, 2, 7, 5, 2, 0, -2]),
        new(HoverTune.Largo, "New World Symphony (Largo) · Dvořák", Cue.Horn,
            [3, 6, 6, 3, 1, -1, 1, 3, 6, 3, 1, 3, 6, 6, 3, 1, -1, 1, 3, 1, -1, -1]),
        new(HoverTune.CanCan, "Can-Can · Offenbach", Cue.Piano,
            [-2, 0, 3, 2, 0, 5, 5, 5, 7, 2, 3, 0, 0, 0, 3, 2, 0, -2, 10, 9, 7, 5, 3, 2, 0, -2]),
        new(HoverTune.Danube, "The Blue Danube · Strauss II", Cue.Strings,
            [-2, -2, 2, 5, 5, 17, 17, 14, 14, -2, -2, 2, 5, 5, 17, 17, 15, 15, -3, -3, 0, 7, 7, 19, 19, 15, 15]),
        new(HoverTune.Turkish, "Turkish March · Mozart", Cue.Piano,
            [-3, -5, -6, -5, -2, 0, -2, -3, -2, 2, 3, 2, 1, 2, 9, 7, 6, 7, 9, 7, 6, 7, 10, 7, 10, 9, 6, 7]),
        new(HoverTune.Lullaby, "Lullaby · Brahms", Cue.Bells,
            [2, 2, 5, 2, 2, 5, 2, 5, 10, 9, 7, 7, 5, 0, 2, 3, 0, 0, 2, 3, 0, 3, 9, 7, 5, 9, 10]),
        new(HoverTune.Bridal, "Bridal Chorus · Wagner", Cue.Organ,
            [-2, 3, 3, 3, -2, 5, 2, 3, -2, 3, 8, 8, 7, 5, 3, 2, 3, 5, 5, -2, 3, 3, 3, -2, 5, 2, 3, -2, 3, 8, 8, 7, 5, 3, 2, 3, 5, 3]),
        new(HoverTune.SwanLake, "Swan Lake · Tchaikovsky", Cue.Flute,
            [4, -3, -1, 0, 2, 4, 0, 4, 0, 4, -3, 0, -3, -7, 0, -3]),
        new(HoverTune.Habanera, "Carmen (Habanera) · Bizet", Cue.Pizzicato,
            [12, 11, 10, 10, 10, 9, 8, 7, 7, 7, 6, 5, 3, 2, 3, 5, 3, 2, 12, 11, 10, 10, 10, 9, 8, 7, 7, 7, 5, 3, 2, 0, 2, 3, 2, 0]),
        new(HoverTune.Forty, "Symphony No. 40 · Mozart", Cue.Strings,
            [1, 0, 0, 1, 0, 0, 1, 0, 0, 8, 8, 7, 5, 5, 3, 1, 1, 0, -2, -2, 0, -2, -2, 0, -2, -2, 0, -2, -2, 7, 7, 5, 4, 4, 1, 0, 0, -2, -4, -4]),
        new(HoverTune.Tell, "William Tell Overture · Rossini", Cue.Horn,
            [5, 5, 5, 5, 5, 5, 5, 5, 10, 12, 14, 5, 5, 5, 5, 5, 5, 5, 10, 14, 12, 9, 10]),
        new(HoverTune.JoyWorld, "Joy to the World · Mason", Cue.Organ,
            [10, 9, 7, 5, 3, 2, 0, -2, 5, 7, 7, 9, 9, 10, 10, 10, 9, 7, 5, 5, 3, 2, 10, 10, 9, 7, 5, 5, 3, 2]),
        new(HoverTune.Jingle, "Jingle Bells · Pierpont", Cue.Bells,
            [2, 2, 2, 2, 2, 2, 2, 5, -2, 0, 2, 3, 3, 3, 3, 3, 2, 2, 2, 2, 0, 0, 2, 0, 5, 2, 2, 2, 2, 2, 2, 2, 5, -2, 0, 2, 3, 3, 3, 3, 3, 2, 2, 2, 5, 5, 3, 0, -2]),
        new(HoverTune.Carol, "Carol of the Bells · Leontovych", Cue.Bells,
            [8, 7, 8, 5, 8, 7, 8, 5, 8, 7, 8, 5, 8, 7, 8, 5, 12, 10, 12, 8, 12, 10, 12, 8, 12, 10, 12, 8, 12, 10, 12, 8]),
        new(HoverTune.Deck, "Deck the Halls · Traditional", Cue.Bells,
            [5, 3, 2, 0, -2, 0, 2, -2, 0, 2, 3, 0, 2, 0, -2, -3, -2, 5, 3, 2, 0, -2, 0, 2, -2, 0, 2, 3, 0, 2, 0, -2, -3, -2]),
        new(HoverTune.Silent, "Silent Night · Gruber", Cue.Flute,
            [5, 7, 5, 2, 5, 7, 5, 2, 12, 12, 9, 10, 10, 5, 7, 7, 10, 9, 7, 5, 7, 5, 2, 7, 7, 10, 9, 7, 5, 7, 5, 2]),
        // Dorian variant, with F sharp on both passes of the opening phrase.
        new(HoverTune.Greensleeves, "Greensleeves · Traditional", Cue.Flute,
            [-5, -2, 0, 2, 4, 2, 0, -3, -7, -5, -3, -2, -5, -5, -6, -5, -3, -6, -10, -5, -2, 0, 2, 4, 2, 0, -3, -7, -5, -3, -2, -3, -5, -6, -8, -6, -5]),
        new(HoverTune.Grace, "Amazing Grace · Traditional", Cue.Organ,
            [-7, -2, 2, -2, 2, 0, -2, -5, -7, -7, -2, 2, -2, 2, 0, 5, 2, 5, 2, 5, 2, -2, -7, -5, -2, -2, -5, -7, -7, -2, 2, -2, 2, 0, -2]),
        new(HoverTune.Auld, "Auld Lang Syne · Traditional", Cue.Horn,
            [-7, -2, -2, -2, 2, 0, -2, 0, 2, -2, -2, 2, 5, 7, 7, 5, 2, 2, -2, 0, -2, 0, 2, -2, -5, -5, -7, -2, -5, -7, -2]),
        new(HoverTune.Saints, "When the Saints Go Marching In · Traditional", Cue.Horn,
            [-2, 2, 3, 5, -2, 2, 3, 5, -2, 2, 3, 5, 2, -2, 2, 0, 2, 2, 0, -2, -2, 2, 5, 5, 5, 3, -2, 2, 3, 5, 2, -2, 0, -2]),
        new(HoverTune.Scarborough, "Scarborough Fair · Traditional", Cue.Flute,
            [0, 0, 7, 7, 2, 3, 2, 0, 7, 10, 12, 10, 7, 9, 5, 7, 12, 12, 12, 10, 7, 7, 5, 3, 2, -2, 0, 7, 5, 3, 2, 0, -2, 0]),
        new(HoverTune.Korobeiniki, "Korobeiniki · Traditional", Cue.Pizzicato,
            [2, -3, -2, 0, -2, -3, -5, -5, -2, 2, 0, -2, -3, -2, 0, 2, -2, -5, -5, 0, 3, 7, 5, 3, 2, -2, 2, 0, -2, -3, -3, -2, 0, 2, -2, -5, -5]),
        new(HoverTune.Frere, "Frère Jacques · Traditional", Cue.Bells,
            [-2, 0, 2, -2, -2, 0, 2, -2, 2, 3, 5, 2, 3, 5, 5, 7, 5, 3, 2, -2, 5, 7, 5, 3, 2, -2, -2, -7, -2, -2, -7, -2]),
        new(HoverTune.Birthday, "Happy Birthday · Hill", Cue.Piano,
            [-7, -7, -5, -7, -2, -3, -7, -7, -5, -7, 0, -2, -7, -7, 5, 2, -2, -3, -5, 3, 3, 2, -2, 0, -2]),
        new(HoverTune.Cucaracha, "La Cucaracha · Traditional", Cue.Pizzicato,
            [-7, -7, -7, -2, 2, -7, -7, -7, -2, 2, -2, -2, -3, -3, -5, -5, -7, -7, -7, -7, -3, 0, -7, -7, -7, -3, 0, 5, 3, 2, 0, -2]),
        new(HoverTune.Wellerman, "Wellerman · Traditional", Cue.Pizzicato,
            [2, 7, 7, 7, 7, 10, 14, 14, 14, 14, 12, 10, 9, 5, 5, 5, 5, 7, 9, 10, 7, 7, 2, 7, 7, 7, 7, 10, 14, 14, 14, 14, 12, 10, 9, 5, 7, 7, 9, 10, 7]),
        new(HoverTune.Off, "Off · keep other sound effects", Cue.Click, []),
    ];

    public static Song Find(HoverTune id) => Songs.First(song => song.Id == id);
    public static IReadOnlyList<Song> Menu { get; } = Songs.OrderBy(s => s.Id != HoverTune.Off)
        .ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private static readonly Song[] Playable = Songs.Where(s => s.Length > 0).ToArray();

    public static HoverTune AtStartup(AppSettings saved, Random random) =>
        !saved.RandomizeTune || saved.Tune == HoverTune.Off ? saved.Tune : Playable[random.Next(Playable.Length)].Id;
}
