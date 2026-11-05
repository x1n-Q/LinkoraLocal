using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Linkora.Local.Services;

namespace Linkora.Local;

public partial class MainWindow : Window, IDisposable
{
    private const int DwmUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmUseImmersiveDarkMode = 20;

    private readonly LinkoraApiClient _api = new();
    private readonly PortDiscoveryService _discovery = new();
    private readonly CloudflaredService _cloudflared = new();
    private readonly ObservableCollection<LocalService> _localServices = [];
    private readonly ObservableCollection<Subdomain> _subdomains = [];
    private readonly ObservableCollection<DomainPool> _pools = [];
    private readonly ObservableCollection<LocalServicePreset> _smartProfiles =
    [
        new("Next.js / Node", 3000, "http", "Common default for Next.js, Express, Remix, and many Node development servers."),
        new("Vite / React", 5173, "http", "Common default for Vite apps, including React, Vue, Svelte, and vanilla projects."),
        new("Laravel / PHP", 8000, "http", "Common default for Laravel artisan serve and many PHP local servers."),
        new("WordPress / Docker", 8080, "http", "Common default for WordPress, Nginx, Apache, and Docker Compose previews."),
        new("Custom local port", 3000, "http", "Use this when your app runs on a different loopback port.")
    ];
    private readonly DispatcherTimer _devicePollTimer;
    private readonly DispatcherTimer _resumeTimer;
    private readonly AppPreferences _preferences;
    private string? _deviceCode;
    private string? _verificationUrl;
    private string? _publishedUrl;
    private DesktopSession? _session;
    private WorkspaceData? _workspace;
    private bool _busy;
    private bool _disposed;
    private bool _loadingPreferences;
    private bool _resumeInProgress;

    public MainWindow()
    {
        InitializeComponent();
        _preferences = AppPreferencesStore.Read();
        _loadingPreferences = true;
        AlwaysOnCheckBox.IsChecked = _preferences.AlwaysOnEnabled;
        _loadingPreferences = false;
        SourceInitialized += (_, _) => EnableDarkTitleBar();
        DeviceNameText.Text = Environment.MachineName;
        LocalServicesList.ItemsSource = _localServices;
        ExistingHostnameCombo.ItemsSource = _subdomains;
        DomainPoolCombo.ItemsSource = _pools;
        SmartProfileCombo.ItemsSource = _smartProfiles;
        SmartProtocolCombo.ItemsSource = new[] { "http", "https" };
        SmartProfileCombo.SelectedIndex = 0;
        SmartProtocolCombo.SelectedIndex = 0;
        ApiEnvironmentText.Text = _api.BaseAddress.Host;
        _cloudflared.OutputReceived += HandleCloudflaredOutput;
        _cloudflared.UnexpectedExit += HandleCloudflaredUnexpectedExit;
        _devicePollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _devicePollTimer.Tick += DevicePollTimer_Tick;
        _resumeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(20)
        };
        _resumeTimer.Tick += ResumeTimer_Tick;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    private void EnableDarkTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var enabled = 1;
        var size = Marshal.SizeOf(enabled);
        if (DwmSetWindowAttribute(
                handle,
                DwmUseImmersiveDarkMode,
                ref enabled,
                size) != 0)
        {
            var fallbackResult = DwmSetWindowAttribute(
                handle,
                DwmUseImmersiveDarkModeBefore20H1,
                ref enabled,
                size);
            if (fallbackResult != 0)
            {
                Debug.WriteLine(
                    $"Dark title bar is unavailable (HRESULT {fallbackResult}).");
            }
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var storedToken = CredentialStore.Read();
        if (!string.IsNullOrWhiteSpace(storedToken))
        {
            _api.SetAccessToken(storedToken);
            try
            {
                await RestoreSessionAsync();
            }
            catch (LinkoraApiException exception)
                when (exception.StatusCode is HttpStatusCode.Unauthorized
                      or HttpStatusCode.Forbidden)
            {
                CredentialStore.Delete();
                _api.SetAccessToken(null);
                ShowSignedOutState();
            }
            catch (Exception exception)
            {
                ShowSignedOutState();
                SetStatus(
                    $"Waiting for Linkora before restoring the session: {exception.Message}");
                if (_preferences.AlwaysOnEnabled)
                {
                    _resumeTimer.Start();
                }
            }
        }
        else
        {
            ShowSignedOutState();
        }

        await RefreshServicesAsync();
        if (_preferences.AlwaysOnEnabled && _session is not null)
        {
            await TryRestorePublishingAsync();
            if (!_cloudflared.IsRunning)
            {
                _resumeTimer.Start();
            }
        }

    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (System.Windows.Application.Current is App { IsQuitting: false })
        {
            e.Cancel = true;
            Hide();
            SetStatus(
                _cloudflared.IsRunning
                    ? "Still publishing in the notification area."
                    : "Linkora Local is running in the notification area.",
                _cloudflared.IsRunning);
        }
    }

