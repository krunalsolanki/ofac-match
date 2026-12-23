namespace OfacMatch.Data;

/// <summary>
/// What changed between two versions of the SDN list (and of the non-SDN lists, when loaded): entries added, removed
/// and changed. Compare lists loaded the same way (for example both with SDN_COMMENTS.CSV, and both with or both without
/// the non-SDN lists), or remarks will differ only because one copy has the cut-off text and the other does not, and
/// every non-SDN entry will look added or removed.
/// </summary>
public sealed class SanctionsListDiff
{
    private SanctionsListDiff(
        IReadOnlyList<SanctionsEntry> added,
        IReadOnlyList<SanctionsEntry> removed,
        IReadOnlyList<SanctionsEntryChange> changed)
    {
        Added = added;
        Removed = removed;
        Changed = changed;
        EntriesToRescreen = added
            .Concat(changed.Where(c => c.AffectsScreening).Select(c => c.After))
            .OrderBy(e => e.Id)
            .ToList();
        EntriesThatLostDetails = changed.Where(c => c.AffectsPastDecisions).ToList();
    }

    /// <summary>Entries in the newer list that the older list did not have, ordered by entry number.</summary>
    public IReadOnlyList<SanctionsEntry> Added { get; }

    /// <summary>Entries in the older list that the newer list no longer has, ordered by entry number.</summary>
    public IReadOnlyList<SanctionsEntry> Removed { get; }

    /// <summary>Entries in both lists whose details changed, ordered by entry number.</summary>
    public IReadOnlyList<SanctionsEntryChange> Changed { get; }

    /// <summary>
    /// The entries to rescreen existing customers against: every added entry, plus changed entries
    /// that gained a name, alias or identifier, changed type or were added to a list (for example moved from a non-SDN
    /// list to the SDN list). A removed name or entry cannot give a new match, so it is not here, but an earlier decision
    /// may have relied on it: see <see cref="Removed"/> and <see cref="EntriesThatLostDetails"/>. A new weak alias alone does not count, because weak
    /// aliases are not screened by default: if you screen them, also rescreen entries with
    /// <see cref="SanctionsEntryChange.WeakAliasesAdded"/>.
    /// </summary>
    public IReadOnlyList<SanctionsEntry> EntriesToRescreen { get; }

    /// <summary>
    /// Changed entries that lost a name, alias, weak alias or identifier, ordered by entry number. An earlier decision
    /// that relied on the removed detail may need another look, and so may one on an entry in <see cref="Removed"/>.
    /// <see cref="Screening.PastDecisions.Find"/> finds them among your saved screening records.
    /// </summary>
    public IReadOnlyList<SanctionsEntryChange> EntriesThatLostDetails { get; }

    /// <summary>Whether anything was added, removed or changed.</summary>
    public bool HasChanges => Added.Count > 0 || Removed.Count > 0 || Changed.Count > 0;

    /// <summary>Compares an older and a newer version of the list.</summary>
    /// <exception cref="ArgumentNullException">A list is null.</exception>
    public static SanctionsListDiff Compare(SanctionsList older, SanctionsList newer)
    {
        Guard.NotNull(older, nameof(older));
        Guard.NotNull(newer, nameof(newer));

        var before = ById(older);
        var after = ById(newer);

        var added = after.Values.Where(e => !before.ContainsKey(e.Id)).OrderBy(e => e.Id).ToList();
        var removed = before.Values.Where(e => !after.ContainsKey(e.Id)).OrderBy(e => e.Id).ToList();
        var changed = after.Values
            .Where(e => before.ContainsKey(e.Id))
            .Select(e => SanctionsEntryChange.Create(before[e.Id], e))
            .OfType<SanctionsEntryChange>()
            .OrderBy(c => c.After.Id)
            .ToList();

        return new SanctionsListDiff(added, removed, changed);
    }

    // OFAC entry numbers are unique; if a file ever repeats one, the last row wins, as in a lookup.
    private static Dictionary<int, SanctionsEntry> ById(SanctionsList list)
    {
        var byId = new Dictionary<int, SanctionsEntry>();
        foreach (var entry in list.Entries)
        {
            byId[entry.Id] = entry;
        }

        return byId;
    }
}

