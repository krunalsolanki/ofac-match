using System.Globalization;
using OfacMatch.Data;

namespace OfacMatch.Screening;

/// <summary>What OFAC removed that an earlier match relied on.</summary>
public enum RemovedDetail
{
    /// <summary>The whole entry was removed from the list.</summary>
    Entry,

    /// <summary>The listed name, alias or weak alias that matched best was removed from the entry.</summary>
    Name,

    /// <summary>
    /// The listed name or alias that matched best is now only a weak alias of the entry. Weak aliases are not screened by
    /// default.
    /// </summary>
    NameNowWeak,

    /// <summary>A listed identifier that matched was removed from the entry, for example a passport number.</summary>
    Identifier,
}

/// <summary>What the same party gives on the newer list.</summary>
public enum PastDecisionOutcome
{
    /// <summary>
    /// Not screened again: no screener was given, or the record holds hashes instead of the searched details. Screen the
    /// customer again from your own data.
    /// </summary>
    NotScreenedAgain,

    /// <summary>The party still matches the entry, on another name or detail.</summary>
    StillMatches,

    /// <summary>The party no longer matches the entry.</summary>
    NoLongerMatches,
}

/// <summary>A match in a saved record that relied on something OFAC has since removed.</summary>
public sealed class PastDecision
{
    internal PastDecision(StoredRecord record, StoredMatch match, IReadOnlyList<RemovedDetail> removed, IReadOnlyList<string> removedValues, PastDecisionOutcome outcome, string? nowMatches)
    {
        RecordNumber = record.Number;
        ScreeningHash = record.ScreeningHash;
        RecordHash = record.RecordHash;
        CustomerId = record.CustomerId;
        AccountId = record.AccountId;
        ScreenedAtUtc = record.ScreenedAtUtc;
        ListFingerprint = record.ListFingerprint;
        HasLaterRecord = record.Next.Count > 0;
        EntryId = match.EntryId;
        ListedName = match.ListedName;
        Status = record.Status[match.EntryId];
        Removed = removed;
        RemovedValues = removedValues;
        Outcome = outcome;
        NowMatches = nowMatches;
    }

    /// <summary>The place of the record among the ones given, from 1.</summary>
    public int RecordNumber { get; }

    /// <summary>The record's screening hash.</summary>
    public string ScreeningHash { get; }

    /// <summary>The record's hash with its reviews.</summary>
    public string RecordHash { get; }

    /// <summary>Your customer ID, as the record has it.</summary>
    public string? CustomerId { get; }

    /// <summary>Your account ID, as the record has it.</summary>
    public string? AccountId { get; }

    /// <summary>When the screening ran.</summary>
    public DateTimeOffset ScreenedAtUtc { get; }

    /// <summary>The list copy it was screened against.</summary>
    public string ListFingerprint { get; }

    /// <summary>Whether one of the records given is a rescreening that follows this one, so the customer was screened again since.</summary>
    public bool HasLaterRecord { get; }

    /// <summary>OFAC's entry number.</summary>
    public int EntryId { get; }

    /// <summary>The entry's primary name, as the record has it.</summary>
    public string ListedName { get; }

    /// <summary>The status of the match from the reviews in the records given, for example "cleared" or "pending review" (<see cref="ScreeningStatuses"/>).</summary>
    public string Status { get; }

    /// <summary>What was removed: the entry, or the matched name (<see cref="RemovedDetail.NameNowWeak"/> when it is now only a weak alias), a matched identifier, or both.</summary>
    public IReadOnlyList<RemovedDetail> Removed { get; }

    /// <summary>The removed values as OFAC listed them.</summary>
    public IReadOnlyList<string> RemovedValues { get; }

    /// <summary>What the same party gives on the newer list.</summary>
    public PastDecisionOutcome Outcome { get; }

    /// <summary>When it still matches, what on, for example "DOE, John (score 100.0)"; otherwise null.</summary>
    public string? NowMatches { get; }

    /// <summary>The result as JSON, on one line unless <paramref name="indented"/> is true.</summary>
    public string ToJson(bool indented = false) => new JsonObject()
        .Add("recordNumber", RecordNumber)
        .Add("screeningHash", ScreeningHash)
        .Add("recordHash", RecordHash)
        .Add("customerId", CustomerId)
        .Add("accountId", AccountId)
        .Add("screenedAtUtc", ScreenedAtUtc)
        .Add("listFingerprint", ListFingerprint)
        .Add("hasLaterRecord", HasLaterRecord)
        .Add("entryId", EntryId)
        .Add("listedName", ListedName)
        .Add("status", Status)
        .Add("removed", JsonArray.Strings(Removed.Select(r => r.ToString())))
        .Add("removedValues", JsonArray.Strings(RemovedValues))
        .Add("outcome", Outcome.ToString())
        .Add("nowMatches", NowMatches)
        .ToJson(indented);
}

