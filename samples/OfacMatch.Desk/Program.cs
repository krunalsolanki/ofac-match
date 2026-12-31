using System.Text;
using OfacMatch.Desk.Components;
using OfacMatch.Desk.Services;
using OfacMatch.Desk.Storage;

// OfacMatch Screening Desk: OFAC screening and screening evidence for a small bank or credit union, on one machine.
//
// Settings (environment variables or appsettings.json):
//   OFACMATCH_DESK_DATA      folder for desk.db and the kept list copies (default %LOCALAPPDATA%\OfacMatch\Desk)
//   OFACMATCH_DATA_DIR       folder with the OFAC list files to use offline (never downloads when set)
//   OFACMATCH_REFRESH_HOURS  how old the downloaded list may get before a newer copy is downloaded (default 24)
//   OFACMATCH_DESK_SEED      "true" to load the sample data on the first start
var builder = WebApplication.CreateBuilder(args);

// "dotnet run" outside the Development environment does not find the page's scripts and styles without this.
builder.WebHost.UseStaticWebAssets();

var options = DeskOptions.From(builder.Configuration);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(_ => new DeskStore(options.DatabaseFile));
builder.Services.AddSingleton<ListService>();
builder.Services.AddSingleton<DeskService>();
builder.Services.AddSingleton<EvidenceService>();
builder.Services.AddSingleton<SampleData>();
builder.Services.AddHostedService<ListRefresher>();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

app.UseAntiforgery();
app.MapStaticAssets();

// Downloads. There is no sign-in, so the desk listens on this machine only (see Urls in appsettings.json, and the README).
app.MapGet("/download/record/{customerId}/{sequence:int}", (string customerId, int sequence, DeskStore store) =>
    store.GetRecord(StoredRecord.MakeId(customerId, sequence)) is { } record
        ? Results.File(new UTF8Encoding(false).GetBytes(record.Json), "application/json", $"{customerId}-{sequence:0000}.json")
        : Results.NotFound());

app.MapGet("/download/evidence-pack", (string? customer, string? asOf, EvidenceService evidence, DeskStore store) =>
{
    var time = Utc.TryParse(asOf, out var t) ? t : DateTimeOffset.UtcNow;
    try
    {
        var zip = evidence.BuildPack(string.IsNullOrWhiteSpace(customer) ? null : customer, time, store.GetSettings().InstitutionName);
        var name = $"evidence-pack-{(string.IsNullOrWhiteSpace(customer) ? "all" : customer)}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmm}.zip";
        return Results.File(zip, "application/zip", name);
    }
    catch (InputException ex)
    {
        return Results.NotFound(ex.Message);
    }
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

/// <summary>Visible to the tests.</summary>
public partial class Program;
