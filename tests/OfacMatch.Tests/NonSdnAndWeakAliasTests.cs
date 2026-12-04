using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>The non-SDN Consolidated Sanctions List and weak aliases. All names are fictional.</summary>
public class NonSdnAndWeakAliasTests
{
    private static SanctionsEntry Entry(SanctionsList list, int id) => list.Entries.Single(e => e.Id == id);

    [Fact]
    public void Sdn_only_load_is_unchanged_and_every_entry_is_on_the_sdn_list()
    {
        var list = TestList.Load();

        Assert.False(list.IncludesNonSdnLists);
        Assert.Equal(5, list.Entries.Count);
        Assert.All(list.Entries, e => Assert.Equal(new[] { "SDN" }, e.Lists));
        Assert.All(list.Entries, e => Assert.True(e.IsOnSdnList));
        Assert.DoesNotContain(list.FileHashes.Keys, k => k.StartsWith("CONS_", StringComparison.Ordinal));
    }

    [Fact]
    public void Non_sdn_entries_record_their_list()
    {
        var list = TestList.LoadWithNonSdn();

        Assert.True(list.IncludesNonSdnLists);
        Assert.Equal(new[] { "SSI", "NS-MBS" }, Entry(list, 200).Lists);
        Assert.Equal(new[] { "NS-CMIC" }, Entry(list, 201).Lists);
        Assert.Equal(new[] { "NS-PLC" }, Entry(list, 202).Lists);
        Assert.Equal(new[] { "CAPTA" }, Entry(list, 203).Lists);
        Assert.Equal(new[] { "FSE" }, Entry(list, 204).Lists);
        Assert.Equal(new[] { "NS-MBS" }, Entry(list, 205).Lists);
        Assert.False(Entry(list, 200).IsOnSdnList);

        // Aliases, addresses and comments come from the CONS files.
        Assert.Equal("NORTHWIND PJSC", Assert.Single(Entry(list, 200).Aliases).Name);
        Assert.Equal("Sylvania", Assert.Single(Entry(list, 201).Addresses).Country);
        Assert.EndsWith("www.harbor-trust.test.", Entry(list, 205).Remarks);
    }

    [Fact]
    public void An_entry_on_both_lists_appears_once_with_both_lists()
    {
        var list = TestList.LoadWithNonSdn();

        Assert.Equal(5 + 6, list.Entries.Count);
        var doe = Entry(list, 100);
        Assert.Equal(new[] { "SDN", "NS-PLC" }, doe.Lists);
        Assert.True(doe.IsOnSdnList);

        // The SDN record is kept, with its aliases and full remarks.
        Assert.Equal("DOE, Johnny", Assert.Single(doe.Aliases).Name);
        Assert.Contains("POB Exampletown", doe.Remarks);
    }

    [Fact]
    public void Fingerprint_covers_the_cons_files()
    {
        var sdnOnly = SanctionsList.Load(new StringReader(TestList.Sdn), new StringReader(TestList.Alt), new StringReader(TestList.Add), new StringReader(TestList.Comments));
        var both = TestList.LoadWithNonSdn();
        var changed = SanctionsList.Load(
            new StringReader(TestList.Sdn), new StringReader(TestList.Alt), new StringReader(TestList.Add), new StringReader(TestList.Comments),
            new StringReader(TestList.ConsPrim.Replace("LAKESIDE", "LAKEVIEW")), new StringReader(TestList.ConsAlt), new StringReader(TestList.ConsAdd), new StringReader(TestList.ConsComments));

        Assert.Equal(
            new[] { "ADD.CSV", "ALT.CSV", "CONS_ADD.CSV", "CONS_ALT.CSV", "CONS_COMMENTS.CSV", "CONS_PRIM.CSV", "SDN.CSV", "SDN_COMMENTS.CSV" },
            both.FileHashes.Keys);
        Assert.Equal(sdnOnly.FileHashes["SDN.CSV"], both.FileHashes["SDN.CSV"]);
        Assert.NotEqual(sdnOnly.Fingerprint, both.Fingerprint);
        Assert.NotEqual(both.Fingerprint, changed.Fingerprint);
    }

