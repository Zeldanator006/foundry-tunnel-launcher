using System.Diagnostics;

namespace FoundryTunnelLauncher;

public sealed class MainForm : Form
{
    private enum State { Idle, Starting, Running, Stopping }

    private readonly Settings _settings = Settings.Load();
    private State _state = State.Idle;
    private CancellationTokenSource? _cts;
    private FoundryServer? _foundry;
    private Cloudflared? _tunnel;
    private OriginFixProxy? _proxy;
    private string? _url;
    private string? _launchedWorld;     // world we passed to Foundry with --world
    private string? _previousDefault;   // Foundry's own default world before that

    // Controls
    private readonly Button _startButton = new();
    private readonly Label _status = new();
    private readonly TextBox _link = new();
    private readonly Button _copyButton = new();
    private readonly Button _openButton = new();
    private readonly TextBox _foundryPath = new();
    private readonly TextBox _dataPath = new();
    private readonly NumericUpDown _port = new();
    private readonly TextBox _log = new();
    private readonly GroupBox _settingsBox = new();
    private readonly GroupBox _worldBox = new();
    private readonly ListView _worlds = new();
    private bool _newWorldMode;

    public MainForm()
    {
        Text = "Tavern Door: open your Foundry table to your players";
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterScreen;
        // Sizes below are at 100% display scaling; LogicalToDeviceUnits scales them for 125%/150%/etc.
        // Never open taller or wider than the screen (minus the taskbar).
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize = new Size(Math.Min(LogicalToDeviceUnits(600), work.Width), Math.Min(LogicalToDeviceUnits(560), work.Height));
        Size = new Size(Math.Min(LogicalToDeviceUnits(720), work.Width), Math.Min(LogicalToDeviceUnits(780), work.Height));
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* default icon */ }
        BuildLayout();
        LoadSettingsIntoUi();
        RefreshWorlds();
        SetState(State.Idle, "Click Start to launch Foundry and get a link for your players.");
    }

    // ---------------------------------------------------------------- layout

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 7,
        };
        // One column that is exactly as wide as the window, so nothing runs off the right edge.
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Resize += (_, _) =>
            _status.MaximumSize = new Size(Math.Max(100, root.ClientSize.Width - root.Padding.Horizontal), 0);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // world picker
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // start button
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // status
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // link row
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // settings
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // log label
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // log
        Controls.Add(root);

        BuildWorldPicker(root);

        _startButton.Text = "Start";
        _startButton.Font = new Font(Font.FontFamily, 16f, FontStyle.Bold);
        _startButton.Height = LogicalToDeviceUnits(64);
        _startButton.Dock = DockStyle.Top;
        _startButton.Margin = new Padding(0, 0, 0, 12);
        _startButton.Click += async (_, _) => await OnStartStopClicked();
        root.Controls.Add(_startButton);

        _status.AutoSize = true;
        _status.MaximumSize = new Size(LogicalToDeviceUnits(600), 0);
        _status.Margin = new Padding(0, 0, 0, 8);
        _status.Font = new Font(Font.FontFamily, 10.5f);
        root.Controls.Add(_status);

        var linkRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, 12) };
        linkRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        linkRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        linkRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _link.ReadOnly = true;
        _link.Dock = DockStyle.Fill;
        _link.Font = new Font("Consolas", 12f);
        _link.PlaceholderText = "Your players' link will appear here";
        _copyButton.Text = "Copy link";
        _copyButton.AutoSize = true;
        _copyButton.Click += (_, _) => CopyLink();
        _openButton.Text = "Open";
        _openButton.AutoSize = true;
        _openButton.Click += (_, _) => { if (_url != null) OpenInBrowser(_url); };
        linkRow.Controls.Add(_link, 0, 0);
        linkRow.Controls.Add(_copyButton, 1, 0);
        linkRow.Controls.Add(_openButton, 2, 0);
        root.Controls.Add(linkRow);

        _settingsBox.Text = "Settings";
        _settingsBox.Dock = DockStyle.Top;
        _settingsBox.AutoSize = true;
        _settingsBox.Padding = new Padding(8);
        _settingsBox.Margin = new Padding(0, 0, 0, 8);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _foundryPath.Dock = DockStyle.Fill;
        _foundryPath.PlaceholderText = @"...\Foundry Virtual Tabletop.exe";
        var browseFoundry = new Button { Text = "Browse...", AutoSize = true };
        browseFoundry.Click += (_, _) => BrowseFoundry();
        AddRow(grid, "Foundry app:", _foundryPath, browseFoundry);

        _dataPath.Dock = DockStyle.Fill;
        _dataPath.PlaceholderText = "(optional; blank = Foundry's default user data folder)";
        var browseData = new Button { Text = "Browse...", AutoSize = true };
        browseData.Click += (_, _) => BrowseData();
        AddRow(grid, "Data folder:", _dataPath, browseData);

        _port.Minimum = 1;
        _port.Maximum = 65535;
        _port.Width = LogicalToDeviceUnits(90);
        var portHint = new Label
        {
            Text = "Same as in Foundry's Configuration (default 30000).",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Anchor = AnchorStyles.Left,
        };
        var portRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        portRow.Controls.Add(_port);
        portRow.Controls.Add(portHint);
        AddRow(grid, "Port:", portRow, null);

        _settingsBox.Controls.Add(grid);
        root.Controls.Add(_settingsBox);

        root.Controls.Add(new Label { Text = "Log", AutoSize = true, ForeColor = SystemColors.GrayText });

        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Dock = DockStyle.Fill;
        _log.Font = new Font("Consolas", 8.5f);
        _log.BackColor = SystemColors.Window;
        root.Controls.Add(_log);
    }

    private void BuildWorldPicker(TableLayoutPanel root)
    {
        _worldBox.Text = "World";
        _worldBox.Dock = DockStyle.Top;
        _worldBox.Height = LogicalToDeviceUnits(200);
        _worldBox.Padding = new Padding(8);
        _worldBox.Margin = new Padding(0, 0, 0, 12);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _worlds.View = View.Details;
        _worlds.FullRowSelect = true;
        _worlds.MultiSelect = false;
        _worlds.HideSelection = false;
        _worlds.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _worlds.Dock = DockStyle.Fill;
        _worlds.Columns.Add("World");
        _worlds.Columns.Add("Game system");
        _worlds.Columns.Add("Last played");
        _worlds.Resize += (_, _) => FitWorldColumns();
        _worlds.ItemActivate += async (_, _) => { if (_state == State.Idle) await StartAsync(); };
        layout.Controls.Add(_worlds, 0, 0);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        var newWorld = new Button { Text = "New world...", AutoSize = true };
        newWorld.Click += async (_, _) => await StartNewWorldAsync();
        var refresh = new Button { Text = "Refresh list", AutoSize = true };
        refresh.Click += (_, _) => RefreshWorlds();
        var hint = new Label
        {
            Text = "Pick a world and click Start, or double-click it.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(8, 8, 0, 0),
        };
        buttons.Controls.Add(newWorld);
        buttons.Controls.Add(refresh);
        buttons.Controls.Add(hint);
        layout.Controls.Add(buttons, 0, 1);

        _worldBox.Controls.Add(layout);
        root.Controls.Add(_worldBox);
    }

    /// <summary>Splits the list's width between its columns so none of them is cut off or scrolls.</summary>
    private void FitWorldColumns()
    {
        var w = _worlds.ClientSize.Width;
        if (w <= 0) return;
        var played = Math.Min(w / 3, Math.Max(LogicalToDeviceUnits(150),
            TextRenderer.MeasureText(DateTime.Now.ToString("g"), _worlds.Font).Width + LogicalToDeviceUnits(16)));
        var system = (w - played) * 11 / 20;
        _worlds.Columns[2].Width = played;
        _worlds.Columns[1].Width = system;
        _worlds.Columns[0].Width = w - played - system;
    }

    /// <summary>Reloads the world list from Foundry's data folder, keeping the selection.</summary>
    private void RefreshWorlds()
    {
        var keep = SelectedWorldId() ?? (_worlds.Items.Count == 0 ? _settings.LastWorld : "");
        _worlds.BeginUpdate();
        _worlds.Items.Clear();

        var normal = new ListViewItem(new[] { "Normal start-up", "Choose or create a world in Foundry", "" }) { Tag = "" };
        normal.Font = new Font(_worlds.Font, FontStyle.Italic);
        _worlds.Items.Add(normal);

        var list = Worlds.List(_dataPath.Text.Trim().Trim('"'));
        foreach (var w in list)
        {
            var played = w.LastPlayed?.ToString("g") ?? "never";
            _worlds.Items.Add(new ListViewItem(new[] { w.Title, w.System, played }) { Tag = w.Id });
        }
        _worlds.EndUpdate();
        FitWorldColumns();

        var select = _worlds.Items.Cast<ListViewItem>().FirstOrDefault(i => (string)i.Tag! == (keep ?? "")) ?? normal;
        select.Selected = true;
        select.Focused = true;
        select.EnsureVisible();

        if (list.Count == 0)
            AppendLog("No Foundry worlds found in the data folder. Use \"New world...\" to make one in Foundry.");
    }

    /// <summary>The selected world's id, "" for normal start-up, or null if nothing is selected.</summary>
    private string? SelectedWorldId() =>
        _worlds.SelectedItems.Count > 0 ? (string?)_worlds.SelectedItems[0].Tag : null;

    private async Task StartNewWorldAsync()
    {
        if (_state != State.Idle) return;
        _worlds.Items[0].Selected = true;
        _newWorldMode = true;
        try { await StartAsync(); }
        finally { _newWorldMode = false; }
    }

    private static void AddRow(TableLayoutPanel grid, string label, Control field, Control? button)
    {
        var row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        grid.Controls.Add(field, 1, row);
        if (button != null) grid.Controls.Add(button, 2, row);
    }

    // ---------------------------------------------------------------- settings

    private void LoadSettingsIntoUi()
    {
        _foundryPath.Text = _settings.FoundryPath;
        _dataPath.Text = _settings.DataPath;
        _port.Value = Math.Clamp(_settings.Port, 1, 65535);
    }

    private void SaveSettingsFromUi()
    {
        _settings.FoundryPath = _foundryPath.Text.Trim().Trim('"');
        _settings.DataPath = _dataPath.Text.Trim().Trim('"');
        _settings.Port = (int)_port.Value;
        if (SelectedWorldId() is string world) _settings.LastWorld = world;
        _settings.Save();
    }

    private void BrowseFoundry()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Pick Foundry Virtual Tabletop.exe (or resources\\app\\main.js for Node)",
            Filter = "Foundry app (*.exe)|*.exe|Foundry Node server (main.js, main.mjs)|*.js;*.mjs|All files|*.*",
        };
        if (File.Exists(_foundryPath.Text)) dlg.InitialDirectory = Path.GetDirectoryName(_foundryPath.Text);
        if (dlg.ShowDialog(this) == DialogResult.OK) _foundryPath.Text = dlg.FileName;
    }

    private void BrowseData()
    {
        using var dlg = new FolderBrowserDialog { Description = "Pick your Foundry user data folder" };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _dataPath.Text = dlg.SelectedPath;
            var port = FoundryLocator.ReadConfiguredPort(dlg.SelectedPath);
            if (port != null) _port.Value = port.Value;
            RefreshWorlds();
        }
    }

    // ---------------------------------------------------------------- start / stop

    private async Task OnStartStopClicked()
    {
        if (_state == State.Idle) await StartAsync();
        else if (_state is State.Starting or State.Running) StopAll("Stopped. Your players' link no longer works.");
    }

    private async Task StartAsync()
    {
        SaveSettingsFromUi();
        _url = null;
        _link.Text = "";
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetState(State.Starting, "Starting...");

        try
        {
            var port = _settings.Port;
            var worldId = SelectedWorldId();
            if (string.IsNullOrEmpty(worldId)) worldId = null;
            var isExe = Path.GetExtension(_settings.FoundryPath).Equals(".exe", StringComparison.OrdinalIgnoreCase);

            // The desktop app ignores our port setting and uses its own options.json.
            if (isExe && FoundryLocator.ReadConfiguredPort(_settings.DataPath) is int configured && configured != port)
            {
                AppendLog($"Foundry's own configuration says port {configured}; using that instead of {port}.");
                port = configured;
                _port.Value = port;
                SaveSettingsFromUi();
            }

            // 1. Foundry
            if (await FoundryServer.IsListeningAsync(port))
            {
                AppendLog($"Something is already running on port {port}. Assuming it's Foundry and using it.");
                if (worldId != null)
                    AppendLog("Foundry was already open, so the app can't pick the world for you. " +
                              "Launch it from Foundry's window, or close Foundry and click Start again.");
            }
            else
            {
                SetStatus("Starting Foundry VTT...");
                _foundry = new FoundryServer();
                _foundry.Log += line => Ui(() => AppendLog("[foundry] " + line));
                _foundry.Exited += code => Ui(() =>
                {
                    if (_state is State.Starting or State.Running)
                        StopAll($"Foundry closed (exit code {code}), so hosting stopped. Click Start to host again.");
                });
                if (worldId != null)
                {
                    _previousDefault = Worlds.ReadDefaultWorld(_settings.DataPath);
                    _launchedWorld = worldId;
                }
                else if (Worlds.ReadDefaultWorld(_settings.DataPath) is string defaultWorld)
                {
                    AppendLog($"Note: Foundry is set to open the world \"{defaultWorld}\" by itself " +
                              "(Setup > Configuration > Default World).");
                }
                _foundry.Start(_settings, worldId);
                AppendLog("Launched " + _settings.FoundryPath + (worldId != null ? $" with world \"{worldId}\"" : ""));

                SetStatus($"Waiting for Foundry to start on port {port}...");
                if (!await FoundryServer.WaitForPortAsync(port, TimeSpan.FromMinutes(3), ct))
                    throw new InvalidOperationException(
                        $"Foundry didn't start listening on port {port} within 3 minutes. " +
                        "Check that the port here matches Foundry's Configuration tab.");
                AppendLog($"Foundry is up on port {port}.");

                if (worldId != null)
                {
                    SetStatus("Opening your world...");
                    if (await FoundryServer.WaitForWorldAsync(port, worldId, TimeSpan.FromSeconds(90), ct))
                        AppendLog($"World \"{worldId}\" is running.");
                    else
                        AppendLog($"Foundry didn't report world \"{worldId}\" as running. " +
                                  "Check Foundry's window; you may need to launch the world there.");
                }
            }

            // 2. Safety check: without an Administrator Password, the public link opens Foundry's
            // Setup screen, where anyone could create, change or delete worlds.
            ct.ThrowIfCancellationRequested();
            if (FoundryLocator.HasAdminPassword(_settings.DataPath) == false)
            {
                AppendLog("WARNING: Foundry has no Administrator Password set.");
                var answer = MessageBox.Show(this,
                    "Foundry doesn't have an Administrator Password.\n\n" +
                    "Anyone with your link could open Foundry's Setup screen and create, change or delete your worlds.\n\n" +
                    "To fix it: in Foundry, go to Setup > Configuration, set an Administrator Password, and save.\n\n" +
                    "Go live anyway?",
                    "No Administrator Password", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    StopAll("Not started. Set an Administrator Password in Foundry (Setup > Configuration), then click Start again.");
                    return;
                }
            }

            // 3. cloudflared
            ct.ThrowIfCancellationRequested();
            SetStatus("Getting the tunnel ready...");
            await Cloudflared.EnsureDownloadedAsync(line => Ui(() => AppendLog(line)), ct);

            // 4. Tunnel. Re-check: some steps above return without awaiting the token, and a
            // Stop clicked in that window must not leave an orphaned cloudflared running.
            ct.ThrowIfCancellationRequested();
            SetStatus("Opening the tunnel...");

            // Local proxy so Foundry accepts players' https connections (see OriginFixProxy).
            _proxy = new OriginFixProxy();
            _proxy.Log += line => Ui(() => AppendLog("[proxy] " + line));
            await _proxy.StartAsync(port, ct);
            AppendLog($"Local proxy on port {_proxy.Port} -> Foundry on port {port}.");
            ct.ThrowIfCancellationRequested();

            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _tunnel = new Cloudflared();
            _tunnel.Log += line => Ui(() => AppendLog("[tunnel] " + line));
            _tunnel.UrlAssigned += url => Ui(() =>
            {
                _url = url;
                _link.Text = url;
                UpdateButtons();
            });
            _tunnel.Connected += () => connected.TrySetResult();
            _tunnel.Exited += code => Ui(() =>
            {
                connected.TrySetException(new InvalidOperationException($"The tunnel exited (code {code}). See the log for details."));
                if (_state == State.Running)
                    StopAll($"The tunnel stopped unexpectedly (code {code}). Click Start to get a new link.");
            });
            _tunnel.Start(_proxy.Port);

            var finished = await Task.WhenAny(connected.Task, Task.Delay(TimeSpan.FromSeconds(90), ct));
            if (finished != connected.Task)
                throw new InvalidOperationException("The tunnel didn't connect within 90 seconds. Check your internet connection and the log.");
            await connected.Task; // surfaces an early exit as an exception
            if (_url == null)
                throw new InvalidOperationException("The tunnel connected but didn't report a link. See the log.");

            var worldTip = _newWorldMode
                ? "In Foundry's window, go to Game Worlds > Create World, then launch it before your players join. "
                : _launchedWorld != null
                    ? "Your world is opening in Foundry. "
                    : "Launch your world in Foundry before they join. ";
            SetState(State.Running,
                "You're live! Send this link to your players. " + worldTip +
                "The link works until you click Stop or close this window. " +
                "(If it doesn't load right away, wait ~30 seconds for it to spread.)");
            AppendLog("Tip: anyone with this link can reach Foundry. Make sure Foundry has an Administrator Password " +
                      "(Setup > Configuration) and your players' user accounts have passwords.");
            CopyLink();

            // If we're using a Foundry we didn't start, we get no exit event for it: watch its port instead.
            if (_foundry == null) _ = WatchExternalFoundryAsync(port, ct);
        }
        catch (OperationCanceledException)
        {
            // User clicked Stop while starting.
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return; // already stopped by the user
            AppendLog("ERROR: " + ex.Message);
            StopAll("Couldn't start: " + ex.Message);
        }
    }

    private async Task WatchExternalFoundryAsync(int port, CancellationToken ct)
    {
        try
        {
            var misses = 0;
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                misses = await FoundryServer.IsListeningAsync(port) ? 0 : misses + 1;
                if (misses >= 3 && _state == State.Running)
                {
                    StopAll("Foundry closed, so hosting stopped. Click Start to host again.");
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
    }

    private void StopAll(string message)
    {
        if (_state == State.Stopping) return;
        SetState(State.Stopping, "Stopping...");
        _cts?.Cancel();

        _tunnel?.Stop();
        _tunnel = null;
        _proxy?.Stop();
        _proxy = null;

        if (_foundry?.LaunchedByUs == true) AppendLog("Closing Foundry...");
        _foundry?.Stop();
        _foundry = null;
        RestoreDefaultWorld();

        _url = null;
        _link.Text = "";
        SetState(State.Idle, message);
        AppendLog(message);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_state is State.Starting or State.Running)
        {
            var answer = MessageBox.Show(this,
                "Players are disconnected when you close this window, and Foundry closes too if this app opened it.\n\nStop hosting and exit?",
                "Stop hosting?", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) { e.Cancel = true; return; }
        }
        _cts?.Cancel();
        _tunnel?.Stop();
        _proxy?.Stop();
        _foundry?.Stop();
        RestoreDefaultWorld();
        base.OnFormClosing(e);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Undo Foundry saving our --world choice as its default world.</summary>
    private void RestoreDefaultWorld()
    {
        if (_launchedWorld == null) return;
        Worlds.RestoreDefaultWorld(_settings.DataPath, _launchedWorld, _previousDefault);
        _launchedWorld = null;
        _previousDefault = null;
    }

    private void SetState(State state, string status)
    {
        _state = state;
        SetStatus(status);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _startButton.Text = _state switch
        {
            State.Idle => "Start",
            State.Starting => "Starting...  (click to cancel)",
            State.Running => "Stop",
            _ => "Stopping...",
        };
        _startButton.Enabled = _state != State.Stopping;
        _settingsBox.Enabled = _state == State.Idle;
        _worldBox.Enabled = _state == State.Idle;
        _copyButton.Enabled = _openButton.Enabled = _url != null;
    }

    private void SetStatus(string text) => _status.Text = text;

    private void AppendLog(string line)
    {
        if (_log.TextLength > 200_000) _log.Text = _log.Text[^100_000..];
        _log.AppendText($"{DateTime.Now:HH:mm:ss}  {line}{Environment.NewLine}");
    }

    private void CopyLink()
    {
        if (_url == null) return;
        try
        {
            Clipboard.SetText(_url);
            AppendLog("Link copied to clipboard: " + _url);
        }
        catch
        {
            // Clipboard can be briefly locked by another app; the link is still in the box.
        }
    }

    private static void OpenInBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* no default browser */ }
    }

    private void Ui(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(action);
        else action();
    }
}