    private async Task RestoreSessionAsync()
    {
        _session = await _api.GetSessionAsync();
        AccountStatusText.Text = _session.Email;
        ConnectAccountButton.Visibility = Visibility.Collapsed;
        SignOutButton.Visibility = Visibility.Visible;
        SignedOutPanel.Visibility = Visibility.Collapsed;
        PublishConfigurationPanel.Visibility = Visibility.Visible;
        await LoadWorkspaceAsync();
        DeviceHealthText.Text = "Connected. Choose a local app and hostname to publish.";
        SetStatus("Account connected securely.", true);
    }

    private void ShowSignedOutState()
    {
        _resumeTimer.Stop();
        _session = null;
        _workspace = null;
        AccountStatusText.Text = "Not connected";
        ConnectAccountButton.Visibility = Visibility.Visible;
        SignOutButton.Visibility = Visibility.Collapsed;
        SignedOutPanel.Visibility = Visibility.Visible;
        PublishConfigurationPanel.Visibility = Visibility.Collapsed;
        DeviceCodePanel.Visibility = Visibility.Collapsed;
        DeviceHealthText.Text = "Connect your account to start publishing.";
        SlotUsageText.Text = "0 / 0";
        ConnectorStateText.Text = "Idle";
        _devicePollTimer.Stop();
        UpdatePublishButton();
    }

    private async Task LoadWorkspaceAsync()
    {
        var poolsTask = _api.GetPoolsAsync();
        var workspaceTask = _api.GetWorkspaceAsync();
        await Task.WhenAll(poolsTask, workspaceTask);

        _pools.Clear();
        foreach (var pool in poolsTask.Result.Where(pool => pool.Status == "ACTIVE"))
        {
            _pools.Add(pool);
        }
        DomainPoolCombo.SelectedIndex = _pools.Count > 0 ? 0 : -1;

        _workspace = workspaceTask.Result;
        _subdomains.Clear();
        foreach (var subdomain in _workspace.Subdomains)
        {
            _subdomains.Add(subdomain);
        }
        SlotUsageText.Text = $"{_subdomains.Count} / {_workspace.Quota}";
        ExistingHostnameCombo.SelectedIndex = _subdomains.Count > 0 ? 0 : -1;

        var canCreate = _subdomains.Count < _workspace.Quota;
        CreateNewHostnameCheckBox.Visibility =
            canCreate ? Visibility.Visible : Visibility.Collapsed;
        if (_subdomains.Count == 0)
        {
            CreateNewHostnameCheckBox.IsChecked = true;
            CreateNewHostnameCheckBox.IsEnabled = false;
        }
        else
        {
            CreateNewHostnameCheckBox.IsEnabled = true;
            CreateNewHostnameCheckBox.IsChecked = false;
        }
        UpdateHostnameMode();
    }

