using ApexCharts;
using HandWStat;
using HandWStat.Configuration;
using HandWStat.Services;
using HandWStat.Services.Analytics;
using HandWStat.Services.Api;
using HandWStat.Services.Recruitment;
using HandWStat.Services.Updates;
using HandWStat.Web.TestHost.WebHostServices;
using Microsoft.Extensions.Logging;

var builder = WebApplication.CreateBuilder(args);

// ASP.NET only wires static web assets automatically in the Development environment,
// and the E2E fixture runs this host under "Test". Without this call the NuGet-provided
// _framework/blazor.web.js 404s, the SignalR circuit never starts, and every page renders
// as static SSR — clicks and keyboard handlers silently do nothing.
builder.WebHost.UseStaticWebAssets();

// ── Blazor Web App with Interactive Server ────────────────────────────────────
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// ── ApexCharts (web variant) ──────────────────────────────────────────────────
builder.Services.AddApexCharts();

// ── Configuration (no MAUI FileSystem — standard IConfiguration) ─────────────
var apiSettings = builder.Configuration.GetSection("ApiSettings").Get<ApiSettings>() ?? new ApiSettings();
var updateSettings = builder.Configuration.GetSection("UpdateSettings").Get<UpdateSettings>() ?? new UpdateSettings();
builder.Services.AddSingleton(apiSettings);
builder.Services.AddSingleton(updateSettings);
builder.Services.AddSingleton(TimeProvider.System);

// ── MAUI service stubs ────────────────────────────────────────────────────────
builder.Services.AddSingleton<IAppVersionProvider, WebAppVersionProvider>();
builder.Services.AddSingleton<IDeviceIdentifierProvider, WebDeviceIdentifierProvider>();
builder.Services.AddSingleton<IExternalLauncher, WebExternalLauncher>();
builder.Services.AddSingleton<IUpdatePreferenceStore, WebUpdatePreferenceStore>();
builder.Services.AddSingleton<IAppAssetReader, WebAppAssetReader>();

// ── Fixture mode (HANDWSTAT_VISUAL_FIXTURE=1) ─────────────────────────────────
// When this variable is set, the host answers the API from FixtureFilterDataset and
// presents an authenticated session, so the filter bars render without real API
// credentials. Nothing else changes: the pages, services and API clients are the
// production ones, which is what makes the preview worth looking at.
var fixtureMode = Environment.GetEnvironmentVariable("HANDWSTAT_VISUAL_FIXTURE") == "1";

// ── HTTP pipeline ─────────────────────────────────────────────────────────────
builder.Services.AddSingleton<HandWStatVersionHandler>();
builder.Services.AddSingleton<FixtureApiHandler>();

// MauiProgram.cs:38-43 hardcodes 30 s. That is too short for /recruitment on an
// unfiltered scope, and the page has no reading for the failure: HttpClient raises
// TaskCanceledException, Recruitment.razor.cs:452 swallows it as "superseded", and the
// null Model falls through PageState's backstop (Recruitment.razor.cs:226-233) to
// InitialLoad — a loader that never ends, with no error, no log and no console entry.
// Configurable here so browser validation can outlast the request without editing the
// shared app; the default stays MAUI's 30 s.
var httpTimeoutSeconds = builder.Configuration.GetValue("ApiSettings:TimeoutSeconds", 30);
builder.Services.AddSingleton(sp => new HttpClient(
    fixtureMode
        ? sp.GetRequiredService<FixtureApiHandler>()
        : sp.GetRequiredService<HandWStatVersionHandler>(),
    disposeHandler: false)
{
    Timeout = TimeSpan.FromSeconds(httpTimeoutSeconds)
});

// ── Update infrastructure ─────────────────────────────────────────────────────
builder.Services.AddSingleton<IUpdateArtifactDownloader>(sp =>
    new UpdateArtifactDownloader(
        sp.GetRequiredService<HttpClient>(),
        Path.Combine(Path.GetTempPath(), "HandWStat", "Updates")));
