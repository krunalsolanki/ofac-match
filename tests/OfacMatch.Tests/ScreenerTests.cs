using System.Text;
using OfacMatch.Data;
using OfacMatch.Matching;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

public class ScreenerTests
{
    private readonly SanctionsScreener _screener = new(TestList.Load());

    [Theory]
    [InlineData("John Michael Doe")]
    [InlineData("DOE, John Michael")]
    [InlineData("Doe John Michael")]
    public void Exact_names_score_100_in_any_order(string name)
    {
        var match = Assert.Single(_screener.Screen(name));

        Assert.Equal(100, match.Score);
        Assert.Equal(100, match.Entry.Id);
    }

    [Fact]
    public void Misspelled_names_still_match()
    {
        var match = Assert.Single(_screener.Screen("Jon Michel Doe"));

        Assert.Equal(100, match.Entry.Id);
        Assert.InRange(match.Score, 85, 99.9);
    }

    [Fact]
    public void Aliases_are_screened_and_reported()
    {
        var match = Assert.Single(_screener.Screen("Johnny Doe"));

        Assert.Equal(NameKind.Aka, match.NameKind);
        Assert.Equal("DOE, Johnny", match.MatchedName);
    }

    [Fact]
    public void Transliterated_names_match()
    {
        var match = Assert.Single(_screener.Screen("Ahmed Mohammed"));

        Assert.Equal(102, match.Entry.Id);
    }

    [Fact]
    public void Company_suffixes_do_not_block_a_match()
    {
        var match = Assert.Single(_screener.Screen("Example Trading Company"));

        Assert.Equal(101, match.Entry.Id);
        Assert.Equal(100, match.Score);
    }

    [Fact]
    public void Former_names_are_matched()
    {
        var match = Assert.Single(_screener.Screen("Example Traders"));

        Assert.Equal(NameKind.Fka, match.NameKind);
    }

    [Theory]
    [InlineData("Jane Smith")]
    [InlineData("Krunal Solanki")]
    [InlineData("John Smith")]
    public void Unrelated_names_do_not_match(string name)
    {
        Assert.Empty(_screener.Screen(name));
    }

    [Fact]
    public void Type_filter_limits_results()
    {
        var request = new ScreeningRequest("Sea Star") { Type = EntryType.Individual };

        Assert.Empty(_screener.Screen(request));
        Assert.Single(_screener.Screen("Sea Star"));
    }

    [Fact]
    public void Date_of_birth_and_country_conflicts_are_flagged_not_hidden()
    {
        var request = new ScreeningRequest("John Michael Doe") { YearOfBirth = 1990, Country = "Sylvania" };

        var match = Assert.Single(_screener.Screen(request));

        Assert.True(match.DateOfBirthConflict);
        Assert.True(match.CountryConflict);
    }

    [Fact]
    public void Matching_date_of_birth_is_not_a_conflict()
    {
        var match = Assert.Single(_screener.Screen(new ScreeningRequest("John Michael Doe") { YearOfBirth = 1971 }));

        Assert.False(match.DateOfBirthConflict);
    }

    [Fact]
    public void Explain_describes_the_evidence()
    {
        var text = _screener.Screen("Jon Michel Doe").Single().Explain();

        Assert.Contains("Entry 100", text);
        Assert.Contains("JON -> JOHN", text);
        Assert.Contains("sounds alike", text);
    }

    [Fact]
    public void Lower_threshold_returns_more_candidates()
    {
        var broad = new SanctionsScreener(TestList.Load(), new ScreeningOptions { MinScore = 50 });

        Assert.True(broad.Screen("John Doe").Count >= _screener.Screen("John Doe").Count);
    }

