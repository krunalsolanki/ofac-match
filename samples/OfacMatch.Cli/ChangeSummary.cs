using System.Globalization;
using System.Text;
using OfacMatch.Data;
using OfacMatch.Screening;

/// <summary>Writes a plain-English Markdown summary of the changes between two versions of the SDN list.</summary>
internal static class ChangeSummary
{
    private const int MaxRows = 200;

    public static string ToMarkdown(SanctionsListDiff diff, string fromLabel, string toLabel)
    {
        var md = new StringBuilder();
        md.AppendLine($"# Changes to the OFAC SDN list: {fromLabel} to {toLabel}");
        md.AppendLine();

        if (!diff.HasChanges)
        {
            md.AppendLine($"OFAC made no changes to the SDN list between {fromLabel} and {toLabel}.");
            md.AppendLine();
            AppendFooter(md);
            return md.ToString();
        }

        var rescreen = diff.Changed.Count(c => c.AffectsScreening);
        md.AppendLine(
            $"Between {fromLabel} and {toLabel}, OFAC added {Count(diff.Added.Count, "entry", "entries")} to the SDN list " +
            (diff.Removed.Count == 0 ? "and removed none. " : $"and removed {Count(diff.Removed.Count, "entry", "entries")}. ") +
            (diff.Changed.Count == 0
                ? "No existing entries changed."
                : $"{Capitalize(Count(diff.Changed.Count, "existing entry", "existing entries"))} changed; " +
                  $"{rescreen} of them gained a name, an alias or an identifier."));
        md.AppendLine();
        md.AppendLine(
            $"Customers should be rescreened against {Count(diff.EntriesToRescreen.Count, "entry", "entries")}: " +
            "the new entries and the changed entries with new names, aliases or identifiers.");
        md.AppendLine();
        if (diff.Removed.Count + diff.EntriesThatLostDetails.Count > 0)
        {
            var lost = new List<string>();
            if (diff.Removed.Count > 0)
            {
                lost.Add(Count(diff.Removed.Count, "removed entry", "removed entries"));
            }

            if (diff.EntriesThatLostDetails.Count > 0)
            {
                lost.Add(Count(diff.EntriesThatLostDetails.Count, "changed entry", "changed entries") + " that lost a name, an alias or an identifier");
            }

            md.AppendLine($"Earlier decisions may need another look when they relied on {string.Join(" or ", lost)}.");
            md.AppendLine();
        }

        if (diff.Added.Count > 0)
        {
            var types = diff.Added.GroupBy(e => e.Type).OrderBy(g => g.Key)
                .Select(g => Count(g.Count(), TypeName(g.Key, plural: false), TypeName(g.Key, plural: true)));
            md.AppendLine($"- **New entries by type:** {string.Join(", ", types)}.");

            var programs = diff.Added.SelectMany(e => e.Programs.Distinct(StringComparer.Ordinal))
                .GroupBy(p => p, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(5)
                .Select(g => $"{g.Key} ({g.Count()})");
            md.AppendLine($"- **Most common programs among new entries:** {string.Join(", ", programs)}.");
        }

        var newIdentifiers = diff.Added.SelectMany(e => e.Identifiers.Concat(e.IdNumbers))
            .Concat(diff.Changed.SelectMany(c => c.IdentifiersAdded))
            .ToList();
        if (newIdentifiers.Count > 0)
        {
            var kinds = newIdentifiers.GroupBy(i => i.Type).OrderBy(g => g.Key)
                .Select(g => Count(g.Count(), IdentifierName(g.Key, plural: false), IdentifierName(g.Key, plural: true)));
            md.AppendLine($"- **New identifiers and ID numbers** (in new and changed entries): {string.Join(", ", kinds)}. A name check alone does not see these.");
        }

        md.AppendLine();
        AppendEntries(md, "New entries", diff.Added);
        AppendEntries(md, "Removed entries", diff.Removed);

        if (diff.Changed.Count > 0)
        {
            // Changes to names, programs, identifiers, type or addresses are listed one by one. Changes only to the
            // remarks or title (OFAC sometimes adds the same note to hundreds of entries) are counted instead.
            var detailed = diff.Changed.Where(c => !OnlyRemarks(c)).ToList();
            var remarksOnly = diff.Changed.Count - detailed.Count;

            md.AppendLine($"## Changed entries ({diff.Changed.Count:N0})");
            md.AppendLine();
            foreach (var change in detailed.Take(MaxRows))
            {
                md.AppendLine($"- **{Escape(change.After.Name)}** (entry {change.After.Id}): {Escape(string.Join("; ", change.Describe()))}.");
            }

            AppendMore(md, detailed.Count);
            if (remarksOnly > 0)
            {
                md.AppendLine();
                md.AppendLine(
                    $"{Capitalize(Count(remarksOnly, "other entry", "other entries"))} changed only in the remarks or the title, " +
                    "for example a new note from OFAC. These changes do not add names or identifiers to screen against.");
            }

            md.AppendLine();
        }

        AppendFooter(md);
        return md.ToString();
    }

    private static bool OnlyRemarks(SanctionsEntryChange c) =>
        c.NamesAdded.Count == 0 && c.NamesRemoved.Count == 0 && c.ProgramsAdded.Count == 0 && c.ProgramsRemoved.Count == 0
        && c.IdentifiersAdded.Count == 0 && c.IdentifiersRemoved.Count == 0 && !c.TypeChanged && !c.AddressesChanged;

    private static void AppendEntries(StringBuilder md, string heading, IReadOnlyList<SanctionsEntry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        md.AppendLine($"## {heading} ({entries.Count})");
        md.AppendLine();
        md.AppendLine("| Entry | Name | Type | Programs |");
        md.AppendLine("|---|---|---|---|");
        foreach (var entry in entries.Take(MaxRows))
        {
            md.AppendLine($"| {entry.Id} | {Escape(entry.Name)} | {entry.Type} | {Escape(string.Join(", ", entry.Programs))} |");
        }

        AppendMore(md, entries.Count);
        md.AppendLine();
    }

    private static void AppendMore(StringBuilder md, int count)
    {
        if (count > MaxRows)
        {
            md.AppendLine();
            md.AppendLine($"…and {count - MaxRows:N0} more.");
        }
    }

    private static void AppendFooter(StringBuilder md)
    {
        var version = typeof(SanctionsList).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        md.AppendLine("---");
        md.AppendLine();
        md.AppendLine(
            $"Generated automatically by [OfacMatch](https://github.com/krunalsolanki/ofac-match) {version} from OFAC's SDN files " +
            "(SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV). It is a summary, not the official record: " +
            "see OFAC's [Recent Actions](https://ofac.treasury.gov/recent-actions) for the official notices. Not legal advice.");
    }

    private static string Count(int n, string singular, string plural) =>
        n.ToString("N0", CultureInfo.InvariantCulture) + " " + (n == 1 ? singular : plural);

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    private static string TypeName(EntryType type, bool plural) => type switch
    {
        EntryType.Individual => plural ? "individuals" : "individual",
        EntryType.Vessel => plural ? "vessels" : "vessel",
        EntryType.Aircraft => plural ? "aircraft" : "aircraft",
        _ => plural ? "entities" : "entity",
    };

    private static string IdentifierName(IdentifierType type, bool plural)
    {
        if (plural)
        {
            return IdentifierNames.Of(type, plural: true);
        }

        // "Passport" -> "passport", but keep "ID number", "MMSI" and "SWIFT/BIC" as they are.
        var one = IdentifierNames.Of(type);
        return one.Length > 1 && char.IsUpper(one[1]) ? one : char.ToLowerInvariant(one[0]) + one.Substring(1);
    }

    // Keep table cells and list items intact: pipes split cells, and line breaks end them.
    private static string Escape(string text) =>
        text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