builder.Services.AddSingleton<IAppUpdateService, AppUpdateService>();
builder.Services.AddSingleton<IUpdateCheckCoordinator, UpdateCheckCoordinator>();

// ── Auth and analytics gateway ────────────────────────────────────────────────
// Two fixtures meet here, from two efforts, and both are kept because they cover
// different layers. The filters effort intercepts at the HTTP handler above, so
// every API client answers from FixtureFilterDataset. The Legends effort overrides
// IAnalyticsGateway, which is the layer its own page reads. A page that needs real
// gateway data in fixture mode will degrade — acceptable, since fixture mode is a
// dev-only preview gated on an environment variable.
if (fixtureMode)
{
    builder.Services.AddSingleton<IApiAuthService, FixtureApiAuthService>();
    builder.Services.AddSingleton<IAnalyticsGateway, FixtureAnalyticsGateway>();
}
else
{
    builder.Services.AddSingleton<IApiAuthService, ApiAuthService>();
    builder.Services.AddSingleton<IAnalyticsGateway, V1AnalyticsGateway>();
}

// ── API clients ───────────────────────────────────────────────────────────────
builder.Services.AddSingleton<CompetitionsApiClient>();
builder.Services.AddSingleton<TeamsApiClient>();
builder.Services.AddSingleton<LookupsApiClient>();
builder.Services.AddSingleton<PlayersApiClient>();
builder.Services.AddSingleton<MatchesApiClient>();
builder.Services.AddSingleton<MatchEventsApiClient>();
builder.Services.AddSingleton<StatsApiClient>();
builder.Services.AddSingleton<ExportApiClient>();

// ── Analytics (always real, except the gateway overridden above) ──────────────
builder.Services.AddSingleton<ILeagueAnalyticsGateway, V2AnalyticsGateway>();
builder.Services.AddSingleton<LeaguePlayerAnalyticsService>();

// ── Business services ─────────────────────────────────────────────────────────
builder.Services.AddSingleton<ReferenceDataService>();
builder.Services.AddSingleton<TeamOfTheDayService>();
builder.Services.AddSingleton<DashboardSnapshotBuilder>();
builder.Services.AddSingleton<StatsDashboardService>();
// Both are registered in MauiProgram.cs (lines 66-67) but were missing here, so
// /recruitment and /legends threw "no registered service" at first render.
builder.Services.AddSingleton<RecruitmentModelService>();
builder.Services.AddSingleton<LegendsService>();
builder.Services.AddSingleton<AnalysisScopeService>();
builder.Services.AddSingleton<GlobalSearchService>();
builder.Services.AddSingleton<CommandBarService>();

builder.Logging.AddConsole();

// ─────────────────────────────────────────────────────────────────────────────
var app = builder.Build();

if (fixtureMode)
{
    // Seed the shared analysis scope before the first circuit so the pages that adopt it
    // on initialisation (PositionProfiles, Export) render with two dimensions selected and
    // two empty. Without a selection the chip groups cannot show a reordered value, and
    // the pages gated on "at least one criterion" never load their catalogues at all.
    app.Services.GetRequiredService<AnalysisScopeService>().Update(FixtureFilterDataset.SeedScope);
    app.Logger.LogWarning("[fixture] HANDWSTAT_VISUAL_FIXTURE=1 — API answered from FixtureFilterDataset");
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

// The shared HandWStat wwwroot is linked in from ..\wwwroot (see the csproj), so the
// files land in the output folder while the static-web-assets manifest still records
// their content root as THIS project's wwwroot, which is empty but for .gitkeep.
// app.css and js/handwstat.js therefore 404 and every page renders with the global
// design system missing. Serving the output copy directly restores them; the default
// middleware above keeps handling the manifest-backed assets (_framework, scoped CSS).
var sharedWebRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (Directory.Exists(sharedWebRoot))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(sharedWebRoot)
    });
}

app.UseAntiforgery();

app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

app.Run();

// Exposed so E2E tests can reference Program via WebApplicationFactory<Program>
public partial class Program { }
