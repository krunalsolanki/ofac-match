using System.Globalization;
using System.Text;
using OfacMatch.Data;

namespace OfacMatch.Screening;

/// <summary>
/// A stable fingerprint (SHA-256, lower-case hex) of a potential match: the listed entry's screening-relevant data and
/// the searched data. Save it with a reviewer's decision, and show the match again only when the fingerprint changes.
/// The library stores no decisions.
/// </summary>
/// <remarks>
/// <para>
/// From the entry it uses the entry number, type, lists, primary name, aliases (with their kind and weak flag), weak
/// aliases, identifiers and ID numbers, dates of birth and address countries (and, when a nationality is searched,
/// the listed nationalities; when a full date of birth is searched, every listed date of birth with its approximate
/// marker and range end): the details a reviewer relies on to clear
/// a match. It does not use the remarks text, programs, title or street addresses, the score, the screening options or
/// the version of OfacMatch, so an unrelated change to the list, a new threshold or a new release does not bring a
/// cleared match back. The exception is a release that reads more of what OFAC lists, such as more kinds of ID number
/// (2.8.0): the entries concerned get a new fingerprint once. From the search it uses the name, type, year of birth, country, email, phone, website, crypto
/// address and ID number, and the nationality, full date of birth and other ID numbers when they are given (a search
/// without them has the same fingerprint as before).
/// </para>
/// <para>
/// Text is used as given, except that spaces at the ends are removed, runs of spaces count as one, and ASCII letters are
/// compared without case. No culture-dependent case or Unicode rules are used, so the fingerprint is the same on every
/// .NET version and operating system.
/// </para>
/// </remarks>
public static class MatchFingerprint
{
    /// <summary>The version of the fingerprint recipe. It changes only if the recipe changes, which the changelog will say.</summary>
    public const string RecipeVersion = "ofacmatch-match-v1";

    /// <summary>The fingerprint of a match between <paramref name="entry"/> and the search <paramref name="request"/>.</summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static string Compute(SanctionsEntry entry, ScreeningRequest request)
    {
        Guard.NotNull(entry, nameof(entry));
        Guard.NotNull(request, nameof(request));

        var b = new StringBuilder();
        Add(b, RecipeVersion);

        // The listed entry.
        Add(b, entry.Id.ToString(CultureInfo.InvariantCulture));
        Add(b, entry.Type.ToString());
        AddSet(b, "lists", entry.Lists);
        Add(b, Text(entry.Name));
        AddSet(b, "aliases", entry.Aliases.Select(a => $"{a.Kind}|{(a.IsWeak ? "weak" : "strong")}|{Text(a.Name)}"));
        AddSet(b, "weak", entry.WeakAliases.Select(a => $"{a.Kind}|{Text(a.Name)}"));
        AddSet(b, "ids", entry.Identifiers.Concat(entry.IdNumbers).Select(i => $"{i.Type}|{Text(i.Value)}|{Text(i.Country)}"));
        AddSet(b, "dob", entry.DatesOfBirth.Select(d => d.ToString()));
        AddSet(b, "countries", entry.Countries.Select(Text));

        // The search.
        Add(b, Text(request.Name));
        Add(b, request.Type?.ToString() ?? string.Empty);
        Add(b, request.YearOfBirth?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        Add(b, Text(request.Country));
        Add(b, Text(request.Email));
        Add(b, Text(request.Phone));
        Add(b, Text(request.Website));
        Add(b, Text(request.CryptoAddress));
        Add(b, Text(request.IdNumber));

        // Added after recipe v1 was released: only when a nationality is searched, so every earlier fingerprint stays the same.
        if (request.Nationality is not null)
        {
            Add(b, "nationality");
            Add(b, Text(request.Nationality));
            AddSet(b, "nationalities", entry.Nationalities.Select(Text));
        }

        // Added after recipe v1 was released: only when a full date of birth is searched, so every earlier fingerprint
        // stays the same. Every listed date of birth is included as listed, with approximate dates and ranges.
        if (request.DateOfBirth is DateTime dateOfBirth)
        {
            Add(b, "dateOfBirth");
            Add(b, dateOfBirth.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            AddSet(b, "listedDatesOfBirth", entry.ListedDatesOfBirth.Select(d => d.ToString()));
        }

        // Added after recipe v1 was released: only when other ID numbers are searched, so every earlier fingerprint stays
        // the same. As a set, because their order does not change what is found.
        if (request.SearchedOtherIdNumbers is { Count: > 0 } others)
        {
            AddSet(b, "otherIdNumbers", others.Select(Text));
        }

        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(new UTF8Encoding(false).GetBytes(b.ToString()));
        var hex = new StringBuilder(hash.Length * 2);
        foreach (var x in hash)
        {
            hex.Append(x.ToString("x2", CultureInfo.InvariantCulture));
        }

        return hex.ToString();
    }

    // Each value is written with its length first, so no value can run into the next.
    private static void Add(StringBuilder b, string value) =>
        b.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append(';');

    // A set of values, sorted and without duplicates, so the order OFAC lists them in does not matter.
    private static void AddSet(StringBuilder b, string label, IEnumerable<string> values)
    {
        var sorted = values.Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal).ToList();
        Add(b, label + "#" + sorted.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var v in sorted)
        {
            Add(b, v);
        }
    }

    // Trimmed, runs of white space as one space, ASCII letters in upper case. Deliberately no culture or Unicode tables.
    private static string Text(string? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        var b = new StringBuilder(value.Length);
        var space = false;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                space = true;
                continue;
            }

            if (space)
            {
                b.Append(' ');
                space = false;
            }

            b.Append(ch >= 'a' && ch <= 'z' ? (char)(ch - 32) : ch);
        }

        return b.ToString();
    }
}
