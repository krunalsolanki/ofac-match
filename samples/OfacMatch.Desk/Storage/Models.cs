namespace OfacMatch.Desk.Storage;

// Documents kept in the LiteDB file. Times are kept as ISO 8601 UTC text (see Utc.Iso), which sorts correctly as
// text and is never changed to local time on the way in or out.

/// <summary>A customer and the details that are screened.</summary>
public sealed class Customer
{
    /// <summary>The bank's own customer number, for example CUST-000201.</summary>
    public string Id { get; set; } = "";

    public string? AccountId { get; set; }

    public string Name { get; set; } = "";

    /// <summary>"Individual" or "Entity", or null to screen every entry type.</summary>
    public string? Type { get; set; }

    /// <summary>Full date of birth as yyyy-MM-dd, when known.</summary>
    public string? DateOfBirth { get; set; }

    public int? YearOfBirth { get; set; }

    /// <summary>Address country.</summary>
    public string? Country { get; set; }

    public string? Nationality { get; set; }

    public string? Email { get; set; }

    /// <summary>Passport, tax ID, company registration and other ID numbers. The first is screened as the ID number, the rest as other ID numbers.</summary>
    public List<string> IdNumbers { get => _idNumbers; set => _idNumbers = value ?? []; }

    private List<string> _idNumbers = [];

    /// <summary>Where each screened detail came from (field name to source), kept in every record.</summary>
    public List<DataSource> DataSources { get; set; } = [];

    public string CreatedAtUtc { get; set; } = "";

    public string? UpdatedAtUtc { get; set; }
}

public sealed class DataSource
{
    public string Field { get; set; } = "";

    public string Source { get; set; } = "";
}

/// <summary>One screening record, kept exactly as OfacMatch wrote it, with a few fields copied out for lists and look-ups.</summary>
public sealed class StoredRecord
{
    /// <summary>Customer id and sequence, for example CUST-000201/0003.</summary>
    public string Id { get; set; } = "";

    public string CustomerId { get; set; } = "";

    /// <summary>1 for the first screening, then 2, 3 and so on.</summary>
    public int Sequence { get; set; }

    public string? Trigger { get; set; }

    public string? TriggerReference { get; set; }

    public string ScreenedAtUtc { get; set; } = "";

    public string? ListDate { get; set; }

    public string ListFingerprint { get; set; } = "";

    public string ScreeningHash { get; set; } = "";

    /// <summary>The record hash after the newest review (the screening hash when there is no review).</summary>
    public string RecordHash { get; set; } = "";

    public string? PreviousRecordHash { get; set; }

    public int MatchCount { get; set; }

    public int ReviewCount { get; set; }

    /// <summary>1 when saved, then one more for each review added. Earlier versions are kept in recordVersions.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The record JSON exactly as OfacMatch wrote it.</summary>
    public string Json { get; set; } = "";

    public static string MakeId(string customerId, int sequence) => $"{customerId}/{sequence:0000}";
}

/// <summary>An earlier version of a record, kept when a review is added. Never changed or removed.</summary>
public sealed class RecordVersion
{
    /// <summary>Record id and version, for example CUST-000201/0001@1.</summary>
    public string Id { get; set; } = "";

    public string RecordId { get; set; } = "";

    public int Version { get; set; }

    public string RecordHash { get; set; } = "";

    public string ReplacedAtUtc { get; set; } = "";

    public string Json { get; set; } = "";
}

/// <summary>
/// One line of the append-only ledger: each record saved and each review added, with the record hash at that moment.
/// The newest line for a record is the "kept record hash" that the record is checked against.
/// </summary>
public sealed class LedgerEntry
{
    public int Id { get; set; }

    public string AtUtc { get; set; } = "";

    /// <summary>"screened", "rescreened", "review added" or "sample loaded".</summary>
    public string Event { get; set; } = "";

    public string CustomerId { get; set; } = "";

    public string RecordId { get; set; } = "";

    public int Version { get; set; }

    public string ScreeningHash { get; set; } = "";

    public string RecordHash { get; set; } = "";

    public string? Note { get; set; }
}

/// <summary>A copy of the OFAC lists that the desk has loaded.</summary>
public sealed class ListCopy
{
    /// <summary>The list fingerprint (OfacMatch's combined hash of the files).</summary>
    public string Id { get; set; } = "";

    public string? ListDate { get; set; }

    public string? DownloadedAtUtc { get; set; }

    public string FirstLoadedAtUtc { get; set; } = "";

    public string Source { get; set; } = "";

    public int Entries { get; set; }

    public List<FileHash> FileHashes { get; set; } = [];

    /// <summary>The folder where a copy of the files was kept, if any.</summary>
    public string? ArchiveFolder { get; set; }
}

public sealed class FileHash
{
    public string File { get; set; } = "";

    public string Sha256 { get; set; } = "";
}

/// <summary>The institution's screening settings. One document with Id 1.</summary>
public sealed class DeskSettings
{
    public int Id { get; set; } = 1;

    public string InstitutionName { get; set; } = "Example Credit Union";

    /// <summary>The minimum score for a potential match (OfacMatch's MinScore).</summary>
    public double Threshold { get; set; } = 85;

    /// <summary>How many matches each record keeps (the record still counts every match).</summary>
    public int MaxResults { get; set; } = 25;

    public string? ThresholdApprovedBy { get; set; }

    public string? ThresholdApprovedAtUtc { get; set; }

    public string? ThresholdApprovalReference { get; set; }

    /// <summary>The firm's time limit to review a potential match, in US business days; null for none.</summary>
    public int? ReviewTimeLimitBusinessDays { get; set; }

    public List<Reviewer> Reviewers { get; set; } = [];

    public List<ExcludedNameSetting> ExcludedNames { get; set; } = [];

    /// <summary>Removes spaces around the texts and makes an empty optional text null, so records do not get empty texts.</summary>
    public void Clean()
    {
        static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        InstitutionName = Text(InstitutionName) ?? "";
        ThresholdApprovedBy = Text(ThresholdApprovedBy);
        ThresholdApprovalReference = Text(ThresholdApprovalReference);
        foreach (var r in Reviewers)
        {
            (r.Name, r.Role) = (Text(r.Name) ?? "", Text(r.Role) ?? "");
        }

        foreach (var e in ExcludedNames)
        {
            (e.Name, e.Reason, e.ApprovedBy) = (Text(e.Name) ?? "", Text(e.Reason) ?? "", Text(e.ApprovedBy));
        }
    }
}

public sealed class Reviewer
{
    public string Name { get; set; } = "";

    public string Role { get; set; } = "";
}

public sealed class ExcludedNameSetting
{
    public string Name { get; set; } = "";

    public string Reason { get; set; } = "";

    public string? ApprovedBy { get; set; }

    public string? ApprovedAtUtc { get; set; }
}
