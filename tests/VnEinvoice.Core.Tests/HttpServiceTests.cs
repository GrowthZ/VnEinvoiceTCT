using System.Net;
using VnEinvoice.Core.Networking;
using VnEinvoice.Core.Tests.Fakes;
using Xunit;

namespace VnEinvoice.Core.Tests;

public sealed class HttpServiceTests
{
    private static PortalHttpOptions Options(int maxRetries = 3) => new()
    {
        BaseUri = new Uri("https://example.test/"),
        MinimumRequestInterval = TimeSpan.Zero,
        RetryDelay = TimeSpan.Zero,
        MaxRetries = maxRetries
    };

    [Fact]
    public async Task PerAccountBearerTokenIsNotShared()
    {
        var handlers = new List<RecordingHttpMessageHandler>();
        using var http = new HttpService(Options(), _ =>
        {
            var handler = new RecordingHttpMessageHandler(_ => HttpStatusCode.OK);
            handlers.Add(handler);
            return handler;
        });
        var companyA = Guid.NewGuid();
        var companyB = Guid.NewGuid();
        http.SetBearerToken(companyA, "tenant-a-token");
        http.SetBearerToken(companyB, "tenant-b-token");

        using var a = await http.SendAsync(companyA, () =>
            new HttpRequestMessage(HttpMethod.Get, "/safe"));
        using var b = await http.SendAsync(companyB, () =>
            new HttpRequestMessage(HttpMethod.Get, "/safe"));

        Assert.Equal(2, handlers.Count);
        Assert.Contains(handlers, h => h.Tokens.SequenceEqual(new[] { "tenant-a-token" }));
        Assert.Contains(handlers, h => h.Tokens.SequenceEqual(new[] { "tenant-b-token" }));
    }

    [Fact]
    public async Task SafeGetRetries502ButPostDoesNot()
    {
        var getHandler = new RecordingHttpMessageHandler(i => i <= 2 ? HttpStatusCode.BadGateway : HttpStatusCode.OK);
        using (var http = new HttpService(Options(), _ => getHandler))
        using (var response = await http.SendAsync(Guid.NewGuid(), () =>
            new HttpRequestMessage(HttpMethod.Get, "/invoices")))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(3, getHandler.CallCount);
        }

        var postHandler = new RecordingHttpMessageHandler(_ => HttpStatusCode.BadGateway);
        using (var http = new HttpService(Options(), _ => postHandler))
        using (var response = await http.SendAsync(Guid.NewGuid(), () =>
            new HttpRequestMessage(HttpMethod.Post, "/auth")))
        {
            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
            Assert.Equal(1, postHandler.CallCount);
        }
    }

    [Fact]
    public async Task ExternalDomainIsBlockedBeforeSending()
    {
        var handler = new RecordingHttpMessageHandler(_ => HttpStatusCode.OK);
        using var http = new HttpService(Options(), _ => handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            http.SendAsync(Guid.NewGuid(), () =>
                new HttpRequestMessage(HttpMethod.Get, "https://other.test/data")));
        Assert.Equal(0, handler.CallCount);
    }

}
