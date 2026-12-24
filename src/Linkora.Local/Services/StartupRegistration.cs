using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32;

namespace Linkora.Local.Services;

internal static class StartupRegistration
{
    public static void SetEnabled(bool enabled)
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
