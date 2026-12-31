using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using OfacMatch.Desk.Services;
using OfacMatch.Desk.Storage;
using OfacMatch.Screening;

namespace OfacMatch.Desk.Tests;

/// <summary>A desk on a fresh database in a temporary folder, with a small fictional offline list.</summary>
public sealed class TestDesk : IDisposable
{
    public TestDesk(bool withList = false)
    {
        Folder = Path.Combine(Path.GetTempPath(), "ofacmatch-desk-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        string? listFolder = null;
        if (withList)
        {
            listFolder = Path.Combine(Folder, "list");
            Directory.CreateDirectory(listFolder);
            File.WriteAllText(Path.Combine(listFolder, "SDN.CSV"),
                "100,\"DOE, John Michael\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 15 Mar 1970; POB Exampletown, Freedonia; Passport A1234567 (Freedonia).\"\r\n" +
                "102,\"MUHAMMAD, Ahmad\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1965.\"\r\n\u001a");
            File.WriteAllText(Path.Combine(listFolder, "ALT.CSV"), "100,1,\"aka\",\"DOE, Johnny\",-0- \r\n\u001a");
            File.WriteAllText(Path.Combine(listFolder, "ADD.CSV"), "100,1,-0- ,\"Exampletown\",\"Freedonia\",-0- \r\n\u001a");
        }

        Options = new DeskOptions { DataFolder = Folder, OfflineListFolder = listFolder };
        Store = new DeskStore(Options.DatabaseFile);
        Lists = new ListService(Options, Store, NullLogger<ListService>.Instance);
        Desk = new DeskService(Store, Lists);
        Evidence = new EvidenceService(Store);
        Sample = new SampleData(Store);
    }

    public string Folder { get; }
    public DeskOptions Options { get; }
    public DeskStore Store { get; }
    public ListService Lists { get; }
    public DeskService Desk { get; }
    public EvidenceService Evidence { get; }
    public SampleData Sample { get; }

    public static string TimelineFolder
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OfacMatch.slnx")))
            {
                dir = dir.Parent;
            }

            return Path.Combine(dir!.FullName, "docs", "sample-record", "timeline");
        }
    }

    public void Dispose()
    {
        Store.Dispose();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public class SampleTimelineTests
{
    private static DateTimeOffset U(int day, int hour, int minute) => new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    // The expected answers in docs/sample-record/timeline/README.md, as "record|entry:status ..." (or "none" when not
    // yet screened). "escalated" is the decision; the README writes it as "escalated, awaiting second review".
    public static TheoryData<string, DateTimeOffset, string, string> Expected => new()
    {
        { "CUST-000201", U(3, 14, 0), "Not yet screened", "none" },
        { "CUST-000201", U(3, 14, 20), "Open", "1|11700:awaiting review 52387:awaiting review" },
        { "CUST-000201", U(3, 15, 0), "Open", "1|11700:escalated 52387:escalated" },
        { "CUST-000201", U(3, 16, 0), "All cleared", "1|11700:cleared 52387:cleared" },
        { "CUST-000201", U(8, 15, 0), "All cleared", "1|11700:cleared 52387:cleared" },
        { "CUST-000201", U(8, 16, 15), "All cleared", "2|52387:cleared" },
        { "CUST-000201", U(15, 12, 0), "All cleared", "4|52387:cleared" },
        { "CUST-000202", U(4, 15, 30), "Open", "1|7221:awaiting review" },
        { "CUST-000202", U(4, 16, 10), "All cleared", "1|7221:cleared" },
        { "CUST-000202", U(9, 12, 0), "All cleared", "2|7221:cleared" },
        { "CUST-000202", U(9, 16, 40), "Open", "3|7221:cleared 59191:awaiting review" },
        { "CUST-000202", U(9, 17, 0), "Open", "3|7221:cleared 59191:escalated" },
        { "CUST-000202", U(10, 12, 0), "Open", "3|7221:cleared 59191:escalated" },
        { "CUST-000202", U(10, 14, 30), "All cleared", "3|7221:cleared 59191:cleared" },
        { "CUST-000202", U(10, 16, 40), "All cleared", "4|7221:cleared 59191:cleared" },
        { "CUST-000203", U(4, 16, 10), "Open", "1|21765:awaiting review 27014:awaiting review 49967:awaiting review" },
        { "CUST-000203", U(4, 16, 30), "Open", "1|21765:escalated 27014:escalated 49967:escalated" },
        { "CUST-000203", U(5, 0, 0), "All cleared", "1|21765:cleared 27014:cleared 49967:cleared" },
        { "CUST-000203", U(10, 14, 30), "All cleared", "3|21765:cleared 27014:cleared 49967:cleared" },
        { "CUST-000203", U(10, 16, 40), "Open", "4|21765:cleared 27014:cleared 49967:awaiting review" },
        { "CUST-000203", U(10, 17, 0), "All cleared", "4|21765:cleared 27014:cleared 49967:cleared" },
        { "CUST-000204", U(5, 13, 50), "Open", "1|44295:awaiting review" },
        { "CUST-000204", U(6, 0, 0), "All cleared", "1|44295:cleared" },
        { "CUST-000204", U(8, 16, 15), "Open", "2|44295:cleared 59318:awaiting review" },
        { "CUST-000204", U(8, 17, 0), "Open", "2|44295:cleared 59318:escalated" },
        { "CUST-000204", U(9, 17, 0), "Open", "3|44295:cleared 59318:escalated" },
        { "CUST-000204", U(15, 12, 0), "Open", "4|44295:cleared 59318:escalated" },
        { "CUST-000205", U(8, 17, 0), "Not yet screened", "none" },
        { "CUST-000205", U(8, 19, 0), "No potential matches", "1|" },
        { "CUST-000205", U(15, 12, 0), "No potential matches", "3|" },
    };

    [Theory]
    [MemberData(nameof(Expected))]
    public void StatusAsOfMatchesTheReadme(string customerId, DateTimeOffset asOf, string summary, string expected)
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);

        var status = StatusRule.At(desk.Store.RecordsFor(customerId), asOf);

        Assert.Equal(summary, status.Summary);
        var actual = status.RecordSequence is int seq
            ? $"{seq}|" + string.Join(" ", status.Matches.OrderBy(m => m.EntryId).Select(m => $"{m.EntryId}:{m.Status}"))
            : "none";
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SampleLoadsEveryRecordAndEverythingVerifies()
    {
        using var desk = new TestDesk();
        var message = desk.Sample.Load(TestDesk.TimelineFolder);

        Assert.Equal("5 customers and 19 records loaded.", message);
        var (records, chains) = desk.Evidence.CheckAll();
        Assert.Equal(19, records.Count);
        Assert.All(records, r => Assert.True(r.Valid, string.Join(" ", r.Problems)));
        Assert.All(chains, c => Assert.True(c.Valid, string.Join(" ", c.Problems)));
        Assert.Equal(2, desk.Store.GetSettings().Reviewers.Count);

        // Loading again adds nothing.
        Assert.StartsWith("0 customers and 0 records loaded", desk.Sample.Load(TestDesk.TimelineFolder));
    }

    [Fact]
    public void AChangedDecisionIsFound()
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);
        var id = StoredRecord.MakeId("CUST-000204", 2);

        desk.Store.TamperForTest(id, json => json.Replace("\"decision\": \"escalated\"", "\"decision\": \"cleared\""));

        var check = desk.Evidence.Check(desk.Store.GetRecord(id)!);
        Assert.False(check.Valid);
        Assert.False(desk.Evidence.CheckChain("CUST-000204").Valid);
    }

    [Fact]
    public void ARemovedReviewIsFoundThroughTheKeptHash()
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);
        var id = StoredRecord.MakeId("CUST-000202", 3);
        var original = desk.Store.GetRecord(id)!;

        // Put back a copy with only the first review: it verifies on its own, but its record hash is not the kept one.
        var reviewOne = desk.Store.AllRecords().Single(r => r.Id == id).Json;
        var withoutLast = ScreeningRecord.AddReview(StripReviews(reviewOne), new ScreeningReview("A. Jones", "Analyst", "escalated", new DateTimeOffset(2026, 12, 9, 16, 50, 0, TimeSpan.Zero)));
        desk.Store.TamperForTest(id, _ => withoutLast);

        var check = desk.Evidence.Check(desk.Store.GetRecord(id)!);
        Assert.False(check.Valid);
        Assert.Contains(check.Problems, p => p.Contains("not the one kept in the ledger", StringComparison.Ordinal));
        Assert.Equal(original.RecordHash, check.KeptHash);
    }

    private static string StripReviews(string json)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        node["reviews"] = new System.Text.Json.Nodes.JsonArray();
        return node.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    [Fact]
    public void EvidencePackHasTheRecordsAndTheSummary()
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);

        var zip = desk.Evidence.BuildPack("CUST-000202", U(9, 17, 0), "Example Credit Union");

        using var archive = new ZipArchive(new MemoryStream(zip));
        var names = archive.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("README.txt", names);
        Assert.Contains("records.csv", names);
        Assert.Contains("ledger.csv", names);
        Assert.Contains("status-as-of.csv", names);
        Assert.Equal(4, names.Count(n => n.StartsWith("records/CUST-000202/", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)));
        using var status = new StreamReader(archive.GetEntry("status-as-of.csv")!.Open());
        var text = status.ReadToEnd();
        Assert.Contains("59191", text);
        Assert.Contains("escalated", text);
        using var readme = new StreamReader(archive.GetEntry("README.txt")!.Open());
        Assert.Contains("every record verified", readme.ReadToEnd());
    }
}

