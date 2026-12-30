#if NET10_0_OR_GREATER
using OfacMatch.Data;
using OfacMatch.Screening;
using OfacMatch.Web;

namespace OfacMatch.Tests;

/// <summary>The browser page's program filter, selection and downloads: nothing may be hidden without saying so.</summary>
public class WebFilterTests
{
    // Three people with the same surname under different programs, and one company under two programs.
    private const string Sdn =
        "1,\"DOE, John\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1970.\"\r\n" +
        "2,\"DOE, John\",\"individual\",\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1980.\"\r\n" +
        "3,\"DOE, John\",\"individual\",\"CYBER4\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1990.\"\r\n" +
        "4,\"HARBOR LIGHT TRADING\",-0- ,\"IRAN] [SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n";

    private static readonly SanctionsScreener Screener = new(SanctionsList.Load(new StringReader(Sdn)));
    private static readonly ListUsed List = new(new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero), 4, "abc", true);

    private static List<BatchResult> Batch(string csv) =>
        BatchFile.Read(csv).Rows.Select(r => BatchFile.Screen(Screener, r, 85, null)).ToList();

    private static List<BatchResult> Sample() => Batch("Name\r\nJohn Doe\r\nHarbor Light Trading\r\nEmily Carter\r\n???\r\n");

    [Fact]
    public void No_filter_shows_everything_and_says_nothing()
    {
        var matches = Screener.Screen("John Doe");
        var view = MatchView.Create(matches, new ResultFilter());
        Assert.Equal(3, view.Shown.Count);
        Assert.Null(view.Hidden);
    }

    [Fact]
    public void Program_filter_shows_matches_in_any_chosen_program_and_counts_the_hidden()
    {
        var filter = new ResultFilter();
        filter.ToggleProgram("IRAN");
        var view = MatchView.Create(Screener.Screen("John Doe"), filter);
        Assert.Equal(2, Assert.Single(view.Shown).Entry.Id);
        Assert.Equal("Showing 1 of 3 potential matches. Hidden: 2 by the program filter.", view.Hidden);

        filter.ToggleProgram("CYBER4");
        Assert.Equal(2, MatchView.Create(Screener.Screen("John Doe"), filter).Shown.Count);

        filter.ShowAll();
        Assert.Null(MatchView.Create(Screener.Screen("John Doe"), filter).Hidden);
    }

    [Fact]
    public void Selected_matches_hidden_by_the_filter_are_mentioned()
    {
        var filter = new ResultFilter();
        filter.ToggleSelected(1);
        filter.ToggleSelected(2);
        filter.ToggleProgram("IRAN");
        filter.OnlySelected = true;
        var view = MatchView.Create(Screener.Screen("John Doe"), filter);
        Assert.Equal(2, Assert.Single(view.Shown).Entry.Id);
        Assert.Contains("Hidden: 2 by the program filter.", view.Hidden);
        Assert.Contains("1 of the hidden results is selected", view.Hidden);
    }

    [Fact]
    public void Removing_the_last_tick_turns_show_only_selected_off()
    {
        var filter = new ResultFilter();
        filter.ToggleSelected(1);
        filter.OnlySelected = true;
        filter.ToggleSelected(1);
        Assert.False(filter.OnlySelected);
        Assert.Null(MatchView.Create(Screener.Screen("John Doe"), filter).Hidden);
    }

    [Fact]
    public void Programs_are_counted_once_per_result()
    {
        var counts = ResultFilter.CountPrograms(Sample().Select(r => r.Matches));
        Assert.Equal(new[] { ("IRAN", 2), ("SDGT", 2), ("CYBER4", 1) }, counts.Select(c => (c.Program, c.Count)));
    }

    [Fact]
    public void Batch_filter_keeps_a_row_with_any_match_in_the_program_and_all_its_matches()
    {
        var filter = new ResultFilter();
        filter.ToggleProgram("CYBER4");
        var view = BatchView.Create(Sample(), filter, onlyReview: false);
        var row = Assert.Single(view.Shown);
        Assert.Equal("John Doe", row.Input.Name);
        var ordered = BatchView.InProgramOrder(row, filter);
        Assert.Equal(3, ordered.Count);
        Assert.Equal(3, ordered[0].Entry.Id);
        Assert.Equal("Showing 1 of 4 rows. Hidden: 3 by the program filter (1 to review, 1 not screened, 1 with no match).", view.Hidden);
    }

    [Fact]
    public void Rows_with_no_match_hidden_by_the_review_filter_are_counted()
    {
        var view = BatchView.Create(Sample(), new ResultFilter(), onlyReview: true);
        Assert.Equal(new[] { "John Doe", "Harbor Light Trading", "???" }, view.Shown.Select(r => r.Input.Name));
        Assert.Equal("Showing 3 of 4 rows. Hidden: 1 with no match (“Show only rows to review” is on).", view.Hidden);
        Assert.Null(BatchView.Create(Sample(), new ResultFilter(), onlyReview: false).Hidden);
    }

    [Fact]
    public void Selected_rows_are_written_in_full_and_marked_as_a_part()
    {
        var all = Sample();
        var text = BatchFile.WriteAuditFile(all.Where(r => r.Input.Name == "John Doe").ToList(), 85, List, DateTimeOffset.UtcNow, inFile: 4, screened: all.Count);
        var rows = BatchFile.Read(text).Rows;
        Assert.Equal(3, rows.Count);
        Assert.Equal(3, text.Split("1 selected of 4 rows screened").Length - 1);
        Assert.DoesNotContain("Harbor", text);

        var full = BatchFile.WriteAuditFile(all, 85, List, DateTimeOffset.UtcNow, inFile: 4);
        Assert.Equal(6, full.Split("all 4 rows screened").Length - 1);

        // A run that was stopped, or a file above the limit, is not "all".
        var stopped = BatchFile.WriteAuditFile(all, 85, List, DateTimeOffset.UtcNow, inFile: 9);
        Assert.Equal(6, stopped.Split("incomplete: 4 of 9 rows in the file screened").Length - 1);
        Assert.DoesNotContain("all 4 rows", stopped);
    }

    [Fact]
    public void Selected_matches_keep_their_number_in_the_full_result()
    {
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1970 };
        var matches = Screener.Screen(request);
        var text = BatchFile.WriteSelectedMatches(request, matches, new[] { matches[2].Entry.Id }, 4, 85, List, DateTimeOffset.UtcNow);
        var line = text.Split("\r\n")[1];
        Assert.StartsWith("1,John Doe,1970,", line);
        Assert.Contains(",Potential match - review,3,100.0,", line);

        // The result is that of the whole screening, also when only a match with another birth year is selected.
        var differs = matches.First(m => m.DateOfBirthConflict);
        Assert.Contains(matches, m => !m.DateOfBirthConflict);
        Assert.Contains(",Potential match - review,", BatchFile.WriteSelectedMatches(request, matches, new[] { differs.Entry.Id }, 0, 85, List, DateTimeOffset.UtcNow));
        Assert.Contains("1 selected of 7 potential matches found", text);
    }

    [Fact]
    public void A_row_with_more_matches_than_it_keeps_says_so()
    {
        var sdn = string.Concat(Enumerable.Range(1, 13).Select(i => $"{i},\"DOE, John\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n"));
        var screener = new SanctionsScreener(SanctionsList.Load(new StringReader(sdn)));
        var row = BatchFile.Screen(screener, new BatchInputRow { RowNumber = 2, Name = "John Doe" }, 85, null);
        Assert.Equal(BatchFile.MaxMatchesPerRow, row.Matches.Count);
        Assert.Equal("3 more potential matches were found; only the best 10 are listed, and the program filter looks only at those.", row.Note);

        // A filter that hides the row says that the row may have a match under that program.
        var filter = new ResultFilter();
        filter.Programs.Add("IRAN");
        Assert.Contains("1 of them had more matches than the page keeps, so check it too", BatchView.Create(new[] { row }, filter, onlyReview: false).Hidden);
    }

    [Fact]
    public void No_match_message_names_the_copy_and_only_details_that_could_find_a_party()
    {
        var meaning = NoMatchMessage.Meaning(List.DownloadedUtc, nonSdnLists: true);
        Assert.Contains("SDN and non-SDN lists downloaded on 18 December 2026", meaning);
        Assert.Contains("not a conclusion about risk", meaning);
        Assert.Contains("does not check ownership", meaning);
        Assert.Contains("Screen again when the list changes", meaning);
        Assert.Contains("SDN list only", NoMatchMessage.Meaning(null, nonSdnLists: false));

        var request = new ScreeningRequest("Emily Carter") { Email = "e@example.com", IdNumber = "AB12345" };
        Assert.StartsWith("Not entered: phone, website, crypto address. ", NoMatchMessage.NotEntered(request));
        Assert.True(NoMatchMessage.UsedIdentifiers(new ScreeningRequest("x") { IdNumber = "AB12345" }));
        Assert.Null(NoMatchMessage.TypeLimit(request));
        request.Type = EntryType.Entity;
        Assert.Contains("type Entity", NoMatchMessage.TypeLimit(request));
    }

    [Theory]
    [InlineData("USCC")]
    [InlineData("USCC No.")]
    [InlineData("Unified Social Credit Code")]
    [InlineData("Unified Social Credit Code (USCC)")]
    [InlineData("unified_social_credit_code")]
    [InlineData("Unified Social Credit Code No. (China)")]
    [InlineData("统一社会信用代码")]
    [InlineData("Company registration number")]
    public void A_social_credit_code_column_is_screened_as_an_id_number(string heading)
    {
        const string listed = "5,\"NORTH PIER ELECTRONICS CO., LTD.\",-0- ,\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Unified Social Credit Code (USCC) 91440300TEST00001X (China).\"\r\n";
        var screener = new SanctionsScreener(SanctionsList.Load(new StringReader(listed)));
        var input = BatchFile.Read($"Customer ID,Name,{heading}\r\n77,Blue River Holdings,91440300 test00001x\r\n");

        Assert.Contains(input.ColumnsUsed, c => c.Contains($"ID number: “{heading}”"));
        var match = Assert.Single(BatchFile.Screen(screener, Assert.Single(input.Rows), 85, null).Matches);
        Assert.Equal(5, match.Entry.Id);
        Assert.NotEmpty(match.IdentifierMatches);
    }

    [Theory]
    [InlineData("USCC,Passport")]
    [InlineData("Passport,USCC")]
    public void Every_id_number_column_is_used_and_the_first_stays_the_first(string headings)
    {
        var input = BatchFile.Read($"Name,{headings}\r\nEmily Carter,A1,B2\r\n");
        Assert.Contains(input.ColumnsUsed, c => c.Contains("ID numbers: “Passport” + “USCC”"));
        var row = Assert.Single(input.Rows);
        Assert.Equal(headings.StartsWith("Passport") ? "A1" : "B2", row.IdNumber);
        Assert.Equal(("USCC", headings.StartsWith("Passport") ? "B2" : "A1"), Assert.Single(row.OtherIdNumbers));
    }

    [Fact]
    public void Numbers_over_the_limit_are_named_and_a_cell_can_hold_several()
    {
        var screener = new SanctionsScreener(SanctionsList.Load(new StringReader("5,\"NORTH PIER\",-0- ,\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Tax ID No. 77001234 (China).\"\r\n")));
        var many = string.Join(";", Enumerable.Range(10000, 22));
        var input = BatchFile.Read($"Name,Tax number\r\nEmily Carter,\"ZZ99999; 77001234\"\r\nJane Example,{many}\r\nJohn Roe,n/a\r\n");
        var results = input.Rows.Select(r => BatchFile.Screen(screener, r, 85, null)).ToList();

        Assert.Equal(5, Assert.Single(results[0].Matches).Entry.Id);
        Assert.Equal("Only 21 ID numbers can be checked for one row. These were not checked: Tax number “10021”.", results[1].Note);
        Assert.Equal("Tax number “n/a” not understood; screened without it.", results[2].Note);
    }

    [Fact]
    public void Several_id_numbers_are_screened_noted_and_written_to_the_file()
    {
        const string listed = "5,\"NORTH PIER ELECTRONICS CO., LTD.\",-0- ,\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"Tax ID No. 77001234 (China).\"\r\n";
        var list = SanctionsList.Load(new StringReader(listed));
        var screener = new SanctionsScreener(list);
        var input = BatchFile.Read("Name,Passport,Tax ID,IMO,USCC\r\nBlue River Holdings,ZZ99999,7700-1234,n/a,\r\nEmily Carter,,77001234,,\r\n");
        var results = input.Rows.Select(r => BatchFile.Screen(screener, r, 85, null)).ToList();

        Assert.All(results, r => Assert.Equal(5, Assert.Single(r.Matches).Entry.Id));
        Assert.Equal("IMO “n/a” not understood; screened without it.", results[0].Note);
        Assert.Null(results[1].Note);
        Assert.Equal("77001234", results[1].Input.IdNumber);

        var matches = screener.Screen(new ScreeningRequest("Blue River Holdings") { IdNumber = "ZZ99999", OtherIdNumbers = ["7700-1234", "ZZ99998"] });
        Assert.True(NoMatchMessage.UsedIdentifiers(new ScreeningRequest("x") { OtherIdNumbers = ["ZZ99998"] }));
        Assert.DoesNotContain("ID number", NoMatchMessage.NotEntered(new ScreeningRequest("x") { OtherIdNumbers = ["ZZ99998"] }));
        Assert.NotEmpty(matches);
    }
}
#endif