    [Fact]
    public void Screening_finds_a_transliterated_given_name_and_explains_it()
    {
        const string sdn =
            "500,\"PETRENKO, Sergey Ivanovich\",\"individual\",\"UKRAINE-EO13660\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a";
        var list = SanctionsList.Load(new StringReader(sdn));
        var withoutEquivalents = new SanctionsScreener(list, new ScreeningOptions { Scoring = new ScoringOptions { UseNameEquivalents = false } });
        var withEquivalents = new SanctionsScreener(list);

        Assert.Empty(withoutEquivalents.Screen("Petrenko Serhii"));
        var match = Assert.Single(withEquivalents.Screen("Petrenko Serhii"));
        Assert.Equal(500, match.Entry.Id);
        Assert.Contains("SERHII -> SERGEY: similarity 0.990, same name in another spelling", match.Explain());

        // A second search reuses the screener's similarity cache.
        Assert.Single(withEquivalents.Screen("Petrenko Serhii"));
    }
    // A list where GUPTA is a common name part (40 fictional parties) and ZAWAHRA a rare one.
    private static SanctionsList CommonNameList()
    {
        var sdn = new StringBuilder();
        for (var i = 0; i < 40; i++)
        {
            sdn.Append($"{700 + i},\"GUPTA, Filler{i:D2}\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        }

        sdn.Append("600,\"GUPTA, Atul Kumar\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        sdn.Append("601,\"ZAWAHRA, Atul Kumar\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        sdn.Append("\u001a");
        return SanctionsList.Load(new StringReader(sdn.ToString()));
    }

    [Fact]
    public void A_weak_given_name_with_a_common_surname_no_longer_alerts()
    {
        var list = CommonNameList();
        var before = new SanctionsScreener(list, new ScreeningOptions { Scoring = new ScoringOptions { CommonPartEntries = 0 } });
        var now = new SanctionsScreener(list);

        Assert.Contains(before.Screen("Rahul Gupta"), m => m.Entry.Id == 600);
        Assert.DoesNotContain(now.Screen("Rahul Gupta"), m => m.Entry.Id == 600);
    }

    [Fact]
    public void The_common_name_rule_keeps_rare_names_and_full_matches()
    {
        var list = CommonNameList();
        var before = new SanctionsScreener(list, new ScreeningOptions { Scoring = new ScoringOptions { CommonPartEntries = 0 } });
        var now = new SanctionsScreener(list);

        // A rare surname still carries a weak given name, exactly as before.
        var rareBefore = Assert.Single(before.Screen("Rahul Zawahra"), m => m.Entry.Id == 601);
        var rareNow = Assert.Single(now.Screen("Rahul Zawahra"), m => m.Entry.Id == 601);
        Assert.Equal(rareBefore.Score, rareNow.Score);

        // The full name is still found, even with a common surname.
        Assert.Contains(now.Screen("Atul Kumar Gupta"), m => m.Entry.Id == 600 && m.Score >= 99);
    }
    [Fact]
    public void A_rare_surname_in_another_transliteration_still_matches_with_a_common_given_name()
    {
        // DMITRY is common on this list (40 fictional parties); GORITSKY is rare.
        var sdn = new StringBuilder();
        for (var i = 0; i < 40; i++)
        {
            sdn.Append($"{800 + i},\"FILLER{i:D2}, Dmitry\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        }

        sdn.Append("900,\"GORITSKY, Dmitry Yuryevich\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a");
        var list = SanctionsList.Load(new StringReader(sdn.ToString()));
        var before = new SanctionsScreener(list, new ScreeningOptions { Scoring = new ScoringOptions { CommonPartEntries = 0 } });
        var now = new SanctionsScreener(list);

        var expected = Assert.Single(before.Screen("Horytskyi Dmytro"), m => m.Entry.Id == 900);
        var actual = Assert.Single(now.Screen("Horytskyi Dmytro"), m => m.Entry.Id == 900);
        Assert.Equal(expected.Score, actual.Score);
    }

    [Theory]
    [InlineData("Limited Liability Company Medstandart", 960)]
    [InlineData("Medstandart LLC", 960)]
    [InlineData("Medstandart, Obshchestvo s ogranichennoy otvetstvennostyu", 960)]
    [InlineData("Mexglobo, Sociedad An\u00f3nima de Capital Variable", 961)]
    [InlineData("Mexglobo S.A. de C.V.", 961)]
    public void A_company_is_found_whichever_way_its_legal_form_is_written(string name, int id)
    {
        var list = SanctionsList.Load(new StringReader(
            "960,\"OBSHCHESTVO S OGRANICHENNOI OTVETSTVENNOSTYU MEDSTANDART\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"
            + "961,\"MEXGLOBO, S.A. DE C.V.\",-0- ,\"SDNTK\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"
            + "962,\"LIMITED LIABILITY COMPANY SANSARA\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a"));

        // Another company can still alert on the shared words of the form, below the right one.
        var match = new SanctionsScreener(list).Screen(name)[0];
        Assert.Equal(id, match.Entry.Id);
        Assert.Equal(100, match.Score);
    }

    // A legal form written in a way the normalization does not know must not hide a company that the full wording finds,
    // and a question mark may stand for a lost space as well as for a lost letter.
    [Theory]
    [InlineData("Ltd Liability Company Bastion", 965)]
    [InlineData("Limited LiabilityCompany Bastion", 965)]
    [InlineData("Limited?Liability?Company?Bastion", 965)]
    [InlineData("JOINT STCOK COMPANY TEKHNO", 966)]
    [InlineData("Obshchestvo ogranichennoi otvetstvennostyu Severnyy", 967)]
    [InlineData("TSYBULSKIY, Aleksandr?Vitalevich", 968)]
    [InlineData("TS?BULSKIY, Aleksandr Vitalevich", 968)]
    public void A_name_the_normalization_reads_wrongly_is_still_found(string name, int id)
    {
        var list = SanctionsList.Load(new StringReader(
            "965,\"LIMITED LIABILITY COMPANY BASTION\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"
            + "966,\"JOINT STOCK COMPANY TEKHNO\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"
            + "967,\"OBSHCHESTVO S OGRANICHENNOI OTVETSTVENNOSTYU SEVERNYY\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"
            + "968,\"TSYBULSKIY, Aleksandr Vitalevich\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a"));

        var match = Assert.Single(new SanctionsScreener(list).Screen(name), m => m.Entry.Id == id);
        Assert.Equal(match.NameScore.ComparedAsWritten, match.Explain().Contains("Compared as written"));
        Assert.Equal(!name.Contains("TS?B"), match.NameScore.ComparedAsWritten);
    }

    [Fact]
    public void A_particle_at_the_end_of_a_surname_counts_as_a_surname_part()
    {
        var list = SanctionsList.Load(new StringReader(
            "971,\"KHORRAM DEL, Hamid\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a"));

        Assert.True(Assert.Single(new SanctionsScreener(list, new ScreeningOptions { MinScore = 50 }).Screen("Reza Khorram Del")).NameScore.GivenNameDiscounted);
    }

    [Fact]
    public void Particles_of_one_surname_do_not_count_as_exact_surname_parts()
    {
        var list = SanctionsList.Load(new StringReader(
            "970,\"DE LOS REYES, Feliciano\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a"));
        var screener = new SanctionsScreener(list, new ScreeningOptions { MinScore = 1 });

        Assert.All(screener.Screen("Adriana Ruiz de los Reyes"), m => Assert.False(m.NameScore.GivenNameDiscounted));
        Assert.Equal(100, Assert.Single(screener.Screen("Feliciano de los Reyes")).Score);
    }

    private static SanctionsList SurnameList() =>
        SanctionsList.Load(new StringReader(
            "950,\"NAVARRETE SOLIS, Guillermo\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"
            + "951,\"PRADO, Guillermo\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a"));

    [Fact]
    public void A_nickname_with_two_exact_surname_parts_is_found()
    {
        var list = SurnameList();
        var before = new SanctionsScreener(list, new ScreeningOptions { Scoring = new ScoringOptions { RelaxGivenNameWhenSurnamesExact = false } });
        var now = new SanctionsScreener(list);

        Assert.DoesNotContain(before.Screen("Memo Navarrete Solis"), m => m.Entry.Id == 950);
        var match = Assert.Single(now.Screen("Memo Navarrete Solis"), m => m.Entry.Id == 950);
        Assert.True(match.NameScore.GivenNameDiscounted);
        Assert.Contains("surname parts match exactly", match.Explain());
    }

    [Fact]
    public void The_exact_surname_rule_needs_two_exact_surname_parts()
    {
        var list = SurnameList();
        var before = new SanctionsScreener(list, new ScreeningOptions { MinScore = 50, Scoring = new ScoringOptions { RelaxGivenNameWhenSurnamesExact = false } });
        var now = new SanctionsScreener(list, new ScreeningOptions { MinScore = 50 });

        // One exact surname part (PRADO) or a misspelt one (SOLIZ) is not enough: the scores are those of version 2.3.0.
        foreach (var (name, id) in new[] { ("Memo Prado", 951), ("Memo Navarrete Soliz", 950) })
        {
            var expected = Assert.Single(before.Screen(name), m => m.Entry.Id == id);
            var actual = Assert.Single(now.Screen(name), m => m.Entry.Id == id);
            Assert.False(actual.NameScore.GivenNameDiscounted);
            Assert.Equal(expected.Score, actual.Score);
        }
    }
}
