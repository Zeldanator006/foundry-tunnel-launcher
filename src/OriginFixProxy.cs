using System.Net;
using System.Net.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace FoundryTunnelLauncher;

/// <summary>
/// A tiny local reverse proxy that sits between cloudflared and Foundry:
///   players -> https://xyz.trycloudflare.com -> cloudflared -> this proxy -> http://127.0.0.1:{foundry port}
///
/// Why: players' browsers send "Origin: https://xyz.trycloudflare.com", but Foundry runs on plain http,
/// so it rejects the live (websocket) connection with "Origin not allowed" and players are stuck on the
/// world's splash screen. Foundry's desktop app can't be told it's behind https (proxySSL isn't allowed
/// in the Electron app), so we rewrite exactly that one Origin to "http://xyz.trycloudflare.com".
/// Any other Origin is passed through untouched, so Foundry's cross-site protection still applies.
/// </summary>
public sealed class OriginFixProxy : IAsyncDisposable
{
    private WebApplication? _app;
    private HttpMessageInvoker? _invoker;

    /// <summary>The local port cloudflared should point at.</summary>
    public int Port { get; private set; }

    public event Action<string>? Log;

    public async Task StartAsync(int foundryPort, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Listen(IPAddress.Loopback, 0); // any free port
            o.Limits.MaxRequestBodySize = null; // Foundry uploads can be large
            o.Limits.MinRequestBodyDataRate = null;
            o.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(5);
        });
        builder.Services.AddHttpForwarder();

        var app = builder.Build();

        _invoker = new HttpMessageInvoker(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
            ActivityHeadersPropagator = null,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        });

        var destination = $"http://127.0.0.1:{foundryPort}/";
        var transformer = new OriginFixTransformer();
        var requestConfig = new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromMinutes(10) };
        var invoker = _invoker;

        app.Map("/{**catch-all}", async (HttpContext context, IHttpForwarder forwarder) =>
        {
            var error = await forwarder.SendAsync(context, destination, invoker, requestConfig, transformer);
            if (error != ForwarderError.None && error != ForwarderError.RequestCanceled &&
                error != ForwarderError.UpgradeRequestCanceled && error != ForwarderError.UpgradeResponseCanceled)
            {
                var ex = context.Features.Get<IForwarderErrorFeature>()?.Exception;
                Log?.Invoke($"Proxy error ({error}) for {context.Request.Path}: {ex?.Message}");
            }
        });

        await app.StartAsync(ct);
        _app = app;

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Port = new Uri(address).Port;
    }

    public async ValueTask DisposeAsync()
    {
        var app = _app;
        _app = null;
        if (app != null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await app.StopAsync(cts.Token);
            }
            catch
            {
                // Shutting down anyway.
            }
            await app.DisposeAsync();
        }
        _invoker?.Dispose();
        _invoker = null;
    }

    /// <summary>Stop synchronously (used when the window is closing).</summary>
    public void Stop()
    {
        // Run on the thread pool so we don't deadlock on the UI thread's synchronization context.
        try { Task.Run(() => DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(4)); } catch { /* ignore */ }
    }

    private sealed class OriginFixTransformer : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest,
            string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);

            // Keep the public host name, as if the player had reached Foundry directly.
            var host = httpContext.Request.Host.Value;
            if (!string.IsNullOrEmpty(host)) proxyRequest.Headers.Host = host;

            var origin = httpContext.Request.Headers.Origin.ToString();
            if (!string.IsNullOrEmpty(host) &&
                string.Equals(origin, "https://" + host, StringComparison.OrdinalIgnoreCase))
            {
                proxyRequest.Headers.Remove("Origin");
                proxyRequest.Headers.TryAddWithoutValidation("Origin", "http://" + host);
            }
        }
    }
}
