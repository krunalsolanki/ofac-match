#if NET
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>The command-line tool's commands for a new list version and for saved records.</summary>
public sealed class RecordCommandsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ofacmatch-commands-" + Guid.NewGuid().ToString("N"));

    public RecordCommandsTests()
    {
        foreach (var folder in new[] { "older", "newer", "records" })
        {
            Directory.CreateDirectory(In(folder));
        }

        WriteList("older", TestList.Alt.Replace("DOE, Johnny", "ZAWAHRA, Bilal"));
        WriteList("newer", TestList.Alt.Replace("DOE, Johnny", "KESTREL, Tobias"));
        var screener = new SanctionsScreener(SanctionsList.LoadFromDirectory(In("older")));
        var request = new ScreeningRequest("Bilal Zawahra");
        var record = screener.CreateRecord(request, screener.Screen(request), recordOptions: new ScreeningRecordOptions { CustomerId = "C-1" });
        File.WriteAllText(In("records", "one.json"), record.ToJson());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string In(params string[] parts) => Path.Combine([_dir, .. parts]);

    private void WriteList(string folder, string alt)
    {
        File.WriteAllText(In(folder, "SDN.CSV"), TestList.Sdn);
        File.WriteAllText(In(folder, "ALT.CSV"), alt);
        File.WriteAllText(In(folder, "ADD.CSV"), TestList.Add);
        File.WriteAllText(In(folder, "SDN_COMMENTS.CSV"), TestList.Comments);
    }

    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        return (RecordCommands.Run(args, output, error), output.ToString(), error.ToString());
    }

    [Fact]
    public void Validate_reports_the_lost_alert_and_writes_the_report()
    {
        File.WriteAllText(In("cases.csv"), "case_id,name\r\nC-1,Bilal Zawahra\r\n");
        var hash = SanctionsList.LoadFromDirectory(In("newer")).RawFileHashes["SDN.CSV"];
        var (code, output, error) = Run("validate", In("older"), In("newer"), "--cases", In("cases.csv"), "--sdn-count", "5", "--hash", "SDN.CSV=" + hash, "--min", "95", "--out", In("report.json"));
        Assert.Equal((0, string.Empty), (code, error));
        Assert.Contains("C-1: alert on entry 100 (DOE, John Michael) disappeared. Removed name or alias: ZAWAHRA, Bilal", output);
        Assert.Contains("Result: no problems", output);
        Assert.Contains("NameRemoved", File.ReadAllText(In("report.json")));

        Assert.Equal(2, Run("validate", In("older"), In("newer"), "--cases", In("cases.csv"), "--sdn-count", "6").Code);
    }

    [Fact]
    public void Validate_does_not_run_with_a_case_it_cannot_read()
    {
        File.WriteAllText(In("cases.csv"), "case_id,name\r\nC-1,Bilal Zawahra\r\nC-2,\r\n");
        var (code, output, error) = Run("validate", In("older"), In("newer"), "--cases", In("cases.csv"));
        Assert.Equal((1, string.Empty), (code, output));
        Assert.Contains("Row 3 was not used: It has no name.", error);
    }

    [Fact]
    public void Past_decisions_names_the_file_and_says_what_was_removed()
    {
        var (code, output, _) = Run("past-decisions", In("older"), In("newer"), "--records", In("records"), "--out", In("found.jsonl"));
        Assert.Equal(2, code);
        Assert.Contains("one.json: customer C-1, entry 100 (DOE, John Michael), pending review. Removed name: ZAWAHRA, Bilal.", output);
        Assert.Single(File.ReadAllLines(In("found.jsonl")));
    }

    [Fact]
    public void Export_and_timeline_write_json_lines_and_report_what_they_left_out()
    {
        var (code, output, _) = Run("export", In("records"), "--out", In("all.jsonl"));
        Assert.Equal(0, code);
        Assert.Contains("1 of 1 records written", output);

        var fromFile = Run("timeline", In("all.jsonl"), "--customer", "C-1");
        Assert.Equal(0, fromFile.Code);
        Assert.Contains("\"customerId\":\"C-1\"", fromFile.Output);
        Assert.Single(fromFile.Output.Trim().Split('\n'));

        File.WriteAllText(In("records", "two.json"), "{}");
        var bad = Run("export", In("records"));
        Assert.Equal(2, bad.Code);
        Assert.Single(bad.Output.Trim().Split('\n'));
        Assert.Contains("Record 2 (two.json)", bad.Error);
        Assert.Contains("1 of 2 records written", bad.Error);
    }

    [Fact]
    public void Out_never_replaces_an_input_file()
    {
        var record = In("records", "one.json");
        var before = File.ReadAllText(record);
        Assert.Equal(1, Run("timeline", record, "--out", record).Code);
        Assert.Equal(1, Run("export", In("records"), "--out", In("records", "one.json")).Code);
        File.WriteAllText(In("other.json"), before);
        Assert.Equal(1, Run("timeline", record, "--out", In("other.json")).Code);
        Assert.Equal(before, File.ReadAllText(In("other.json")));
        Assert.Equal(before, File.ReadAllText(record));
        File.WriteAllText(In("cases.csv"), "case_id,name\r\nC-1,Bilal Zawahra\r\n");
        Assert.Contains("would replace an input file", Run("validate", In("older"), In("newer"), "--cases", In("cases.csv"), "--out", In("cases.csv")).Error);
        Assert.StartsWith("case_id", File.ReadAllText(In("cases.csv")));
    }

    [Fact]
    public void Wrong_options_and_missing_files_have_their_own_exit_codes()
    {
        Assert.Equal(1, Run("validate", In("older"), In("newer")).Code);
        Assert.Equal(1, Run("validate", In("older"), In("newer"), "--cases", In("no.csv")).Code);
        Assert.Equal(1, Run("export").Code);
        Assert.Equal(1, Run("export", In("records"), "--colour", "red").Code);
        Assert.Equal(1, Run("export", In("no-such-folder")).Code);
        Assert.Equal(1, Run("export", In("older")).Code);
        Assert.Equal(3, Run("past-decisions", In("older"), In("nowhere"), "--records", In("records")).Code);
    }
}
#endif
