using ApexCharts;
using HandWStat.Configuration;
using HandWStat.Services;
using HandWStat.Services.Analytics;
using HandWStat.Services.Api;
using HandWStat.Services.Recruitment;
using HandWStat.Services.Updates;
using Microsoft.Extensions.Logging;

namespace HandWStat;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var apiSettings = AppSettingsLoader.LoadApiSettings();
        var updateSettings = AppSettingsLoader.LoadUpdateSettings();

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddApexChartsMaui();
        builder.Services.AddSingleton(apiSettings);
        builder.Services.AddSingleton(updateSettings);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IAppVersionProvider, MauiAppVersionProvider>();
        builder.Services.AddSingleton<IDeviceIdentifierProvider, DeviceIdentifierProvider>();
        builder.Services.AddSingleton<IExternalLauncher, MauiExternalLauncher>();
        builder.Services.AddSingleton<IUpdatePreferenceStore, MauiUpdatePreferenceStore>();
        builder.Services.AddSingleton<IAppAssetReader, MauiAppAssetReader>();
        builder.Services.AddSingleton<HandWStatVersionHandler>();
        builder.Services.AddSingleton(serviceProvider => new HttpClient(
            serviceProvider.GetRequiredService<HandWStatVersionHandler>(),
            disposeHandler: false)
        {
            // 30 s was not enough for the league-wide reads. Measured against the
            // production API with every player of the competition:
            //   GET  api/Stats/players            10.8 s / 1.8 MB
            //   POST api/Stats/compare/players    31.8 s / 9.1 MB  (1521 ids)
            // so the Scouting cohort load alone needs ~43 s and used to fail on the
            // default unfiltered scope. HttpClient.Timeout is per-client and cannot be
            // lengthened for one call, only shortened by a CancellationToken, so the
            // shared value has to cover the slowest legitimate read.
            // The cost of raising it is that a genuinely unreachable host now takes 90 s
            // to report instead of 30; callers that need to react sooner pass their own
            // CancellationToken, which still wins.
            Timeout = TimeSpan.FromSeconds(90)
        });
        builder.Services.AddSingleton<IAppUpdateService, AppUpdateService>();
        builder.Services.AddSingleton<IUpdateCheckCoordinator, UpdateCheckCoordinator>();
        builder.Services.AddSingleton<IUpdateArtifactDownloader>(serviceProvider =>
            new UpdateArtifactDownloader(
                serviceProvider.GetRequiredService<HttpClient>(),
                Path.Combine(FileSystem.CacheDirectory, "HandWStat", "Updates")));
        builder.Services.AddSingleton<IApiAuthService, ApiAuthService>();
        builder.Services.AddSingleton<CompetitionsApiClient>();
        builder.Services.AddSingleton<TeamsApiClient>();
        builder.Services.AddSingleton<LookupsApiClient>();
        builder.Services.AddSingleton<PlayersApiClient>();
        builder.Services.AddSingleton<MatchesApiClient>();
        builder.Services.AddSingleton<MatchEventsApiClient>();
        builder.Services.AddSingleton<StatsApiClient>();
        builder.Services.AddSingleton<ExportApiClient>();
        builder.Services.AddSingleton<IAnalyticsGateway, V1AnalyticsGateway>();
        builder.Services.AddSingleton<ILeagueAnalyticsGateway, V2AnalyticsGateway>();
        builder.Services.AddSingleton<LeaguePlayerAnalyticsService>();
        builder.Services.AddSingleton<ReferenceDataService>();
        builder.Services.AddSingleton<TeamOfTheDayService>();
        builder.Services.AddSingleton<DashboardSnapshotBuilder>();
        builder.Services.AddSingleton<StatsDashboardService>();
        builder.Services.AddSingleton<RecruitmentModelService>();
        builder.Services.AddSingleton<LegendsService>();
        builder.Services.AddSingleton<AnalysisScopeService>();
        builder.Services.AddSingleton<GlobalSearchService>();
        builder.Services.AddSingleton<CommandBarService>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
