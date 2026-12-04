namespace OfacMatch.Data;

/// <summary>
/// Short codes of the OFAC lists an entry can be on (<see cref="SanctionsEntry.Lists"/>): the SDN list and the six lists
/// of OFAC's non-SDN Consolidated Sanctions List.
/// </summary>
public static class SanctionsListNames
{
    /// <summary>Specially Designated Nationals and Blocked Persons List. Property of listed parties is blocked.</summary>
    public const string Sdn = "SDN";

    /// <summary>Sectoral Sanctions Identifications List.</summary>
    public const string Ssi = "SSI";

    /// <summary>Foreign Sanctions Evaders List.</summary>
    public const string Fse = "FSE";

    /// <summary>Non-SDN Palestinian Legislative Council List.</summary>
    public const string NsPlc = "NS-PLC";

    /// <summary>List of Foreign Financial Institutions Subject to Correspondent Account or Payable-Through Account Sanctions.</summary>
    public const string Capta = "CAPTA";

    /// <summary>Non-SDN Menu-Based Sanctions List.</summary>
    public const string NsMbs = "NS-MBS";

    /// <summary>Non-SDN Chinese Military-Industrial Complex Companies List.</summary>
    public const string NsCmic = "NS-CMIC";

    internal static readonly IReadOnlyList<string> SdnOnly = new[] { Sdn };

    // Display order: SDN first, then the non-SDN lists in the order OFAC presents them.
    private static readonly string[] Order = { Sdn, Ssi, Fse, NsPlc, Capta, NsMbs, NsCmic };

    /// <summary>The full name of a list, for example "Sectoral Sanctions Identifications List" for "SSI".</summary>
    public static string FullName(string code) => code switch
    {
        Sdn => "Specially Designated Nationals and Blocked Persons List",
        Ssi => "Sectoral Sanctions Identifications List",
        Fse => "Foreign Sanctions Evaders List",
        NsPlc => "Non-SDN Palestinian Legislative Council List",
        Capta => "Correspondent Account or Payable-Through Account Sanctions List",
        NsMbs => "Non-SDN Menu-Based Sanctions List",
        NsCmic => "Non-SDN Chinese Military-Industrial Complex Companies List",
        _ => code,
    };

    /// <summary>
    /// The non-SDN lists of an entry from OFAC's consolidated files (CONS_PRIM.CSV), worked out from its program tags,
    /// because the CSV files have no list column. The rule matched OFAC's own list names (from its enhanced XML) for all
    /// 486 consolidated entries on 4 December 2026. A program tag that names no other list means the Menu-Based Sanctions
    /// list, unless the entry is also on the SDN list, where such a tag is the SDN program.
    /// </summary>
    internal static IReadOnlyList<string> FromConsolidatedPrograms(IReadOnlyList<string> programs, bool alsoOnSdn)
    {
        var lists = new HashSet<string>(StringComparer.Ordinal);
        var other = false;
        foreach (var program in programs)
        {
            switch (program.ToUpperInvariant())
            {
                case "UKRAINE-EO13662": lists.Add(Ssi); break;
                case "NS-PLC": lists.Add(NsPlc); break;
                case "CMIC-EO13959": lists.Add(NsCmic); break;
                case "561-RELATED": lists.Add(Capta); break;
                case var p when p == "FSE" || p.StartsWith("FSE-", StringComparison.Ordinal): lists.Add(Fse); break;
                case "-": break; // from a tag with spaces, such as "CAATSA - RUSSIA"
                default: other = true; break;
            }
        }

        if ((other && !alsoOnSdn) || lists.Count == 0)
        {
            lists.Add(NsMbs);
        }

        return Sorted(lists);
    }

    internal static IReadOnlyList<string> Sorted(IEnumerable<string> lists)
    {
        var set = new HashSet<string>(lists, StringComparer.Ordinal);
        return Order.Where(set.Contains).Concat(set.Where(l => Array.IndexOf(Order, l) < 0).OrderBy(l => l, StringComparer.Ordinal)).ToList();
    }
}
