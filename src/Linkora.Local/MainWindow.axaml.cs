using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Controls.ApplicationLifetimes;
using Linkora.Local.Services;

namespace Linkora.Local;

public partial class MainWindow : Window, IAsyncDisposable
{
    private readonly LinkoraApiClient _api = new();
    private readonly ProjectRunner _runner = new();
    private readonly CloudflaredService _connector = new();
    private readonly PortDiscoveryService _discovery = new();
    private readonly AppPreferences _preferences = AppPreferencesStore.Read();
    private readonly ObservableCollection<LocalService> _localServices = [];
    private readonly ObservableCollection<Subdomain> _hostnames = [];
    private readonly ObservableCollection<DomainPool> _pools = [];
    private readonly DispatcherTimer _pollTimer = new();
    private readonly DispatcherTimer _resumeTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly StringBuilder _logs = new();
    private LocalProject? _project;
    private DesktopSession? _session;
    private string? _deviceCode;
    private string? _approvalUrl;
    private string? _publicUrl;
    private string? _activeLocalUrl;
    private DateTimeOffset _deviceExpires;
    private CancellationTokenSource? _verification;
    private TrayIcon? _tray;
    private bool _runnerMode;
    private bool _opened;
    private int _page;
    private bool _busy;
    private bool _polling;
    private bool _hasToken;
    private int _runGeneration;
    private bool _resuming;
    private bool _loading;
    private bool _quitting;
    private bool _disposed;
    private int _quota;
    public bool StartInBackground { get; set; }

