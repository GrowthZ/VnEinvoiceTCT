using System.Net;
using System.Net.Http.Headers;
using VnEinvoice.Core.Networking;
using Xunit;

namespace VnEinvoice.Core.Tests;

public sealed class HttpRetryPolicyTests
{
    private static HttpRetryPolicy Policy(List<TimeSpan> delays) => new(
        delay: (duration, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            delays.Add(duration);
            return Task.CompletedTask;
        }, jitter: () => 0);

    [Fact]
    public async Task ExecuteAsync_Two502ResponsesThenSuccess_RetriesWithBackoff()
    {
        var delays = new List<TimeSpan>();
        var calls = 0;

        using var result = await Policy(delays).ExecuteAsync(_ => Task.FromResult(
            new HttpResponseMessage(++calls <= 2 ? HttpStatusCode.BadGateway : HttpStatusCode.OK)), true, default);

        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(3, calls);
        Assert.Equal(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4) }, delays);
    }

    [Fact]
    public async Task ExecuteAsync_Timeout_ExhaustsThreeRetries()
    {
        var delays = new List<TimeSpan>();
        var calls = 0;

        await Assert.ThrowsAsync<TaskCanceledException>(() => Policy(delays).ExecuteAsync(_ =>
        {
            calls++;
            throw new TaskCanceledException("Synthetic request timeout");
        }, true, default));

        Assert.Equal(4, calls);
        Assert.Equal(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8) }, delays);
    }

    [Fact]
    public async Task ExecuteAsync_RateLimited_RespectsRetryAfter()
    {
        var delays = new List<TimeSpan>();
        var calls = 0;

        using var result = await Policy(delays).ExecuteAsync(_ =>
        {
            var response = new HttpResponseMessage(++calls == 1 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK);
            if (calls == 1) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(15));
            return Task.FromResult(response);
        }, true, default);

        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(2, calls);
        Assert.Equal(TimeSpan.FromSeconds(15), Assert.Single(delays));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.BadGateway, false)]
    public async Task ExecuteAsync_NonRetryableRequest_ReturnsFirstResponse(HttpStatusCode status, bool safe)
    {
        var delays = new List<TimeSpan>();
        var calls = 0;

        using var result = await Policy(delays).ExecuteAsync(_ =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(status));
        }, safe, default);

        Assert.Equal(status, result.StatusCode);
        Assert.Equal(1, calls);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task ExecuteAsync_UserCancelsDuringRequest_DoesNotRetry()
    {
        var delays = new List<TimeSpan>();
        var calls = 0;
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Policy(delays).ExecuteAsync(ct =>
        {
            calls++;
            cancellation.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }, true, cancellation.Token));

        Assert.Equal(1, calls);
        Assert.Empty(delays);
    }
}
