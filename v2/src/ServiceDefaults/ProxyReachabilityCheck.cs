using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ServiceDefaults;

internal sealed class ProxyReachabilityCheck(
    IReadOnlyList<IPAddress> configuredAddresses, DnsProxyForwarder? dns, int port) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        var peers = configuredAddresses.Concat(dns?.DnsAddresses ?? []).Distinct().ToArray();
        if (peers.Length == 0)
            return HealthCheckResult.Unhealthy("No trusted proxy address has resolved.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var results = await Task.WhenAll(peers.Select(address => CanConnectAsync(address, timeout.Token)));
        cancellationToken.ThrowIfCancellationRequested();
        return results.Any(reachable => reachable)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"No trusted proxy accepted a TCP connection on port {port}.");
    }

    private async Task<bool> CanConnectAsync(IPAddress address, CancellationToken token)
    {
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, port, token);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
    }
}
