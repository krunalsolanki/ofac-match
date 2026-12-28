using OfacMatch.Matching;

namespace OfacMatch.Tests;

public class MatchingTests
{
    [Theory]
    [InlineData("MARTHA", "MARHTA", 0.9444)]
    [InlineData("DWAYNE", "DUANE", 0.8222)]
    [InlineData("DIXON", "DICKSONX", 0.7667)]
    public void Jaro_matches_published_values(string a, string b, double expected)
    {
        Assert.Equal(expected, JaroWinkler.Jaro(a, b), 4);
    }

    [Theory]
    [InlineData("MARTHA", "MARHTA", 0.9611)]
    [InlineData("DWAYNE", "DUANE", 0.8400)]
    [InlineData("DIXON", "DICKSONX", 0.8133)]
    public void JaroWinkler_matches_published_values(string a, string b, double expected)
    {
        Assert.Equal(expected, JaroWinkler.Similarity(a, b), 4);
    }

    [Fact]
    public void JaroWinkler_skips_prefix_bonus_below_threshold_unless_disabled()
    {
        var jaro = JaroWinkler.Jaro("ABCXYZ", "ABQRST");

        Assert.True(jaro <= 0.7);
        Assert.Equal(jaro, JaroWinkler.Similarity("ABCXYZ", "ABQRST"));
        Assert.True(JaroWinkler.Similarity("ABCXYZ", "ABQRST", boostThreshold: 0) > jaro);
    }

    [Theory]
    [InlineData("Robert", "R163")]
    [InlineData("Rupert", "R163")]
    [InlineData("Rubin", "R150")]
    [InlineData("Ashcraft", "A261")]
    [InlineData("Tymczak", "T522")]
    [InlineData("Pfister", "P236")]
    [InlineData("Lee", "L000")]
    [InlineData("", "")]
    public void Soundex_matches_standard_codes(string value, string expected)
    {
        Assert.Equal(expected, Soundex.Encode(value));
    }

    [Theory]
    [InlineData("José Müller", "JOSE MULLER")]
    [InlineData("AL-ZAWAHIRI, Dr. Ayman", "AL ZAWAHIRI AYMAN")]
    [InlineData("'ABBAS, Yasir", "ABBAS YASIR")]
    [InlineData("O'Neil", "ONEIL")]
    public void Tokenize_normalizes_names(string raw, string expected)
    {
        Assert.Equal(expected, string.Join(" ", NameNormalizer.Tokenize(raw)));
    }

    [Theory]
    [InlineData("EXAMPLE TRADING CO., LTD.", "EXAMPLE TRADING")]
    [InlineData("Acme Holdings S.A.", "ACME HOLDINGS")]
    [InlineData("Acme Holdings Compaly", "ACME HOLDINGS")]
    [InlineData("Acme Limted", "ACME")]
    [InlineData("Unlimited Corporate Services LLC", "UNLIMITED CORPORATE SERVICES")]
    public void Tokenize_can_drop_legal_suffixes(string raw, string expected)
    {
        Assert.Equal(expected, string.Join(" ", NameNormalizer.Tokenize(raw, removeLegalSuffixes: true)));
    }

    [Theory]
    [InlineData("Limited Liability Company \"Vektor\"", "VEKTOR")]
    [InlineData("Vektor, Limited Liability Company", "VEKTOR")]
    [InlineData("Vektor Limited Liability Co.", "VEKTOR")]
    [InlineData("LIMITED LIABLITY COMPANY VEKTOR", "VEKTOR")]
    [InlineData("Private Limited Liability Company Vektor", "VEKTOR")]
    [InlineData("Vektor Public Limited Liability Company", "VEKTOR")]
    [InlineData("Vektor Private Limited", "VEKTOR")]
    [InlineData("Public Limited Company Vektor", "VEKTOR")]
    [InlineData("Joint Stocks Trading", "JOINT STOCKS TRADING")]
    [InlineData("Private Limited Partners", "PRIVATE PARTNERS")]
    [InlineData("Public Limited Edition Prints", "PUBLIC EDITION PRINTS")]
    [InlineData("Public Joint-Stock Company Vektor", "VEKTOR")]
    [InlineData("Obshchestvo s ogranichennoi otvetstvennostyu Vektor", "VEKTOR")]
    [InlineData("OBSCHESTVO S ORGANICHENNOY OTVETSTVENNOST'YU VEKTOR", "VEKTOR")]
    [InlineData("Otkrytoye aktsionernoye obshchestvo Vektor", "VEKTOR")]
    [InlineData("Sociedad An\u00f3nima de Capital Variable", "DE CV")]
    [InlineData("Mexglobo, S.A. de C.V.", "MEXGLOBO DE CV")]
    [InlineData("Mexglobo, Sociedad An\u00f3nima de Capital Variable", "MEXGLOBO DE CV")]
    [InlineData("Mexglobo S. de R.L. de C.V.", "MEXGLOBO S DE RL DE CV")]
    [InlineData("Mexglobo Sociedad de Responsabilidad Limitada de Capital Variable", "MEXGLOBO S DE RL DE CV")]
    [InlineData("Inversiones Compa\u00f1\u00eda An\u00f3nima", "INVERSIONES CA")]
    [InlineData("Limited Liability Company", "LIMITED LIABILITY COMPANY")]
    [InlineData("Stock Exchange Joint Venture", "STOCK EXCHANGE JOINT VENTURE")]
    [InlineData("Liability Insurance Sociedad Mercantil", "LIABILITY INSURANCE SOCIEDAD MERCANTIL")]
    public void Tokenize_compares_legal_forms_written_in_full_like_short_ones(string raw, string expected)
    {
        Assert.Equal(expected, string.Join(" ", NameNormalizer.TokenizeRepaired(raw, removeLegalSuffixes: true)));
    }

