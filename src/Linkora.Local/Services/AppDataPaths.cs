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

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Linkora",
                "Local");
        }
    }
}
