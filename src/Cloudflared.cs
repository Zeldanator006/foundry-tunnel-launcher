using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FoundryTunnelLauncher;

/// <summary>
/// Downloads (once) and runs Cloudflare's free "quick tunnel" client.
/// A quick tunnel needs no Cloudflare account and no port forwarding: it gives a
/// random https://*.trycloudflare.com address that forwards to the local Foundry server.
/// </summary>
public sealed class Cloudflared : IDisposable
{
    private const string DownloadUrl =
        "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";

    private static readonly Regex UrlPattern = new(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);

    private Process? _process;

    public static string ExePath => Path.Combine(Settings.AppFolder, "cloudflared.exe");

    /// <summary>Raised for every line cloudflared prints.</summary>
    public event Action<string>? Log;

    /// <summary>Raised once with the public URL.</summary>
    public event Action<string>? UrlAssigned;

    /// <summary>Raised once the tunnel has a live connection to Cloudflare.</summary>
    public event Action? Connected;

    /// <summary>Raised if cloudflared exits.</summary>
    public event Action<int>? Exited;

    public static async Task EnsureDownloadedAsync(Action<string> log, CancellationToken ct)
    {
        if (File.Exists(ExePath)) return;

        log("Downloading cloudflared (one-time, ~60 MB) from github.com/cloudflare/cloudflared ...");
        var tmp = ExePath + ".download";
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FoundryTunnelLauncher/1.0");
            using var resp = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(tmp);
            await src.CopyToAsync(dst, ct);
        }
        File.Move(tmp, ExePath, overwrite: true);
        log("cloudflared downloaded.");
    }

    public void Start(int port)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ExePath,
            // 127.0.0.1 rather than localhost avoids IPv6 (::1) lookups Foundry may not answer on.
            Arguments = $"tunnel --no-autoupdate --url http://127.0.0.1:{port}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var urlSeen = false;
        var connectedSeen = false;

        void Handle(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Log?.Invoke(line);

            if (!urlSeen)
            {
                var m = UrlPattern.Match(line);
                if (m.Success && !m.Value.StartsWith("https://api.", StringComparison.Ordinal))
                {
                    urlSeen = true;
                    UrlAssigned?.Invoke(m.Value);
                }
            }

            if (!connectedSeen && line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase))
            {
                connectedSeen = true;
                Connected?.Invoke();
            }
        }

        _process.OutputDataReceived += (_, e) => Handle(e.Data);
        _process.ErrorDataReceived += (_, e) => Handle(e.Data);
        _process.Exited += (_, _) => Exited?.Invoke(SafeExitCode(_process));

        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    private static int SafeExitCode(Process? p)
    {
        try { return p?.ExitCode ?? -1; } catch { return -1; }
    }

    public void Stop()
    {
        var p = _process;
        _process = null;
        if (p == null) return;
        try
        {
            p.EnableRaisingEvents = false;
            if (!p.HasExited) p.Kill(entireProcessTree: true);
        }
        catch
        {
            // Already gone.
        }
        p.Dispose();
    }

    public void Dispose() => Stop();
}
