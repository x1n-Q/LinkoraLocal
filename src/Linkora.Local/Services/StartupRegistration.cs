using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32;
#if WINDOWS
using Windows.ApplicationModel;
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace Linkora.Local.Services;

internal static class StartupRegistration
{
    public static async Task SetEnabledAsync(bool enabled)
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            uint length = 0;
            const int NoPackageIdentity = 15700;
            if (GetCurrentPackageFullName(ref length, null) != NoPackageIdentity)
            {
                var task = await StartupTask.GetAsync("LinkoraConnectStartup");
                if (!enabled) { task.Disable(); return; }
                var state = await task.RequestEnableAsync();
                if (state is not (StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy))
                    throw new InvalidOperationException("Enable Linkora Connect under Windows Settings → Apps → Startup, then try again. Windows may have disabled startup for this app or by policy.");
                using var legacy = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                legacy?.DeleteValue("Linkora Local", throwOnMissingValue: false);
                return;
            }
        }
#endif
        SetUnpackagedStartup(enabled);
        await Task.CompletedTask;
    }
#if WINDOWS
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);
#endif

    private static void SetUnpackagedStartup(bool enabled)
    {
        var executable = Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable)) throw new InvalidOperationException("The application executable could not be found.");
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)
                ?? throw new InvalidOperationException("Startup settings could not be opened.");
            if (enabled) key.SetValue("Linkora Local", $"\"{executable}\" --background", RegistryValueKind.String);
            else key.DeleteValue("Linkora Local", throwOnMissingValue: false);
            return;
        }
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(config) || !Path.IsPathRooted(config))
            config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        var path = Path.Combine(config, "autostart", "top.linkora.Connect.desktop");
        if (!enabled) { File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "[Desktop Entry]\nType=Application\nName=Linkora Connect\nExec=" + EscapeExec(executable) + " --background\nTerminal=false\nX-GNOME-Autostart-enabled=true\n");
    }

    internal static string EscapeExec(string value)
    {
        if (value.Contains('\n') || value.Contains('\r')) throw new InvalidOperationException("The executable path is not valid for automatic startup.");
        // Desktop Entry Exec has its own escaping rules; '%' is a field-code prefix.
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal).Replace("$", "\\$", StringComparison.Ordinal).Replace("%", "%%", StringComparison.Ordinal) + "\"";
    }
}
