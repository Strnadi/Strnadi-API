using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServiceDefaults;
using Xunit;

namespace ServiceDefaults.Tests;

public class TrustedReverseProxyTests
{
    [Fact]
    public async Task RunningPipelineReplacesRotatedAddressesAndDropsFailedNames()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ReverseProxy:KnownProxies:0"] = "traefik";
        builder.Configuration["ReverseProxy:KnownProxies:1"] = "192.0.2.1";
        builder.AddTrustedReverseProxy();

        var old = IPAddress.Parse("192.0.2.7");
        var current = IPAddress.Parse("192.0.2.9");
        var ipv6 = IPAddress.Parse("2001:db8::9");
        IPAddress[] answers = [old];
        builder.Services.AddSingleton(sp => new DnsProxyForwarder(["traefik"],
            (_, _) => answers.Length > 0 ? Task.FromResult(answers) :
                Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound)),
            sp.GetRequiredService<IOptionsFactory<ForwardedHeadersOptions>>(), sp.GetRequiredService<ILoggerFactory>()));
        await using var app = builder.Build();
        var forwarder = app.Services.GetRequiredService<DnsProxyForwarder>();
        var pipeline = BuildPipeline(app);

        Assert.Equal("http", await RequestScheme(pipeline, old));
        await forwarder.RefreshAsync(default);
        Assert.Equal("https", await RequestScheme(pipeline, old));

        answers = [current, ipv6];
        await forwarder.RefreshAsync(default);
        Assert.Equal("http", await RequestScheme(pipeline, old));
        Assert.Equal("https", await RequestScheme(pipeline, current.MapToIPv6()));
        Assert.Equal("https", await RequestScheme(pipeline, ipv6));

        answers = [];
        await forwarder.RefreshAsync(default);
        Assert.Equal("http", await RequestScheme(pipeline, current));
        Assert.Equal("http", await RequestScheme(pipeline, ipv6));
        Assert.Equal("https", await RequestScheme(pipeline, IPAddress.Parse("192.0.2.1")));

        answers = [current];
        await forwarder.RefreshAsync(default);
        Assert.Equal("https", await RequestScheme(pipeline, current));
    }

    [Fact]
    public async Task HostedWorkerRefreshesWithoutRebuildingThePipeline()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ReverseProxy:KnownProxies:0"] = "traefik";
        builder.AddTrustedReverseProxy();

        var old = IPAddress.Parse("192.0.2.7");
        var replacement = IPAddress.Parse("192.0.2.9");
        var answer = old;
        builder.Services.AddSingleton(sp => new DnsProxyForwarder(["traefik"],
            (_, _) => Task.FromResult<IPAddress[]>([Volatile.Read(ref answer)]),
            sp.GetRequiredService<IOptionsFactory<ForwardedHeadersOptions>>(), sp.GetRequiredService<ILoggerFactory>()));
        await using var app = builder.Build();
        var pipeline = BuildPipeline(app);
        var worker = app.Services.GetServices<IHostedService>().OfType<DnsProxyForwarder>().Single();
        await worker.StartAsync(default);
        try
        {
            await WaitForTrustedPeer(pipeline, old);
            Volatile.Write(ref answer, replacement);
            await WaitForTrustedPeer(pipeline, replacement);
            Assert.Equal("http", await RequestScheme(pipeline, old));
        }
        finally
        {
            await worker.StopAsync(default);
        }
    }

    private static async Task WaitForTrustedPeer(RequestDelegate pipeline, IPAddress peer)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (await RequestScheme(pipeline, peer) != "https")
            await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
    }

    [Fact]
    public async Task IpOnlyConfigurationUsesStandardMiddleware()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ReverseProxy:KnownProxies:0"] = "192.0.2.1";
        builder.AddTrustedReverseProxy();
        await using var app = builder.Build();
        Assert.Null(app.Services.GetService<DnsProxyForwarder>());
        var pipeline = BuildPipeline(app);
        Assert.Equal("https", await RequestScheme(pipeline, IPAddress.Parse("192.0.2.1")));
        Assert.Equal("http", await RequestScheme(pipeline, IPAddress.Parse("192.0.2.2")));
    }

    [Fact]
    public async Task ReadinessChecksTheResolvedListenerAndReportsFailureAfterItCloses()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ReverseProxy:KnownProxies:0"] = "traefik";
        builder.Configuration["ReverseProxy:HealthCheckPort"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        builder.AddTrustedReverseProxy();
        builder.Services.AddSingleton(sp => new DnsProxyForwarder(["traefik"],
            (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
            sp.GetRequiredService<IOptionsFactory<ForwardedHeadersOptions>>(), sp.GetRequiredService<ILoggerFactory>()));
        await using var app = builder.Build();
        var checks = app.Services.GetRequiredService<HealthCheckService>();
        Assert.Equal(HealthStatus.Unhealthy, (await checks.CheckHealthAsync()).Entries["proxy-reach"].Status);
        await app.Services.GetRequiredService<DnsProxyForwarder>().RefreshAsync(default);
        Assert.Equal(HealthStatus.Healthy, (await checks.CheckHealthAsync()).Entries["proxy-reach"].Status);
        using var accepted = await listener.AcceptTcpClientAsync();
        listener.Stop();
        Assert.Equal(HealthStatus.Unhealthy, (await checks.CheckHealthAsync()).Entries["proxy-reach"].Status);
        Assert.Empty((await checks.CheckHealthAsync(check => check.Tags.Contains("live"))).Entries);
    }

    [Theory]
    [InlineData("*.internal")]
    [InlineData("172.24.0.0/16")]
    [InlineData("https://traefik")]
    [InlineData("traefik:443")]
    public void RejectsInvalidConfiguration(string entry)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ReverseProxy:KnownProxies:0"] = entry;
        Assert.Throws<FormatException>(() => builder.AddTrustedReverseProxy());
    }

    private static RequestDelegate BuildPipeline(WebApplication app)
    {
        var pipeline = new ApplicationBuilder(app.Services);
        pipeline.UseTrustedReverseProxy();
        pipeline.Run(_ => Task.CompletedTask);
        return pipeline.Build();
    }

    private static async Task<string> RequestScheme(RequestDelegate pipeline, IPAddress peer)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = peer;
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.1";
        await pipeline(context);
        return context.Request.Scheme;
    }
}
