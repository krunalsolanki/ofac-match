using OfacMatch.Data;

namespace OfacMatch.Tests;

public class DiffTests
{
    private static SanctionsList Load(string sdn, string alt = "", string add = "") =>
        SanctionsList.Load(new StringReader(sdn), new StringReader(alt), new StringReader(add));

    private const string Doe =
        "100,\"DOE, John Michael\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 15 Mar 1970.\"\r\n";

    private const string Example =
        "101,\"EXAMPLE TRADING CO., LTD.\",-0- ,\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n";

    [Fact]
    public void Same_list_has_no_changes()
    {
        var diff = SanctionsListDiff.Compare(TestList.Load(), TestList.Load());

        Assert.False(diff.HasChanges);
        Assert.Empty(diff.Added);
        Assert.Empty(diff.Removed);
        Assert.Empty(diff.Changed);
        Assert.Empty(diff.EntriesToRescreen);
    }

    [Fact]
    public void Finds_added_and_removed_entries()
    {
        var older = Load(Doe);
        var newer = Load(Example);

        var diff = SanctionsListDiff.Compare(older, newer);

        Assert.Equal(101, Assert.Single(diff.Added).Id);
        Assert.Equal(100, Assert.Single(diff.Removed).Id);
        Assert.Empty(diff.Changed);
        // Removed names need no rescreening; new ones do.
        Assert.Equal(101, Assert.Single(diff.EntriesToRescreen).Id);
    }

    [Fact]
    public void New_alias_is_a_change_that_needs_rescreening()
    {
        var older = Load(Doe);
        var newer = Load(Doe, alt: "100,1,\"aka\",\"DOE, Johnny\",-0- \r\n");

        var change = Assert.Single(SanctionsListDiff.Compare(older, newer).Changed);

        Assert.Equal(new[] { "DOE, Johnny" }, change.NamesAdded);
        Assert.True(change.AffectsScreening);
        Assert.Contains("New name or alias: DOE, Johnny", change.Describe());
    }

    [Fact]
    public void New_crypto_address_is_reported_as_a_new_identifier()
    {
        var older = Load(Example);
        var newer = Load(Example.Replace(
            "-0- \r\n",
            "\"Digital Currency Address - XBT 1ExampleAddressForTestsOnly1234567.\"\r\n"));

        var diff = SanctionsListDiff.Compare(older, newer);
        var change = Assert.Single(diff.Changed);

        var identifier = Assert.Single(change.IdentifiersAdded);
        Assert.Equal(IdentifierType.CryptoAddress, identifier.Type);
        Assert.True(change.AffectsScreening);
        Assert.Single(diff.EntriesToRescreen);
        // The remarks changed only because of the identifier, so they are not reported twice.
        Assert.DoesNotContain("Other details changed (title or remarks)", change.Describe());
    }

    [Fact]
    public void Program_and_address_changes_do_not_need_rescreening()
    {
        var older = Load(Example);
        var newer = Load(
            Example.Replace("\"IRAN\"", "\"IRAN] [SDGT\""),
            add: "101,1,\"1 Harbor Road\",\"Port City\",\"Sylvania\",-0- \r\n");

        var diff = SanctionsListDiff.Compare(older, newer);
        var change = Assert.Single(diff.Changed);

        Assert.Equal(new[] { "SDGT" }, change.ProgramsAdded);
        Assert.True(change.AddressesChanged);
        Assert.False(change.AffectsScreening);
        Assert.Empty(diff.EntriesToRescreen);
    }

    [Fact]
    public void Removed_alias_and_remarks_change_are_described()
    {
        var older = Load(Doe, alt: "100,1,\"aka\",\"DOE, Johnny\",-0- \r\n");
        var newer = Load(Doe.Replace("DOB 15 Mar 1970.", "DOB 15 Mar 1971."));

        var change = Assert.Single(SanctionsListDiff.Compare(older, newer).Changed);

        Assert.Equal(new[] { "DOE, Johnny" }, change.NamesRemoved);
        Assert.True(change.OtherDetailsChanged);
        Assert.False(change.AffectsScreening);
        Assert.Equal(
            new[] { "Name or alias removed: DOE, Johnny", "Other details changed (title or remarks)" },
            change.Describe());
    }

    [Fact]
    public void Compare_rejects_null_lists()
    {
        Assert.Throws<ArgumentNullException>(() => SanctionsListDiff.Compare(null!, TestList.Load()));
        Assert.Throws<ArgumentNullException>(() => SanctionsListDiff.Compare(TestList.Load(), null!));
    }
}
