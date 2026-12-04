using OfacMatch.Data;

namespace OfacMatch.Tests;

/// <summary>A small synthetic list in OFAC's legacy flat-file format. All names are fictional.</summary>
internal static class TestList
{
    public const string Sdn =
        "100,\"DOE, John Michael\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 15 Mar 1970; POB Exampletown, Freedonia.\"\r\n" +
        "101,\"EXAMPLE TRADING CO., LTD.\",-0- ,\"IRAN] [SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"a.k.a. 'ETC'.\"\r\n" +
        "102,\"MUHAMMAD, Ahmad\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1965; alt. DOB 1966.\"\r\n" +
        "103,\"SEA STAR\",\"vessel\",\"IRAN\",-0- ,\"9ABC1\",\"Crude Oil Tanker\",-0- ,-0- ,\"Freedonia\",-0- ,-0- \r\n" +
        "104,\"O'NEIL, Seamus\",\"individual\",\"SDNTK\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB Jun 1980.\"\r\n" +
        "\u001a";

    public const string Alt =
        "100,1,\"aka\",\"DOE, Johnny\",-0- \r\n" +
        "101,2,\"fka\",\"EXAMPLE TRADERS LIMITED\",-0- \r\n" +
        "\u001a";

    public const string Add =
        "100,1,-0- ,\"Exampletown\",\"Freedonia\",-0- \r\n" +
        "101,2,\"1 Harbor Road\",\"Port City\",\"Sylvania\",-0- \r\n" +
        "\u001a";

    /// <summary>The overflow text for entry 104, as SDN_COMMENTS.CSV publishes it.</summary>
    public const string CommentsTail = " Website www.oneil-example.test.";

    public const string Comments =
        "104,\"" + CommentsTail + "\"\r\n" +
        "\u001a";

    /// <summary>
    /// A small fictional non-SDN Consolidated Sanctions List (CONS_PRIM.CSV). Entry 100 is also on the SDN list;
    /// entry 202 has a weak alias in its remarks, as OFAC publishes them.
    /// </summary>
    public const string ConsPrim =
        "100,\"DOE, John Michael\",\"individual\",\"SDGT] [NS-PLC\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 15 Mar 1970.\"\r\n" +
        "200,\"NORTHWIND ENERGY PJSC\",-0- ,\"UKRAINE-EO13662] [RUSSIA-EO14024\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Executive Order 13662 Directive Determination - Subject to Directive 4.\"\r\n" +
        "201,\"LAKESIDE MILITARY ELECTRONICS CO\",-0- ,\"CMIC-EO13959\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n" +
        "202,\"ROE, Richard\",\"individual\",\"NS-PLC\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1960; a.k.a. 'RICKY'.\"\r\n" +
        "203,\"EXAMPLE OFFSHORE BANK\",-0- ,\"561-Related\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n" +
        "204,\"EVADER HOLDINGS LTD\",-0- ,\"FSE-SY\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n" +
        "205,\"HARBOR TRUST COMPANY\",-0- ,\"HKAA\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n" +
        "\u001a";

    public const string ConsAlt =
        "200,10,\"aka\",\"NORTHWIND PJSC\",-0- \r\n" +
        "\u001a";

    public const string ConsAdd =
        "201,11,-0- ,\"Lakeside\",\"Sylvania\",-0- \r\n" +
        "\u001a";

    public const string ConsComments =
        "205,\" Website www.harbor-trust.test.\"\r\n" +
        "\u001a";

    /// <summary>The SDN list and the fictional non-SDN list together.</summary>
    public static SanctionsList LoadWithNonSdn() =>
        SanctionsList.Load(
            new StringReader(Sdn), new StringReader(Alt), new StringReader(Add), new StringReader(Comments),
            new StringReader(ConsPrim), new StringReader(ConsAlt), new StringReader(ConsAdd), new StringReader(ConsComments));

    public static SanctionsList Load() =>
        SanctionsList.Load(new StringReader(Sdn), new StringReader(Alt), new StringReader(Add));
}
