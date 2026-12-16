#if NET
using System.Text.Json;
using System.Text.RegularExpressions;
using OfacMatch.Data;

namespace OfacMatch.Tests;

// The SDN change-history data (docs/sdn-changes/data) is written by the command-line tool's ChangeData.
// These tests check that every ID number the Markdown summary counts is also in the per-date JSON file.
public class ChangeDataTests
{
    private const string Kept =
        "200,\"EXAMPLE TRADING CO., LTD.\",-0- ,\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n";

    private const string Added =
        "201,\"DOE, John\",\"individual\",\"CYBER4\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ," +
        "\"DOB 15 Mar 1970; Passport A1234567 (Freedonia); National ID No. 660000 73767 (Sylvania); Email Address doe@example.test.\"\r\n";

    private const string Removed =
        "202,\"SAMPLE HOLDING LLC\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Tax ID No. 7701234567 (Freedonia).\"\r\n";

    private static SanctionsList Load(string sdn) =>
        SanctionsList.Load(new StringReader(sdn), new StringReader(""), new StringReader(""));

    private static JsonElement WriteJson(SanctionsListDiff diff, SanctionsList older, SanctionsList newer, string dir)
    {
        // The list folders do not exist, so the file hashes in lists.csv are left empty.
        ChangeData.Write(diff, older, newer, Path.Combine(dir, "old"), Path.Combine(dir, "new"), "2026-12-10", "2026-12-15", dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "2026-12-15.json"))).RootElement.Clone();
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ofacmatch-changedata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Added_and_removed_entries_keep_their_id_numbers()
    {
        var older = Load(Kept + Removed);
        var newer = Load(Kept + Added);
        var dir = TempDir();
        try
        {
            var json = WriteJson(SanctionsListDiff.Compare(older, newer), older, newer, dir);

            var added = Assert.Single(json.GetProperty("added").EnumerateArray());
            Assert.Equal(201, added.GetProperty("id").GetInt32());
            // "identifiers" keeps its meaning: email, website, phone, fax and crypto addresses.
            var email = Assert.Single(added.GetProperty("identifiers").EnumerateArray());
            Assert.Equal("doe@example.test", email.GetProperty("value").GetString());
            var ids = added.GetProperty("id_numbers").EnumerateArray().ToList();
            Assert.Equal(2, ids.Count);
            Assert.Equal("Passport", ids[0].GetProperty("type").GetString());
            Assert.Equal("A1234567", ids[0].GetProperty("value").GetString());
            Assert.Equal("Freedonia", ids[0].GetProperty("country").GetString());
            Assert.Equal("NationalId", ids[1].GetProperty("type").GetString());
            Assert.Equal("660000 73767", ids[1].GetProperty("value").GetString());
            Assert.Equal("Sylvania", ids[1].GetProperty("country").GetString());

            var removed = Assert.Single(json.GetProperty("removed").EnumerateArray());
            var tax = Assert.Single(removed.GetProperty("id_numbers").EnumerateArray());
            Assert.Equal("TaxId", tax.GetProperty("type").GetString());
            Assert.Equal("7701234567", tax.GetProperty("value").GetString());
            Assert.Empty(removed.GetProperty("identifiers").EnumerateArray());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Entry_without_id_numbers_has_an_empty_list()
    {
        var older = Load(Kept);
        var newer = Load(Kept + "203,\"PLAIN NAME LTD\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        var dir = TempDir();
        try
        {
            var added = Assert.Single(WriteJson(SanctionsListDiff.Compare(older, newer), older, newer, dir)
                .GetProperty("added").EnumerateArray());

            Assert.Equal(JsonValueKind.Array, added.GetProperty("id_numbers").ValueKind);
            Assert.Empty(added.GetProperty("id_numbers").EnumerateArray());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Json_holds_every_new_identifier_and_id_number_the_summary_counts()
    {
        // A new entry, and a changed entry that gains a registration number.
        var older = Load(Kept);
        var newer = Load(Kept.Replace("-0- \r\n", "\"Registration Number 1027700000000 (Freedonia).\"\r\n") + Added);
        var diff = SanctionsListDiff.Compare(older, newer);
        var dir = TempDir();
        try
        {
            var json = WriteJson(diff, older, newer, dir);

            var inAdded = json.GetProperty("added").EnumerateArray()
                .Sum(e => e.GetProperty("identifiers").GetArrayLength() + e.GetProperty("id_numbers").GetArrayLength());
            var inChanged = json.GetProperty("changed").EnumerateArray()
                .SelectMany(c => c.GetProperty("changes").EnumerateArray())
                .Count(f => f.GetProperty("field").GetString() == "identifier" && f.GetProperty("new_value").ValueKind == JsonValueKind.String);
            Assert.Equal(4, inAdded + inChanged); // email, passport and national ID; and the registration number

            var markdown = ChangeSummary.ToMarkdown(diff, "10 December 2026", "15 December 2026");
            // The summary's line, e.g. "... (in new and changed entries): 1 email, 1 passport, ...". Its counts add up to the same total.
            var line = markdown.Split('\n').Single(l => l.Contains("New identifiers and ID numbers"));
            var counted = Regex.Matches(line.Substring(line.IndexOf("):", StringComparison.Ordinal)), @"(\d+) [a-z]")
                .Sum(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(inAdded + inChanged, counted);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
#endif
