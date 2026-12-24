using System.IO;

namespace Linkora.Local.Services;

internal static class AppDataPaths
{
    private const string DataDirectoryEnvironmentVariable = "LINKORA_LOCAL_DATA_DIR";

    public static string Root
    {
        get
        {
            var configuredPath = Environment.GetEnvironmentVariable(
                DataDirectoryEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                try
                {
                    return Path.GetFullPath(
                        Environment.ExpandEnvironmentVariables(configuredPath));
                }
                catch
                {
                    // Fall back to the standard per-user location.
                }
            }

            if (!OperatingSystem.IsWindows())
            {
                var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                return Path.Combine(string.IsNullOrWhiteSpace(dataHome) || !Path.IsPathRooted(dataHome)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
                    : dataHome, "linkora-connect");
            }
            // Retain the existing Store app's preferences during Windows upgrades.
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Linkora",
                "Local");
        }
    }
}
