using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

public class IdNumberTests
{
    private static SanctionsEntry Entry(string remarks, int id = 1, EntryType type = EntryType.Entity) =>
        new(id, "EXAMPLE PARTY", type, new[] { "SDGT" }, null, remarks);

    private static SanctionsScreener Screener(params string[] remarks)
    {
        var rows = string.Concat(remarks.Select((r, i) =>
            $"{500 + i},\"EXAMPLE PARTY {i}\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"{r}\"\r\n"));
        return new SanctionsScreener(SanctionsList.Load(new StringReader(rows)));
    }

    [Theory]
    [InlineData("Passport A1234567 (Freedonia) expires 02 Aug 2030", IdentifierType.Passport, "A1234567", "Freedonia")]
    [InlineData("alt. Passport 19820215", IdentifierType.Passport, "19820215", null)]
    [InlineData("National ID No. 660000 73767 (Sylvania)", IdentifierType.NationalId, "660000 73767", "Sylvania")]
    [InlineData("Identification Number AO 2879097 (Freedonia) expires 30 Oct 2012", IdentifierType.NationalId, "AO 2879097", "Freedonia")]
    [InlineData("D.N.I. 78.865.882 (Sylvania)", IdentifierType.NationalId, "78.865.882", "Sylvania")]
    [InlineData("Tax ID No. AABA 670850 Y.", IdentifierType.TaxId, "AABA 670850 Y", null)]
    [InlineData("R.F.C. DIB-771110-HQ1 (Freedonia).", IdentifierType.TaxId, "DIB-771110-HQ1", "Freedonia")]
    [InlineData("Registration Number 22839 (Exampleshire) (Freedonia)", IdentifierType.RegistrationNumber, "22839", "Freedonia")]
    [InlineData("C.R. No. CH-217.0.135.719-4 (Sylvania).", IdentifierType.RegistrationNumber, "CH-217.0.135.719-4", "Sylvania")]
    [InlineData("Vessel Registration Identification IMO 9187629", IdentifierType.ImoNumber, "9187629", null)]
    [InlineData("Identification Number IMO 5342883.", IdentifierType.ImoNumber, "5342883", null)]
    [InlineData("MMSI 572469210", IdentifierType.Mmsi, "572469210", null)]
    [InlineData("SWIFT/BIC EXMPGB2L", IdentifierType.SwiftBic, "EXMPGB2L", null)]
    [InlineData("Legal Entity Number 549300EXAMPLE0000001", IdentifierType.OtherIdNumber, "549300EXAMPLE0000001", null)]
    [InlineData("National ID No. D489833(9) (Sylvania)", IdentifierType.NationalId, "D489833(9)", "Sylvania")]
    [InlineData("Unified Social Credit Code (USCC) 91990000EXAMPLE01X (Freedonia).", IdentifierType.RegistrationNumber, "91990000EXAMPLE01X", "Freedonia")]
    [InlineData("alt. Unified Social Credit Code (USCC) 91990000EXAMPLE01X", IdentifierType.RegistrationNumber, "91990000EXAMPLE01X", null)]
    [InlineData("United Social Credit Code Certificate (USCCC) 91990000EXAMPLE01X (Freedonia)", IdentifierType.RegistrationNumber, "91990000EXAMPLE01X", "Freedonia")]
    [InlineData("Economic Register Number (CBLS) DMCC-990001 (Freedonia)", IdentifierType.RegistrationNumber, "DMCC-990001", "Freedonia")]
    [InlineData("alt. Economic Register Number (CBLS) 99000001 (Freedonia).", IdentifierType.RegistrationNumber, "99000001", "Freedonia")]
    [InlineData("Central Registration System Number 0999-0000-0000-0001 (Sylvania)", IdentifierType.RegistrationNumber, "0999-0000-0000-0001", "Sylvania")]
    [InlineData("RIF # J-99000001-0 (Sylvania).", IdentifierType.TaxId, "J-99000001-0", "Sylvania")]
    [InlineData("Enterprise Number 0999.000.001 (Sylvania).", IdentifierType.RegistrationNumber, "0999.000.001", "Sylvania")]
    [InlineData("UK Company Number 09900001 (United Kingdom)", IdentifierType.RegistrationNumber, "09900001", "United Kingdom")]
    [InlineData("Government Gazette Number 99000001 (Sylvania).", IdentifierType.RegistrationNumber, "99000001", "Sylvania")]
    [InlineData("Government Gazette Number 99000001.", IdentifierType.RegistrationNumber, "99000001", null)]
    [InlineData("C.I.N. U99999ZZ2099PTC000001 (Freedonia).", IdentifierType.RegistrationNumber, "U99999ZZ2099PTC000001", "Freedonia")]
    [InlineData("Istanbul Chamber of Comm. No. 990001-5 (Freedonia)", IdentifierType.RegistrationNumber, "990001-5", "Freedonia")]
    [InlineData("RFC EXA990101AA1 (Sylvania)", IdentifierType.TaxId, "EXA990101AA1", "Sylvania")]
    [InlineData("Public Registration Number 990001, Doc. 990002 (Freedonia).", IdentifierType.RegistrationNumber, "990001", "Freedonia")]
    [InlineData("Public Registration Number ZZ00-99-000001 (Freedonia)", IdentifierType.RegistrationNumber, "ZZ00-99-000001", "Freedonia")]
    [InlineData("Italian Fiscal Code: XXXYYY99A01Z999X", IdentifierType.TaxId, "XXXYYY99A01Z999X", null)]
    [InlineData("alt. Italian Fiscal Code XXXYYY99A01Z999X.", IdentifierType.TaxId, "XXXYYY99A01Z999X", null)]
    public void Parses_id_numbers_from_remarks(string remarks, IdentifierType type, string value, string? country)
    {
        var id = Assert.Single(Entry(remarks).IdNumbers);

        Assert.Equal(type, id.Type);
        Assert.Equal(value, id.Value);
        Assert.Equal(country, id.Country);
    }

