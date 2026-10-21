using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Core.Tests.Fakes;
using Xunit;

namespace VnEinvoice.Core.Tests;

public sealed class AuthenticationCoordinatorTests
{
    private static SessionKey Key() => new(Guid.NewGuid(), TaxPortalKind.EInvoice);

    [Fact]
    public async Task EnsureAsync_ExpiredSession_UsesSupportedRefresh()
    {
        using var sessions = new SessionManager();
        var key = Key();
        sessions.Establish(key, "expired-test-token", DateTimeOffset.UtcNow.AddDays(-1));
        var authentication = new FakeAuthenticationService
        {
            Refresh = (actualKey, previous, _) =>
            {
                Assert.Equal(key, actualKey);
                Assert.Equal("expired-test-token", previous.Token);
                return Task.FromResult<AuthenticationResult?>(new("fresh-test-token"));
            }
        };

        var result = await new AuthenticationCoordinator(sessions, authentication).EnsureAsync(key, default);

        Assert.Equal("fresh-test-token", result.Token);
        Assert.True(result.Usable);
        Assert.Equal(SessionState.Authenticated, sessions.Get(key).State);
        Assert.Equal(1, authentication.RefreshCalls);
        Assert.Equal(0, authentication.ReauthenticateCalls);
    }

    [Fact]
    public async Task RecoverUnauthorizedAsync_ConcurrentFailures_RefreshesOnce()
    {
        using var sessions = new SessionManager();
        var key = Key();
        sessions.Establish(key, "old-test-token");
        var failedVersion = sessions.Get(key).Snapshot().Version;
        var refreshResult = new TaskCompletionSource<AuthenticationResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var authentication = new FakeAuthenticationService { Refresh = (_, _, ct) => refreshResult.Task.WaitAsync(ct) };
        var coordinator = new AuthenticationCoordinator(sessions, authentication);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Keep the first refresh in flight while the other callers reach the account lock.
        var requests = Enumerable.Range(0, 10)
            .Select(_ => coordinator.RecoverUnauthorizedAsync(key, failedVersion, timeout.Token)).ToArray();
        Assert.All(requests, request => Assert.False(request.IsCompleted));
        refreshResult.SetResult(new("fresh-test-token"));
        var results = await Task.WhenAll(requests);

        Assert.Equal(1, authentication.RefreshCalls);
        Assert.Equal(0, authentication.ReauthenticateCalls);
        Assert.All(results, result =>
        {
            Assert.Equal("fresh-test-token", result.Token);
            Assert.Equal(failedVersion + 1, result.Version);
        });
    }

    [Fact]
    public async Task EnsureAsync_InteractiveVerificationRequired_DoesNotLoopAuthentication()
    {
        using var sessions = new SessionManager();
        var key = Key();
        sessions.Establish(key, "expired-test-token", DateTimeOffset.UtcNow.AddDays(-1));
        var authentication = new FakeAuthenticationService();
        var coordinator = new AuthenticationCoordinator(sessions, authentication);

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => coordinator.EnsureAsync(key, default));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => coordinator.EnsureAsync(key, default));

        Assert.Equal(SessionState.HumanVerificationRequired, sessions.Get(key).State);
        Assert.Equal(1, authentication.RefreshCalls);
        Assert.Equal(1, authentication.ReauthenticateCalls);
    }

    [Fact]
    public async Task EnsureAsync_ValidOpaqueTokenWithoutExpiry_DoesNotAuthenticate()
    {
        using var sessions = new SessionManager();
        var key = Key();
        sessions.Establish(key, "opaque-test-token");
        var authentication = new FakeAuthenticationService();

        var result = await new AuthenticationCoordinator(sessions, authentication).EnsureAsync(key, default);

        Assert.Equal("opaque-test-token", result.Token);
        Assert.Equal(0, authentication.RefreshCalls);
        Assert.Equal(0, authentication.ReauthenticateCalls);
    }

    [Fact]
    public void Logout_OnlyClearsSelectedAccountAndPortal()
    {
        using var sessions = new SessionManager();
        var companyA = Key();
        var companyB = Key();
        var otherPortal = companyA with { PortalId = TaxPortalKind.ETax };
        sessions.Establish(companyA, "company-a-test-token");
        sessions.Establish(companyB, "company-b-test-token");
        sessions.Establish(otherPortal, "other-portal-test-token");

        sessions.Logout(companyA);

        Assert.Null(sessions.Get(companyA).Snapshot().Token);
        Assert.Equal(SessionState.Disconnected, sessions.Get(companyA).State);
        Assert.Equal("company-b-test-token", sessions.Get(companyB).Snapshot().Token);
        Assert.Equal("other-portal-test-token", sessions.Get(otherPortal).Snapshot().Token);
    }
}