public class DeskFlowTests
{
    private static CustomerInput John() => new()
    {
        CustomerId = "CUST-1",
        AccountId = "CHK-1",
        Name = "John Michael Doe",
        Type = "Individual",
        DateOfBirth = "1985-02-01",
        Country = "United States",
        Source = "Account opening form",
        Reference = "Application 1",
    };

    [Fact]
    public async Task OnboardReviewAndRescreenMakeAValidChain()
    {
        using var desk = new TestDesk(withList: true);
        desk.Store.SaveSettings(new DeskSettings { Reviewers = [new Reviewer { Name = "A. Jones", Role = "Analyst" }] });

        var first = await desk.Desk.OnboardAsync(John());
        Assert.Equal(1, first.Sequence);
        Assert.Equal("onboarding", first.Trigger);
        Assert.True(first.MatchCount >= 1);

        var reviewed = desk.Desk.AddReview(first.Id, first.Version, "A. Jones", "Analyst", ScreeningDecisions.Cleared,
            "Born in 1985; the listed person in 1970.", [100], null, null, null);
        Assert.Equal(2, reviewed.Version);
        Assert.Single(desk.Store.VersionsOf(first.Id));
        Assert.True(desk.Evidence.Check(reviewed).Valid);

        var second = await desk.Desk.RescreenAsync("CUST-1", ScreeningTriggers.PeriodicRescreen, "Test");
        Assert.Equal(2, second.Sequence);
        Assert.Equal(first.ScreeningHash, second.PreviousRecordHash);
        Assert.True(desk.Evidence.CheckChain("CUST-1").Valid);

        // Entry 100 is unchanged, so its decision carries over.
        var status = StatusRule.At(desk.Store.RecordsFor("CUST-1"), DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(StatusRule.Cleared, status.Matches.Single(m => m.EntryId == 100).Status);
        Assert.Equal(1, status.Matches.Single(m => m.EntryId == 100).CarriedFrom);
    }

    [Fact]
    public async Task AReviewOnAnOutOfDateVersionIsRefused()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Escalated, "Same name.", [100], null, null, null);

