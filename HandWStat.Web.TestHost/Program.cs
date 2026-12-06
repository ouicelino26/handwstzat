using ApexCharts;
using HandWStat;
using HandWStat.Configuration;
using HandWStat.Services;
using HandWStat.Services.Analytics;
using HandWStat.Services.Api;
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

// ── HTTP pipeline ─────────────────────────────────────────────────────────────
builder.Services.AddSingleton<HandWStatVersionHandler>();
builder.Services.AddSingleton(sp => new HttpClient(
    sp.GetRequiredService<HandWStatVersionHandler>(),
    disposeHandler: false)
{
    Timeout = TimeSpan.FromSeconds(30)
});

// ── Update infrastructure ─────────────────────────────────────────────────────
builder.Services.AddSingleton<IUpdateArtifactDownloader>(sp =>
    new UpdateArtifactDownloader(
        sp.GetRequiredService<HttpClient>(),
        Path.Combine(Path.GetTempPath(), "HandWStat", "Updates")));
builder.Services.AddSingleton<IAppUpdateService, AppUpdateService>();
builder.Services.AddSingleton<IUpdateCheckCoordinator, UpdateCheckCoordinator>();

// ── Fixture mode (HANDWSTAT_VISUAL_FIXTURE=1) ─────────────────────────────────
// When this variable is set, the host replaces the real API auth service and
// analytics gateway with in-memory stubs so the page renders without real API
// credentials. All other registrations remain unchanged.
var fixtureMode = Environment.GetEnvironmentVariable("HANDWSTAT_VISUAL_FIXTURE") == "1";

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

// ── API clients (not used in fixture mode but needed for DI completeness) ─────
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
builder.Services.AddSingleton<LegendsService>();
builder.Services.AddSingleton<AnalysisScopeService>();
builder.Services.AddSingleton<GlobalSearchService>();
builder.Services.AddSingleton<CommandBarService>();

builder.Logging.AddConsole();

// ─────────────────────────────────────────────────────────────────────────────
var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

app.Run();

// Exposed so E2E tests can reference Program via WebApplicationFactory<Program>
public partial class Program { }
