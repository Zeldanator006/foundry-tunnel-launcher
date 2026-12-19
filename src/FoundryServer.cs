using System.Diagnostics;
using System.Net.Sockets;

namespace FoundryTunnelLauncher;

/// <summary>Starts and stops the local Foundry VTT server.</summary>
public sealed class FoundryServer : IDisposable
{
    private Process? _process;

    /// <summary>True when we launched Foundry ourselves (so we should also close it).</summary>
    public bool LaunchedByUs => _process != null;

    public event Action<string>? Log;
    public event Action<int>? Exited;

    public static async Task<bool> IsListeningAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await client.ConnectAsync("127.0.0.1", port, cts.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Waits until Foundry's /api/status reports the given world as running.
    /// Returns false on timeout (e.g. the world id isn't valid), so the caller can warn and carry on.
    /// </summary>
    public static async Task<bool> WaitForWorldAsync(int port, string worldId, TimeSpan timeout, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var json = await http.GetStringAsync($"http://127.0.0.1:{port}/api/status", ct);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.TryGetProperty("active", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.True &&
                    r.TryGetProperty("world", out var w) && w.ValueKind == System.Text.Json.JsonValueKind.String &&
                    w.GetString() == worldId)
                    return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Not ready yet.
            }
            await Task.Delay(1000, ct);
        }
        return false;
    }

    public static async Task<bool> WaitForPortAsync(int port, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (await IsListeningAsync(port)) return true;
            await Task.Delay(1000, ct);
        }
        return false;
    }

    /// <summary>
    /// Launches Foundry. Accepts either the desktop app (.exe) or the Node entry point
    /// (resources\app\main.js / main.mjs), which is run with "node" from PATH.
    /// </summary>
    /// <param name="worldId">World to open straight away (Foundry's --world flag), or null for the normal Setup screen.</param>
    public void Start(Settings settings, string? worldId = null)
    {
        var path = settings.FoundryPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new InvalidOperationException(
                "Foundry VTT wasn't found. Click \"Settings\" and pick \"Foundry Virtual Tabletop.exe\".");

        // Foundry only understands the "--name=value" form.
        var worldArg = string.IsNullOrWhiteSpace(worldId) ? "" : $" \"--world={worldId}\"";

        ProcessStartInfo psi;
        var ext = Path.GetExtension(path).ToLowerInvariant();

        if (ext is ".js" or ".mjs")
        {
            // Headless Node server: we can pass the port and data path directly.
            var args = $"\"{path}\" --port={settings.Port}";
            if (!string.IsNullOrWhiteSpace(settings.DataPath))
                args += $" --dataPath=\"{settings.DataPath.TrimEnd('\\')}\"";
            args += worldArg;

            psi = new ProcessStartInfo("node", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(path)!,
            };
        }
        else
        {
            // Desktop app: it opens its own window and reads the port from its options.json.
            psi = new ProcessStartInfo(path, worldArg.Trim())
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(path)!,
            };
        }

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _process.Exited += (_, _) =>
        {
            int code;
            try { code = _process?.ExitCode ?? -1; } catch { code = -1; }
            Exited?.Invoke(code);
        };

        try
        {
            _process.Start();
        }
        catch (System.ComponentModel.Win32Exception) when (ext is ".js" or ".mjs")
        {
            _process = null;
            throw new InvalidOperationException(
                "Couldn't run \"node\". Install Node.js from nodejs.org, or point Settings at \"Foundry Virtual Tabletop.exe\" instead.");
        }

        if (psi.RedirectStandardOutput)
        {
            _process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(e.Data); };
            _process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Log?.Invoke(e.Data); };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
    }

    /// <summary>Closes Foundry if we started it: politely first, then forcefully.</summary>
    public void Stop()
    {
        var p = _process;
        _process = null;
        if (p == null) return;
        try
        {
            p.EnableRaisingEvents = false;
            if (!p.HasExited)
            {
                if (p.CloseMainWindow() && p.WaitForExit(8000)) { p.Dispose(); return; }
                p.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Already gone.
        }
        p.Dispose();
    }

    public void Dispose() => Stop();
}
