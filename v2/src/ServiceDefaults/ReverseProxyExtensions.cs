using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ServiceDefaults;

public static class ReverseProxyExtensions
{
    public static TBuilder AddTrustedReverseProxy<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        var entries = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
        List<IPAddress> addresses = [];
        HashSet<string> hosts = new(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (IPAddress.TryParse(entry, out var address))
            {
                addresses.Add(address);
                continue;
            }

            const string label = "[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?";
            if (string.IsNullOrEmpty(entry) || entry.Length > 253 || !entry.Any(char.IsAsciiLetter) ||
                !Regex.IsMatch(entry, $@"\A{label}(?:\.{label})*\z"))
                throw new FormatException("Expected an IP address or DNS hostname in ReverseProxy:KnownProxies.");
            hosts.Add(entry);
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var address in addresses)
                options.KnownProxies.Add(address);
        });
        if (hosts.Count > 0)
        {
            builder.Services.AddSingleton(sp => new DnsProxyForwarder(hosts, Dns.GetHostAddressesAsync,
                sp.GetRequiredService<IOptionsFactory<ForwardedHeadersOptions>>(),
                sp.GetRequiredService<ILoggerFactory>()));
            builder.Services.AddHostedService(sp => sp.GetRequiredService<DnsProxyForwarder>());
        }
        if (entries.Length > 0)
        {
            var port = builder.Configuration.GetValue("ReverseProxy:HealthCheckPort", 443);
            if (port is < 1 or > 65535)
                throw new FormatException("ReverseProxy:HealthCheckPort must be between 1 and 65535.");

            builder.Services.AddSingleton(sp => new ProxyReachabilityCheck(addresses, sp.GetService<DnsProxyForwarder>(), port));
            builder.Services.AddHealthChecks().AddCheck<ProxyReachabilityCheck>("proxy-reach");
        }
        return builder;
    }

    public static IApplicationBuilder UseTrustedReverseProxy(this IApplicationBuilder app)
    {
        var forwarder = app.ApplicationServices.GetService<DnsProxyForwarder>();
        if (forwarder is null)
            return app.UseForwardedHeaders();

        return app.Use((HttpContext context, RequestDelegate next) =>
        {
            forwarder.ApplyForwarders(context);
            return next(context);
        });
    }
}
