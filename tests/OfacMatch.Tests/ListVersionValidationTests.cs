using System.Text;
using OfacMatch.Data;
using OfacMatch.Matching;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>Comparing two versions of the list, and finding past decisions that relied on something removed. All names are fictional.</summary>
public class ListVersionValidationTests
{
    private const string Remarks = "DOB 1970; Passport P1234567 (Iran); Email Address john@doe-example.test.";

    private static string Row(int id, string name, string type = "\"individual\"", string remarks = "-0- ") =>
        $"{id},\"{name}\",{type},\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,{(remarks == "-0- " ? remarks : "\"" + remarks + "\"")}\r\n";

    private static SanctionsList Load(string sdn, string alt = "") =>
        SanctionsList.Load(new StringReader(sdn + "\u001a"), new StringReader(alt + "\u001a"));

    // Twelve other entries, so that adding or removing one is not a large fall.
    private static readonly string Others = string.Concat(Enumerable.Range(0, 12).Select(i => Row(900 + i, $"QX{i:D2}ZY, Vw{i:D2}")));

    private static SanctionsList Older() => Load(Others + Row(1, "DOE, John", remarks: Remarks) + Row(2, "ROE, Richard"), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");

    private static ListValidationCase Case(string id, string name, ListValidationCaseKind kind = ListValidationCaseKind.Customer, params int[] entries) =>
        new(id, new ScreeningRequest(name), kind, entries);

    [Fact]
    public void Same_list_gives_no_difference_and_says_what_was_not_checked()
    {
        var report = ListVersionValidation.Run(Older(), Older(), new[] { Case("C-1", "John Doe"), Case("C-2", "Nobody Known") });
        Assert.True(report.Passed);
        Assert.Empty(report.Differences);
        Assert.Equal(2, report.CasesScreened);
        Assert.Equal(1, report.AlertsOnOlder);
        Assert.Equal(1, report.AlertsOnNewer);
        Assert.Contains(report.Notes, n => n.Contains("same fingerprint"));
        Assert.Contains(report.Notes, n => n.Contains("published hashes"));
        Assert.Contains(report.Notes, n => n.Contains("number of SDN entries was not checked"));
    }

    [Fact]
    public void Added_and_removed_entries_explain_their_alerts()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks) + Row(3, "NEWMAN, Oskar"), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");
        var report = ListVersionValidation.Run(Older(), newer, new[] { Case("C-1", "John Doe"), Case("C-2", "Richard Roe"), Case("C-3", "Oskar Newman") });

        Assert.True(report.Passed);
        Assert.Collection(report.Differences,
            d => Assert.Equal(("C-2", 2, AlertDifferenceType.Disappeared, AlertDifferenceCause.EntryRemoved), (d.CaseId, d.EntryId, d.Type, d.Cause)),
            d => Assert.Equal(("C-3", 3, AlertDifferenceType.Appeared, AlertDifferenceCause.EntryAdded), (d.CaseId, d.EntryId, d.Type, d.Cause)));
    }

    [Fact]
    public void Alias_changes_explain_only_the_alerts_that_rest_on_them()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks) + Row(2, "ROE, Richard"), "2,1,\"aka\",\"KESTREL, Tobias\",-0- \r\n");
        var cases = new[] { Case("C-1", "Bilal Zawahra"), Case("C-2", "Tobias Kestrel"), Case("C-3", "John Doe") };
        var report = ListVersionValidation.Run(Older(), newer, cases);

        Assert.Collection(report.Differences,
            d =>
            {
                Assert.Equal(("C-1", AlertDifferenceCause.NameRemoved), (d.CaseId, d.Cause));
                Assert.Equal("Removed name or alias: ZAWAHRA, Bilal", Assert.Single(d.ListChanges));
                Assert.Equal("C-1: alert on entry 1 (DOE, John) disappeared. Removed name or alias: ZAWAHRA, Bilal", d.ToString());
            },
            d => Assert.Equal(("C-2", AlertDifferenceCause.NameAdded), (d.CaseId, d.Cause)));

        // The other way round, each cause is the opposite one.
        Assert.Equal(
            new[] { AlertDifferenceCause.NameAdded, AlertDifferenceCause.NameRemoved },
            ListVersionValidation.Run(newer, Older(), cases).Differences.Select(d => d.Cause));
    }

    [Fact]
    public void Identifier_changes_explain_an_alert_on_an_identifier()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: "DOB 1970; Email Address john@doe-example.test.") + Row(2, "ROE, Richard"), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");
        var cases = new[]
        {
            new ListValidationCase("C-1", new ScreeningRequest("Someone Else") { IdNumber = "P1234567" }),
            new ListValidationCase("C-2", new ScreeningRequest("Someone Else") { Email = "john@doe-example.test" }),
        };

        var lost = Assert.Single(ListVersionValidation.Run(Older(), newer, cases).Differences);
        Assert.Equal(("C-1", AlertDifferenceCause.IdentifierRemoved), (lost.CaseId, lost.Cause));
        Assert.Contains("P1234567", Assert.Single(lost.ListChanges));

        var gained = Assert.Single(ListVersionValidation.Run(newer, Older(), cases).Differences);
        Assert.Equal(AlertDifferenceCause.IdentifierAdded, gained.Cause);
    }

    [Fact]
    public void Type_change_explains_an_alert_for_one_type_only()
    {
        var newer = Load(Others + Row(1, "DOE, John", "-0- ", Remarks) + Row(2, "ROE, Richard"), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");
        var cases = new[] { new ListValidationCase("C-1", new ScreeningRequest("John Doe") { Type = EntryType.Individual }) };
        var difference = Assert.Single(ListVersionValidation.Run(Older(), newer, cases).Differences);
        Assert.Equal(AlertDifferenceCause.TypeChanged, difference.Cause);
        Assert.Equal("Type changed from Individual to Entity", Assert.Single(difference.ListChanges));
    }

    // The common-name rule counts the parties that use a word. SMITH goes from 34 to 40 parties, so a match that rests
    // on it stops counting although its own entry did not change.
    [Fact]
    public void Word_counts_that_moved_are_found_as_the_cause()
    {
        static SanctionsList Smiths(int count) =>
            Load(Row(1, "SMITH, Robert") + string.Concat(Enumerable.Range(0, count).Select(i => Row(600 + i, $"SMITH, Qx{i:D2}zy"))));

        var options = new ScreeningOptions { MinScore = 70 };
        SanctionsList few = Smiths(33), many = Smiths(39);
        var name = new[] { "Robbin Smith", "Rupert Smith", "Ron Smith", "Roberto Smith", "Bert Smith", "Smith", "Albert Smith", "Norbert Smith" }
            .FirstOrDefault(n => new SanctionsScreener(few, options).Screen(n).Any(m => m.Entry.Id == 1) != new SanctionsScreener(many, options).Screen(n).Any(m => m.Entry.Id == 1));
        Assert.NotNull(name);

        var report = ListVersionValidation.Run(few, many, new[] { Case("C-1", name!, ListValidationCaseKind.KnownHit, 1) }, options);
        var difference = Assert.Single(report.Differences, d => d.EntryId == 1);
        Assert.Equal(AlertDifferenceCause.WordCountsChanged, difference.Cause);
        Assert.Contains("SMITH 34 to 40", difference.ListChanges.Last());

        // A known hit that stops alerting without a change to its entry needs attention.
        Assert.Contains(report.Problems, p => p.Contains("Known hit C-1 no longer alerts on entry 1"));
    }

    [Fact]
    public void A_difference_with_no_list_change_behind_it_is_a_problem()
    {
        // The same list screened with a higher threshold stands for a matching error in one of the runs.
        var older = new SanctionsScreener(Older(), new ScreeningOptions { MinScore = 70 });
        var newer = new SanctionsScreener(Older(), new ScreeningOptions { MinScore = 99.9 });
        var report = ListVersionValidation.Compare(older, newer, new[] { Case("C-1", "Jon Doe", ListValidationCaseKind.KnownHit, 1) }, null);
        Assert.Equal(AlertDifferenceCause.Unexplained, Assert.Single(report.Differences).Cause);
        Assert.False(report.Passed);
        Assert.Contains("No list change explains this", Assert.Single(report.Problems));

        var other = ListVersionValidation.Compare(newer, older, new[] { Case("C-1", "Jon Doe") }, null);
        Assert.Equal(AlertDifferenceCause.Unexplained, Assert.Single(other.Differences).Cause);
        Assert.False(other.Passed);
    }

    private static string Filler(int count, string word) => string.Concat(Enumerable.Range(0, count).Select(i => Row(600 + i, $"{word}, Qx{i:D2}zy")));

    // The type changed too, but undoing that change does not bring the alert back, so it may not be the explanation.
    [Fact]
    public void A_type_change_that_makes_no_difference_does_not_explain_a_lost_alert()
    {
        var older = Load(Filler(33, "HARBOR") + Row(1, "HARBOR ROBERTA", "-0- "));
        var newer = Load(Filler(39, "HARBOR") + Row(1, "HARBOR ROBERTA", "\"vessel\""));
        var cases = new[] { Case("H-1", "Harbor Ron", ListValidationCaseKind.KnownHit, 1) };
        var options = new ScreeningOptions { MinScore = 70 };
        var report = ListVersionValidation.Run(older, newer, cases, options);
        Assert.Equal(AlertDifferenceCause.WordCountsChanged, Assert.Single(report.Differences, d => d.EntryId == 1).Cause);
        Assert.False(report.Passed);

        // A matching error in the newer run is not excused by it either.
        var vessel = Load(Filler(33, "HARBOR") + Row(1, "HARBOR ROBERTA", "\"vessel\""));
        var broken = ListVersionValidation.Compare(new SanctionsScreener(older, options), new SanctionsScreener(vessel, new ScreeningOptions { MinScore = 99 }), cases, null);
        Assert.Equal(AlertDifferenceCause.Unexplained, Assert.Single(broken.Differences, d => d.EntryId == 1).Cause);
        Assert.False(broken.Passed);
    }

    [Fact]
    public void A_known_hit_lost_to_a_type_change_is_a_problem()
    {
        var newer = Load(Others + Row(1, "DOE, John", "-0- ", Remarks) + Row(2, "ROE, Richard"), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");
        var cases = new[] { new ListValidationCase("H-1", new ScreeningRequest("John Doe") { Type = EntryType.Individual }, ListValidationCaseKind.KnownHit, 1) };
        var report = ListVersionValidation.Run(Older(), newer, cases);
        Assert.Equal(AlertDifferenceCause.TypeChanged, Assert.Single(report.Differences).Cause);
        Assert.Contains("still lists the name", Assert.Single(report.Problems));
    }

    // The entry leaves the people, but so does one count of its own word. Undoing only the type must count it again.
    [Fact]
    public void Undoing_a_type_change_counts_the_words_of_the_entry_again()
    {
        var older = Load(Filler(16, "HARBOR") + Row(1, "HARBOR, Roberta"));
        var newer = Load(Filler(17, "HARBOR") + Row(1, "HARBOR, Roberta", "-0- "));
        var options = new ScreeningOptions { MinScore = 80, Scoring = new ScoringOptions { RareWordWeightingForPeople = true } };
        var cases = new[] { new ListValidationCase("H-1", new ScreeningRequest("Ron Harbor") { Type = EntryType.Individual }, ListValidationCaseKind.KnownHit, 1) };
        var report = ListVersionValidation.Run(older, newer, cases, options);
        Assert.Equal(AlertDifferenceCause.WordCountsChanged, Assert.Single(report.Differences, d => d.EntryId == 1).Cause);
        Assert.False(report.Passed);
    }

    [Fact]
    public void The_report_does_not_show_searched_words_that_are_not_in_the_listed_name()
    {
        var older = Load(Filler(33, "SMITH") + Row(1, "SMITH, Robert"));
        var newer = Load(Filler(39, "SMITH") + Row(1, "SMITH, Robert") + Row(2, "PETRONELLA, Zed"));
        var name = new[] { "Robbin Smith Petronella", "Rob Smith Petronella", "Robert Petronella Smith", "Ron Smith Petronella" };
        var all = string.Empty;
        foreach (var minScore in new[] { 55, 60, 65, 70, 75, 80 })
        {
            var json = ListVersionValidation.Run(older, newer, name.Select((n, i) => Case("C-" + i, n)), new ScreeningOptions { MinScore = minScore }).ToJson();
            Assert.DoesNotContain("PETRONELLA 0 to 1", json);
            all += json;
        }

        Assert.Contains("SMITH 34 to 40, and a searched word that is not in the listed name", all);
    }

    [Fact]
    public void An_alias_that_became_weak_is_described_as_such()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks.TrimEnd('.') + "; a.k.a. 'ZAWAHRA, Bilal'.") + Row(2, "ROE, Richard"));
        var difference = Assert.Single(ListVersionValidation.Run(Older(), newer, new[] { Case("C-1", "Bilal Zawahra") }).Differences);
        Assert.Equal("Now only a weak alias, which these settings do not screen: ZAWAHRA, Bilal", Assert.Single(difference.ListChanges));

        var json = Record(new ScreeningRequest("Bilal Zawahra")).ToJson();
        Assert.Equal(RemovedDetail.NameNowWeak, Assert.Single(Assert.Single(PastDecisions.Find(SanctionsListDiff.Compare(Older(), newer), new[] { json }).Found).Removed));

        // From weak to ordinary nothing is lost.
        var back = SanctionsListDiff.Compare(newer, Older());
        Assert.Empty(back.EntriesThatLostDetails);
        Assert.Empty(PastDecisions.Find(back, new[] { json }).Found);
    }

    [Fact]
    public void A_removed_identifier_is_found_when_its_country_was_corrected_after_the_screening()
    {
        SanctionsList With(string remarks) => Load(Others + Row(1, "DOE, John", remarks: remarks) + Row(2, "ROE, Richard"));
        var corrected = With("DOB 1970; Passport P1234567 (Iraq).");
        var json = Record(new ScreeningRequest("Someone Else") { IdNumber = "P1234567" }).ToJson();
        var found = Assert.Single(PastDecisions.Find(SanctionsListDiff.Compare(corrected, With("DOB 1970.")), new[] { json }).Found);
        Assert.Equal(RemovedDetail.Identifier, Assert.Single(found.Removed));
    }

    [Fact]
    public void A_minimum_score_of_a_case_itself_is_noted()
    {
        var cases = new[] { new ListValidationCase("C-1", new ScreeningRequest("John Doe") { MinScore = 99 }) };
        Assert.Contains(ListVersionValidation.Run(Older(), Older(), cases).Notes, n => n.Contains("minimum score of their own"));
    }

    [Fact]
    public void Known_cases_are_checked_even_when_nothing_changed()
    {
        var report = ListVersionValidation.Run(Older(), Older(), new[]
        {
            Case("H-1", "John Doe", ListValidationCaseKind.KnownHit, 1),
            Case("H-2", "Nobody Known", ListValidationCaseKind.KnownHit, 2),
            Case("H-3", "John Doe", ListValidationCaseKind.KnownHit, 777),
            Case("F-1", "Nobody Known", ListValidationCaseKind.KnownFalsePositive, 1),
        });
        Assert.Equal(
            new[] { "Known hit H-2 does not alert on entry 2 in either version.", "Known hit H-3 expects entry 777, which is in neither version." },
            report.Problems);
        Assert.Contains("Known false positive F-1 does not alert on entry 1 in either version.", report.Notes);
    }

    [Fact]
    public void A_known_hit_removed_by_OFAC_is_a_note_not_a_problem()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");
        var report = ListVersionValidation.Run(Older(), newer, new[] { Case("H-1", "Richard Roe", ListValidationCaseKind.KnownHit, 2) });
        Assert.True(report.Passed);
        Assert.True(Assert.Single(report.Differences).IsKnownEntry);
        Assert.Contains(report.Notes, n => n.StartsWith("Known hit H-1 no longer alerts on entry 2, because of a list change", StringComparison.Ordinal));
    }

    [Fact]
    public void Copy_is_checked_against_what_was_expected()
    {
        var list = Older();
        var cases = new[] { Case("C-1", "John Doe") };
        var good = new ExpectedListVersion { SdnEntryCount = 14, FileHashes = { ["sdn.csv"] = list.FileHashes["SDN.CSV"].ToUpperInvariant(), ["ALT.CSV"] = list.FileHashes["ALT.CSV"] } };
        Assert.Empty(ListVersionValidation.Run(list, list, cases, expected: good).Problems);

        var bad = new ExpectedListVersion { SdnEntryCount = 15, FileHashes = { ["SDN.CSV"] = new string('0', 64), ["ADD.CSV"] = new string('1', 64) } };
        var report = ListVersionValidation.Run(list, list, cases, expected: bad);
        Assert.False(report.Passed);
        Assert.Contains(report.Problems, p => p.Contains("14 SDN entries, but 15 were expected"));
        Assert.Contains(report.Problems, p => p.StartsWith("SDN.CSV is not the expected file", StringComparison.Ordinal));
        Assert.Contains(report.Problems, p => p.Contains("no such file") && p.Contains("ADD.CSV"));
        Assert.Contains(report.Notes, n => n.Contains("No published hash was given for ALT.CSV"));
    }

    [Fact]
    public void Incomplete_or_differently_loaded_copies_are_problems()
    {
        var cut = Load(Row(1, "DOE, John", remarks: Remarks));
        Assert.Contains(ListVersionValidation.Run(Older(), cut, new[] { Case("C-1", "John Doe") }).Problems, p => p.Contains("suggests an incomplete file"));

        var sdnOnly = SanctionsList.Load(new StringReader(Others + Row(1, "DOE, John", remarks: Remarks) + Row(2, "ROE, Richard") + "\u001a"));
        Assert.Contains(ListVersionValidation.Run(Older(), sdnOnly, new[] { Case("C-1", "John Doe") }).Problems, p => p.Contains("Only the older version has ALT.CSV"));
    }

    [Fact]
    public void Result_limit_does_not_make_an_alert_look_lost()
    {
        var newer = Load(Others + Row(1, "DOE, John") + Row(2, "ROE, Richard") + Row(3, "DOE, John"));
        var older = Load(Others + Row(1, "DOE, John") + Row(2, "ROE, Richard"));
        var cases = new[] { new ListValidationCase("C-1", new ScreeningRequest("John Doe") { MaxResults = 1 }) };
        var report = ListVersionValidation.Run(older, newer, cases, new ScreeningOptions { MaxResults = 1 });
        Assert.Equal((3, AlertDifferenceType.Appeared), (Assert.Single(report.Differences).EntryId, report.Differences[0].Type));
        Assert.DoesNotContain("MaxResults", report.Options.Keys);
    }

    [Fact]
    public void Report_has_case_ids_but_not_the_screened_details()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks) + Row(2, "ROE, Richard"));
        var json = ListVersionValidation.Run(Older(), newer, new[] { new ListValidationCase("C-1", new ScreeningRequest("Billal Zawahra") { Email = "private@customer.test" }) }).ToJson();
        Assert.Contains("\"C-1\"", json);
        Assert.Contains("NameRemoved", json);
        Assert.DoesNotContain("Billal", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private@", json);
        Assert.Contains("\"casesScreened\": 1", json);
    }

    [Fact]
    public void Wrong_arguments_are_refused()
    {
        Assert.Throws<ArgumentException>(() => ListVersionValidation.Run(Older(), Older(), Array.Empty<ListValidationCase>()));
        Assert.Throws<ArgumentException>(() => ListVersionValidation.Run(Older(), Older(), new[] { Case("C-1", "A B"), Case("C-1", "C D") }));
        Assert.Throws<ArgumentException>(() => Case("H-1", "John Doe", ListValidationCaseKind.KnownHit));
    }

    [Fact]
    public void Cases_are_read_from_csv_and_bad_rows_are_reported()
    {
        const string csv = "case_id,Kind,name,type,date_of_birth,id_number,entry_ids,colour\r\n" +
            "H-1,known hit,\"Doe, John\",individual,1970-03-15,P12345,1;2 3,red\r\n" +
            "C-1,,Jane Roe,,,,,\r\n" +
            "C-1,,Jane Roe,,,,,\r\n" +
            "C-2,maybe,Jane Roe,,,,,\r\n" +
            "C-3,,,,,,,\r\n" +
            "C-4,,Jane Roe,7,,,,\r\n" +
            "C-5,,Jane Roe,,15/03/1970,,,\r\n" +
            "H-2,known_hit,Jane Roe,,,,,\r\n" +
            "F-1,known_false_positive,Jane Roe,,,,9x,\r\n";
        var cases = ListValidationCase.ReadCsv(new StringReader(csv), out var problems);

        Assert.Equal(new[] { "H-1", "C-1" }, cases.Select(c => c.CaseId));
        Assert.Equal(new[] { 1, 2, 3 }, cases[0].EntryIds);
        Assert.Equal((EntryType.Individual, new DateTime(1970, 3, 15), "P12345", ListValidationCaseKind.KnownHit), (cases[0].Request.Type!.Value, cases[0].Request.DateOfBirth!.Value, cases[0].Request.IdNumber, cases[0].Kind));
        Assert.True(problems.Count == 8, string.Join("\n", problems));
        Assert.Contains("colour", problems[0]);
        Assert.All(problems.Skip(1), p => Assert.StartsWith("Row ", p));
        Assert.DoesNotContain(problems, p => p.Contains("Parameter"));

        // A comma without quotation marks would cut the name, and a wrong encoding would change it.
        Assert.Empty(ListValidationCase.ReadCsv(new StringReader("case_id,kind,name\r\nC-1,customer,SMITH, John\r\nC-2,customer,Jos\uFFFD Doe\r\n"), out var cut));
        Assert.Contains("more cells than the header names", cut[0]);
        Assert.Contains("UTF-8", cut[1]);

        Assert.Empty(ListValidationCase.ReadCsv(new StringReader("case_id,name,\r\nC-1,SMITH, John\r\n"), out var trailing));
        Assert.Single(trailing);
        Assert.Single(ListValidationCase.ReadCsv(new StringReader("case_id,name,\r\nC-1,John Smith,\r\n"), out _));

        // A quotation mark that is never closed would take the rest of the file into one cell.
        Assert.Empty(ListValidationCase.ReadCsv(new StringReader("case_id,name\r\nC-1,\"Jane Roe\r\nC-2,John Doe\r\n"), out var open));
        Assert.Contains("closing quotation mark", Assert.Single(open));

        Assert.Throws<FormatException>(() => ListValidationCase.ReadCsv(new StringReader("John Doe\r\n"), out _));
        Assert.Throws<FormatException>(() => ListValidationCase.ReadCsv(new StringReader(string.Empty), out _));
        Assert.Throws<FormatException>(() => ListValidationCase.ReadCsv(new StringReader("case_id,name,Name\r\n"), out _));
    }

    // Past decisions.

    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static ScreeningRecord Record(ScreeningRequest request, QueryHashing? hashing = null)
    {
        var screener = new SanctionsScreener(Older());
        return screener.CreateRecord(request, screener.Screen(request), At, hashing, new ScreeningRecordOptions { CustomerId = "C-1" });
    }

    [Fact]
    public void Decision_on_a_removed_alias_is_found_with_its_status_and_new_outcome()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks) + Row(2, "ROE, Richard"));
        var diff = SanctionsListDiff.Compare(Older(), newer);
        Assert.Equal(1, Assert.Single(diff.EntriesThatLostDetails).After.Id);
        Assert.Empty(diff.EntriesToRescreen);

        var onAlias = Record(new ScreeningRequest("Bilal Zawahra"));
        onAlias.AddReview(new ScreeningReview("A. Jones", "Analyst", "Cleared", At.AddHours(1)));
        var onAliasAndPassport = Record(new ScreeningRequest("Bilal Zawahra") { IdNumber = "P1234567" });
        var onPrimary = Record(new ScreeningRequest("John Doe"));

        var result = PastDecisions.Find(diff, new[] { onAlias.ToJson(), onAliasAndPassport.ToJson(), onPrimary.ToJson() }, new SanctionsScreener(newer));
        Assert.Empty(result.Problems);
        Assert.Equal(3, result.RecordsChecked);
        Assert.Collection(result.Found,
            d =>
            {
                Assert.Equal((1, "C-1", 1, "cleared", PastDecisionOutcome.NoLongerMatches), (d.RecordNumber, d.CustomerId, d.EntryId, d.Status, d.Outcome));
                Assert.Equal(new[] { RemovedDetail.Name }, d.Removed);
                Assert.Equal(new[] { "ZAWAHRA, Bilal" }, d.RemovedValues);
                Assert.Null(d.NowMatches);
                Assert.Contains("\"outcome\":\"NoLongerMatches\"", d.ToJson());
            },
            d =>
            {
                Assert.Equal((2, "pending review", PastDecisionOutcome.StillMatches), (d.RecordNumber, d.Status, d.Outcome));
                Assert.Contains("P1234567", d.NowMatches);
            });

        Assert.All(PastDecisions.Find(diff, new[] { onAlias.ToJson() }).Found, d => Assert.Equal(PastDecisionOutcome.NotScreenedAgain, d.Outcome));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decision_on_a_removed_identifier_or_entry_is_found_also_when_the_query_is_hashed(bool hashed)
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: "DOB 1970."), "1,1,\"aka\",\"ZAWAHRA, Bilal\",-0- \r\n");
        var diff = SanctionsListDiff.Compare(Older(), newer);
        var hashing = hashed ? new QueryHashing(Encoding.UTF8.GetBytes("a key of at least 32 bytes for the test")) : null;
        var passport = Record(new ScreeningRequest("Someone Else") { IdNumber = "P1234567" }, hashing);
        var removed = Record(new ScreeningRequest("Richard Roe"), hashing);
        var found = PastDecisions.Find(diff, new[] { passport.ToJson(), removed.ToJson() }, new SanctionsScreener(newer)).Found;

        Assert.Equal(new[] { RemovedDetail.Identifier, RemovedDetail.Entry }, found.Select(d => Assert.Single(d.Removed)));
        Assert.Contains("P1234567", Assert.Single(found[0].RemovedValues));
        Assert.All(found, d => Assert.Equal(hashed ? PastDecisionOutcome.NotScreenedAgain : PastDecisionOutcome.NoLongerMatches, d.Outcome));
    }

    [Fact]
    public void Record_that_was_changed_is_reported_and_not_used()
    {
        var newer = Load(Others + Row(1, "DOE, John", remarks: Remarks));
        var json = Record(new ScreeningRequest("Richard Roe")).ToJson().Replace("C-1", "C-2");
        var result = PastDecisions.Find(SanctionsListDiff.Compare(Older(), newer), new[] { json });
        Assert.Empty(result.Found);
        Assert.Equal(0, result.RecordsChecked);
        Assert.Contains("Record 1 does not verify", Assert.Single(result.Problems));
    }
}
