using System.Threading;
using HandWStat.Models.Analytics;
using HandWStat.Models.Contracts;
using HandWStat.Services;
using HandWStat.Services.Api;
using Microsoft.AspNetCore.Components;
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

    private CancellationTokenSource? _cts;

    protected LegendsSnapshot? Snapshot { get; set; }
    protected bool IsBusy { get; set; }
    protected string? ErrorMessage { get; set; }

    protected LegendsBoard? Board { get; set; }
    protected LegendsCategory ActiveCategory { get; set; } = LegendsCategory.Scorers;

    protected void SetCategory(LegendsCategory category)
    {
        ActiveCategory = category;
        StateHasChanged();
    }

    protected override async Task OnInitializedAsync()
    {
        if (!AuthService.Session.IsAuthenticated)
        {
            Navigation.NavigateTo("/");
            return;
        }

        await LoadAsync();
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