/// <summary>
/// Finds earlier decisions to look at again after OFAC removes something: saved records whose match relied on a name,
/// alias, identifier or whole entry that the newer list no longer has. <see cref="SanctionsListDiff.EntriesToRescreen"/>
/// covers only what was added, because a removal cannot give a new match; this covers the other side.
/// </summary>
/// <remarks>
/// These are likely cases, not proof of what a reviewer relied on. A record keeps the best matching name of each entry
/// only, so a match on a removed name that was not the best one is not found; nor is a removed date of birth, address or
/// nationality; nor a decision made without a saved record.
/// </remarks>
public sealed class PastDecisions
{
    private PastDecisions(IReadOnlyList<PastDecision> found, IReadOnlyList<string> problems, int recordsChecked)
    {
        Found = found;
        Problems = problems;
        RecordsChecked = recordsChecked;
    }

    /// <summary>The matches that relied on something removed, in the order of the records given.</summary>
    public IReadOnlyList<PastDecision> Found { get; }

    /// <summary>The records that were not checked and why, and two copies of one record. Empty when all were checked.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>How many records were checked.</summary>
    public int RecordsChecked { get; }

    /// <summary>Finds the past decisions that relied on what <paramref name="diff"/> removed.</summary>
    /// <param name="diff">The changes between the list the decisions were made on, or a later one, and the list in use now.</param>
    /// <param name="recordJsons">The saved records, each as stored, in any order.</param>
    /// <param name="newer">
    /// A screener on the newer list, with your settings, to say whether each party still matches the entry. The record's
    /// own minimum score is used. Null leaves <see cref="PastDecision.Outcome"/> as not screened again.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="diff"/> or <paramref name="recordJsons"/> is null.</exception>
    public static PastDecisions Find(SanctionsListDiff diff, IEnumerable<string> recordJsons, SanctionsScreener? newer = null)
    {
        Guard.NotNull(diff, nameof(diff));
        Guard.NotNull(recordJsons, nameof(recordJsons));
        var set = StoredRecordSet.Read(recordJsons);
        foreach (var first in set.Records.Where(r => r.Previous is null))
        {
            first.UpdateStatus();
        }

        foreach (var record in set.Records)
        {
            foreach (var review in record.Reviews)
            {
                record.Apply(review);
            }
        }

        var removedEntries = new HashSet<int>(diff.Removed.Select(e => e.Id));
        var lost = diff.EntriesThatLostDetails.ToDictionary(c => c.After.Id);
        var found = new List<PastDecision>();
        foreach (var record in set.Records.OrderBy(r => r.Number))
        {
            Dictionary<int, ScreeningMatch>? now = null;
            var screenedAgain = false;
            foreach (var match in record.Matches)
            {
                var (removed, values) = WhatWasRemoved(match, removedEntries, lost);
                if (removed.Count == 0)
                {
                    continue;
                }

                if (newer is not null && !screenedAgain)
                {
                    now = ScreenAgain(record, newer, set.Problems);
                    screenedAgain = true;
                }

                var still = now is not null && now.TryGetValue(match.EntryId, out var m) ? m : null;
                found.Add(new PastDecision(record, match, removed, values,
                    now is null ? PastDecisionOutcome.NotScreenedAgain : still is null ? PastDecisionOutcome.NoLongerMatches : PastDecisionOutcome.StillMatches,
                    still is null ? null : Describe(still)));
            }
        }

        return new PastDecisions(found, set.Problems, set.Records.Count);
    }

