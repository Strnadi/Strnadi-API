using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ServiceDefaults;

internal sealed class DnsProxyForwarder(
    IReadOnlyCollection<string> hosts,
    Func<string, CancellationToken, Task<IPAddress[]>> resolve,
    IOptionsFactory<ForwardedHeadersOptions> optionsFactory,
    ILoggerFactory loggerFactory) : BackgroundService
{
    private readonly ILogger logger = loggerFactory.CreateLogger<DnsProxyForwarder>();
    private sealed record Snapshot(ForwardedHeadersMiddleware? Middleware, IPAddress[] DnsAddresses);

    private Snapshot current = BuildSnapshot([], optionsFactory, loggerFactory);

    internal IReadOnlyList<IPAddress> DnsAddresses => Volatile.Read(ref current).DnsAddresses;
    public void ApplyForwarders(HttpContext context) => Volatile.Read(ref current).Middleware?.ApplyForwarders(context);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            await RefreshAsync(stoppingToken);
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RefreshAsync(CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var results = await Task.WhenAll(hosts.Select(async host =>
        {
            try
            {
                return await resolve(host, timeout.Token).WaitAsync(timeout.Token);
            }
            catch (Exception ex) when (ex is SocketException ||
                (ex is OperationCanceledException && !stoppingToken.IsCancellationRequested))
            {
                logger.LogWarning(ex, "Could not resolve trusted proxy {Host}. Omitting it from the trusted addresses.", host);
                return Array.Empty<IPAddress>();
            }
        }));

        // In-flight requests can finish with the old options. Never mutate the list they are reading.
        var next = BuildSnapshot(results.SelectMany(addresses => addresses).Distinct().ToArray(), optionsFactory, loggerFactory);
        Volatile.Write(ref current, next);
    }

    private static Snapshot BuildSnapshot(IPAddress[] addresses,
        IOptionsFactory<ForwardedHeadersOptions> optionsFactory, ILoggerFactory loggerFactory)
    {
        var options = optionsFactory.Create(Options.DefaultName);
        foreach (var address in addresses)
            options.KnownProxies.Add(address);

        // ASP.NET interprets two empty allowlists as trusting every peer.
        if (options.KnownProxies.Count == 0 && options.KnownIPNetworks.Count == 0)
            return new Snapshot(null, addresses);

        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, loggerFactory, Options.Create(options));
        return new Snapshot(middleware, addresses);
    }
}
