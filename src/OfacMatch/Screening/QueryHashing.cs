using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OfacMatch.Matching;

namespace OfacMatch.Screening;

/// <summary>
/// How a <see cref="ScreeningRecord"/> stores the searched details when they should not be kept as plain text: each
/// field as a SHA-256 hash, or as an HMAC-SHA256 with your own secret key.
/// </summary>
/// <remarks>
/// <para>
/// Each field is normalized the way the screener reads it before hashing, so the same customer data always gives the
/// same hash: the name as its name parts in natural order ("DOE, John" and "john doe" give "JOHN DOE"), the email in
/// lower case, the phone number as digits, the website as host and path, the crypto address and ID number without
/// spaces, dots and dashes, the country trimmed and in upper case (ASCII letters), and the year of birth as digits.
/// The hashed text is the field name, a colon and the normalized value, for example <c>name:JOHN DOE</c>.
/// </para>
/// <para>
/// A plain SHA-256 hash proves what was screened, but anyone who has the record can guess common names or numbers,
/// hash each guess and compare. A secret key (HMAC-SHA256) stops that, as long as the key is kept secret; but then the
/// record can be checked only by someone who holds the key, and a lost key cannot be recovered. Keep the key in a
/// secrets store, not next to the records.
/// </para>
/// </remarks>
public sealed class QueryHashing
{
    private readonly byte[]? _key;

    /// <summary>Plain SHA-256 hashes, which anyone can recompute (and so guess).</summary>
    public QueryHashing()
    {
    }

    /// <summary>HMAC-SHA256 hashes with a secret key, which only a holder of the key can recompute.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="key"/> is shorter than 16 bytes.</exception>
    public QueryHashing(byte[] key)
    {
        Guard.NotNull(key, nameof(key));
        if (key.Length < 16)
        {
            throw new ArgumentException("The key must be at least 16 bytes. Use a random key from a secrets store.", nameof(key));
        }

        _key = (byte[])key.Clone();
    }

    /// <summary>"SHA-256" or "HMAC-SHA256".</summary>
    public string Method => _key is null ? "SHA-256" : "HMAC-SHA256";

    /// <summary>Whether a secret key is used.</summary>
    public bool IsKeyed => _key is not null;

    /// <summary>
    /// The hash (lower-case hex) of one already normalized field value, for example <c>Hash("name", "JOHN DOE")</c>.
    /// Use <see cref="ScreeningRecordQuery.Create"/> to hash a whole request the way a record does.
    /// </summary>
    public string Hash(string field, string normalizedValue)
    {
        Guard.NotNull(field, nameof(field));
        Guard.NotNull(normalizedValue, nameof(normalizedValue));
        var bytes = new UTF8Encoding(false).GetBytes(field + ":" + normalizedValue);
        byte[] hash;
        if (_key is null)
        {
            using var sha = SHA256.Create();
            hash = sha.ComputeHash(bytes);
        }
        else
        {
            using var hmac = new HMACSHA256(_key);
            hash = hmac.ComputeHash(bytes);
        }

        var hex = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return hex.ToString();
    }

    /// <summary>
    /// The match fingerprint as a keyed record stores it. A plain fingerprint is a hash of the listed entry (public) and
    /// the searched data, so it could be guessed like an unkeyed hash; with a key, the record stores
    /// <c>Hash("fingerprint", fingerprint)</c> instead. Without a key, the fingerprint is returned unchanged.
    /// </summary>
    public string ProtectFingerprint(string fingerprint)
    {
        Guard.NotNull(fingerprint, nameof(fingerprint));
        return _key is null ? fingerprint : Hash("fingerprint", fingerprint);
    }

    internal static string NormalizeName(string name) => string.Join(" ", NameNormalizer.Tokenize(NameNormalizer.ToNaturalOrder(name)));

    internal static string? NormalizeEmail(string? value) => value is null ? null : IdentifierNormalizer.Email(value) ?? value.Trim();

    internal static string? NormalizePhone(string? value) => value is null ? null : IdentifierNormalizer.Phone(value) ?? value.Trim();

    internal static string? NormalizeWebsite(string? value) =>
        value is null ? null : IdentifierNormalizer.Website(value) is { } site ? IdentifierNormalizer.WebsiteKey(site) : value.Trim();

    internal static string? NormalizeCrypto(string? value) => value is null ? null : IdentifierNormalizer.Crypto(value) ?? value.Trim();

    internal static string? NormalizeIdNumber(string? value) => value is null ? null : IdentifierNormalizer.IdNumber(value) ?? value.Trim();

    // Trimmed, runs of white space as one space, ASCII letters in upper case: how the screener compares countries.
    internal static string? NormalizeCountry(string? value)
    {
        if (value is null)
        {
            return null;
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