        Assert.Throws<InvalidOperationException>(() =>
            desk.Desk.AddReview(first.Id, 1, "B. Lee", "Analyst", ScreeningDecisions.Cleared, "Different person.", [100], null, null, null));
    }

    [Fact]
    public async Task ADuplicateCustomerAndAReviewWithoutReasonAreRefused()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());

        await Assert.ThrowsAsync<InputException>(() => desk.Desk.OnboardAsync(John()));
        Assert.Throws<InputException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, " ", [100], null, null, null));
    }

    [Fact]
    public async Task ACustomerFileOnboardsNewCustomersAndRescreensKnownOnes()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(John());
        var rows = CustomerFile.Read(
            "customerId,name,yearOfBirth,country\n" +
            "CUST-1,John Michael Doe,1985,United States\n" +
            "CUST-2,\"Smith, Anna\",1990,United States\n" +
            ",No Number,,\n" +
            "CUST-3,Bad Year,19x0,\n");

        var results = await desk.Desk.ScreenFileAsync(rows);

        Assert.Equal("periodic rescreen", results[0].Record!.Trigger);
        Assert.Equal(2, results[0].Record!.Sequence);
        Assert.Equal("onboarding", results[1].Record!.Trigger);
        Assert.Equal("Smith, Anna", desk.Store.GetCustomer("CUST-2")!.Name);
        Assert.NotNull(results[2].Error);
        Assert.NotNull(results[3].Error);
        Assert.Null(desk.Store.GetCustomer("CUST-3"));
    }

    [Fact]
    public async Task ARefusedReviewLeavesNothingBehindAndALaterReviewWorks()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());

        // A decision time before the screening is refused by OfacMatch.
        Assert.Throws<InputException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared,
            "Too early.", [100], DateTimeOffset.UtcNow.AddDays(-30), null, null));
        Assert.Empty(desk.Store.VersionsOf(first.Id));

        var reviewed = desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [100], null, null, null);
        Assert.Equal(2, reviewed.Version);
        Assert.True(desk.Evidence.Check(reviewed).Valid);
    }

    [Fact]
    public async Task ADeletedNewestRecordOrCustomerIsFound()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(John());
        var second = await desk.Desk.RescreenAsync("CUST-1", ScreeningTriggers.PeriodicRescreen, "Test");

        desk.Store.DeleteForTest(recordId: second.Id);
        Assert.Contains(desk.Evidence.CheckChain("CUST-1").Problems, p => p.Contains("missing from the store", StringComparison.Ordinal));

        desk.Store.DeleteForTest(customerId: "CUST-1");
        var (_, chains) = desk.Evidence.CheckAll();
        Assert.Contains(chains, c => c.CustomerId == "CUST-1" && !c.Valid);
    }

    [Fact]
    public async Task ACustomerFileKeepsDetailsItLeavesOut()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(John());

        var results = await desk.Desk.ScreenFileAsync(CustomerFile.Read("customerId,name\nCUST-1,John Michael Doe\n"));

        var customer = desk.Store.GetCustomer("CUST-1")!;
        Assert.Equal("1985-02-01", customer.DateOfBirth);
        Assert.Equal("Individual", customer.Type);
        Assert.Equal("CHK-1", customer.AccountId);
        Assert.Contains("\"sameQuery\": true", results[0].Record!.Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CustomerNumbersDifferingInCaseAreDifferentCustomers()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(John());
        var lower = John();
        lower.CustomerId = "cust-1";

        var record = await desk.Desk.OnboardAsync(lower);

        Assert.Equal("cust-1", record.CustomerId);
        Assert.Equal(1, record.Sequence);
        Assert.Equal(2, desk.Store.AllCustomers().Count);
    }

    [Fact]
    public void ABackdatedDecisionIsMarked()
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);

        // The sample reviews were entered on 15 December, after the decision times they carry.
        var status = StatusRule.At(desk.Store.RecordsFor("CUST-000202"), new DateTimeOffset(2026, 12, 9, 17, 0, 0, TimeSpan.Zero));
        Assert.True(status.Matches.Single(m => m.EntryId == 59191).RecordedAfter(status.AsOf));
    }

    [Fact]
    public async Task ACustomerIsFoundByAnyOfItsIdNumbers()
    {
        using var desk = new TestDesk(withList: true);
        var record = await desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "CUST-9", Name = "Peter Quill", IdNumbers = "ZZ-77001; a 1234567; ZZ-77001;", Source = "Passport" });

        Assert.Equal(1, record.MatchCount);
        Assert.Contains("\"matchedBy\": \"Identifier\"", record.Json, StringComparison.Ordinal);
        Assert.Equal(["ZZ-77001", "a 1234567"], desk.Store.GetCustomer("CUST-9")!.IdNumbers);
        Assert.Equal(["name", "idNumber", "otherIdNumbers"], desk.Store.GetCustomer("CUST-9")!.DataSources.Select(d => d.Field));

        // A file without the column keeps the numbers; a file with it replaces them.
        var kept = await desk.Desk.ScreenFileAsync(CustomerFile.Read("customerId,name\nCUST-9,Peter Quill\n"));
        Assert.Contains("\"sameQuery\": true", kept[0].Record!.Json, StringComparison.Ordinal);
        var replaced = await desk.Desk.ScreenFileAsync(CustomerFile.Read("customerId,name,idNumber,idNumbers\nCUST-9,Peter Quill,ZZ-88001,ZZ-88002; ZZ-88003\n"));
        Assert.Equal(0, replaced[0].Record!.MatchCount);
        Assert.Equal(["ZZ-88001", "ZZ-88002", "ZZ-88003"], desk.Store.GetCustomer("CUST-9")!.IdNumbers);
        Assert.True(desk.Evidence.CheckChain("CUST-9").Valid);
    }

    [Theory]
    [InlineData("n/a")]
    [InlineData("ZZ-77001; 12")]
    public async Task AnIdNumberThatCannotBeReadIsRefusedAndNothingIsSaved(string numbers)
    {
        using var desk = new TestDesk(withList: true);
        await Assert.ThrowsAsync<InputException>(() => desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "CUST-9", Name = "Peter Quill", IdNumbers = numbers }));
        await Assert.ThrowsAsync<InputException>(() => desk.Desk.LookUpAsync(new CustomerInput { Name = "Peter Quill", IdNumbers = string.Join(";", Enumerable.Range(10000, 22)) }));
        Assert.Null(desk.Store.GetCustomer("CUST-9"));

        await desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "CUST-9", Name = "Peter Quill", IdNumbers = "ZZ-77001" });
        var row = Assert.Single(await desk.Desk.ScreenFileAsync([new CustomerInput { CustomerId = "CUST-9", Name = "Peter Quill", IdNumbers = numbers }]));
        Assert.NotNull(row.Error);
        Assert.Equal(["ZZ-77001"], desk.Store.GetCustomer("CUST-9")!.IdNumbers);
    }

    [Fact]
    public async Task TheDocumentsOfAReviewAreInTheRecordAndThePack()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("passport"u8));
        var passport = new EvidenceInput { Description = "Passport copy, \"page 2\"", Reference = "DOC-17", Sha256 = hash, VerificationMethod = "original seen", VerifiedAt = DateTimeOffset.UtcNow };

        var reviewed = desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [100], null, null, null, [passport]);

        var check = desk.Evidence.Check(reviewed);
        Assert.True(check.Valid);
        Assert.Empty(check.Warnings);
        var line = Assert.Single(EvidenceService.EvidenceIn(reviewed.Json));
        Assert.Equal(("1", "identity document", "DOC-17", hash.ToLowerInvariant()), (line.Review, line.Kind, line.Reference, line.Sha256));
        Assert.True(EvidenceService.CompareFile(check, "scan.pdf", hash).Found);
        Assert.False(EvidenceService.CompareFile(check, "scan.pdf", new string('0', 64)).Found);
        Assert.False(EvidenceService.CompareFile(check with { Valid = false }, "scan.pdf", hash).Found);

        using var archive = new ZipArchive(new MemoryStream(desk.Evidence.BuildPack("CUST-1", DateTimeOffset.UtcNow, "Example")));
        using var csv = new StreamReader(archive.GetEntry("evidence.csv")!.Open());
        Assert.Contains("CUST-1/0001,CUST-1,1,identity document,\"Passport copy, \"\"page 2\"\"\",DOC-17," + hash.ToLowerInvariant(), csv.ReadToEnd());

        desk.Store.TamperForTest(first.Id, json => json.Replace("DOC-17", "DOC-18"));
        Assert.False(desk.Evidence.Check(desk.Store.GetRecord(first.Id)!).Valid);
    }

    [Fact]
    public async Task ADocumentThatIsNotCompleteIsRefusedAndTheReviewIsNotSaved()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        InputException Refused(params EvidenceInput[] evidence) => Assert.Throws<InputException>(() =>
            desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [100], null, null, null, evidence));
        EvidenceInput Good() => new() { Description = "Passport copy", Reference = "DOC-17" };

        Assert.StartsWith("Document 2: give the kind", Refused(Good(), new EvidenceInput { Description = "Passport copy" }).Message);
        var badHash = Good();
        badHash.Sha256 = "abc";
        Assert.StartsWith("Document 1: ", Refused(badHash).Message);
        var future = Good();
        future.VerifiedAt = DateTimeOffset.UtcNow.AddHours(1);
        Assert.Contains("future", Refused(future).Message);
        Assert.Contains("at most 20", Refused(Enumerable.Range(0, 21).Select(_ => Good()).ToArray()).Message);
        Assert.Equal(0, desk.Store.GetRecord(first.Id)!.ReviewCount);
    }

    [Fact]
    public async Task ALabelIsNotAReasonToClearButCanGoWithAnotherDecision()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());

        var ex = Assert.Throws<InputException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "False positive", [100], null, null, null));
        Assert.Contains("is a label, not a reason", ex.Message);
        Assert.Equal(1, desk.Store.GetRecord(first.Id)!.Version);

        Assert.Equal(2, desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Escalated, "TBD", [100], null, null, null).Version);
    }

    [Fact]
    public void WarningsOfTheSampleAreShownAndDoNotMakeARecordInvalid()
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);
        var (records, _) = desk.Evidence.CheckAll("CUST-000202");
        Assert.All(records, r => Assert.True(r.Valid && r.Warnings.Count == 1));

        using var archive = new ZipArchive(new MemoryStream(desk.Evidence.BuildPack("CUST-000202", DateTimeOffset.UtcNow, "Example")));
        using var csv = new StreamReader(archive.GetEntry("records.csv")!.Open());
        Assert.Contains("The list was loaded at", csv.ReadToEnd());
        using var readme = new StreamReader(archive.GetEntry("README.txt")!.Open());
        Assert.Contains("Warnings: 4 records have a point to look at.", readme.ReadToEnd());
    }

    private static string PackText(byte[] pack, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(pack));
        using var reader = new StreamReader(archive.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task SavingTheSettingsDoesNotBreakTheCheckAndThePackHasTheWholeLedger()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(John());
        desk.Store.SaveSettings(desk.Store.GetSettings(), "threshold 85");

        var (records, chains) = desk.Evidence.CheckAll();
        Assert.True(records.All(r => r.Valid) && chains.All(c => c.Valid));
        Assert.Contains("settings saved", PackText(desk.Evidence.BuildPack(null, DateTimeOffset.UtcNow, "Example"), "ledger.csv"));

        // The lines of a deleted customer stay in the ledger of the pack.
        desk.Store.DeleteForTest(recordId: "CUST-1/0001", customerId: "CUST-1");
        Assert.Equal(3, PackText(desk.Evidence.BuildPack(null, DateTimeOffset.UtcNow, "Example"), "ledger.csv").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("reviews: null")]
    [InlineData("reviews: [{}]")]
    [InlineData("time")]
    public async Task ARecordThatCannotBeReadIsAProblemAndDoesNotStopThePack(string change)
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        desk.Store.TamperForTest(first.Id, json => change switch
        {
            "reviews: null" => json.Replace("\"reviews\": []", "\"reviews\": null"),
            "reviews: [{}]" => json.Replace("\"reviews\": []", "\"reviews\": [{}]"),
            "time" => json.Replace(first.ScreenedAtUtc, "yesterday"),
            _ => change,
        });

        var record = desk.Store.GetRecord(first.Id)!;
        Assert.False(desk.Evidence.Check(record).Valid);
        var status = StatusRule.At([record], DateTimeOffset.UtcNow);
        Assert.Equal((true, "Unreadable record"), (status.Open, status.Summary));
        var pack = desk.Evidence.BuildPack(null, DateTimeOffset.UtcNow, "Example");
        Assert.Contains("PROBLEM", PackText(pack, "records.csv"));
        Assert.Contains("Unreadable record", PackText(pack, "status-as-of.csv"));
        Assert.Throws<InvalidOperationException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [100], null, null, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => desk.Desk.RescreenAsync("CUST-1", ScreeningTriggers.PeriodicRescreen, null));
    }

    [Fact]
    public async Task NothingIsAddedToAnOlderCopyOrAfterADeletedRecord()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        var before = first.Json;
        desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Escalated, "Same name.", [100], null, null, null);
        var reviewed = desk.Store.GetRecord(first.Id)!.Json;

        desk.Store.TamperForTest(first.Id, _ => before);
        Assert.Contains("ledger", Assert.Throws<InvalidOperationException>(() => desk.Desk.AddReview(first.Id, 2, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [100], null, null, null)).Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => desk.Desk.RescreenAsync("CUST-1", ScreeningTriggers.PeriodicRescreen, null));

        desk.Store.TamperForTest(first.Id, _ => reviewed);
        var second = await desk.Desk.RescreenAsync("CUST-1", ScreeningTriggers.PeriodicRescreen, null);
        desk.Store.DeleteForTest(recordId: second.Id);
        Assert.Contains("missing", (await Assert.ThrowsAsync<InvalidOperationException>(() => desk.Desk.RescreenAsync("CUST-1", ScreeningTriggers.PeriodicRescreen, null))).Message);
    }

    [Fact]
    public async Task ACustomerIsNotChangedWhenTheRecordIsNotSaved()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        desk.Store.TamperForTest(first.Id, _ => "{}");
        var row = CustomerFile.Read("customerId,name,country\nCUST-1,John Michael Doe,Freedonia\n");
        Assert.NotNull(Assert.Single(await desk.Desk.ScreenFileAsync(row)).Error);
        Assert.NotEqual("Freedonia", desk.Store.GetCustomer("CUST-1")!.Country);
    }

    [Fact]
    public async Task FieldsNextToARecordMustAgreeWithIt()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        desk.Store.ChangeRecordForTest(first.Id, r => { r.MatchCount = 0; r.ScreenedAtUtc = "2020-01-01T00:00:00.000Z"; });
        Assert.Contains("screening time, matches", string.Join(" ", desk.Evidence.Check(desk.Store.GetRecord(first.Id)!).Problems));
    }

    [Fact]
    public async Task MatchesThatWereNotKeptLeaveTheCustomerOpen()
    {
        using var desk = new TestDesk(withList: true);
        var settings = desk.Store.GetSettings();
        settings.MaxResults = 1;
        settings.Threshold = 70;
        desk.Store.SaveSettings(settings);
        // The name finds one entry and the ID number the other.
        var first = await desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "C1", Name = "Ahmad Muhammad", IdNumbers = "A1234567" });
        var kept = Assert.Single(StatusRule.At([first], DateTimeOffset.UtcNow).Matches);
        desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [kept.EntryId], null, null, null);
        var status = StatusRule.At(desk.Store.RecordsFor("C1"), DateTimeOffset.UtcNow);
        Assert.Equal((1, true, "Open"), (status.LeftOut, status.Open, status.Summary));
    }

    [Fact]
    public async Task AFileUpdateKeepsWhatDidNotChangeAndItsSource()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "C1", Name = "Peter Quill", DateOfBirth = "1985-02-01", Country = "Canada", IdNumbers = "ZZ-77001; ZZ-88002", Source = "Account opening form" });
        async Task<Customer> Update(string header, string row)
        {
            Assert.Null(Assert.Single(await desk.Desk.ScreenFileAsync(CustomerFile.Read($"customerId,name,{header}\nC1,Peter Quill,{row}\n"))).Error);
            return desk.Store.GetCustomer("C1")!;
        }

        var c = await Update("dateOfBirth,yearOfBirth,idNumbers", ",1985,;");
        Assert.Equal(("1985-02-01", 2), (c.DateOfBirth, c.IdNumbers.Count));
        c = await Update("country,source", "Mexico,Address change form");
        Assert.Equal("country: Address change form", string.Join("; ", c.DataSources.Where(s => s.Source != "Account opening form").Select(s => $"{s.Field}: {s.Source}")));
        Assert.Equal(5, c.DataSources.Count);
        c = await Update("country", "Canada");
        Assert.DoesNotContain(c.DataSources, s => s.Field == "country");
        c = await Update("yearOfBirth", "1990");
        Assert.Equal((null, 1990), (c.DateOfBirth, c.YearOfBirth));
    }

    [Theory]
    [InlineData("customerId,name,country\nC1,\"Peter Quill,Canada\nC2,John Michael Doe,Canada\n", "never closed")]
    [InlineData("customerId,name,country\nC1,\"Peter Quill,Canada\nC2,\"John Michael Doe\",Canada\n", "closes in the middle")]
    [InlineData("customerId,name,name\nC1,A B,C D\n", "more than once")]
    [InlineData("customerId,name\nC1,Jos\uFFFD\n", "UTF-8")]
    public void AFileThatCannotBeReadSafelyIsRefused(string text, string message) =>
        Assert.Contains(message, Assert.Throws<InputException>(() => CustomerFile.Read(text)).Message);

    [Theory]
    [InlineData("C1,Doe, John Michael,,,", "has 6 cells and the header has 5")]
    [InlineData("C1,\"A B\nC2\",,,", "line break")]
    [InlineData("C1,A B,1985-02-01,1990,", "does not agree")]
    [InlineData("C1,A B,,,\"ZZ-77001, A1234567\"", "semicolons")]
    public async Task ARowWithAMistakeIsReportedAndTheNextOneIsScreened(string row, string message)
    {
        using var desk = new TestDesk(withList: true);
        var results = await desk.Desk.ScreenFileAsync(CustomerFile.Read($"customerId,name,dateOfBirth,yearOfBirth,idNumbers\n{row}\nC9,5\" Pipe Supply,,,\n"));
        Assert.Equal(2, results.Count);
        Assert.Contains(message, results[0].Error);
        Assert.Equal("5\" Pipe Supply", desk.Store.GetCustomer(results[1].Record!.CustomerId)!.Name);
        Assert.Null(desk.Store.GetCustomer("C1"));
    }

    [Fact]
    public async Task AReportToOfacGoesOnlyWithItsOwnDecision()
    {
        using var desk = new TestDesk(withList: true);
        var first = await desk.Desk.OnboardAsync(John());
        var at = DateTimeOffset.UtcNow;
        Assert.Contains("goes with", Assert.Throws<InputException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Cleared, "Born in 1985.", [100], null, at, null)).Message);
        Assert.Contains("time", Assert.Throws<InputException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.ReportedToOfac, "Filed.", [100], null, null, "R-1")).Message);
        Assert.Contains("Select", Assert.Throws<InputException>(() => desk.Desk.AddReview(first.Id, 1, "A. Jones", "Analyst", ScreeningDecisions.Blocked, "Listed.", [], null, null, null)).Message);
    }

    [Fact]
    public void TheSampleIsNotLoadedAgainOverItsOldLedgerLines()
    {
        using var desk = new TestDesk();
        desk.Sample.Load(TestDesk.TimelineFolder);
        foreach (var r in desk.Store.AllRecords()) desk.Store.DeleteForTest(recordId: r.Id);
        foreach (var c in desk.Store.AllCustomers()) desk.Store.DeleteForTest(customerId: c.Id);

        Assert.StartsWith("0 customers and 0 records loaded; 19 records skipped", desk.Sample.Load(TestDesk.TimelineFolder));
        Assert.True(desk.Store.IsEmpty);
    }

    [Fact]
    public async Task EmptySettingsTextsAreNotWrittenIntoRecords()
    {
        using var desk = new TestDesk(withList: true);
        var settings = desk.Store.GetSettings();
        settings.ThresholdApprovedBy = " J. Smith ";
        settings.ThresholdApprovedAtUtc = "2026-12-01T00:00:00.000Z";
        settings.ThresholdApprovalReference = " ";
        desk.Store.SaveSettings(settings);
        var json = (await desk.Desk.OnboardAsync(John())).Json;
        Assert.Contains("\"approvedBy\": \"J. Smith\"", json);
        Assert.DoesNotContain("\"reference\": \"\"", json);
    }

    [Fact]
    public async Task CustomersThatDifferOnlyInCaseGetTheirOwnFolders()
    {
        using var desk = new TestDesk(withList: true);
        await desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "CUST-1", Name = "Peter Quill" });
        await desk.Desk.OnboardAsync(new CustomerInput { CustomerId = "cust-1", Name = "Mary Quill" });
        using var archive = new ZipArchive(new MemoryStream(desk.Evidence.BuildPack(null, DateTimeOffset.UtcNow, "Example")));
        Assert.Equal(archive.Entries.Count, archive.Entries.Select(e => e.FullName.ToUpperInvariant()).Distinct().Count());
    }

    [Fact]
    public void CustomerFileRefusesUnknownColumns()
    {
        var ex = Assert.Throws<InputException>(() => CustomerFile.Read("customerId,name,ssn\nC1,A B,123\n"));
        Assert.Contains("ssn", ex.Message);
    }

    [Fact]
    public void CsvValuesThatLookLikeFormulasAreQuoted()
    {
        Assert.Equal("'=1+2,\"a,b\",-5,'\tx,\"'\n=1\"", EvidenceService.Csv("=1+2", "a,b", "-5", "\tx", "\n=1"));
    }
}