/// <summary>How one entry changed between two versions of the list.</summary>
public sealed class SanctionsEntryChange
{
    private SanctionsEntryChange(SanctionsEntry before, SanctionsEntry after)
    {
        Before = before;
        After = after;

        var namesBefore = Names(before);
        var namesAfter = Names(after);
        NamesAdded = namesAfter.Where(n => !namesBefore.Contains(n)).ToList();
        NamesRemoved = namesBefore.Where(n => !namesAfter.Contains(n)).ToList();

        ProgramsAdded = after.Programs.Where(p => !before.Programs.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        ProgramsRemoved = before.Programs.Where(p => !after.Programs.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();

        // Contact and payment identifiers and ID numbers together: a new passport number matters as much as a new email.
        var listedBefore = before.Identifiers.Concat(before.IdNumbers).ToList();
        var listedAfter = after.Identifiers.Concat(after.IdNumbers).ToList();
        var idsBefore = new HashSet<string>(listedBefore.Select(IdentifierKey), StringComparer.Ordinal);
        var idsAfter = new HashSet<string>(listedAfter.Select(IdentifierKey), StringComparer.Ordinal);
        IdentifiersAdded = listedAfter.Where(i => !idsBefore.Contains(IdentifierKey(i))).ToList();
        IdentifiersRemoved = listedBefore.Where(i => !idsAfter.Contains(IdentifierKey(i))).ToList();

        ListsAdded = after.Lists.Where(l => !before.Lists.Contains(l)).ToList();
        ListsRemoved = before.Lists.Where(l => !after.Lists.Contains(l)).ToList();

        var weakBefore = new HashSet<string>(before.WeakAliases.Select(a => a.Name), StringComparer.Ordinal);
        var weakAfter = new HashSet<string>(after.WeakAliases.Select(a => a.Name), StringComparer.Ordinal);
        WeakAliasesAdded = after.WeakAliases.Select(a => a.Name).Where(n => !weakBefore.Contains(n)).ToList();
        WeakAliasesRemoved = before.WeakAliases.Select(a => a.Name).Where(n => !weakAfter.Contains(n)).ToList();

        TypeChanged = before.Type != after.Type;
        AddressesChanged = !new HashSet<string>(before.Addresses.Select(AddressKey), StringComparer.Ordinal)
            .SetEquals(after.Addresses.Select(AddressKey));
        OtherDetailsChanged = !string.Equals(before.Title, after.Title, StringComparison.Ordinal)
            || !string.Equals(before.Remarks, after.Remarks, StringComparison.Ordinal);
    }

    /// <summary>The entry in the older list.</summary>
    public SanctionsEntry Before { get; }

    /// <summary>The entry in the newer list.</summary>
    public SanctionsEntry After { get; }

    /// <summary>Lists the entry was added to, for example "SDN" when a non-SDN entry is designated.</summary>
    public IReadOnlyList<string> ListsAdded { get; }

    /// <summary>Lists the entry was removed from.</summary>
    public IReadOnlyList<string> ListsRemoved { get; }

    /// <summary>Weak aliases (from the remarks) that the newer entry has and the older one did not.</summary>
    public IReadOnlyList<string> WeakAliasesAdded { get; }

    /// <summary>Weak aliases that the older entry had and the newer one does not.</summary>
    public IReadOnlyList<string> WeakAliasesRemoved { get; }

    /// <summary>Primary names and aliases (not weak aliases) that the newer entry has and the older one did not.</summary>
    public IReadOnlyList<string> NamesAdded { get; }

    /// <summary>Primary names and aliases that the older entry had and the newer one does not.</summary>
    public IReadOnlyList<string> NamesRemoved { get; }

    /// <summary>Sanctions programs the entry was added to.</summary>
    public IReadOnlyList<string> ProgramsAdded { get; }

    /// <summary>Sanctions programs the entry was removed from.</summary>
    public IReadOnlyList<string> ProgramsRemoved { get; }

    /// <summary>Email addresses, websites, phone numbers, crypto addresses and ID numbers that are new in this entry.</summary>
    public IReadOnlyList<SanctionsIdentifier> IdentifiersAdded { get; }

    /// <summary>Identifiers that the older entry had and the newer one does not.</summary>
    public IReadOnlyList<SanctionsIdentifier> IdentifiersRemoved { get; }

    /// <summary>Whether the entry type changed, for example from entity to vessel.</summary>
    public bool TypeChanged { get; }

    /// <summary>Whether the set of addresses changed.</summary>
    public bool AddressesChanged { get; }

    /// <summary>Whether the title or the remarks text changed (remarks also hold dates of birth and identifiers).</summary>
    public bool OtherDetailsChanged { get; }

    /// <summary>
    /// Whether customers should be rescreened against this entry: it gained a name, alias or identifier,
    /// changed type (which changes which customers it is compared with), or was added to a list.
    /// </summary>
    public bool AffectsScreening => NamesAdded.Count > 0 || IdentifiersAdded.Count > 0 || TypeChanged || ListsAdded.Count > 0;

    /// <summary>
    /// Whether an earlier decision may have relied on something this entry no longer has: a name, alias, weak alias or
    /// identifier was removed. An alias that is now only a weak alias counts, because weak aliases are not screened by
    /// default; a weak alias that is now an ordinary one does not.
    /// </summary>
    public bool AffectsPastDecisions => NamesRemoved.Count > 0 || WeakAliasesRemoved.Except(NamesAdded, StringComparer.Ordinal).Any() || IdentifiersRemoved.Count > 0;

    /// <summary>The changes in plain English, one line each, for example "New alias: DOE, Johnny".</summary>
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string>();
        lines.AddRange(NamesAdded.Select(n => $"New name or alias: {n}"));
        lines.AddRange(NamesRemoved.Select(n => $"Name or alias removed: {n}"));
        lines.AddRange(WeakAliasesAdded.Select(n => $"New weak alias: {n}"));
        lines.AddRange(WeakAliasesRemoved.Select(n => $"Weak alias removed: {n}"));
        if (ListsAdded.Count > 0)
        {
            lines.Add($"Added to list: {string.Join(", ", ListsAdded)}");
        }

        if (ListsRemoved.Count > 0)
        {
            lines.Add($"Removed from list: {string.Join(", ", ListsRemoved)}");
        }

        if (TypeChanged)
        {
            lines.Add($"Type changed from {Before.Type} to {After.Type}");
        }

        if (ProgramsAdded.Count > 0)
        {
            lines.Add($"Added to program: {string.Join(", ", ProgramsAdded)}");
        }

        if (ProgramsRemoved.Count > 0)
        {
            lines.Add($"Removed from program: {string.Join(", ", ProgramsRemoved)}");
        }

        lines.AddRange(IdentifiersAdded.Select(i => $"New identifier: {i}"));
        lines.AddRange(IdentifiersRemoved.Select(i => $"Identifier removed: {i}"));
        if (AddressesChanged)
        {
            lines.Add("Addresses changed");
        }

        // Identifier and weak alias changes already come from the remarks, so only mention the remarks when nothing above explains them.
        if (OtherDetailsChanged && IdentifiersAdded.Count == 0 && IdentifiersRemoved.Count == 0
            && WeakAliasesAdded.Count == 0 && WeakAliasesRemoved.Count == 0)
        {
            lines.Add("Other details changed (title or remarks)");
        }

        return lines;
    }

    // Returns null when nothing changed.
    internal static SanctionsEntryChange? Create(SanctionsEntry before, SanctionsEntry after)
    {
        var change = new SanctionsEntryChange(before, after);
        var changed = change.NamesAdded.Count > 0 || change.NamesRemoved.Count > 0
            || change.ProgramsAdded.Count > 0 || change.ProgramsRemoved.Count > 0
            || change.IdentifiersAdded.Count > 0 || change.IdentifiersRemoved.Count > 0
            || change.ListsAdded.Count > 0 || change.ListsRemoved.Count > 0
            || change.TypeChanged || change.AddressesChanged || change.OtherDetailsChanged;
        return changed ? change : null;
    }

    private static List<string> Names(SanctionsEntry entry)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var name in new[] { entry.Name }.Concat(entry.Aliases.Select(a => a.Name)))
        {
            if (seen.Add(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static string IdentifierKey(SanctionsIdentifier identifier) => $"{identifier.Type}|{identifier.Value}";

    private static string AddressKey(SanctionsAddress address) =>
        $"{address.Street}|{address.CityStateZip}|{address.Country}";
}