    [Fact]
    public void Empty_cons_file_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => SanctionsList.Load(
            new StringReader(TestList.Sdn), null, null, null, new StringReader("<html>Error</html>")));
    }

    [Fact]
    public void Load_from_directory_reads_the_cons_files_when_present_unless_told_not_to()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ofacmatch-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "SDN.CSV"), TestList.Sdn);
            Assert.Throws<FileNotFoundException>(() => SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: true));
            Assert.Equal(5, SanctionsList.LoadFromDirectory(folder).Entries.Count);

            File.WriteAllText(Path.Combine(folder, "CONS_PRIM.CSV"), TestList.ConsPrim);
            Assert.Equal(11, SanctionsList.LoadFromDirectory(folder).Entries.Count);
            Assert.Equal(11, SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: true).Entries.Count);
            Assert.Equal(5, SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).Entries.Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_non_sdn_match_says_which_list_and_that_it_is_not_the_sdn_list()
    {
        var screener = new SanctionsScreener(TestList.LoadWithNonSdn());

        var match = screener.Screen("Northwind Energy PJSC").First();

        Assert.Equal(200, match.Entry.Id);
        Assert.False(match.IsOnSdnList);
        Assert.Equal(new[] { "SSI", "NS-MBS" }, match.Lists);
        var explanation = match.Explain();
        Assert.Contains("Non-SDN list: SSI (Sectoral Sanctions Identifications List), NS-MBS (Non-SDN Menu-Based Sanctions List)", explanation);
        Assert.Contains("not on the SDN list", explanation);
    }

    [Fact]
    public void A_match_on_both_lists_names_both()
    {
        var match = new SanctionsScreener(TestList.LoadWithNonSdn()).Screen("John Michael Doe").First();

        Assert.Equal(100, match.Entry.Id);
        Assert.True(match.IsOnSdnList);
        Assert.Contains("Lists: SDN, NS-PLC (Non-SDN Palestinian Legislative Council List)", match.Explain());
    }

    [Fact]
    public void An_sdn_only_explanation_has_no_list_line()
    {
        var explanation = new SanctionsScreener(TestList.Load()).Screen("John Michael Doe").First().Explain();

        Assert.DoesNotContain("List", explanation);
    }

    [Fact]
    public void Weak_aliases_are_read_from_the_remarks_and_kept_apart_from_alt_aliases()
    {
        var entry = Entry(TestList.Load(), 101);

        var weak = Assert.Single(entry.WeakAliases);
        Assert.Equal("ETC", weak.Name);
        Assert.Equal(NameKind.Aka, weak.Kind);
        Assert.True(weak.IsWeak);
        Assert.All(entry.Aliases, a => Assert.False(a.IsWeak));
        Assert.Equal("EXAMPLE TRADERS LIMITED", Assert.Single(entry.Aliases).Name);
    }

    [Fact]
    public void Weak_alias_parsing_handles_kinds_and_apostrophes()
    {
        var entry = new SanctionsEntry(
            1, "EXAMPLE, Person", EntryType.Individual, new[] { "SDGT" }, null,
            "DOB 1970; a.k.a. 'ABU-'UMAR'; f.k.a. 'AL-QA'QA'; n.k.a. 'NEW NAME'; a.k.a. 'ABU-'UMAR'; Linked To: EXAMPLE GROUP.");

        Assert.Equal(new[] { "ABU-'UMAR", "AL-QA'QA", "NEW NAME" }, entry.WeakAliases.Select(a => a.Name));
        Assert.Equal(new[] { NameKind.Aka, NameKind.Fka, NameKind.Nka }, entry.WeakAliases.Select(a => a.Kind));
        Assert.Equal(new[] { "EXAMPLE GROUP" }, entry.LinkedTo);
    }

    [Fact]
    public void Weak_aliases_are_not_screened_by_default()
    {
        var matches = new SanctionsScreener(TestList.Load()).Screen("ETC");

        Assert.DoesNotContain(matches, m => m.Entry.Id == 101);
    }

    [Fact]
    public void Weak_aliases_are_screened_and_marked_when_asked()
    {
        var screener = new SanctionsScreener(TestList.LoadWithNonSdn(), new ScreeningOptions { ScreenWeakAliases = true });

        var etc = screener.Screen("ETC").Single(m => m.Entry.Id == 101);
        Assert.True(etc.MatchedWeakAlias);
        Assert.Equal(NameKind.Aka, etc.NameKind);
        Assert.Contains("\"ETC\" (weak alias)", etc.Explain());
        Assert.Contains("Confirm the match with other details", etc.Explain());

        // Weak aliases on the non-SDN lists too.
        Assert.True(screener.Screen("Ricky").Single(m => m.Entry.Id == 202).MatchedWeakAlias);
    }

    [Fact]
    public void A_primary_name_match_is_not_marked_weak()
    {
        var screener = new SanctionsScreener(TestList.Load(), new ScreeningOptions { ScreenWeakAliases = true });

        var match = screener.Screen("Example Trading Co Ltd").First();

        Assert.Equal(101, match.Entry.Id);
        Assert.False(match.MatchedWeakAlias);
        Assert.DoesNotContain("weak alias", match.Explain());
    }

    [Fact]
    public void Screening_weak_aliases_does_not_change_other_scores()
    {
        var list = TestList.Load();
        var plain = new SanctionsScreener(list);
        var withWeak = new SanctionsScreener(list, new ScreeningOptions { ScreenWeakAliases = true });

        foreach (var name in new[] { "John Doe", "Ahmad Muhammad", "Seamus O'Neil", "Example Traders" })
        {
            Assert.Equal(
                plain.Screen(name).Select(m => (m.Entry.Id, m.Score)),
                withWeak.Screen(name).Select(m => (m.Entry.Id, m.Score)));
        }
    }

    [Fact]
    public void Diff_reports_list_changes_and_weak_alias_changes()
    {
        var older = TestList.LoadWithNonSdn();

        // Entry 200 is designated on the SDN list too, and entry 101 gains a weak alias.
        var newerSdn = TestList.Sdn
            .Replace("a.k.a. 'ETC'.", "a.k.a. 'ETC'; a.k.a. 'EXTRA'.")
            .Replace("\u001a", "200,\"NORTHWIND ENERGY PJSC\",-0- ,\"UKRAINE-EO13662] [RUSSIA-EO14024\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Executive Order 13662 Directive Determination - Subject to Directive 4.\"\r\n\u001a");
        var newer = SanctionsList.Load(
            new StringReader(newerSdn), new StringReader(TestList.Alt), new StringReader(TestList.Add), new StringReader(TestList.Comments),
            new StringReader(TestList.ConsPrim), new StringReader(TestList.ConsAlt), new StringReader(TestList.ConsAdd), new StringReader(TestList.ConsComments));

        var diff = SanctionsListDiff.Compare(older, newer);

        var designated = diff.Changed.Single(c => c.After.Id == 200);
        Assert.Equal(new[] { "SDN" }, designated.ListsAdded);
        Assert.Equal(new[] { "NS-MBS" }, designated.ListsRemoved);
        Assert.True(designated.AffectsScreening);
        Assert.Contains("Added to list: SDN", designated.Describe());

        var weak = diff.Changed.Single(c => c.After.Id == 101);
        Assert.Equal(new[] { "EXTRA" }, weak.WeakAliasesAdded);
        Assert.Empty(weak.NamesAdded);
        Assert.False(weak.AffectsScreening);
        Assert.Equal(new[] { "New weak alias: EXTRA" }, weak.Describe());

        Assert.Equal(new[] { 200 }, diff.EntriesToRescreen.Select(e => e.Id));
    }
}
