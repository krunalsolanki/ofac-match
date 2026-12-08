using System.Text;
using OfacMatch.Data;
using OfacMatch.Matching;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>Rare-word weighting (<see cref="ScoringOptions.UseRareWordWeighting"/>). All names are fictional.</summary>
public class RareWordTests
{
    // ENTERPRISES is used by 30 fictional companies: common, but below the common-name rule's 35 parties,
    // so only the weighting can make it count for less. SMITH is used by 30 fictional people.
    private static SanctionsList List()
    {
        var sdn = new StringBuilder();
        for (var i = 0; i < 30; i++)
        {
            sdn.Append($"{500 + i},\"QX{i:D2}ZY ENTERPRISES\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
            sdn.Append($"{600 + i},\"SMITH, Filler{i:D2}\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        }

        sdn.Append("700,\"GOLDVAST ENTERPRISES LTD.\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        sdn.Append("701,\"ZAWAHRA, Robert\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n");
        sdn.Append("\u001a");
        return SanctionsList.Load(new StringReader(sdn.ToString()));
    }

    private static ScreeningOptions Options(bool weighting, double minScore = 85, bool people = true) => new()
    {
        MinScore = minScore,
        MaxResults = 100,
        Scoring = new ScoringOptions { UseRareWordWeighting = weighting, RareWordWeightingForPeople = people, RareWordWeight = 1, RareWordHalfEntries = 10 },
    };

    [Fact]
    public void People_are_not_weighted_unless_asked()
    {
        Assert.False(new ScoringOptions().RareWordWeightingForPeople);

        var list = List();
        var before = new SanctionsScreener(list, Options(weighting: false, minScore: 0));
        var companiesOnly = new SanctionsScreener(list, Options(weighting: true, minScore: 0, people: false));
        foreach (var name in new[] { "Robert Smith", "Rob Zawahra", "Smith Filler01" })
        {
            var expected = before.Screen(new ScreeningRequest(name) { Type = EntryType.Individual }).Select(m => (m.Entry.Id, m.Score)).ToList();
            var actual = companiesOnly.Screen(new ScreeningRequest(name) { Type = EntryType.Individual });
            Assert.Equal(expected, actual.Select(m => (m.Entry.Id, m.Score)).ToList());
            Assert.All(actual, m => Assert.False(m.NameScore.RareWordsWeighted));
        }

        var company = Assert.Single(companiesOnly.Screen(new ScreeningRequest("Goldvast Enterprises") { Type = EntryType.Entity }), m => m.Entry.Id == 700);
        Assert.True(company.NameScore.RareWordsWeighted);
    }

    [Fact]
    public void The_weighting_is_on_by_default_for_companies_and_changes_nothing_when_off()
    {
        Assert.True(new ScoringOptions().UseRareWordWeighting);
        Assert.False(new ScoringOptions().RareWordWeightingForPeople);
        Assert.True(Assert.Single(new SanctionsScreener(List()).Screen("Goldvast Enterprises"), m => m.Entry.Id == 700).NameScore.RareWordsWeighted);

        var list = List();
        var off = new SanctionsScreener(list, new ScreeningOptions { Scoring = new ScoringOptions { UseRareWordWeighting = false } });
        var match = Assert.Single(off.Screen("Goldvast Enterprises"), m => m.Entry.Id == 700);
        Assert.False(match.NameScore.RareWordsWeighted);
        Assert.All(match.NameScore.Parts, p => Assert.Null(p.Weight));
        Assert.All(match.NameScore.Parts, p => Assert.Null(p.Rarity));
        Assert.DoesNotContain("Rare-word weighting", match.Explain());
    }

    [Fact]
    public void A_match_resting_on_a_common_business_word_no_longer_alerts()
    {
        var list = List();
        var before = new SanctionsScreener(list, Options(weighting: false));
        var now = new SanctionsScreener(list, Options(weighting: true));

        Assert.Contains(before.Screen(new ScreeningRequest("Gordon Enterprises") { Type = EntryType.Entity }), m => m.Entry.Id == 700);
        Assert.DoesNotContain(now.Screen(new ScreeningRequest("Gordon Enterprises") { Type = EntryType.Entity }), m => m.Entry.Id == 700);
    }

    [Fact]
    public void The_rare_word_still_carries_the_match_even_misspelt()
    {
        var now = new SanctionsScreener(List(), Options(weighting: true));

        Assert.Equal(100, Assert.Single(now.Screen("Goldvast Enterprises Limited"), m => m.Entry.Id == 700).Score);
        Assert.Contains(now.Screen("Goldvats Enterprises"), m => m.Entry.Id == 700 && m.Score >= 90);
        Assert.Contains(now.Screen("Robert Zawahra"), m => m.Entry.Id == 701 && m.Score == 100);
    }

    [Fact]
    public void A_given_name_that_does_not_match_counts_in_full()
    {
        // ROBERT does not match FILLER00, so the common surname SMITH must not carry the name.
        var list = List();
        var before = new SanctionsScreener(list, Options(weighting: false, minScore: 0));
        var now = new SanctionsScreener(list, Options(weighting: true, minScore: 0));

        var expected = Assert.Single(before.Screen("Robert Smith"), m => m.Entry.Id == 600);
        var actual = Assert.Single(now.Screen("Robert Smith"), m => m.Entry.Id == 600);
        Assert.True(actual.Score <= expected.Score);
        var robert = Assert.Single(actual.NameScore.Parts, p => p.QueryPart == "ROBERT");
        Assert.Equal(1, robert.Rarity);
    }

    [Fact]
    public void The_explanation_shows_each_part_share_and_the_shares_add_up_to_one()
    {
        var now = new SanctionsScreener(List(), Options(weighting: true, minScore: 0));
        var match = Assert.Single(now.Screen(new ScreeningRequest("Gordon Enterprises") { Type = EntryType.Entity }), m => m.Entry.Id == 700);

        Assert.True(match.NameScore.RareWordsWeighted);
        Assert.Equal(1, match.NameScore.Parts.Sum(p => p.Weight!.Value), 9);
        var enterprises = Assert.Single(match.NameScore.Parts, p => p.QueryPart == "ENTERPRISES");
        Assert.Equal(10.0 / (10 + 31 - 1), enterprises.Rarity!.Value, 9);
        var explanation = match.Explain();
        Assert.Contains("Rare-word weighting: words used by many listed parties count for less", explanation);
        Assert.Contains("ENTERPRISES -> ENTERPRISES: similarity 1.000, sounds alike, share", explanation);
        Assert.Contains("(common word)", explanation);
    }

    [Fact]
    public void No_shares_are_shown_when_the_score_was_taken_from_the_listed_name()
    {
        // The extra searched word TRADING is allowed for by scoring from the listed name's side, whose own parts were
        // weighted, so the searched parts' shares would not describe the score.
        var now = new SanctionsScreener(List(), Options(weighting: true, minScore: 0));
        var match = Assert.Single(now.Screen(new ScreeningRequest("Goldvast Trading Enterprises") { Type = EntryType.Entity }), m => m.Entry.Id == 700);

        Assert.True(match.NameScore.ScoredFromListedName);
        Assert.True(match.NameScore.RareWordsWeighted);
        Assert.All(match.NameScore.Parts, p => Assert.Null(p.Weight));
        Assert.All(match.NameScore.Parts, p => Assert.Null(p.Rarity));
        var explanation = match.Explain();
        Assert.Contains("Rare-word weighting: words used by many listed parties count for less", explanation);
        Assert.DoesNotContain("share", explanation);
    }

    [Fact]
    public void The_quick_bound_never_drops_a_name_that_reaches_the_threshold()
    {
        // Every name that scores at least 85 with no threshold must also be found with the threshold,
        // with the same score.
        var list = List();
        var all = new SanctionsScreener(list, Options(weighting: true, minScore: 0));
        var cut = new SanctionsScreener(list, Options(weighting: true, minScore: 85));
        foreach (var name in new[] { "Gordon Enterprises", "Goldvast Enterprise", "Goldvast Trading Enterprises", "Robert Smith", "Rob Zawahra",
            "Robert James Zawahra", "Smith Filler01", "QX01ZY Enterprises", "Golden Vast Enterprises", "Zawahra" })
        {
            var expected = all.Screen(name).Where(m => m.Score >= 85).Select(m => (m.Entry.Id, m.Score)).OrderBy(x => x.Id).ToList();
            var actual = cut.Screen(name).Select(m => (m.Entry.Id, m.Score)).OrderBy(x => x.Id).ToList();
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void The_scorer_on_its_own_does_not_weight_words()
    {
        var scorer = new NameScorer(new ScoringOptions { UseRareWordWeighting = true });
        var score = scorer.Score("GOLDMAN ENTERPRISES", "GOLDVAST ENTERPRISES");

        Assert.False(score.RareWordsWeighted);
        Assert.Equal(new NameScorer().Score("GOLDMAN ENTERPRISES", "GOLDVAST ENTERPRISES").Score, score.Score);
    }

    [Fact]
    public void Settings_out_of_range_are_refused()
    {
        var options = new ScoringOptions();
        Assert.Throws<ArgumentOutOfRangeException>(() => options.RareWordWeight = 1.5);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.RareWordWeight = -0.1);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.RareWordHalfEntries = 0.5);
    }
}