    private async Task RefreshServicesAsync()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        RefreshButton.IsEnabled = false;
        ScanningPanel.Visibility = Visibility.Visible;
        NoServicesPanel.Visibility = Visibility.Collapsed;
        LocalServicesList.Visibility = Visibility.Collapsed;
        SetStatus("Scanning loopback services…");
        try
        {
            var manualServices = _localServices
                .Where(service => service.ProcessId <= 0)
                .ToList();
            var services = await _discovery.DiscoverAsync();
            _localServices.Clear();
            foreach (var service in services)
            {
                _localServices.Add(service);
            }
            foreach (var manualService in manualServices)
            {
                if (_localServices.Any(service =>
                        service.Port == manualService.Port
                        && service.Protocol.Equals(
                            manualService.Protocol,
                            StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                _localServices.Add(manualService);
            }
            if (_localServices.Count > 0)
            {
                LocalServicesList.Visibility = Visibility.Visible;
                LocalServicesList.SelectedIndex = 0;
                DeviceHealthText.Text =
                    $"{_localServices.Count} local app{(_localServices.Count == 1 ? "" : "s")} ready to publish.";
                SetStatus(
                    $"{_localServices.Count} local web service{(_localServices.Count == 1 ? "" : "s")} found.",
                    true);
            }
            else
            {
                NoServicesPanel.Visibility = Visibility.Visible;
                DeviceHealthText.Text = "No local apps detected yet. Start one or use a Smart Publish profile.";
                SetStatus("No publishable HTTP services were found.");
            }
        }
        catch (Exception exception)
        {
            NoServicesPanel.Visibility = Visibility.Visible;
            SetStatus($"Service scan failed: {exception.Message}", false, true);
        }
        finally
        {
            ScanningPanel.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
            _busy = false;
            UpdatePublishButton();
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshServicesAsync();

    private void SmartProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SmartProfileCombo.SelectedItem is not LocalServicePreset preset)
        {
            return;
        }

        SmartPortTextBox.Text = preset.Port.ToString(CultureInfo.InvariantCulture);
        SmartProtocolCombo.SelectedItem = preset.Protocol;
        SmartProfileDetailText.Text = preset.Detail;
        UpdateSmartProfileButton();
    }

    private void SmartPortTextBox_TextChanged(object sender, TextChangedEventArgs e) =>
        UpdateSmartProfileButton();

    private void UpdateSmartProfileButton()
    {
        if (UseSmartProfileButton is null)
        {
            return;
        }
        UseSmartProfileButton.IsEnabled = TryReadSmartPort(out _);
    }

    private bool TryReadSmartPort(out int port)
    {
        return int.TryParse(SmartPortTextBox.Text.Trim(), out port)
               && port is >= 1024 and <= 65535;
    }

    private void UseSmartProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadSmartPort(out var port)
            || SmartProfileCombo.SelectedItem is not LocalServicePreset preset
            || SmartProtocolCombo.SelectedItem is not string protocol)
        {
            SetStatus("Enter a loopback HTTP port from 1024 to 65535.", false, true);
            return;
        }

        var existing = _localServices.FirstOrDefault(service =>
            service.Port == port
            && service.Protocol.Equals(protocol, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            LocalServicesList.SelectedItem = existing;
            LocalServicesList.ScrollIntoView(existing);
            SetStatus($"{existing.ServiceUrl} is selected for publishing.", true);
            return;
        }

        var service = new LocalService(
            port,
            0,
            "Manual Smart Publish profile",
            preset.Name == "Custom local port" ? $"Custom app on port {port}" : preset.Name,
            protocol);
        _localServices.Add(service);
        LocalServicesList.Visibility = Visibility.Visible;
        NoServicesPanel.Visibility = Visibility.Collapsed;
        LocalServicesList.SelectedItem = service;
        LocalServicesList.ScrollIntoView(service);
        SetStatus($"{service.ServiceUrl} is ready to publish.", true);
    }

    private async void ConnectAccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        ConnectAccountButton.IsEnabled = false;
        SetStatus("Creating a secure browser authorization…");
        try
        {
            var authorization = await _api.StartDeviceAsync();
            if (!IsTrustedLinkoraUrl(authorization.VerificationUrl))
            {
                throw new InvalidOperationException(
                    "Linkora returned an invalid browser authorization address.");
            }
            _deviceCode = authorization.DeviceCode;
            _verificationUrl = authorization.VerificationUrl;
            DeviceCodeText.Text = authorization.UserCode;
            DeviceCodePanel.Visibility = Visibility.Visible;
            _devicePollTimer.Interval = TimeSpan.FromSeconds(
                Math.Clamp(authorization.PollInterval, 2, 10));
            _devicePollTimer.Start();
            OpenUrl(_verificationUrl);
            SetStatus("Confirm the matching code in your browser.");
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, false, true);
        }
        finally
        {
            ConnectAccountButton.IsEnabled = true;
            _busy = false;
        }
    }

    private void OpenBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_verificationUrl))
        {
            OpenUrl(_verificationUrl);
        }
    }

    private async void DevicePollTimer_Tick(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_deviceCode))
        {
            _devicePollTimer.Stop();
            return;
        }
        _devicePollTimer.Stop();
        try
        {
            var result = await _api.PollDeviceAsync(_deviceCode);
            if (result.Status == "APPROVED" && !string.IsNullOrWhiteSpace(result.AccessToken))
            {
                CredentialStore.Save(result.AccessToken);
                _api.SetAccessToken(result.AccessToken);
                _deviceCode = null;
                _verificationUrl = null;
                DeviceCodePanel.Visibility = Visibility.Collapsed;
                await RestoreSessionAsync();
                return;
            }
            _devicePollTimer.Start();
        }
        catch (LinkoraApiException exception)
            when (exception.StatusCode is HttpStatusCode.TooManyRequests)
        {
            _devicePollTimer.Interval = TimeSpan.FromSeconds(8);
            _devicePollTimer.Start();
        }
        catch (Exception exception)
        {
            _deviceCode = null;
            DeviceCodePanel.Visibility = Visibility.Collapsed;
            SetStatus(exception.Message, false, true);
        }
    }

    private async void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        await StopPublishingSafelyAsync();
        try
        {
            await _api.RevokeSessionAsync();
        }
        catch
        {
            // Local removal still signs this device out if the server is unavailable.
        }
        CredentialStore.Delete();
        _api.SetAccessToken(null);
        ShowSignedOutState();
        SetStatus("This computer has been disconnected.");
    }

    private async void AlwaysOnCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingPreferences)
        {
            return;
        }

        var enabled = AlwaysOnCheckBox.IsChecked == true;
        try
        {
            StartupRegistration.SetEnabled(enabled);
            _preferences.AlwaysOnEnabled = enabled;

            if (enabled
                && LocalServicesList.SelectedItem is LocalService service
                && !string.IsNullOrWhiteSpace(_publishedUrl)
                && Uri.TryCreate(_publishedUrl, UriKind.Absolute, out var publishedUri))
            {
                _preferences.Hostname = publishedUri.Host;
                _preferences.ServiceUrl = service.ServiceUrl;
            }

            AppPreferencesStore.Save(_preferences);
            if (enabled)
            {
                _resumeTimer.Start();
                await TryRestorePublishingAsync();
                SetStatus(
                    _cloudflared.IsRunning
                        ? "Always-on publishing is enabled."
                        : "Always-on publishing is enabled and will reconnect after this service is published.",
                    _cloudflared.IsRunning);
            }
            else
            {
                _resumeTimer.Stop();
                SetStatus("Automatic startup and reconnect are disabled.", _cloudflared.IsRunning);
            }
        }
        catch (Exception exception)
        {
            _loadingPreferences = true;
            AlwaysOnCheckBox.IsChecked = !enabled;
            _loadingPreferences = false;
            SetStatus($"Always-on setup failed: {exception.Message}", false, true);
        }
    }

    private void LocalServicesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LocalServicesList.SelectedItem is LocalService service)
        {
            SelectedServiceText.Text = service.ServiceUrl;
            CurrentTargetText.Text = $"{service.ServiceUrl} · {service.Name}";
        }
        else
        {
            SelectedServiceText.Text = "Select a service on the left";
            CurrentTargetText.Text = "No local app selected";
        }
        UpdatePublishButton();
    }

    private void ExistingHostnameCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdatePublishButton();

    private void CreateNewHostnameCheckBox_Changed(object sender, RoutedEventArgs e) =>
        UpdateHostnameMode();

    private void UpdateHostnameMode()
    {
        if (NewHostnamePanel is null || ExistingHostnamePanel is null)
        {
            return;
        }
        var createNew = CreateNewHostnameCheckBox.IsChecked == true;
        NewHostnamePanel.Visibility = createNew ? Visibility.Visible : Visibility.Collapsed;
        ExistingHostnamePanel.Visibility = createNew ? Visibility.Collapsed : Visibility.Visible;
        UpdateHostnamePreview();
        UpdatePublishButton();
    }

    private void HostnameLabelTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateHostnamePreview();
        UpdatePublishButton();
    }

    private void DomainPoolCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateHostnamePreview();
        UpdatePublishButton();
    }

    private void UpdateHostnamePreview()
    {
        if (HostnamePreviewText is null)
        {
            return;
        }
        var label = HostnameLabelTextBox.Text.Trim().ToLowerInvariant();
        var pool = DomainPoolCombo.SelectedItem as DomainPool;
        HostnamePreviewText.Text =
            label.Length > 0 && pool is not null ? $"{label}.{pool.Domain}" : "";
    }

    private void UpdatePublishButton()
    {
        if (PublishButton is null)
        {
            return;
        }
        var hasService = LocalServicesList.SelectedItem is LocalService;
        var createNew = CreateNewHostnameCheckBox.IsChecked == true;
        var hasDestination = createNew
            ? DomainPoolCombo.SelectedItem is DomainPool
              && ValidHostnameLabel(HostnameLabelTextBox.Text)
            : ExistingHostnameCombo.SelectedItem is Subdomain;
        PublishButton.IsEnabled =
            !_busy && !_cloudflared.IsRunning && _session is not null && hasService && hasDestination;
    }

    private async void PublishButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || LocalServicesList.SelectedItem is not LocalService service)
        {
            return;
        }
        _busy = true;
        PublishButton.IsEnabled = false;
        SetStatus("Preparing the managed tunnel…");
        ConnectorStateText.Text = "Preparing";
        try
        {
            if (!TryGetSafeLoopbackServiceUrl(service.ServiceUrl, out var localServiceUrl)
                || !await IsLocalServiceAvailableAsync(localServiceUrl))
            {
                throw new InvalidOperationException(
                    "The selected local app is no longer responding. Start it and scan again.");
            }

            string hostname;
            string token;
            if (CreateNewHostnameCheckBox.IsChecked == true)
            {
                if (DomainPoolCombo.SelectedItem is not DomainPool pool)
                {
                    throw new InvalidOperationException("Choose a domain pool.");
                }
                var label = HostnameLabelTextBox.Text.Trim().ToLowerInvariant();
                if (!ValidHostnameLabel(label))
                {
                    throw new InvalidOperationException("Enter a valid hostname label.");
                }
                var claim = await _api.ClaimHostnameAsync(pool.Id, label, localServiceUrl);
                if (claim.Status == "UNDER_REVIEW")
                {
                    throw new InvalidOperationException(
                        "This hostname is awaiting a short safety review before it can be published.");
                }
                hostname = claim.Hostname;
                var credential = await _api.CreateTunnelAsync(claim.Id, localServiceUrl);
                token = credential.Token ?? "";
            }
            else
            {
                if (ExistingHostnameCombo.SelectedItem is not Subdomain subdomain)
                {
                    throw new InvalidOperationException("Choose a hostname.");
                }
                if (subdomain.ConnectionType != "MANAGED_TUNNEL")
                {
                    throw new InvalidOperationException(
                        "This hostname uses a direct DNS connection. Linkora Local requires a managed tunnel hostname.");
                }
                hostname = subdomain.Hostname;
                if (subdomain.ManagedTunnel is null)
                {
                    var credential = await _api.CreateTunnelAsync(subdomain.Id, localServiceUrl);
                    token = credential.Token ?? "";
                }
                else
                {
                    var credential = await _api.ConnectTunnelAsync(
                        subdomain.ManagedTunnel.Id,
                        localServiceUrl);
                    token = credential.TunnelToken ?? "";
                }
            }

            SetStatus("Starting the encrypted connector…");
            ConnectorStateText.Text = "Starting";
            await _cloudflared.StartAsync(token);
            _publishedUrl = $"https://{hostname}";
            if (_preferences.AlwaysOnEnabled)
            {
                _preferences.Hostname = hostname;
                _preferences.ServiceUrl = localServiceUrl;
                AppPreferencesStore.Save(_preferences);
                _resumeTimer.Start();
            }
            PublishedUrlText.Text = _publishedUrl;
            PublishedPanel.Visibility = Visibility.Visible;
            PublishButton.Visibility = Visibility.Collapsed;
            ConnectorStateText.Text = "Online";
            DeviceHealthText.Text = "Publishing through a Linkora managed tunnel.";
            SetStatus("Connector started. Waiting for the Cloudflare edge…", true);
            _ = VerifyPublishedUrlAsync(_publishedUrl);
            await LoadWorkspaceAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Publishing failed", exception);
            ConnectorStateText.Text = _cloudflared.IsRunning ? "Online" : "Needs attention";
            SetStatus(exception.Message, false, true);
        }
        finally
        {
            _busy = false;
            UpdatePublishButton();
        }
    }

    private async Task VerifyPublishedUrlAsync(string url)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        for (var attempt = 0; attempt < 8 && _cloudflared.IsRunning; attempt += 1)
        {
            try
            {
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if ((int)response.StatusCode < 500)
                {
                    RunOnUi(() => SetStatus($"{url} is online.", true));
                    return;
                }
            }
            catch
            {
                // Edge propagation can take several seconds.
            }
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        if (_cloudflared.IsRunning)
        {
            RunOnUi(() =>
                SetStatus("The connector is running; public edge verification is still pending."));
        }
    }

    private void OpenPublishedButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_publishedUrl))
        {
            OpenUrl(_publishedUrl);
        }
    }

    private async void StopPublishingButton_Click(object sender, RoutedEventArgs e) =>
        await StopPublishingSafelyAsync();

    public async Task StopPublishingSafelyAsync(bool disableAlwaysOn = true)
    {
        try
        {
            await StopPublishingAsync(disableAlwaysOn);
        }
        catch (Exception exception)
        {
            AppLogger.Error("Stopping local publishing failed", exception);
            RunOnUi(() => SetStatus(
                "Publishing stopped, but Windows could not save every preference. "
                + "You can safely try again.",
                false,
                true));
        }
    }

    private async Task StopPublishingAsync(bool disableAlwaysOn = true)
    {
        Exception? preferenceError = null;
        if (disableAlwaysOn && _preferences.AlwaysOnEnabled)
        {
            _resumeTimer.Stop();
            _preferences.AlwaysOnEnabled = false;
            try
            {
                AppPreferencesStore.Save(_preferences);
                StartupRegistration.SetEnabled(false);
            }
            catch (Exception exception)
            {
                preferenceError = exception;
                AppLogger.Error("Disabling always-on publishing failed", exception);
            }
            _loadingPreferences = true;
            AlwaysOnCheckBox.IsChecked = false;
            _loadingPreferences = false;
        }

        await _cloudflared.StopAsync();
        RunOnUi(() =>
        {
            _publishedUrl = null;
            PublishedPanel.Visibility = Visibility.Collapsed;
            PublishButton.Visibility = Visibility.Visible;
            ConnectorStateText.Text = "Idle";
            DeviceHealthText.Text = _session is null
                ? "Connect your account to start publishing."
                : "Connected. Choose a local app and hostname to publish.";
            SetStatus(
                preferenceError is null
                    ? "Local publishing stopped."
                    : "Local publishing stopped. Windows startup settings could not be updated.",
                false,
                preferenceError is not null);
            UpdatePublishButton();
        });
    }

    private async void ResumeTimer_Tick(object? sender, EventArgs e) =>
        await TryRestorePublishingAsync();

    private async Task TryRestorePublishingAsync()
    {
        if (!_preferences.AlwaysOnEnabled
            || _resumeInProgress
            || _busy
            || _cloudflared.IsRunning
            || string.IsNullOrWhiteSpace(_preferences.Hostname)
            || string.IsNullOrWhiteSpace(_preferences.ServiceUrl))
        {
            return;
        }

        _resumeInProgress = true;
        try
        {
            if (_session is null)
            {
                SetStatus("Restoring the Linkora device session…");
                await RestoreSessionAsync();
            }

            if (!TryGetSafeLoopbackServiceUrl(
                    _preferences.ServiceUrl,
                    out var localServiceUrl))
            {
                _resumeTimer.Stop();
                SetStatus(
                    "The saved always-on service is not a safe loopback HTTP address.",
                    false,
                    true);
                return;
            }
            if (!await IsLocalServiceAvailableAsync(localServiceUrl))
            {
                SetStatus(
                    $"Waiting for {localServiceUrl} before restoring the hostname.");
                return;
            }

            var subdomain = _subdomains.FirstOrDefault(item =>
                item.Hostname.Equals(
                    _preferences.Hostname,
                    StringComparison.OrdinalIgnoreCase));
            if (subdomain is null)
            {
                _resumeTimer.Stop();
                SetStatus(
                    "The saved always-on hostname is no longer available in this account.",
                    false,
                    true);
                return;
            }
            if (subdomain.ConnectionType != "MANAGED_TUNNEL")
            {
                _resumeTimer.Stop();
                SetStatus(
                    "The saved hostname is not configured for a managed tunnel.",
                    false,
                    true);
                return;
            }

            SetStatus("Restoring the always-on encrypted connector…");
            ConnectorStateText.Text = "Restoring";
            string token;
            if (subdomain.ManagedTunnel is null)
            {
                var credential = await _api.CreateTunnelAsync(
                    subdomain.Id,
                    localServiceUrl);
                token = credential.Token ?? "";
            }
            else
            {
                var credential = await _api.ConnectTunnelAsync(
                    subdomain.ManagedTunnel.Id,
                    localServiceUrl);
                token = credential.TunnelToken ?? "";
            }

            await _cloudflared.StartAsync(token);
            _publishedUrl = $"https://{subdomain.Hostname}";
            PublishedUrlText.Text = _publishedUrl;
            PublishedPanel.Visibility = Visibility.Visible;
            PublishButton.Visibility = Visibility.Collapsed;
            ConnectorStateText.Text = "Online";
            DeviceHealthText.Text = "Always-on publishing restored.";

            var matchingService = _localServices.FirstOrDefault(item =>
                item.ServiceUrl.Equals(
                    localServiceUrl,
                    StringComparison.OrdinalIgnoreCase));
            if (matchingService is not null)
            {
                LocalServicesList.SelectedItem = matchingService;
            }
            ExistingHostnameCombo.SelectedItem = subdomain;
            SetStatus($"{_publishedUrl} was restored automatically.", true);
            _ = VerifyPublishedUrlAsync(_publishedUrl);
        }
        catch (LinkoraApiException exception)
            when (exception.StatusCode is HttpStatusCode.Unauthorized
                  or HttpStatusCode.Forbidden)
        {
            _resumeTimer.Stop();
            CredentialStore.Delete();
            _api.SetAccessToken(null);
            ShowSignedOutState();
            SetStatus(
                "The saved Linkora session expired. Open the app and connect the account again.",
                false,
                true);
        }
        catch (Exception exception)
        {
            ConnectorStateText.Text = "Retrying";
            SetStatus(
                $"Automatic reconnect is waiting to retry: {exception.Message}",
                false,
                true);
        }
        finally
        {
            _resumeInProgress = false;
            UpdatePublishButton();
        }
    }

    private static async Task<bool> IsLocalServiceAvailableAsync(string serviceUrl)
    {
        try
        {
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true
            };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(2)
            };
            using var response = await client.GetAsync(
                serviceUrl,
                HttpCompletionOption.ResponseHeadersRead);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetSafeLoopbackServiceUrl(
        string value,
        out string normalizedUrl)
    {
        normalizedUrl = "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !uri.IsLoopback
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Port is < 1024 or > 65535)
        {
            return false;
        }

        normalizedUrl = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    private void HandleCloudflaredOutput(string line)
    {
        if (line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase))
        {
            RunOnUi(() =>
            {
                ConnectorStateText.Text = "Online";
                SetStatus("Secure edge connection established.", true);
            });
        }
        else if (line.Contains("error", StringComparison.OrdinalIgnoreCase))
        {
            RunOnUi(() =>
            {
                ConnectorStateText.Text = "Retrying";
                SetStatus("The connector reported an error. Retrying automatically.");
            });
        }
    }

    private void HandleCloudflaredUnexpectedExit(int? exitCode)
    {
        AppLogger.Info(
            $"Tunnel connector exited unexpectedly"
            + (exitCode is null ? "." : $" with code {exitCode}."));
        RunOnUi(() =>
        {
            _publishedUrl = null;
            PublishedPanel.Visibility = Visibility.Collapsed;
            PublishButton.Visibility = Visibility.Visible;
            ConnectorStateText.Text = _preferences.AlwaysOnEnabled ? "Retrying" : "Stopped";
            DeviceHealthText.Text = _preferences.AlwaysOnEnabled
                ? "The connector stopped and will reconnect automatically."
                : "The connector stopped. Choose Publish when the local app is ready.";
            SetStatus(
                _preferences.AlwaysOnEnabled
                    ? "The secure connector stopped. Automatic reconnect is waiting to retry."
                    : "The secure connector stopped unexpectedly. You can publish again.",
                false,
                true);
            if (_preferences.AlwaysOnEnabled)
            {
                _resumeTimer.Start();
            }
            UpdatePublishButton();
        });
    }

    private void RunOnUi(Action action)
    {
        if (_disposed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        try
        {
            if (Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _ = Dispatcher.BeginInvoke(action, DispatcherPriority.Normal);
            }
        }
        catch (InvalidOperationException)
        {
            // The window is already shutting down.
        }
        catch (TaskCanceledException)
        {
            // The dispatcher finished shutting down between the checks.
        }
    }

    private static bool ValidHostnameLabel(string value) =>
        Regex.IsMatch(
            value.Trim(),
            @"^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private static bool IsTrustedLinkoraUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("linkora.top", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".linkora.top", StringComparison.OrdinalIgnoreCase));

    private enum StatusTone
    {
        Neutral,
        Info,
        Success,
        Warning,
        Error
    }

    private void SetStatus(string message, bool healthy = false, bool error = false)
    {
        var tone = error
            ? StatusTone.Error
            : healthy
                ? StatusTone.Success
                : ResolveStatusTone(message);
        var (dot, text, background, border) = tone switch
        {
            StatusTone.Info => ("#3478C5", "#265E9B", "#EAF2FC", "#BFD5EF"),
            StatusTone.Success => ("#1F9D65", "#176B49", "#E8F5EE", "#B8DEC9"),
            StatusTone.Warning => ("#D08A17", "#8A5A0A", "#FFF4D8", "#E8CF91"),
            StatusTone.Error => ("#D1435B", "#9F243A", "#FBEAEC", "#F0BBC4"),
            _ => ("#7B817B", "#626861", "#F1F1EC", "#D7D8D1")
        };

        StatusText.Text = message;
        StatusDot.Fill = BrushFromHex(dot);
        StatusDot.Stroke = BrushFromHex(dot);
        StatusText.Foreground = BrushFromHex(text);
        StatusBadge.Background = BrushFromHex(background);
        StatusBadge.BorderBrush = BrushFromHex(border);
    }

    private static StatusTone ResolveStatusTone(string message)
    {
        if (ContainsAny(message, "authorization", "browser"))
        {
            return StatusTone.Info;
        }

        if (ContainsAny(
                message,
                "waiting",
                "retry",
                "scanning",
                "preparing",
                "starting",
                "restoring",
                "creating",
                "confirm",
                "pending"))
        {
            return StatusTone.Warning;
        }

        if (ContainsAny(
                message,
                "connected",
                "ready",
                "found",
                "selected",
                "online",
                "established",
                "restored",
                "enabled"))
        {
            return StatusTone.Success;
        }

        return StatusTone.Neutral;
    }

    private static bool ContainsAny(string value, params string[] terms) =>
        terms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static SolidColorBrush BrushFromHex(string value) =>
        new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value));

    protected override void OnClosed(EventArgs e)
    {
        Dispose();
        base.OnClosed(e);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _devicePollTimer.Stop();
        _resumeTimer.Stop();
        _cloudflared.OutputReceived -= HandleCloudflaredOutput;
        _cloudflared.UnexpectedExit -= HandleCloudflaredUnexpectedExit;
        _api.Dispose();
        _discovery.Dispose();
        Task.Run(async () => await _cloudflared.DisposeAsync()).GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }
}
