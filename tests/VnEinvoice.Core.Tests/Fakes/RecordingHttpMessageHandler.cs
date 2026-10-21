using System.Collections.Concurrent;
using System.Net;

namespace VnEinvoice.Core.Tests.Fakes;

internal sealed class RecordingHttpMessageHandler(Func<int, HttpStatusCode> status) : HttpMessageHandler
{
    private int callCount;
    public int CallCount => Volatile.Read(ref callCount);
    public ConcurrentQueue<string?> Tokens { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var attempt = Interlocked.Increment(ref callCount);
        Tokens.Enqueue(request.Headers.Authorization?.Parameter);
        return Task.FromResult(new HttpResponseMessage(status(attempt)));
    }
}
