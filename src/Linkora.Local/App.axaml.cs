using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Linkora.Local.Services;

namespace Linkora.Local;

public partial class App : Application, IDisposable
{
    private Mutex? _instance;
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var smokeTest = desktop.Args?.Contains("--smoke-test", StringComparer.Ordinal) == true;
            _instance = new Mutex(true, smokeTest ? "Linkora.Connect.SmokeTest" : "Linkora.Local.SingleInstance", out var firstInstance);
            if (!firstInstance) { desktop.Shutdown(); return; }
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var window = new MainWindow(initializeSession: !smokeTest, runnerMode:
                desktop.Args?.Contains("--runner", StringComparer.Ordinal) == true ? true :
                desktop.Args?.Contains("--simple", StringComparer.Ordinal) == true ? false : null);
            if (smokeTest) window.Opened += (_, _) => DispatcherTimer.RunOnce(async () => await window.QuitAsync(), TimeSpan.FromSeconds(3));
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, e) => { e.Cancel = true; _ = window.QuitAsync(); };
            desktop.Exit += (_, _) => { Dispose(); };
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                AppLogger.Error("Unhandled UI error", e.Exception);
                window.ShowError("That action could not finish. Try again; diagnostics are available in Activity.");
                e.Handled = true;
            };
            window.StartInBackground = desktop.Args?.Contains("--background", StringComparer.OrdinalIgnoreCase) == true;
        }
        base.OnFrameworkInitializationCompleted();
    }
    public void Dispose() { _instance?.Dispose(); _instance = null; GC.SuppressFinalize(this); }
}
