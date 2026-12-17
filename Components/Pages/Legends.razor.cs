using System.Threading;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Services;
using HandWStat.Services.Api;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace HandWStat.Components.Pages;

public class LegendsBase : ComponentBase, IDisposable
{
    [Inject]
    protected LegendsService LegendsService { get; set; } = default!;

    [Inject]
    protected IApiAuthService AuthService { get; set; } = default!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [Inject]
    protected ILogger<LegendsBase> Logger { get; set; } = default!;

    [Inject]
    protected StatsDashboardService DashboardService { get; set; } = default!;

    private CancellationTokenSource? _cts;

    protected LegendsSnapshot? Snapshot { get; set; }
    protected bool IsBusy { get; set; }
    protected string? ErrorMessage { get; set; }

    protected LegendsBoard? Board { get; set; }
    protected LegendsCategory ActiveCategory { get; set; } = LegendsCategory.Scorers;

    // ── The analytics player table ───────────────────────────────────────────
    // The same table the Today page shows, through AnalyticsPlayerTablePanel. The
    // filter state is this page's own and starts empty, which for DashboardFilterState
    // means the whole league over every season — the reading this page is about.

    protected DashboardFilterState TableFilters { get; set; } = new();
    protected DashboardPlayerTable PlayerTable { get; set; } = DashboardPlayerTable.Empty;
    protected bool IsPlayerTableLoading { get; set; }
    protected string? PlayerTableError { get; set; }

    /// <summary>
    /// Loads the table. Separate from the Hall of Legends load on purpose: the records
    /// above come from LegendsService and must appear without waiting on a second,
    /// slower call, so a failure here leaves the page's own content standing.
    /// </summary>
    protected async Task LoadPlayerTableAsync()
    {
        IsPlayerTableLoading = true;
        PlayerTableError = null;

        // Rendered before the await and again after it, and that is the whole point.
        // Measured against production the two calls behind this take 11.3 s for the 1521
        // players and 32.4 s for their comparison — 44 s in which nothing repaints by
        // itself. Without these the page sat on an empty table with no loader for the
        // whole time and read as "everything is null", which is exactly how it was
        // reported.
        StateHasChanged();

        try
        {
            PlayerTable = await DashboardService.LoadPlayerTableAsync(TableFilters);
        }
        catch (Exception ex)
        {
            Logger.Log(LogLevel.Warning, ex, "The Hall of Legends analytics table could not be loaded.");
            PlayerTableError = ex.Message;
            PlayerTable = DashboardPlayerTable.Empty;
        }
        finally
        {
            IsPlayerTableLoading = false;
            StateHasChanged();
        }
    }

    // ── Wall tablist ─────────────────────────────────────────────────────────

    /// <summary>
    /// Display order of the Wall tabs. Also the traversal order used by the
    /// arrow-key handler, so the visual order and the keyboard order cannot
    /// diverge.
    /// </summary>
    protected static readonly LegendsCategory[] TabOrder =
    [
        LegendsCategory.Scorers,
        LegendsCategory.Assists,
        LegendsCategory.Defense,
        LegendsCategory.Goalkeepers,
    ];

    /// <summary>
    /// Id of the single tabpanel the four tabs control. The panel is swapped
    /// in place rather than duplicated per category, so every tab points at
    /// this id and the panel is labelled by whichever tab is active.
    /// </summary>
    protected const string WallPanelId = "legend-wall-panel";

    /// <summary>Element references of the four tabs, used to move focus with the arrow keys.</summary>
    protected ElementReference[] TabElements { get; } = new ElementReference[TabOrder.Length];

    protected static string TabId(LegendsCategory category) => $"legend-tab-{category}";

    protected void SetCategory(LegendsCategory category)
    {
        ActiveCategory = category;
        StateHasChanged();
    }

    /// <summary>
    /// Roving-tabindex keyboard navigation for the Wall tablist, per the
    /// WAI-ARIA tabs pattern: Left/Right move the selection one step and wrap
    /// at both ends, Home/End jump to the extremes. Selection and focus move
    /// together, which is why the handler also focuses the target tab.
    /// </summary>
    protected async Task OnTabKeyDownAsync(KeyboardEventArgs args)
    {
        var current = Array.IndexOf(TabOrder, ActiveCategory);
        if (current < 0)
        {
            return;
        }

        var next = LegendsTabNavigation.NextTabIndex(current, args.Key, TabOrder.Length);

        if (next == current)
        {
            return;
        }

        SetCategory(TabOrder[next]);
        await TabElements[next].FocusAsync();
    }

    protected override async Task OnInitializedAsync()
    {
        if (!AuthService.Session.IsAuthenticated)
        {
            Navigation.NavigateTo("/");
            return;
        }

        await LoadAsync();

        // After the records, never before: the Hall of Legends is what this page is for,
        // and the table is an addition that must not delay it.
        await LoadPlayerTableAsync();
    }

    private async Task LoadAsync()
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _cts, next);
        previous?.Cancel();
        previous?.Dispose();

        IsBusy = true;
        ErrorMessage = null;
        await InvokeAsync(StateHasChanged);

        try
        {
            Snapshot = await LegendsService.LoadLegendsAsync(next.Token);
            Board = Snapshot is not null ? LegendsBoardBuilder.Build(Snapshot.Players) : null;
        }
        catch (OperationCanceledException) when (next.IsCancellationRequested) { }
        catch (ApiRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            AuthService.Logout();
            Navigation.NavigateTo("/");
            return;
        }
        catch (Exception ex)
        {
            ErrorMessage = "Le Hall of Legends n'est pas disponible pour le moment.";
            Logger.LogError(ex, "Failed to load legends.");
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _cts, null, next), next))
            {
                IsBusy = false;
                await InvokeAsync(StateHasChanged);
            }

            next.Dispose();
        }
    }

    protected static string GetInitials(string? fullName)
    {
        var parts = (fullName ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }

    public void Dispose()
    {
        var current = Interlocked.Exchange(ref _cts, null);
        current?.Cancel();
        current?.Dispose();
    }
}