    [Theory]
    [InlineData("GARC?A", "GARCA")]
    [InlineData("GARC\uFFFDA", "GARCA")]
    [InlineData("N\u00c3\u0161\u00c3\u2018EZ", "NUNEZ")] // UTF-8 read as Windows-1252
    [InlineData("N\u00c3\u009a\u00c3\u0091EZ", "NUNEZ")] // UTF-8 read as Latin-1
    [InlineData("Jos\u00c3\u00a9 Garc\u00c3\u00ada", "JOSE GARCIA")]
    [InlineData("JOS\u00c3\u2030 PEREZ", "JOSE PEREZ")]
    [InlineData("\u201cIRM\u00c3\u201d SILVA", "IRMA SILVA")] // a real letter before a quotation mark
    [InlineData("IRM\u00c3\u00a0SILVA", "IRMA SILVA")] // and before a no-break space
    [InlineData("IRM\u00c3\u2014SILVA", "IRMA SILVA")] // and before a dash
    [InlineData("JO\u00c3O S\u00c3O", "JOAO SAO")]
    public void Tokenize_repairs_damaged_accented_letters(string raw, string expected)
    {
        Assert.Equal(expected, string.Join(" ", NameNormalizer.TokenizeRepaired(raw)));
    }

    [Theory]
    [InlineData("Ltd Liability Company Vektor", "Limited Liability Company Vektor")]
    [InlineData("Vektor S.A. de C.V.", "Vektor Sociedad An\u00f3nima de Capital Variable")]
    [InlineData("Juan?Garcia Lopez", "Juan Garcia Lopez")]
    public void Scorer_compares_two_raw_company_names_as_screening_does(string searched, string listed)
    {
        Assert.Equal(100, new NameScorer().Score(searched, listed, companies: true).Score);
    }

    [Theory]
    [InlineData("Ltd Liability Company Bastion", true, "LIABILITY BASTION")]
    [InlineData("Limited Liability Company Bastion", true, "LIABILITY BASTION")]
    [InlineData("Aleksandr?Vitalevich", false, "ALEKSANDR VITALEVICH")]
    public void Public_tokenize_reads_a_name_as_written(string raw, bool company, string expected)
    {
        Assert.Equal(expected, string.Join(" ", NameNormalizer.Tokenize(raw, company)));
    }

    [Fact]
    public void Legal_forms_are_kept_in_personal_names()
    {
        Assert.Equal("LIMITED LIABILITY COMPANY VEKTOR", string.Join(" ", NameNormalizer.TokenizeRepaired("Limited Liability Company Vektor")));
    }

    [Theory]
    [InlineData("DOE, John Michael", "John Michael DOE")]
    [InlineData("SEA STAR", "SEA STAR")]
    public void ToNaturalOrder_moves_last_name_to_the_end(string raw, string expected)
    {
        Assert.Equal(expected, NameNormalizer.ToNaturalOrder(raw));
    }

    [Fact]
    public void Scorer_reports_100_for_identical_names()
    {
        var score = new NameScorer().Score("John Doe", "John Doe");

        Assert.Equal(100, score.Score);
    }

    [Fact]
    public void Scorer_ignores_word_order_through_name_parts()
    {
        var score = new NameScorer().Score("Doe John", "John Doe");

        Assert.Equal(MatchTechnique.NameParts, score.Technique);
        Assert.True(score.Score >= 99, $"score {score.Score}");
    }

