using HandWStat.Services;

namespace HandWStat.Web.TestHost.WebHostServices;

/// <summary>
/// Fixture implementation of <see cref="IApiAuthService"/> used when
/// HANDWSTAT_VISUAL_FIXTURE=1. Always presents an authenticated session so the
/// authentication guard every filter-bar page opens with lets the page render
/// without real API credentials.
/// </summary>
internal sealed class FixtureApiAuthService : IApiAuthService
{
    public ApiSession Session { get; } = new ApiSession(
        IsAuthenticated: true,
        Username: "fixture",
        Role: "Admin",
        AccessToken: "fixture-token",
        Message: "Fixture session");

#pragma warning disable CS0067 // The fixture never raises SessionChanged; callers observe the fixed session.
    public event Action? SessionChanged;
#pragma warning restore CS0067

    public Task<ApiSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default)
        => Task.FromResult(Session);

    public void Logout() { }

    public void ApplyAuthorization(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer fixture-token");
    }
}
