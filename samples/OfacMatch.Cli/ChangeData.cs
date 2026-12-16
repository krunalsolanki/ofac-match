using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OfacMatch.Data;

/// <summary>
/// Writes the changes between two copies of the SDN list as research data: a cumulative changes.csv
/// (one row per change), one JSON file per comparison, and lists.csv with SHA-256 hashes of each copy.
/// </summary>
internal static class ChangeData
{
    private static readonly string[] ListFiles = { "SDN.CSV", "ALT.CSV", "ADD.CSV", "SDN_COMMENTS.CSV" };
    private const string ChangesHeader = "list_date,previous_list_date,entry_id,entry_name,entry_type,programs,change,field,old_value,new_value";
    private const string ListsHeader = "list_date,entries,aliases,identifiers,sha256_sdn,sha256_alt,sha256_add,sha256_comments";

    public static void Write(SanctionsListDiff diff, SanctionsList older, SanctionsList newer,
        string olderFolder, string newerFolder, string fromDate, string toDate, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = Rows(diff, fromDate, toDate).ToList();

        // changes.csv: replace any earlier rows for the same list date, so a rerun doesn't duplicate them.
        var changesPath = Path.Combine(outDir, "changes.csv");
        var kept = File.Exists(changesPath)
            ? File.ReadAllLines(changesPath).Skip(1).Where(l => !l.StartsWith(toDate + ",", StringComparison.Ordinal))
            : Enumerable.Empty<string>();
        File.WriteAllLines(changesPath, new[] { ChangesHeader }.Concat(kept).Concat(rows), new UTF8Encoding(false));

        // lists.csv: one row per list copy, with hashes that prove which files were compared.
        var listsPath = Path.Combine(outDir, "lists.csv");
        var lists = File.Exists(listsPath) ? File.ReadAllLines(listsPath).Skip(1).ToList() : new List<string>();
        Upsert(lists, ListRow(fromDate, older, olderFolder));
        Upsert(lists, ListRow(toDate, newer, newerFolder));
        lists.Sort(StringComparer.Ordinal);
        File.WriteAllLines(listsPath, new[] { ListsHeader }.Concat(lists), new UTF8Encoding(false));

        var json = new
        {
            list_date = toDate,
            previous_list_date = fromDate,
            counts = new
            {
                added = diff.Added.Count,
                removed = diff.Removed.Count,
                changed = diff.Changed.Count,
                to_rescreen = diff.EntriesToRescreen.Count,
            },
            added = diff.Added.Select(Summary),
            removed = diff.Removed.Select(Summary),
            changed = diff.Changed.Select(c => new
            {
                id = c.After.Id,
                name = c.After.Name,
                affects_screening = c.AffectsScreening,
                changes = Fields(c).Select(f => new { field = f.Field, old_value = f.Old, new_value = f.New }),
            }),
        };
        File.WriteAllText(
            Path.Combine(outDir, toDate + ".json"),
            JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    // "identifiers" keeps its first meaning (email, website, phone, fax and crypto addresses). ID numbers such as
    // passports and registration numbers are listed separately in "id_numbers", with the country OFAC gives.
    // The Markdown summary counts both, so both must be here.
    private static object Summary(SanctionsEntry e) => new
    {
        id = e.Id,
        name = e.Name,
        type = e.Type.ToString(),
        programs = e.Programs,
        aliases = e.Aliases.Select(a => a.Name),
        identifiers = e.Identifiers.Select(i => new { type = i.Type.ToString(), label = i.Label, value = i.Value }),
        id_numbers = e.IdNumbers.Select(i => new { type = i.Type.ToString(), label = i.Label, value = i.Value, country = i.Country }),
    };

    private static IEnumerable<string> Rows(SanctionsListDiff diff, string fromDate, string toDate)
    {
        string Row(SanctionsEntry e, string change, string field, string? oldValue, string? newValue) =>
            string.Join(",", new[]
            {
                toDate, fromDate, e.Id.ToString(CultureInfo.InvariantCulture), e.Name, e.Type.ToString(),
                string.Join(";", e.Programs), change, field, oldValue ?? "", newValue ?? "",
            }.Select(Csv));

        foreach (var e in diff.Added)
        {
            yield return Row(e, "added", "", null, e.Name);
        }

        foreach (var e in diff.Removed)
        {
            yield return Row(e, "removed", "", e.Name, null);
        }

        foreach (var c in diff.Changed)
        {
            foreach (var f in Fields(c))
            {
                yield return Row(c.After, "changed", f.Field, f.Old, f.New);
            }
        }
    }

    // One record per changed detail. Remarks and title are given in full, since they hold dates of birth and notes.
    private static IEnumerable<(string Field, string? Old, string? New)> Fields(SanctionsEntryChange c)
    {
        foreach (var n in c.NamesAdded) yield return ("name", null, n);
        foreach (var n in c.NamesRemoved) yield return ("name", n, null);
        if (c.TypeChanged) yield return ("type", c.Before.Type.ToString(), c.After.Type.ToString());
        foreach (var p in c.ProgramsAdded) yield return ("program", null, p);
        foreach (var p in c.ProgramsRemoved) yield return ("program", p, null);
        foreach (var i in c.IdentifiersAdded) yield return ("identifier", null, i.ToString());
        foreach (var i in c.IdentifiersRemoved) yield return ("identifier", i.ToString(), null);
        if (c.AddressesChanged) yield return ("address", Addresses(c.Before), Addresses(c.After));
        if (!string.Equals(c.Before.Title, c.After.Title, StringComparison.Ordinal)) yield return ("title", c.Before.Title, c.After.Title);
        if (!string.Equals(c.Before.Remarks, c.After.Remarks, StringComparison.Ordinal)) yield return ("remarks", c.Before.Remarks, c.After.Remarks);
    }

    private static string Addresses(SanctionsEntry e) =>
        string.Join(" | ", e.Addresses.Select(a => string.Join(", ", new[] { a.Street, a.CityStateZip, a.Country }.Where(x => !string.IsNullOrWhiteSpace(x)))));

    private static string ListRow(string date, SanctionsList list, string folder) =>
        string.Join(",", new[]
        {
            date,
            list.Entries.Count.ToString(CultureInfo.InvariantCulture),
            list.Entries.Sum(e => e.Aliases.Count).ToString(CultureInfo.InvariantCulture),
            list.Entries.Sum(e => e.Identifiers.Count).ToString(CultureInfo.InvariantCulture),
        }.Concat(ListFiles.Select(f => Hash(Path.Combine(folder, f)))));

    private static void Upsert(List<string> rows, string row)
    {
        var date = row.Substring(0, row.IndexOf(',', StringComparison.Ordinal) + 1);
        rows.RemoveAll(r => r.StartsWith(date, StringComparison.Ordinal));
        rows.Add(row);
    }

    // Empty when the file is missing (older copies may lack SDN_COMMENTS.CSV).
    private static string Hash(string path)
    {
        if (!File.Exists(path))
        {
            return "";
        }

        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string Csv(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