    [Fact]
    public void Scorer_credits_names_that_sound_alike()
    {
        var score = new NameScorer().Score("Mohammed Ahmed", "Muhammad Ahmad");

        Assert.All(score.Parts, p => Assert.True(p.SoundsAlike));
        Assert.True(score.Score >= 85, $"score {score.Score}");
    }

    [Theory]
    [InlineData("1234", "5678")]
    [InlineData("Иван", "Петр")]
    public void Parts_without_latin_letters_do_not_sound_alike(string searched, string listed)
    {
        // Soundex gives no code for a part with no A-Z letters, and two missing codes are not a match.
        var score = new NameScorer().Score(searched, listed);

        Assert.All(score.Parts, p => Assert.False(p.SoundsAlike));
        Assert.Equal(0, score.Score);
    }

    [Fact]
    public void Scorer_does_not_let_a_shared_first_name_carry_the_score()
    {
        var strict = new NameScorer().Score("John Smith", "John Numbi");
        var ofacStyle = new NameScorer(new ScoringOptions { RequireAllPartsForFullName = false }).Score("John Smith", "John Numbi");

        Assert.False(strict.FullNameCounts);
        Assert.True(strict.Score < 85, $"strict score {strict.Score}");
        Assert.Equal(Math.Max(ofacStyle.FullNameScore, ofacStyle.NamePartsScore), ofacStyle.Score);
    }

    [Fact]
    public void Scorer_tolerates_an_extra_middle_name_in_the_search()
    {
        var score = new NameScorer().Score("Ayman James Al Zawahiri", "Ayman Al Zawahiri");
        var before = new NameScorer(new ScoringOptions { AllowExtraSearchedParts = false }).Score("Ayman James Al Zawahiri", "Ayman Al Zawahiri");

        Assert.True(score.ScoredFromListedName);
        Assert.True(score.Score >= 85, $"score {score.Score}");
        Assert.True(before.Score < 85, $"score without the rule {before.Score}");
    }

    [Fact]
    public void Extra_word_rule_keeps_a_single_extra_middle_name_cheap()
    {
        var score = new NameScorer().Score("Milan Jennifer Lukic", "Milan Lukic");
        var before = new NameScorer(new ScoringOptions { MiddleExtraWordOnly = false }).Score("Milan Jennifer Lukic", "Milan Lukic");

        Assert.True(score.ScoredFromListedName);
        Assert.False(score.ExtraWordsPenalized);
        Assert.Equal(before.Score, score.Score);
        Assert.Equal(95.6, score.Score);
    }

    [Fact]
    public void Extra_word_rule_example_from_the_documentation()
    {
        // docs/how-scoring-works.md: 8 of 18 searched letters have no partner, at 0.5 instead of 0.1.
        Assert.Equal(77.8, new NameScorer().Score("Milan Lukic Jennifer", "Milan Lukic").Score);
        Assert.Equal(95.6, new NameScorer(new ScoringOptions { MiddleExtraWordOnly = false }).Score("Milan Lukic Jennifer", "Milan Lukic").Score);
    }

    [Theory]
    [InlineData("Milan Lukic Jennifer")]
    [InlineData("Jennifer Milan Lukic")]
    [InlineData("Milan Ana Maria Lukic")]
    public void Extra_word_rule_penalizes_other_extra_words(string searched)
    {
        var score = new NameScorer().Score(searched, "Milan Lukic");
        var before = new NameScorer(new ScoringOptions { MiddleExtraWordOnly = false }).Score(searched, "Milan Lukic");

        Assert.True(score.ScoredFromListedName);
        Assert.True(score.ExtraWordsPenalized);
        Assert.False(before.ExtraWordsPenalized);
        Assert.True(before.Score >= 85, $"score without the rule {before.Score}");
        Assert.True(score.Score < 85, $"score {score.Score}");
    }

    [Fact]
    public void Extra_word_rule_needs_well_matched_parts_around_the_middle_word()
    {
        // LUKAS for LUKIC is not a strong match, so JENNIFER is not treated as a middle name.
        var score = new NameScorer().Score("Milan Jennifer Lukas", "Milan Lukic");

        Assert.True(score.ExtraWordsPenalized);
    }

    [Fact]
    public void Extra_word_and_exact_surname_rules_are_on_by_default()
    {
        var options = new ScoringOptions();

        Assert.True(options.MiddleExtraWordOnly);
        Assert.Equal(0.5, options.OtherExtraWordPenalty);
        Assert.True(options.RelaxGivenNameWhenSurnamesExact);
        Assert.Equal(0.4, options.RelaxedGivenNameWeight);
    }

