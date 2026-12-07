namespace HandWStat.Components.Shared;

/// <summary>
/// Debounces scope publication on the filter bars.
///
/// Every chip toggle used to trigger a full reload, and some pages fire up to ten
/// parallel requests per reload: checking four teams one at a time launched four waves.
/// <see cref="RunAsync"/> waits <see cref="DefaultDelay"/> before starting the work and
/// <b>cancels the previous wave</b> — not just its pending delay, but the work itself,
/// through the <see cref="CancellationToken"/> it handed out. Pages thread that token
/// into their API calls so a superseded wave stops on the wire instead of racing the
/// newer one to the page state.
/// </summary>
public sealed class ScopeDebouncer : IDisposable
{
    /// <summary>Quiet period before a scope change is published.</summary>
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(350);

    private readonly TimeSpan _delay;
    private CancellationTokenSource? _cts;

    public ScopeDebouncer(TimeSpan? delay = null) => _delay = delay ?? DefaultDelay;

    /// <summary>
    /// Cancels any wave still running or waiting, then — if this wave survives the quiet
    /// period — runs <paramref name="work"/> with the token that a later wave will cancel.
    /// Returns without throwing when superseded.
    /// </summary>
    public async Task RunAsync(Func<CancellationToken, Task> work)
    {
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _cts, cts);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            await Task.Delay(_delay, cts.Token);
            await work(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer wave; the newer one owns the page state now.
        }
    }

    public void Dispose()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        cts?.Cancel();
        cts?.Dispose();
    }
}