    [Theory]
    [InlineData("91990000EXAMPLE01X")]
    [InlineData("91990000 example 01x")]
    [InlineData("9199-0000-EXAMPLE-01X")]
    public void Finds_a_chinese_company_by_its_social_credit_code(string typed)
    {
        var screener = Screener("Unified Social Credit Code (USCC) 91990000EXAMPLE01X (China).", "Unified Social Credit Code (USCC) 91990000EXAMPLE02X (China).");

        var match = Assert.Single(screener.Screen(new ScreeningRequest("OTHER NAME") { IdNumber = typed }));

        Assert.Equal(500, match.Entry.Id);
        Assert.Equal("Unified Social Credit Code (USCC)", Assert.Single(match.IdentifierMatches).Listed.Label);
    }

    [Fact]
    public void Id_numbers_are_kept_apart_from_contact_identifiers()
    {
        var entry = Entry("Email Address info@example.test; Passport A1234567 (Freedonia); DOB 1970.");

        Assert.Equal(IdentifierType.Email, Assert.Single(entry.Identifiers).Type);
        Assert.Equal(IdentifierType.Passport, Assert.Single(entry.IdNumbers).Type);
    }

    [Fact]
    public void Two_numbers_in_one_part_keep_the_first()
    {
        var id = Assert.Single(Entry("Passport OR801168 and Kuwaiti National ID No. 281020505755").IdNumbers);

        Assert.Equal("OR801168", id.Value);
    }

    [Theory]
    [InlineData("A 123 4567")]
    [InlineData("a1234567")]
    [InlineData("A-1234567.")]
    public void Matches_ignoring_spaces_punctuation_and_case(string query)
    {
        var screener = Screener("Passport A1234567 (Freedonia)");

        var hit = Assert.Single(screener.ScreenIdentifier(IdentifierType.IdNumber, query));
        Assert.Equal(IdentifierMatchLevel.Exact, hit.Level);
        Assert.Equal(IdentifierType.Passport, hit.Listed.Type);
    }

    [Theory]
    [InlineData("IMO 9187629")]
    [InlineData("9187629")]
    [InlineData("imo9187629")]
    public void Imo_number_matches_with_or_without_the_prefix(string query)
    {
        var screener = Screener("Vessel Registration Identification IMO 9187629");

        Assert.Single(screener.ScreenIdentifier(IdentifierType.IdNumber, query));
    }

    [Fact]
    public void Swift_branch_code_matches_the_listed_bank()
    {
        var screener = Screener("SWIFT/BIC EXMPGB2L");

        var hit = Assert.Single(screener.ScreenIdentifier(IdentifierType.IdNumber, "EXMPGB2LXXX"));
        Assert.Equal(IdentifierMatchLevel.SameBank, hit.Level);
        Assert.Equal(IdentifierMatchLevel.Exact, Assert.Single(screener.ScreenIdentifier(IdentifierType.SwiftBic, "EXMP GB 2L")).Level);
    }

    [Fact]
    public void A_specific_type_only_matches_numbers_of_that_type()
    {
        var screener = Screener("Passport 77001234 (Freedonia)", "Tax ID No. 77001234 (Sylvania)");

        Assert.Equal(2, screener.ScreenIdentifier(IdentifierType.IdNumber, "77001234").Count);
        Assert.Equal(IdentifierType.TaxId, Assert.Single(screener.ScreenIdentifier(IdentifierType.TaxId, "77001234")).Listed.Type);
    }

    [Fact]
    public void Screening_request_finds_a_party_by_id_number_when_the_name_differs()
    {
        var screener = Screener("Vessel Registration Identification IMO 9187629");

        var match = Assert.Single(screener.Screen(new ScreeningRequest("Completely Different Name") { IdNumber = "IMO 9187629" }));

        Assert.Equal(MatchBasis.Identifier, match.MatchedBy);
        Assert.Contains("ID number IMO 9187629 matches listed Vessel Registration Identification IMO 9187629", match.Explain());
    }

    [Theory]
    [InlineData("1234")]
    [InlineData("ABCDEFG")]
    [InlineData("--")]
    public void Too_short_or_digitless_id_numbers_are_rejected(string value)
    {
        Assert.Throws<ArgumentException>(() => new ScreeningRequest("Name") { IdNumber = value });
    }

    [Fact]
    public void Unrelated_numbers_do_not_match()
    {
        var screener = Screener("Passport A1234567 (Freedonia)", "Registration Number 22839 (Sylvania)");

        Assert.Empty(screener.ScreenIdentifier(IdentifierType.IdNumber, "A1234568"));
        Assert.Empty(screener.ScreenIdentifier(IdentifierType.IdNumber, "228390"));
    }

    [Fact]
    public void List_diff_reports_a_new_id_number()
    {
        var older = SanctionsList.Load(new StringReader("600,\"SEA STAR\",\"vessel\",\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"));
        var newer = SanctionsList.Load(new StringReader("600,\"SEA STAR\",\"vessel\",\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Vessel Registration Identification IMO 9187629.\"\r\n"));

        var change = Assert.Single(SanctionsListDiff.Compare(older, newer).Changed);

        Assert.Equal(IdentifierType.ImoNumber, Assert.Single(change.IdentifiersAdded).Type);
        Assert.True(change.AffectsScreening);
    }
}