    public MainWindow() : this(initializeSession: true) { }
    internal MainWindow(bool initializeSession, bool? runnerMode = null)
    {
        InitializeComponent();
        HostnameCombo.ItemsSource = _hostnames;
        PoolCombo.ItemsSource = _pools;
        LocalAppsList.ItemsSource = _localServices;
        SetMode(runnerMode ?? _preferences.UseProjectRunner, persist: false);
        PlatformText.Text = OperatingSystem.IsWindows() ? "Windows desktop" : "Linux desktop";
        LogPathText.Text = $"Application diagnostics: {AppLogger.LogPath}";
        _loading = true;
        AlwaysOnCheck.IsChecked = _preferences.AlwaysOnEnabled;
        _loading = false;
        _runner.OutputReceived += line => OnUi(() => AppendLog("project", line));
        _runner.Exited += code => OnUi(() =>
        {
            ProjectStateText.Text = $"Stopped · exit code {code}";
            StopProjectButton.IsEnabled = false;
            ChooseFolderButton.IsEnabled = true;
            RunButton.IsEnabled = _project is not null;
            PortBox.IsEnabled = true;
            CommandCombo.IsEnabled = _project is not null;
            ActiveRunnerNotice.IsVisible = false;
            AppendLog("project", $"Process exited with code {code}.");
        });
        _connector.OutputReceived += line => OnUi(() =>
        {
            AppendLog("connector", line);
            if (line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase))
                SetStatus("Secure connector connected. Checking public HTTPS…");
        });
        _connector.UnexpectedExit += _ => OnUi(() =>
        {
            _verification?.Cancel();
            PublishedStateText.Text = "Connector stopped";
            _publicUrl = null;
            SetStatus(_preferences.AlwaysOnEnabled ? "Connector stopped. Automatic reconnect will retry." : "Connector stopped. Publish again when your local app is ready.", true);
            UpdateControls();
        });
        _pollTimer.Tick += async (_, _) => await PollAuthorizationAsync();
        _resumeTimer.Tick += async (_, _) => await ResumePublishingAsync();
        Closing += (_, args) =>
        {
            if (_quitting) return;
            args.Cancel = true;
            if (_preferences.AlwaysOnEnabled && OperatingSystem.IsWindows() && _tray?.IsVisible == true) Hide();
            else _ = QuitAsync();
        };
        if (initializeSession)
            Opened += async (_, _) =>
            {
                CreateTray();
                if (StartInBackground && OperatingSystem.IsWindows() && _tray?.IsVisible == true) Hide();
                await RestoreAsync();
                _opened = true;
                if (!_runnerMode) await RefreshLocalAppsAsync();
            };
    }

    private void CreateTray()
    {
        try
        {
            var icons = new TrayIcons();
            using var stream = AssetLoader.Open(new Uri("avares://Linkora.Local/Assets/linkora.png"));
            Icon = new WindowIcon(stream);
            _tray = new TrayIcon { Icon = Icon, ToolTipText = "Linkora Connect", IsVisible = true };
            var menu = new NativeMenu();
            var open = new NativeMenuItem("Open Linkora Connect");
            open.Click += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
            var stop = new NativeMenuItem("Stop publishing");
            stop.Click += async (_, _) => await PerformAsync(() => StopPublishingAsync(disableResume: true));
            var quit = new NativeMenuItem("Quit Linkora Connect");
            quit.Click += async (_, _) => await QuitAsync();
            menu.Items.Add(open); menu.Items.Add(stop); menu.Items.Add(new NativeMenuItemSeparator()); menu.Items.Add(quit);
            _tray.Menu = menu;
            _tray.Clicked += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
            icons.Add(_tray);
            TrayIcon.SetIcons(Avalonia.Application.Current!, icons);
            // Linux desktops vary in tray support. Keep the window discoverable even without a tray host.
            if (!OperatingSystem.IsWindows())
                BackgroundNote.Text = "On Linux, minimize the window to keep publishing. Closing it quits the app. Tray controls are available when your desktop supports them.";
        }
        catch (Exception exception)
        {
            _tray?.Dispose(); _tray = null;
            AppLogger.Error("Tray initialization", exception);
            BackgroundNote.Text = "Minimize the window to keep publishing. Closing it quits the app.";
        }
    }

    internal void SetMode(bool runner, bool persist = false)
    {
        _runnerMode = runner;
        RunnerCard.IsVisible = runner;
        LocalAppsResults.IsVisible = !runner;
        ScanButton.IsVisible = !runner;
        ActiveRunnerNotice.IsVisible = !runner && _runner.IsRunning;
        SimpleModeButton.Classes.Set("selected", !runner);
        RunnerModeButton.Classes.Set("selected", runner);
        ProjectNav.Content = runner ? "Project runner" : "Localhost apps";
        LocalAppsTitle.Text = runner ? "Preview and publish" : "Running on localhost";
        LocalAppsDescription.Text = runner ? "Check your app’s URL before sharing it online." : "Select the app you want to share.";
        if (persist)
        {
            _preferences.UseProjectRunner = runner;
            try { AppPreferencesStore.Save(_preferences); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            { ShowError("Mode changed, but the preference could not be saved. Check your free disk space."); }
        }
        SetPage(0);
    }
    private async void SimpleMode_Click(object? sender, RoutedEventArgs e)
    {
        SetMode(false, persist: true);
        if (_opened) await RefreshLocalAppsAsync();
    }
    private void RunnerMode_Click(object? sender, RoutedEventArgs e) => SetMode(true, persist: true);
    private void SetPage(int page)
    {
        _page = page;
        RunPage.IsVisible = page == 0; PublishPage.IsVisible = page == 1; SettingsPage.IsVisible = page == 2;
        ProjectNav.Classes.Set("active", page == 0); PublishNav.Classes.Set("active", page == 1); ActivityNav.Classes.Set("active", page == 2);
        PageTitle.Text = page switch { 0 => _runnerMode ? "Run a project. Make it yours." : "Share an app from localhost.", 1 => "Give your project a real address.", _ => "Keep your connection in view." };
        PageDescription.Text = page switch { 0 => _runnerMode ? "Choose a folder, run your project, then publish when ready." : "Choose a running local app and connect it to your Linkora hostname.", 1 => "Connect your account and publish through a managed tunnel.", _ => "Local activity, startup, and automatic reconnection." };
        ContentScroll.Offset = Vector.Zero;
    }
    private void ProjectNav_Click(object? sender, RoutedEventArgs e) => SetPage(0);
    private void PublishNav_Click(object? sender, RoutedEventArgs e) => SetPage(1);
    private void ActivityNav_Click(object? sender, RoutedEventArgs e) => SetPage(2);

    private async void ChooseFolder_Click(object? sender, RoutedEventArgs e) => await PerformAsync(async () =>
    {
        if (_runner.IsRunning) throw new InvalidOperationException("Stop the current project before choosing another folder.");
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose a project folder", AllowMultiple = false });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (path is not null) SelectProject(path);
    });
    private async void LoadFolder_Click(object? sender, RoutedEventArgs e) => await PerformAsync(() =>
    {
        if (_runner.IsRunning) throw new InvalidOperationException("Stop the current project before choosing another folder.");
        if (string.IsNullOrWhiteSpace(FolderPathBox.Text)) throw new InvalidOperationException("Enter a project folder path or use Choose folder.");
        SelectProject(FolderPathBox.Text.Trim());
        return Task.CompletedTask;
    });
    internal void SelectProject(string directory)
    {
        _project = ProjectInspector.Inspect(directory);
        SetMode(true, persist: false);
        ProjectNameText.Text = _project.Name;
        FolderPathBox.Text = _project.Directory;
        ProjectDescription.Text = $"{_project.Kind} · choose a command, then run your project.";
        CommandCombo.ItemsSource = _project.Options;
        CommandCombo.IsEnabled = true;
        CommandCombo.SelectedIndex = 0;
        PortBox.Text = _project.SuggestedPort.ToString(CultureInfo.InvariantCulture);
        RunButton.IsEnabled = true;
        SetStatus("Project selected. Review the command, then press Run project.");
    }
    private void Command_Changed(object? sender, SelectionChangedEventArgs e) => UpdateCommandPreview();
    private void Port_Changed(object? sender, TextChangedEventArgs e)
    {
        if (LocalUrlBox is null || _runner.IsRunning) return;
        if (TryPort(out var port)) LocalUrlBox.Text = $"http://127.0.0.1:{port}";
        UpdateCommandPreview();
    }
    private bool TryPort(out int port) => int.TryParse(PortBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;
    private void UpdateCommandPreview()
    {
        if (CommandPreview is null || CommandCombo.SelectedItem is not RunOption option || !TryPort(out var port)) return;
        var args = option.Arguments.Select(x => x.Replace("{port}", port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        if (option.Runtime == "static") { CommandPreview.Text = $"Serve static files at http://127.0.0.1:{port}"; return; }
        CommandPreview.Text = option.Runtime + " " + string.Join(" ", args.Select(x => x.Contains(' ') ? $"\"{x}\"" : x));
    }
    private async void Run_Click(object? sender, RoutedEventArgs e) => await PerformAsync(async () =>
    {
        if (_project is null || CommandCombo.SelectedItem is not RunOption option || !TryPort(out var port))
            throw new InvalidOperationException("Choose a project command and a port between 1024 and 65535.");
        if (_connector.IsRunning) throw new InvalidOperationException("Stop publishing before switching the project that serves this hostname.");
        var listener = new TcpListener(IPAddress.Loopback, port);
        try { listener.Start(); } catch (SocketException) { throw new InvalidOperationException($"Port {port} is already in use. Choose another port or connect the running app below."); }
        finally { listener.Stop(); }
        var generation = ++_runGeneration;
        await _runner.StartAsync(_project, option, port, _lifetime.Token);
        LocalUrlBox.Text = $"http://127.0.0.1:{port}";
        ProjectStateText.Text = "Process started";
        RunButton.IsEnabled = false; StopProjectButton.IsEnabled = true; ChooseFolderButton.IsEnabled = false;
        PortBox.IsEnabled = false; CommandCombo.IsEnabled = false;
        AppendLog("app", $"Started {_project.Name} with {option.Label}.");
        SetStatus("Project process started. Open Activity to see output; dependencies must already be installed.");
        _ = WatchLocalAppAsync(LocalUrlBox.Text!, generation);
    });
    private async Task WatchLocalAppAsync(string url, int generation)
    {
        for (var index = 0; index < 30 && generation == _runGeneration && _runner.IsRunning && !_lifetime.IsCancellationRequested; index++)
        {
            if (await IsReachableAsync(url, local: true))
            {
                OnUi(() => { if (generation == _runGeneration) { ProjectStateText.Text = "Responding locally"; SetStatus("Your local app is responding. Continue to publish when ready."); } });
                return;
            }
            try { await Task.Delay(1000, _lifetime.Token); } catch (OperationCanceledException) { return; }
        }
        if (generation == _runGeneration && _runner.IsRunning) OnUi(() => SetStatus("Process is running, but the selected URL is not responding. Check Activity and use the URL printed by your project.", true));
    }
    private async void StopProject_Click(object? sender, RoutedEventArgs e) => await PerformAsync(async () =>
    {
        await StopPublishingAsync(disableResume: true);
        ++_runGeneration;
        await _runner.StopAsync();
        ProjectStateText.Text = "Stopped";
        StopProjectButton.IsEnabled = false; ChooseFolderButton.IsEnabled = true;
        PortBox.IsEnabled = true; CommandCombo.IsEnabled = _project is not null; RunButton.IsEnabled = _project is not null;
        SetStatus("Project and publishing stopped.");
    });
    private void LocalUrl_Changed(object? sender, TextChangedEventArgs e)
    {
        if (PublishTargetText is null) return;
        PublishTargetText.Text = "Local app: " + LocalUrlBox.Text;
        UpdateControls();
    }
    private async void Scan_Click(object? sender, RoutedEventArgs e) => await RefreshLocalAppsAsync();
    private async Task RefreshLocalAppsAsync() => await PerformAsync(async () =>
    {
        ScanButton.IsEnabled = false; ScanProgress.IsVisible = true;
        EmptyAppsText.Text = "Checking local web services…";
        SetStatus("Checking local web services…");
        try
        {
            var services = await _discovery.DiscoverAsync(_lifetime.Token);
            var selectedUrl = (LocalAppsList.SelectedItem as LocalService)?.ServiceUrl;
            _localServices.Clear();
            foreach (var service in services) _localServices.Add(service);
            NoLocalApps.IsVisible = services.Count == 0;
            LocalAppsList.IsVisible = services.Count > 0;
            LocalAppsList.SelectedItem = services.FirstOrDefault(x => x.ServiceUrl == selectedUrl);
            EmptyAppsText.Text = "Start your app, then refresh. You can also enter its local URL below.";
            SetStatus(services.Count > 0 ? $"{services.Count} local apps found. Select one to continue." : "No local web apps found. Start an app or enter its URL.");
        }
        finally { ScanProgress.IsVisible = false; ScanButton.IsEnabled = true; }
    });
    private void Service_Changed(object? sender, SelectionChangedEventArgs e)
    { if (LocalAppsList.SelectedItem is LocalService service) LocalUrlBox.Text = service.ServiceUrl; }
    private async void OpenLocal_Click(object? sender, RoutedEventArgs e) => await PerformAsync(() =>
    {
        if (!TryLocalUrl(LocalUrlBox.Text, out var url)) throw new InvalidOperationException("Enter a loopback HTTP/HTTPS URL with a port from 1024 to 65535.");
        OpenUrl(url); return Task.CompletedTask;
    });

    private async Task RestoreAsync()
    {
        await PerformAsync(async () =>
        {
            try
            {
                var token = await Task.Run(CredentialStore.Read);
                if (string.IsNullOrEmpty(token)) return;
                _api.SetAccessToken(token); _hasToken = true;
                await LoadAccountAsync();
            }
            catch (LinkoraApiException exception) when (exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            { await Task.Run(CredentialStore.Delete); _api.SetAccessToken(null); _hasToken = false; SetStatus("Your device sign-in expired. Connect your account again."); }
        });
        if (_preferences.AlwaysOnEnabled)
        {
            try { await StartupRegistration.SetEnabledAsync(true); }
            catch (Exception exception)
            {
                _preferences.AlwaysOnEnabled = false;
                _loading = true; AlwaysOnCheck.IsChecked = false; _loading = false;
                ShowError("Automatic startup needs attention: " + exception.Message);
            }
            if (_preferences.AlwaysOnEnabled) { _resumeTimer.Start(); await ResumePublishingAsync(); }
        }
    }
    private async void Account_Click(object? sender, RoutedEventArgs e) => await PerformAsync(async () =>
    {
        if (_session is not null)
        {
            await StopPublishingAsync(disableResume: true);
            await _api.RevokeSessionAsync(_lifetime.Token);
            await Task.Run(CredentialStore.Delete);
            _api.SetAccessToken(null); _hasToken = false; _session = null;
            _hostnames.Clear(); _pools.Clear(); AccountText.Text = "This device is disconnected."; AccountButton.Content = "Connect account";
            HostnameControls.IsEnabled = false; UpdateControls(); return;
        }
        var authorization = await _api.StartDeviceAsync(_lifetime.Token);
        if (!IsTrustedApprovalUrl(authorization.VerificationUrl)) throw new InvalidOperationException("The server returned an unexpected approval address.");
        _deviceCode = authorization.DeviceCode; _approvalUrl = authorization.VerificationUrl;
        _deviceExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(authorization.ExpiresIn, 30, 900));
        DeviceCodeText.Text = authorization.UserCode; DevicePanel.IsVisible = true;
        AccountButton.IsEnabled = false;
        _pollTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(authorization.PollInterval, 2, 10)); _pollTimer.Start();
        OpenUrl(_approvalUrl);
        SetStatus("Compare the code and approve this device in your browser.");
    });
    private async Task PollAuthorizationAsync()
    {
        if (_polling || _deviceCode is null) return;
        if (DateTimeOffset.UtcNow >= _deviceExpires) { CancelSignIn(); SetStatus("The sign-in code expired. Connect again for a fresh code.", true); return; }
        _polling = true;
        var code = _deviceCode;
        try
        {
            var result = await _api.PollDeviceAsync(code, _lifetime.Token);
            if (_deviceCode != code) return;
            if (result.Status is "DENIED" or "EXPIRED") { CancelSignIn(); SetStatus("Authorization ended. Connect again when ready.", true); return; }
            if (result.Status != "APPROVED" || string.IsNullOrEmpty(result.AccessToken)) return;
            _api.SetAccessToken(result.AccessToken); _hasToken = true;
            try { await Task.Run(() => CredentialStore.Save(result.AccessToken)); }
            catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException)
            { AppendLog("account", "Sign-in is limited to this session because the desktop keyring is unavailable."); }
            CancelSignIn();
            await LoadAccountAsync();
        }
        catch (LinkoraApiException exception) when (exception.StatusCode == HttpStatusCode.TooManyRequests) { _pollTimer.Interval = TimeSpan.FromSeconds(8); }
        catch (Exception exception) { CancelSignIn(); ShowError(exception.Message); }
        finally { _polling = false; }
    }
    private void CancelSignIn() { _pollTimer.Stop(); _deviceCode = null; _approvalUrl = null; DevicePanel.IsVisible = false; AccountButton.IsEnabled = true; }
    private void CancelSignIn_Click(object? sender, RoutedEventArgs e) => CancelSignIn();
    private async void Approval_Click(object? sender, RoutedEventArgs e) => await PerformAsync(() => { if (_approvalUrl is not null) OpenUrl(_approvalUrl); return Task.CompletedTask; });
    private async Task LoadAccountAsync()
    {
        var session = await _api.GetSessionAsync(_lifetime.Token);
        var workspace = await _api.GetWorkspaceAsync(_lifetime.Token);
        var pools = await _api.GetPoolsAsync(_lifetime.Token);
        _session = session;
        _hostnames.Clear(); _pools.Clear();
        foreach (var item in workspace.Subdomains.Where(x => x.ConnectionType == "MANAGED_TUNNEL")) _hostnames.Add(item);
        foreach (var pool in pools.Where(x => x.Status == "ACTIVE")) _pools.Add(pool);
        _quota = workspace.Quota - workspace.Subdomains.Count;
        HostnameCombo.SelectedIndex = _hostnames.Count > 0 ? 0 : -1;
        PoolCombo.SelectedIndex = _pools.Count > 0 ? 0 : -1;
        NewHostnameCheck.IsChecked = _hostnames.Count == 0 && _quota > 0;
        NewHostnameCheck.IsEnabled = _quota > 0;
        AccountText.Text = _session.Email; AccountButton.Content = "Disconnect"; HostnameControls.IsEnabled = true;
        QuotaText.Text = $"{Math.Max(0, _quota)} hostname slots available · {_hostnames.Count} managed tunnel hostnames";
        UpdateControls(); SetStatus("Account connected. Choose a hostname to publish.");
    }
    private void Hostname_Changed(object? sender, SelectionChangedEventArgs e) => UpdateControls();
    private void Label_Changed(object? sender, TextChangedEventArgs e) => UpdateControls();
    private void HostnameMode_Changed(object? sender, RoutedEventArgs e) => UpdateControls();
    private void UpdateControls()
    {
        if (PublishButton is null) return;
        RunButton.IsEnabled = !_busy && !_runner.IsRunning && _project is not null && TryPort(out _);
        StopProjectButton.IsEnabled = !_busy && _runner.IsRunning;
        ChooseFolderButton.IsEnabled = !_busy && !_runner.IsRunning;
        LoadFolderButton.IsEnabled = !_busy && !_runner.IsRunning;
        FolderPathBox.IsEnabled = !_busy && !_runner.IsRunning;
        ScanButton.IsEnabled = !_busy;
        AccountButton.IsEnabled = !_busy && _deviceCode is null;
        ActiveRunnerNotice.IsVisible = !_runnerMode && _runner.IsRunning;
        var create = NewHostnameCheck.IsChecked == true;
        NewHostnamePanel.IsVisible = create; HostnameCombo.IsVisible = !create;
        var label = HostnameLabelBox.Text?.Trim().ToLowerInvariant() ?? "";
        var pool = PoolCombo.SelectedItem as DomainPool;
        HostnamePreview.Text = create && pool is not null && label.Length > 0 ? $"{label}.{pool.Domain}" : "";
        var destination = create ? _quota > 0 && pool is not null && ValidLabel(label) : HostnameCombo.SelectedItem is Subdomain;
        PublishButton.IsEnabled = !_busy && !_connector.IsRunning && _session is not null && destination && TryLocalUrl(LocalUrlBox.Text, out _);
        StopTunnelButton.IsEnabled = !_busy && _connector.IsRunning;
        LocalUrlBox.IsEnabled = !_connector.IsRunning;
        HostnameControls.IsEnabled = !_connector.IsRunning && _session is not null;
    }
    private async void Publish_Click(object? sender, RoutedEventArgs e) => await PerformAsync(async () =>
    {
        if (_session is null) throw new InvalidOperationException("Connect your Linkora account first.");
        if (!TryLocalUrl(LocalUrlBox.Text, out var local) || !await IsReachableAsync(local, local: true))
            throw new InvalidOperationException("Your local app is not responding. Run it first, then confirm its URL.");
        Subdomain destination;
        if (NewHostnameCheck.IsChecked == true)
        {
            if (PoolCombo.SelectedItem is not DomainPool pool || !ValidLabel(HostnameLabelBox.Text?.Trim().ToLowerInvariant() ?? ""))
                throw new InvalidOperationException("Choose a domain ending and a valid hostname label.");
            var claim = await _api.ClaimHostnameAsync(pool.Id, HostnameLabelBox.Text!.Trim().ToLowerInvariant(), local, _lifetime.Token);
            await LoadAccountAsync();
            destination = _hostnames.FirstOrDefault(x => x.Id == claim.Id)
                ?? throw new InvalidOperationException("The hostname was reserved. Refresh your account to continue setup.");
            HostnameCombo.SelectedItem = destination; NewHostnameCheck.IsChecked = false;
            if (claim.Status == "UNDER_REVIEW") throw new InvalidOperationException("Your hostname is reserved and awaiting a safety review. Publish after approval.");
        }
        else destination = HostnameCombo.SelectedItem as Subdomain ?? throw new InvalidOperationException("Choose a managed tunnel hostname.");
        await StartPublishingAsync(destination, local);
    });
    private async Task StartPublishingAsync(Subdomain destination, string local)
    {
        if (destination.ConnectionType != "MANAGED_TUNNEL") throw new InvalidOperationException("Choose a managed tunnel hostname.");
        SetStatus("Preparing the encrypted connector…");
        var credential = destination.ManagedTunnel is null
            ? await _api.CreateTunnelAsync(destination.Id, local, _lifetime.Token)
            : await _api.ConnectTunnelAsync(destination.ManagedTunnel.Id, local, _lifetime.Token);
        if (credential.LocalPreview) throw new InvalidOperationException("This server is in preview mode and cannot publish a public tunnel.");
        await _connector.StartAsync(credential.Token ?? credential.TunnelToken ?? "", _lifetime.Token);
        _publicUrl = $"https://{destination.Hostname}"; _activeLocalUrl = local;
        _preferences.Hostname = destination.Hostname; _preferences.ServiceUrl = local;
        try { AppPreferencesStore.Save(_preferences); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { AppLogger.Error("Saving reconnect preferences", exception); AppendLog("app", "Connection is running, but reconnect preferences could not be saved. Check free disk space."); }
        PublishedUrlText.Text = _publicUrl; PublishedStateText.Text = "Connector started · checking HTTPS…"; PublishedPanel.IsVisible = true;
        SetStatus("Connector started. Public HTTPS may take a few minutes to become ready.");
        _verification?.Cancel(); _verification?.Dispose();
        _verification = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = VerifyPublicAsync(_publicUrl, _verification.Token);
        // A new tunnel must be loaded before reconnecting, so retries do not create it again.
        try { var workspace = await _api.GetWorkspaceAsync(_lifetime.Token); destination.ManagedTunnel = workspace.Subdomains.FirstOrDefault(x => x.Id == destination.Id)?.ManagedTunnel; }
        catch (Exception exception) { AppLogger.Error("Refreshing tunnel summary", exception); }
        UpdateControls();
    }
    private async Task VerifyPublicAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            for (var attempt = 0; attempt < 30; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await IsReachableAsync(url, local: false))
                {
                    OnUi(() => { if (_publicUrl == url) { PublishedStateText.Text = "Public HTTPS is reachable"; SetStatus("Your project is online."); } });
                    return;
                }
                await Task.Delay(3000, cancellationToken);
            }
            OnUi(() => { if (_publicUrl == url) { PublishedStateText.Text = "Connector running · HTTPS is still being prepared"; SetStatus("HTTPS is taking longer than usual. Keep the connector running and check Activity."); } });
        }
        catch (OperationCanceledException) { }
    }
    private async void StopTunnel_Click(object? sender, RoutedEventArgs e) => await PerformAsync(() => StopPublishingAsync(disableResume: true));
    private async Task StopPublishingAsync(bool disableResume)
    {
        _verification?.Cancel();
        await _connector.StopAsync();
        _publicUrl = null; _activeLocalUrl = null; PublishedPanel.IsVisible = false;
        Exception? saveError = null;
        if (disableResume && _preferences.AlwaysOnEnabled)
        {
            _resumeTimer.Stop(); _preferences.AlwaysOnEnabled = false;
            _loading = true; AlwaysOnCheck.IsChecked = false; _loading = false;
            try { await StartupRegistration.SetEnabledAsync(false); AppPreferencesStore.Save(_preferences); }
            catch (Exception exception) { saveError = exception; AppLogger.Error("Saving stopped publishing preferences", exception); }
        }
        UpdateControls();
        SetStatus(saveError is null ? "Publishing stopped. Your local project can keep running." :
            "Publishing stopped. Startup preferences could not be saved; check your disk space and disable startup again.", saveError is not null);
    }

    private async void AlwaysOn_Changed(object? sender, RoutedEventArgs e)
    {
        if (_loading) return;
        await PerformAsync(async () =>
        {
            var enabled = AlwaysOnCheck.IsChecked == true;
            try { await StartupRegistration.SetEnabledAsync(enabled); }
            catch { _loading = true; AlwaysOnCheck.IsChecked = _preferences.AlwaysOnEnabled; _loading = false; throw; }
            _preferences.AlwaysOnEnabled = enabled; AppPreferencesStore.Save(_preferences);
            if (enabled) _resumeTimer.Start(); else _resumeTimer.Stop();
            SetStatus(enabled ? "Startup and automatic reconnection enabled. Project commands still require Run project." : "Startup and automatic reconnection disabled.");
        });
    }
    private async Task ResumePublishingAsync()
    {
        if (!_preferences.AlwaysOnEnabled || _resuming || _busy || _connector.IsRunning || !_hasToken ||
            _preferences.Hostname is null || !TryLocalUrl(_preferences.ServiceUrl, out var local)) return;
        _resuming = true;
        try
        {
            if (_session is null) await LoadAccountAsync();
            if (!await IsReachableAsync(local, local: true)) return;
            // Refresh before every automatic retry: a failed first setup may already have created a tunnel.
            var workspace = await _api.GetWorkspaceAsync(_lifetime.Token);
            var destination = workspace.Subdomains.FirstOrDefault(x => x.Hostname == _preferences.Hostname && x.ConnectionType == "MANAGED_TUNNEL");
            if (destination is null) { _resumeTimer.Stop(); return; }
            LocalUrlBox.Text = local;
            await StartPublishingAsync(destination, local);
        }
        catch (LinkoraApiException exception) when (exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _resumeTimer.Stop(); _hasToken = false; _session = null; _api.SetAccessToken(null);
            AccountText.Text = "Your device sign-in expired. Connect again."; AccountButton.Content = "Connect account";
            ShowError("Automatic reconnection needs a fresh browser sign-in.");
        }
        catch (Exception exception) { ShowError("Automatic reconnect will retry: " + exception.Message); }
        finally { _resuming = false; UpdateControls(); }
    }

    internal static bool TryLocalUrl(string? value, out string normalized)
    {
        normalized = "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !uri.IsLoopback ||
            uri.Port is < 1024 or > 65535 || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        normalized = uri.GetLeftPart(UriPartial.Authority); return true;
    }
    internal static bool IsTrustedApprovalUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host.Equals("linkora.top", StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo);
    private static bool ValidLabel(string label) => Regex.IsMatch(label, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z", RegexOptions.CultureInvariant);
    private static async Task<bool> IsReachableAsync(string url, bool local)
    {
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = !local };
            if (local) handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            return (int)response.StatusCode < 500;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException) { return false; }
    }
    private static void OpenUrl(string value) => Process.Start(new ProcessStartInfo(value) { UseShellExecute = true });
    private void Guide_Click(object? sender, RoutedEventArgs e) => OpenUrl("https://linkora.top/guides/cloudflare-tunnel");
    private async void OpenPublished_Click(object? sender, RoutedEventArgs e) => await PerformAsync(() => { if (_publicUrl is not null) OpenUrl(_publicUrl); return Task.CompletedTask; });
    private async void CopyPublished_Click(object? sender, RoutedEventArgs e) => await PerformAsync(async () => { if (_publicUrl is not null && Clipboard is { } clipboard) { await clipboard.SetTextAsync(_publicUrl); SetStatus("Address copied."); } });
    private void ClearLog_Click(object? sender, RoutedEventArgs e) { _logs.Clear(); LogsBox.Text = ""; }
    private async void Quit_Click(object? sender, RoutedEventArgs e) => await QuitAsync();
    public async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true; _lifetime.Cancel(); _pollTimer.Stop(); _resumeTimer.Stop(); _verification?.Cancel();
        try { await _connector.StopAsync(); await _runner.StopAsync(); }
        catch (Exception exception) { AppLogger.Error("Stopping child processes", exception); }
        finally
        {
            await DisposeAsync();
            Close();
            (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true; _quitting = true;
        _lifetime.Cancel(); _pollTimer.Stop(); _resumeTimer.Stop(); _verification?.Cancel();
        _tray?.Dispose(); _tray = null;
        await _runner.DisposeAsync(); await _connector.DisposeAsync();
        _api.Dispose(); _discovery.Dispose(); _verification?.Dispose(); _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }
    private async Task PerformAsync(Func<Task> action)
    {
        if (_busy || _quitting) return;
        _busy = true; UpdateControls();
        try { await action(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) { AppLogger.Error("Action failed", exception); ShowError(exception.Message); }
        finally { _busy = false; UpdateControls(); }
    }
    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text; StatusPanel.Background = Brush.Parse(error ? "#F4E6E3" : "#E9EBE0");
    }
    public void ShowError(string text) { SetStatus(text, true); AppendLog("app", text); }
    private void AppendLog(string category, string line)
    {
        // Project output is bounded and kept in memory; it may contain the project's own sensitive values.
        line = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "", RegexOptions.CultureInvariant);
        _logs.AppendLine(CultureInfo.InvariantCulture, $"{DateTime.Now:HH:mm:ss} [{category}] {line[..Math.Min(line.Length, 4000)]}");
        if (_logs.Length > 64000) _logs.Remove(0, _logs.Length - 48000);
        LogsBox.Text = _logs.ToString(); LogsBox.CaretIndex = LogsBox.Text.Length;
    }
    private void OnUi(Action action) { if (!_quitting) Dispatcher.UIThread.Post(() => { if (!_quitting) action(); }); }
}
