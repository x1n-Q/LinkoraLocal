using System.Diagnostics;
using System.IO;

namespace Linkora.Local.Services;

internal sealed class CloudflaredService : IAsyncDisposable
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private Process? _process;
    public event Action<string>? OutputReceived;
    public event Action<int?>? UnexpectedExit;
    public bool IsRunning
    {
        get
        {
            try
            {
                return _process is { HasExited: false };
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    public async Task StartAsync(string tunnelToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tunnelToken))
        {
            throw new InvalidOperationException("Linkora did not issue a tunnel credential.");
        }

        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync();
            var executable = FindCloudflared()
                             ?? throw new FileNotFoundException(
                                 "cloudflared was not found. Install it or place cloudflared.exe beside Linkora Local.");

            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("tunnel");
            startInfo.ArgumentList.Add("--no-autoupdate");
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("--token");
            startInfo.ArgumentList.Add(tunnelToken);

            var recentOutput = new Queue<string>();
            var outputLock = new object();
            void RelayOutput(string? line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                var sanitized = line.Replace(
                    tunnelToken,
                    "[redacted]",
                    StringComparison.Ordinal);
                lock (outputLock)
                {
                    if (recentOutput.Count == 8)
                    {
                        recentOutput.Dequeue();
                    }
                    recentOutput.Enqueue(sanitized);
                }
                OutputReceived?.Invoke(sanitized);
            }

            var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true
            };
            var startupConfirmed = false;
            process.OutputDataReceived += (_, eventArgs) => RelayOutput(eventArgs.Data);
            process.ErrorDataReceived += (_, eventArgs) => RelayOutput(eventArgs.Data);
            process.Exited += (_, _) =>
            {
                if (!startupConfirmed || !ReferenceEquals(_process, process))
                {
                    return;
                }

                int? exitCode = null;
                try
                {
                    exitCode = process.ExitCode;
                }
                catch
                {
                    // The exit notification is still useful without an exit code.
                }
                OutputReceived?.Invoke("Tunnel connector stopped unexpectedly.");
                UnexpectedExit?.Invoke(exitCode);
            };

            _process = process;
            try
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException("cloudflared could not be started.");
                }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken);
                if (process.HasExited)
                {
                    process.WaitForExit();
                    string? detail;
                    lock (outputLock)
                    {
                        detail = recentOutput.FirstOrDefault(line =>
                                     line.Contains("error", StringComparison.OrdinalIgnoreCase)
                                     || line.Contains("incorrect usage", StringComparison.OrdinalIgnoreCase)
                                     || line.Contains("failed", StringComparison.OrdinalIgnoreCase))
                                 ?? recentOutput.LastOrDefault();
                    }
                    throw new InvalidOperationException(
                        $"cloudflared stopped unexpectedly with exit code {process.ExitCode}."
                        + (string.IsNullOrWhiteSpace(detail) ? "" : $" {detail}"));
                }

                startupConfirmed = true;
                if (process.HasExited)
                {
                    throw new InvalidOperationException(
                        $"cloudflared stopped unexpectedly with exit code {process.ExitCode}.");
                }
            }
            catch
            {
                if (ReferenceEquals(_process, process))
                {
                    _process = null;
                }
                await StopProcessAsync(process);
                throw;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        var process = _process;
        _process = null;
        if (process is null)
        {
            return;
        }
        await StopProcessAsync(process);
    }

    private static async Task StopProcessAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception)
        {
            // The process may already have exited between the checks.
        }
        finally
        {
            process.Dispose();
        }
    }

    private static string? FindCloudflared()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "cloudflared.exe"),
            Path.Combine(AppContext.BaseDirectory, "tools", "cloudflared.exe"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "cloudflared",
                "cloudflared.exe"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "cloudflared",
                "cloudflared.exe")
        };
        var direct = candidates.FirstOrDefault(File.Exists);
        if (direct is not null)
        {
            return direct;
        }

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), "cloudflared.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _lifecycleGate.Dispose();
    }
}