    [Fact]
    public void Exact_surname_rule_needs_the_list()
    {
        // Without a list the scorer does not know which parts are the surname, so nothing changes.
        var score = new NameScorer().Score("Memo Navarrete Solis", "Guillermo Navarrete Solis");
        var off = new NameScorer(new ScoringOptions { RelaxGivenNameWhenSurnamesExact = false }).Score("Memo Navarrete Solis", "Guillermo Navarrete Solis");

        Assert.False(score.GivenNameDiscounted);
        Assert.Equal(off.Score, score.Score);
    }

    [Theory]
    [InlineData("John Tiger", "Tiger")]
    [InlineData("Ayman Smith", "Ayman Al Zawahiri")]
    public void Extra_part_rule_does_not_match_on_one_shared_part(string searched, string listed)
    {
        var score = new NameScorer().Score(searched, listed);

        Assert.False(score.ScoredFromListedName);
        Assert.True(score.Score < 85, $"score {score.Score}");
    }
    [Theory]
    [InlineData("Serhii Petrenko", "Sergey Ivanovich PETRENKO")]
    [InlineData("Iouri Sokolov", "Yuri SOKOLOV")]
    [InlineData("Dmytro Kovalenko", "Dmitry KOVALENKO")]
    [InlineData("Siarhei Kavalenka", "Sergei KAVALENKA")]
    [InlineData("Oleksii Ivanenko", "Aleksey IVANENKO")]
    public void Name_equivalents_match_transliterations_of_the_same_given_name(string searched, string listed)
    {
        var off = new NameScorer(new ScoringOptions { UseNameEquivalents = false }).Score(searched, listed);
        var on = new NameScorer().Score(searched, listed);

        Assert.True(on.Score > off.Score, $"on {on.Score}, off {off.Score}");
        Assert.True(on.Score >= 85, $"score {on.Score}");
        Assert.Contains(on.Parts, p => p.SameNameInAnotherSpelling && p.Similarity == 0.99);
    }

    [Fact]
    public void Name_equivalents_are_on_by_default_and_never_link_different_names()
    {
        Assert.True(new ScoringOptions().UseNameEquivalents);

        var on = new NameScorer();
        var different = on.Score("Andrey Petrov", "Sergey Petrov");
        Assert.DoesNotContain(different.Parts, p => p.SameNameInAnotherSpelling);
        Assert.Equal(new NameScorer(new ScoringOptions { UseNameEquivalents = false }).Score("Andrey Petrov", "Sergey Petrov").Score, different.Score);

        // The same spelling is an ordinary exact match, not a transliteration.
        var same = on.Score("Sergey Petrov", "Sergey Petrov");
        Assert.DoesNotContain(same.Parts, p => p.SameNameInAnotherSpelling);
    }

    [Fact]
    public void Name_equivalents_leave_names_outside_the_table_unchanged()
    {
        var off = new NameScorer(new ScoringOptions { UseNameEquivalents = false }).Score("Ayman Zawahiri", "AL ZAWAHIRI, Dr. Ayman");
        var on = new NameScorer().Score("Ayman Zawahiri", "AL ZAWAHIRI, Dr. Ayman");

        Assert.Equal(off.Score, on.Score);
    }
    [Theory]
    [InlineData("Romanov Valentin", "ROMANOV, Mikhail Valentinovich")]
    [InlineData("Kazakova Petra", "KAZAKOVA, Olga Petrovna")]
    [InlineData("Shevchenko Taras", "SHEVCHENKO, Oleh Tarasovych")]
    public void A_given_name_does_not_match_a_listed_patronymic(string searched, string listed)
    {
        var before = new NameScorer(new ScoringOptions { PatronymicAware = false }).Score(searched, listed);
        var now = new NameScorer().Score(searched, listed);

        Assert.True(before.Score >= 85, $"before {before.Score}");
        Assert.True(now.Score < 85, $"now {now.Score}");
    }

    [Theory]
    [InlineData("Mikhail Valentinovich Romanov", "ROMANOV, Mikhail Valentinovich")]
    [InlineData("Mikhail Valentinovch Romanov", "ROMANOV, Mikhail Valentinovich")]
    [InlineData("Roman Abramovic", "ABRAMOVICH, Roman")]
    [InlineData("Dobrov Vadim Sergueievitch", "DOBROV, Vadim Sergeevich")]
    [InlineData("Mikhail Romanov", "ROMANOV, Mikhail Valentinovich")]
    public void Patronymics_and_surnames_still_match_themselves_with_typos(string searched, string listed)
    {
        var before = new NameScorer(new ScoringOptions { PatronymicAware = false }).Score(searched, listed);
        var now = new NameScorer().Score(searched, listed);

        Assert.Equal(before.Score, now.Score);
        Assert.True(now.Score >= 85, $"score {now.Score}");
    }
}
