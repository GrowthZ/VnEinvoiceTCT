using VnEinvoice.Core.Networking;
using Xunit;

namespace VnEinvoice.Core.Tests;

public sealed class PortalCircuitBreakerTests
{
    [Fact]
    public void BeforeRequest_ThresholdReached_BlocksRequests()
    {
        var circuit = new PortalCircuitBreaker(threshold: 2, breakDuration: TimeSpan.FromHours(1));
        circuit.Failure();
        circuit.BeforeRequest();
        circuit.Failure();

        var error = Assert.Throws<CircuitOpenException>(() => circuit.BeforeRequest());

        Assert.True(error.RetryIn > TimeSpan.Zero);
    }

    [Fact]
    public void Success_ResetsConsecutiveFailures()
    {
        var circuit = new PortalCircuitBreaker(threshold: 2);
        circuit.Failure();
        circuit.Success();
        circuit.Failure();

        circuit.BeforeRequest();
    }
}
