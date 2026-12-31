using System.Globalization;

namespace OfacMatch.Desk.Storage;

/// <summary>Times as fixed-width ISO 8601 UTC text, the same form OfacMatch writes in its records.</summary>
public static class Utc
{
    public static string Iso(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static DateTimeOffset Parse(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    public static bool TryParse(string? text, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);

    /// <summary>For pages: "2026-12-09 16:30 UTC".</summary>
    public static string Show(string? text) =>
        TryParse(text, out var t) ? t.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC" : "";

    public static string Show(DateTimeOffset time) => Show(Iso(time));

    /// <summary>For pages: the first 12 characters of a hash.</summary>
    public static string Short(string? hash) => hash is { Length: > 12 } ? hash[..12] + "…" : hash ?? "";

    /// <summary>For pages: "2026-12-09".</summary>
    public static string Day(string? text) =>
        TryParse(text, out var t) ? t.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
}
