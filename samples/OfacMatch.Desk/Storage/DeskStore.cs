using LiteDB;

namespace OfacMatch.Desk.Storage;

/// <summary>
/// The desk's data, in one LiteDB file (an embedded document store; no database server). Records are kept exactly as
/// OfacMatch wrote them. A record is replaced only when a review is added, and the version before is kept. Every
/// change also adds a line to the ledger, which is never changed.
/// </summary>
public sealed class DeskStore : IDisposable
{
    private readonly LiteDatabase _db;
    private readonly object _write = new();

    public DeskStore(string databaseFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(databaseFile));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        DatabaseFile = Path.GetFullPath(databaseFile);

        // LiteDB's shared global mapper builds each type's mapping on first use, which is not safe when two threads
        // do it at once. This store has its own mapper, and every type is mapped here, before anything else runs.
        // Texts are kept exactly as they are: by default LiteDB trims them and turns an empty text into null.
        var mapper = new BsonMapper { TrimWhitespace = false, EmptyStringToNull = false };
        mapper.ToDocument(new Customer());
        mapper.ToDocument(new StoredRecord());
        mapper.ToDocument(new RecordVersion());
        mapper.ToDocument(new LedgerEntry());
        mapper.ToDocument(new ListCopy());
        mapper.ToDocument(new DeskSettings());
        // Ordinal collation: customer numbers that differ only in upper and lower case are different customers.
        // The collation is fixed when the file is created.
        _db = new LiteDatabase(new ConnectionString
        {
            Filename = DatabaseFile,
            Connection = ConnectionType.Direct,
            Collation = new Collation(System.Globalization.CultureInfo.InvariantCulture.LCID, System.Globalization.CompareOptions.Ordinal),
        }, mapper);
        Records.EnsureIndex(r => r.CustomerId);
        Versions.EnsureIndex(v => v.RecordId);
        Ledger.EnsureIndex(l => l.RecordId);
        Ledger.EnsureIndex(l => l.CustomerId);
    }

    public string DatabaseFile { get; }

    private ILiteCollection<Customer> Customers => _db.GetCollection<Customer>("customers");

    private ILiteCollection<StoredRecord> Records => _db.GetCollection<StoredRecord>("records");

    private ILiteCollection<RecordVersion> Versions => _db.GetCollection<RecordVersion>("recordVersions");

    private ILiteCollection<LedgerEntry> Ledger => _db.GetCollection<LedgerEntry>("ledger");

    private ILiteCollection<ListCopy> Lists => _db.GetCollection<ListCopy>("listCopies");

    private ILiteCollection<DeskSettings> SettingsCollection => _db.GetCollection<DeskSettings>("settings");

    public bool IsEmpty => Customers.Count() == 0 && Records.Count() == 0;

    // Customers

    public Customer? GetCustomer(string id) => Customers.FindById(id);

    public List<Customer> AllCustomers() => Customers.FindAll().OrderBy(c => c.Id, StringComparer.Ordinal).ToList();

    public void SaveCustomer(Customer customer)
    {
        lock (_write)
        {
            Customers.Upsert(customer);
        }
    }

    // Records

    public StoredRecord? GetRecord(string id) => Records.FindById(id);

    public List<StoredRecord> RecordsFor(string customerId) =>
        Records.Find(r => r.CustomerId == customerId).OrderBy(r => r.Sequence).ToList();

    public List<StoredRecord> AllRecords() =>
        Records.FindAll().OrderBy(r => r.CustomerId, StringComparer.Ordinal).ThenBy(r => r.Sequence).ToList();

    public StoredRecord? LatestRecord(string customerId) =>
        Records.Find(r => r.CustomerId == customerId).OrderByDescending(r => r.Sequence).FirstOrDefault();

    /// <summary>
    /// Saves a new record as the customer's next one. <paramref name="build"/> gets the latest record (or null) inside
    /// the write lock, so two screenings of the same customer can't both take the same place in the chain. When
    /// <paramref name="customer"/> is given, the customer's details are saved together with the record or not at all.
    /// </summary>
    public StoredRecord AddRecord(string customerId, Func<StoredRecord?, StoredRecord> build, string ledgerEvent, string? note = null, Customer? customer = null)
    {
        lock (_write)
        {
            var latest = LatestRecord(customerId);

            // A new record after a deleted or changed one would hide the problem, so it is refused.
            var stored = Records.Find(r => r.CustomerId == customerId).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            if (LedgerForCustomer(customerId).FirstOrDefault(l => l.RecordId is { Length: > 0 } && !stored.Contains(l.RecordId)) is { } missing)
            {
                throw new InvalidOperationException($"Record {missing.RecordId} is in the ledger but missing from the store, so nothing was added. See the Evidence page.");
            }

            if (latest is not null)
            {
                RequireKeptHash(latest);
            }

            var record = build(latest);
            record.CustomerId = customerId;
            record.Sequence = (latest?.Sequence ?? 0) + 1;
            record.Id = StoredRecord.MakeId(customerId, record.Sequence);
            record.Version = 1;
            InTransaction(() =>
            {
                if (customer is not null)
                {
                    Customers.Upsert(customer);
                }

                Records.Insert(record);
                AppendLedger(record, ledgerEvent, note);
            });
            return record;
        }
    }

    /// <summary>Replaces a record with a newer version of itself (a review added); the version before is kept.</summary>
    public StoredRecord ReplaceRecord(string recordId, int expectedVersion, Func<StoredRecord, StoredRecord> update, string ledgerEvent, string? note = null)
    {
        lock (_write)
        {
            var current = Records.FindById(recordId) ?? throw new InvalidOperationException($"Record {recordId} was not found.");
            if (current.Version != expectedVersion)
            {
                throw new InvalidOperationException("Someone else changed this record since you opened it. Open it again and repeat the review.");
            }

            RequireKeptHash(current);

            // The new version is made first: when it is refused, nothing has been written.
            var updated = update(current);
            updated.Id = current.Id;
            updated.CustomerId = current.CustomerId;
            updated.Sequence = current.Sequence;
            updated.Version = current.Version + 1;
            InTransaction(() =>
            {
                Versions.Insert(new RecordVersion
                {
                    Id = $"{current.Id}@{current.Version}",
                    RecordId = current.Id,
                    Version = current.Version,
                    RecordHash = current.RecordHash,
                    ReplacedAtUtc = Utc.Iso(DateTimeOffset.UtcNow),
                    Json = current.Json,
                });
                Records.Update(updated);
                AppendLedger(updated, ledgerEvent, note);
            });
            return updated;
        }
    }

    // The record must be the one the ledger kept: not an older copy, and not one with a review removed.
    private void RequireKeptHash(StoredRecord record)
    {
        var kept = KeptHash(record.Id);
        var hash = OfacMatch.Screening.ScreeningRecordVerifier.Verify(record.Json).RecordHash;
        if (kept is null || kept.Version != record.Version || !string.Equals(kept.RecordHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Record {record.Id} is not the one kept in the ledger: it was changed, or it is an older copy. Nothing was added. See the Evidence page.");
        }
    }

    // All the writes of one change are saved together or not at all.
    private void InTransaction(Action write)
    {
        _db.BeginTrans();
        try
        {
            write();
            _db.Commit();
        }
        catch (LiteException ex)
        {
            _db.Rollback();
            throw new InvalidOperationException($"The change could not be saved, so nothing was changed: {ex.Message}", ex);
        }
        catch
        {
            _db.Rollback();
            throw;
        }
    }

    public RecordVersion? GetVersion(string recordId, int version) => Versions.FindById($"{recordId}@{version}");

    public List<RecordVersion> VersionsOf(string recordId) =>
        Versions.Find(v => v.RecordId == recordId).OrderBy(v => v.Version).ToList();

    public List<RecordVersion> AllVersions() =>
        Versions.FindAll().OrderBy(v => v.RecordId, StringComparer.Ordinal).ThenBy(v => v.Version).ToList();

    // Ledger

    public List<LedgerEntry> LedgerFor(string recordId) => Ledger.Find(l => l.RecordId == recordId).OrderBy(l => l.Id).ToList();

    public List<LedgerEntry> LedgerForCustomer(string customerId) => Ledger.Find(l => l.CustomerId == customerId).OrderBy(l => l.Id).ToList();

    public List<LedgerEntry> AllLedger() => Ledger.FindAll().OrderBy(l => l.Id).ToList();

    /// <summary>The newest ledger line for a record: the record hash kept outside the record.</summary>
    public LedgerEntry? KeptHash(string recordId) => Ledger.Find(l => l.RecordId == recordId).OrderByDescending(l => l.Id).FirstOrDefault();

    private void AppendLedger(StoredRecord record, string ledgerEvent, string? note) =>
        Ledger.Insert(new LedgerEntry
        {
            AtUtc = Utc.Iso(DateTimeOffset.UtcNow),
            Event = ledgerEvent,
            CustomerId = record.CustomerId,
            RecordId = record.Id,
            Version = record.Version,
            ScreeningHash = record.ScreeningHash,
            RecordHash = record.RecordHash,
            Note = note,
        });

    // List copies

    public ListCopy? GetListCopy(string fingerprint) => Lists.FindById(fingerprint);

    public List<ListCopy> AllListCopies() => Lists.FindAll().OrderBy(l => l.FirstLoadedAtUtc, StringComparer.Ordinal).ToList();

    public void SaveListCopy(ListCopy copy)
    {
        lock (_write)
        {
            Lists.Upsert(copy);
        }
    }

    // Settings

    public DeskSettings GetSettings() => SettingsCollection.FindById(1) ?? new DeskSettings();

    public void SaveSettings(DeskSettings settings, string? note = null)
    {
        lock (_write)
        {
            settings.Id = 1;
            settings.Clean();
            InTransaction(() =>
            {
                SettingsCollection.Upsert(settings);
                if (note is not null)
                {
                    Ledger.Insert(new LedgerEntry { AtUtc = Utc.Iso(DateTimeOffset.UtcNow), Event = "settings saved", Note = note });
                }
            });
        }
    }

    /// <summary>For the tests only: changes a stored record directly, the way someone editing the file would.</summary>
    internal void TamperForTest(string recordId, Func<string, string> change)
    {
        var record = Records.FindById(recordId);
        record.Json = change(record.Json);
        Records.Update(record);
    }

    /// <summary>For the tests only: changes the fields next to a stored record's JSON.</summary>
    internal void ChangeRecordForTest(string recordId, Action<StoredRecord> change)
    {
        var record = Records.FindById(recordId);
        change(record);
        Records.Update(record);
    }

    /// <summary>For the tests only: deletes a record or a customer directly.</summary>
    internal void DeleteForTest(string? recordId = null, string? customerId = null)
    {
        if (recordId is not null) Records.Delete(recordId);
        if (customerId is not null) Customers.Delete(customerId);
    }

    public void Dispose() => _db.Dispose();
}