    private static (List<RemovedDetail> Removed, List<string> Values) WhatWasRemoved(StoredMatch match, HashSet<int> removedEntries, Dictionary<int, SanctionsEntryChange> lost)
    {
        var removed = new List<RemovedDetail>();
        var values = new List<string>();
        if (removedEntries.Contains(match.EntryId))
        {
            removed.Add(RemovedDetail.Entry);
            values.Add(match.ListedName);
            return (removed, values);
        }

        if (!lost.TryGetValue(match.EntryId, out var change))
        {
            return (removed, values);
        }

        // A match found by an identifier alone also has a closest name, but it did not rely on it.
        if (match.MatchedName is { } name && match.MatchedBy != nameof(MatchBasis.Identifier)
            && change.NamesRemoved.Concat(change.WeakAliasesRemoved).Contains(name, StringComparer.Ordinal)
            && !change.NamesAdded.Contains(name, StringComparer.Ordinal))
        {
            removed.Add(change.After.WeakAliases.Any(a => a.Name == name) ? RemovedDetail.NameNowWeak : RemovedDetail.Name);
            values.Add(name);
        }

        // The record describes each match as "Passport A1 matches listed Passport A1 (Iran)", and keeps the listed side
        // also when the searched details are hashed.
        // The label and the country are not compared: OFAC may have corrected them between the record and the older list.
        // Of the entry's values that fit, the longest is the one meant ("12 345" also ends with "345").
        var gone = new HashSet<string>(change.IdentifiersRemoved.Select(i => i.Value), StringComparer.Ordinal);
        var listedValues = change.Before.Identifiers.Concat(change.Before.IdNumbers).Select(i => i.Value).Distinct(StringComparer.Ordinal).ToList();
        var relied = new HashSet<string>(match.IdentifierMatches
            .Select(text => listedValues.Where(v => ListsValue(text, v)).OrderByDescending(v => v.Length).FirstOrDefault())
            .OfType<string>().Where(gone.Contains), StringComparer.Ordinal);
        var identifiers = change.IdentifiersRemoved.Where(i => relied.Contains(i.Value)).Select(i => i.ToString()).ToList();
        if (identifiers.Count > 0)
        {
            removed.Add(RemovedDetail.Identifier);
            values.AddRange(identifiers);
        }

        return (removed, values);
    }

    private static bool ListsValue(string text, string value)
    {
        var at = text.LastIndexOf(" listed ", StringComparison.Ordinal);
        if (at < 0)
        {
            return false;
        }

        var listed = text.Substring(at);
        var country = listed.LastIndexOf(" (", StringComparison.Ordinal);
        return listed.EndsWith(" " + value, StringComparison.Ordinal)
            || (country >= 0 && listed.EndsWith(")", StringComparison.Ordinal) && listed.Substring(0, country).EndsWith(" " + value, StringComparison.Ordinal));
    }

    // The searched details of the record against the newer list, at the record's own minimum score; null when they are hashed.
    private static Dictionary<int, ScreeningMatch>? ScreenAgain(StoredRecord record, SanctionsScreener newer, List<string> problems)
    {
        var query = (JsonObject)record.Root["query"]!;
        if (query.GetString("hashMethod") is not null)
        {
            return null;
        }

        try
        {
            var request = new ScreeningRequest(query.GetString("name") ?? string.Empty)
            {
                Type = query.GetString("type") is { } type ? (EntryType)Enum.Parse(typeof(EntryType), type) : null,
                YearOfBirth = StoredRecord.Int(query["yearOfBirth"]),
                Country = query.GetString("country"),
                Nationality = query.GetString("nationality"),
                Email = query.GetString("email"),
                Phone = query.GetString("phone"),
                Website = query.GetString("website"),
                CryptoAddress = query.GetString("cryptoAddress"),
                IdNumber = query.GetString("idNumber"),
                OtherIdNumbers = (query["otherIdNumbers"] as JsonArray)?.Items.OfType<JsonValue>().Select(v => v.Text).ToList() ?? new List<string>(),
            };
            if ((record.Root["options"] as JsonObject)?.GetString(nameof(ScreeningOptions.MinScore)) is { } minScore)
            {
                request.MinScore = double.Parse(minScore, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            return newer.Screen(request, int.MaxValue).ToDictionary(m => m.Entry.Id);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            problems.Add($"Record {record.Number} could not be screened again: {ex.Message.Split('\r', '\n')[0]}");
            return null;
        }
    }

    private static string Describe(ScreeningMatch match)
    {
        var name = $"{match.MatchedName} (score {match.Score.ToString("0.0", CultureInfo.InvariantCulture)})";
        var identifiers = string.Join(", ", match.IdentifierMatches.Select(i => i.Listed.ToString()));
        return match.MatchedBy switch
        {
            MatchBasis.Name => name,
            MatchBasis.Identifier => identifiers,
            _ => $"{name}, {identifiers}",
        };
    }
}
