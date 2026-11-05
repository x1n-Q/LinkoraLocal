using System.IO;

namespace Linkora.Local.Services;

internal static class AppLogger
{
    private const long MaximumLogBytes = 512 * 1024;
    private static readonly object Sync = new();

    public static string LogPath => Path.Combine(
        AppDataPaths.Root,
        "logs",
        "Linkora.Local.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception exception) =>
        Write("ERROR", $"{context}: {exception}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                var directory = Path.GetDirectoryName(LogPath)!;
                Directory.CreateDirectory(directory);
                RotateIfNeeded();
                File.AppendAllText(
                    LogPath,
                    $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Diagnostics must never become a reason for the app to fail.
        }
    }

    private static void RotateIfNeeded()
    {
        if (!File.Exists(LogPath) || new FileInfo(LogPath).Length < MaximumLogBytes)
        {
            return;
        }

        var previousPath = LogPath + ".previous";
        File.Move(LogPath, previousPath, overwrite: true);
    }
}
