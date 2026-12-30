using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OfacMatch.Screening;

/// <summary>Suggested values for <see cref="EvidenceItem.Kind"/>. Any other text may be used.</summary>
public static class EvidenceKinds
{
    /// <summary>The answer of a screening system.</summary>
    public const string ScreeningResponse = "screening response";

    /// <summary>A document that shows who owns the party.</summary>
    public const string OwnershipDocument = "ownership document";

    /// <summary>A passport, a national ID card or another identity document.</summary>
    public const string IdentityDocument = "identity document";

    /// <summary>A note in your own system.</summary>
    public const string InternalNote = "internal note";

    /// <summary>A source outside the firm, for example a web page or a public register.</summary>
    public const string OutsideSource = "outside source";
}

/// <summary>
/// A document or other source a reviewer relied on, added to a review (<see cref="ScreeningReview.Evidence"/>). The
/// record keeps what it is, where the firm keeps it and, when given, the hash of the file. The file itself is never
/// stored in the record or sent anywhere.
/// </summary>
/// <remarks>
/// The hash proves that a file is the same one the reviewer had. Keeping that file, and being able to find it from the
/// reference, stays with the firm. The description and the reference are stored as given, also when the record hashes the
/// searched details (<see cref="QueryHashing"/>), so do not put personal data in them that the record must not hold.
/// </remarks>
public sealed class EvidenceItem
{
    private string? _sha256;
    private string? _verificationMethod;

    /// <summary>Creates an evidence item.</summary>
    /// <param name="kind">What kind of evidence it is, for example one of <see cref="EvidenceKinds"/>. Any text.</param>
    /// <param name="description">What it is, for example "Company registry extract".</param>
    /// <param name="reference">Where the firm keeps it: a document number or a link.</param>
    /// <exception cref="ArgumentException">An argument is null or empty.</exception>
    public EvidenceItem(string kind, string description, string reference)
    {
        Kind = Guard.NotEmpty(kind, nameof(kind)).Trim();
        Description = Guard.NotEmpty(description, nameof(description)).Trim();
        Reference = Guard.NotEmpty(reference, nameof(reference)).Trim();
    }

    /// <summary>What kind of evidence it is.</summary>
    public string Kind { get; }

    /// <summary>What it is.</summary>
    public string Description { get; }

    /// <summary>Where the firm keeps it.</summary>
    public string Reference { get; }

    /// <summary>
    /// The SHA-256 of the file's bytes, 64 hexadecimal characters (stored in lower case): the value <c>sha256sum</c> gives.
    /// Null when there is no file, for example for a web page or a note in a system.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not 64 hexadecimal characters.</exception>
    public string? Sha256
    {
        get => _sha256;
        set
        {
            var text = value?.Trim();
            if (!string.IsNullOrEmpty(text) && !IsSha256(text!))
            {
                throw new ArgumentException("The SHA-256 must be 64 hexadecimal characters.", nameof(value));
            }

            _sha256 = string.IsNullOrEmpty(text) ? null : text!.ToLowerInvariant();
        }
    }

    /// <summary>When the firm obtained it; null when not given.</summary>
    public DateTimeOffset? ObtainedAtUtc { get; set; }

    /// <summary>
    /// How the firm checked that it is genuine, for example "original seen", "certified copy" or "checked with the
    /// issuer"; null when not given.
    /// </summary>
    public string? VerificationMethod
    {
        get => _verificationMethod;
        set => _verificationMethod = string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
    }

    /// <summary>When the firm checked it, which can be another day than <see cref="ObtainedAtUtc"/>; null when not given.</summary>
    public DateTimeOffset? VerifiedAtUtc { get; set; }

    /// <summary>Creates an item for a file and works out its <see cref="Sha256"/>. The file is only read.</summary>
    /// <param name="path">The file.</param>
    /// <param name="kind">As for the constructor.</param>
    /// <param name="description">As for the constructor.</param>
    /// <param name="reference">As for the constructor. The path is not stored, because it often holds a user name.</param>
    /// <exception cref="ArgumentException">An argument is null or empty.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static EvidenceItem FromFile(string path, string kind, string description, string reference)
    {
        Guard.NotEmpty(path, nameof(path));
        var item = new EvidenceItem(kind, description, reference);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sha = SHA256.Create();
        var hex = new StringBuilder(64);
        foreach (var b in sha.ComputeHash(file))
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        item.Sha256 = hex.ToString();
        return item;
    }

    // As the record stores it: a copy, so a later change to the caller's object cannot make the record differ from its hash.
    internal EvidenceItem Copy() => new(Kind, Description, Reference)
    {
        Sha256 = Sha256,
        ObtainedAtUtc = ObtainedAtUtc?.ToUniversalTime(),
        VerificationMethod = VerificationMethod,
        VerifiedAtUtc = VerifiedAtUtc?.ToUniversalTime(),
    };

    // The optional fields are written only when given.
    internal JsonObject ToNode()
    {
        var node = new JsonObject().Add("kind", Kind).Add("description", Description).Add("reference", Reference);
        if (Sha256 is not null)
        {
            node.Add("sha256", Sha256);
        }

        if (ObtainedAtUtc is not null)
        {
            node.Add("obtainedAtUtc", ObtainedAtUtc);
        }

        if (VerificationMethod is not null)
        {
            node.Add("verificationMethod", VerificationMethod);
        }

        if (VerifiedAtUtc is not null)
        {
            node.Add("verifiedAtUtc", VerifiedAtUtc);
        }

        return node;
    }

    /// <summary>The evidence of a stored review; empty when it has none, null when it is not shaped like evidence.</summary>
    internal static IReadOnlyList<EvidenceItem>? Read(JsonObject review)
    {
        if (review["evidence"] is null or JsonValue { Kind: JsonValueKind.Null })
        {
            return Array.Empty<EvidenceItem>();
        }

        if (review["evidence"] is not JsonArray list)
        {
            return null;
        }

        var items = list.Items.Select(ReadItem).OfType<EvidenceItem>().ToList();
        return items.Count == list.Items.Count ? items : null;
    }

    private static EvidenceItem? ReadItem(JsonNode node)
    {
        if (node is not JsonObject item
            || item.GetString("kind") is not { } kind || string.IsNullOrWhiteSpace(kind)
            || item.GetString("description") is not { } description || string.IsNullOrWhiteSpace(description)
            || item.GetString("reference") is not { } reference || string.IsNullOrWhiteSpace(reference)
            || !Optional(item, "sha256", IsSha256)
            || !Optional(item, "obtainedAtUtc", IsTime)
            || !Optional(item, "verificationMethod", _ => true)
            || !Optional(item, "verifiedAtUtc", IsTime))
        {
            return null;
        }

        return new EvidenceItem(kind, description, reference)
        {
            Sha256 = item.GetString("sha256"),
            ObtainedAtUtc = Time(item, "obtainedAtUtc"),
            VerificationMethod = item.GetString("verificationMethod"),
            VerifiedAtUtc = Time(item, "verifiedAtUtc"),
        };
    }

    private static bool Optional(JsonObject item, string name, Func<string, bool> isValid) =>
        item[name] is null or JsonValue { Kind: JsonValueKind.Null } || (item.GetString(name) is { } text && isValid(text));

    private static bool IsTime(string text) => ScreeningRecordVerifier.TryParseTime(text, out _);

    private static DateTimeOffset? Time(JsonObject item, string name) =>
        ScreeningRecordVerifier.TryParseTime(item.GetString(name), out var time) ? time : null;

    private static bool IsSha256(string text) =>
        text.Length == 64 && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
}
