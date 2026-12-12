namespace GameLibrary.Domain.Policies;

/// <summary>Plain-language durations for explanations.</summary>
public static class Elapsed
{
    /// <summary>"3 days", "8 months", "2 years". Months and years are rounded to the nearest whole one.</summary>
    public static string Span(TimeSpan elapsed) => elapsed.TotalDays switch
    {
        < 2 => "a day",
        < 45 => $"{(int)elapsed.TotalDays} days",
        < 548 when Math.Round(elapsed.TotalDays / 30.44) < 12 => Count((int)Math.Round(elapsed.TotalDays / 30.44), "month"),
        _ => Count(Math.Max(1, (int)Math.Round(elapsed.TotalDays / 365.25)), "year"),
    };

    private static string Count(int count, string unit) => count == 1 ? $"a {unit}" : $"{count} {unit}s";

    /// <summary>"today", "yesterday", "3 days ago".</summary>
    public static string Ago(TimeSpan elapsed) => elapsed.TotalDays switch
    {
        < 1 => "today",
        < 2 => "yesterday",
        _ => $"{Span(elapsed)} ago",
    };
}
