using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Linkora.Local.Services;
using Forms = System.Windows.Forms;

namespace Linkora.Local;

public partial class App : System.Windows.Application, IDisposable
{
    private Mutex? _singleInstanceMutex;
    private Forms.NotifyIcon? _trayIcon;
    public bool IsQuitting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _singleInstanceMutex = new Mutex(true, "Linkora.Local.SingleInstance", out var isFirstInstance);
        if (!isFirstInstance)
        {
            System.Windows.MessageBox.Show(
                "Linkora Local is already running in the notification area.",
                "Linkora Local",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        AppLogger.Info("Linkora Local 0.1.1 started.");
        if (Environment.GetEnvironmentVariable("LINKORA_SOFTWARE_RENDERING") == "1")
        {
            RenderOptions.ProcessRenderMode =
                System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        var startInBackground = e.Args.Any(
            argument => argument.Equals("--background", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow();
        MainWindow = window;
        CreateTrayIcon(window);
        if (startInBackground)
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowState = WindowState.Minimized;
            window.Show();
            window.Hide();
        }
        else
        {
            window.Show();
        }
    }

    private void CreateTrayIcon(MainWindow window)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Linkora Local", null, (_, _) => ShowWindow(window));
        menu.Items.Add("Stop publishing", null, async (_, _) =>
            await window.StopPublishingSafelyAsync());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, async (_, _) => await QuitAsync(window));

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Linkora Local",
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty)
                   ?? SystemIcons.Shield,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowWindow(window);
    }

    private static void ShowWindow(MainWindow window)
    {
        window.ShowInTaskbar = true;
        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
    }

    public async Task QuitAsync(MainWindow window)
    {
        IsQuitting = true;
        try
        {
            await window.StopPublishingSafelyAsync(disableAlwaysOn: false);
        }
        finally
        {
            _trayIcon?.Dispose();
            _trayIcon = null;
            window.Close();
            Shutdown();
        }
    }

    private static void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs eventArgs)
    {
        AppLogger.Error("Unhandled UI error", eventArgs.Exception);
        eventArgs.Handled = true;
        System.Windows.MessageBox.Show(
            "Linkora Local recovered from an unexpected error. Try the action again. "
            + $"Details were saved to:{Environment.NewLine}{AppLogger.LogPath}",
            "Linkora Local",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs eventArgs)
    {
        if (eventArgs.ExceptionObject is Exception exception)
        {
            AppLogger.Error("Unhandled application error", exception);
        }
    }

    private static void OnUnobservedTaskException(
        object? sender,
        UnobservedTaskExceptionEventArgs eventArgs)
    {
        AppLogger.Error("Unobserved background task error", eventArgs.Exception);
        eventArgs.SetObserved();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLogger.Info($"Linkora Local exited with code {e.ApplicationExitCode}.");
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        GC.SuppressFinalize(this);
    }
}
