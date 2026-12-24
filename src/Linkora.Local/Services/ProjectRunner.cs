using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Linkora.Local.Services;

internal sealed record RunOption(string Label, string Runtime, string[] Arguments)
{
    public override string ToString() => Label;
}

internal sealed record LocalProject(string Directory, string Name, string Kind, int SuggestedPort, IReadOnlyList<RunOption> Options);

internal static partial class ProjectInspector
{
    public static LocalProject Inspect(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (!System.IO.Directory.Exists(directory))
            throw new DirectoryNotFoundException("Choose an existing project folder.");
        var name = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar));
        var package = Path.Combine(directory, "package.json");
        if (File.Exists(package))
        {
            if (new FileInfo(package).Length > 1024 * 1024)
                throw new InvalidOperationException("This package.json is too large to read safely.");
            using var json = JsonDocument.Parse(File.ReadAllText(package));
            var options = new List<RunOption>();
            if (json.RootElement.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Object)
                foreach (var script in scripts.EnumerateObject().OrderBy(x => x.Name == "dev" ? 0 : x.Name == "start" ? 1 : x.Name == "preview" ? 2 : 3))
                    if (SafeScript().IsMatch(script.Name) && script.Value.ValueKind == JsonValueKind.String)
                    {
                        var command = script.Value.GetString() ?? "";
                        var args = new List<string> { "run", script.Name };
                        // Vite ignores PORT. Pin its HTTP listener instead of silently choosing another port.
                        if (Regex.IsMatch(command, @"\Avite(?:\s|$)", RegexOptions.CultureInvariant) && !command.Contains("build", StringComparison.Ordinal))
                            args.AddRange(["--", "--host", "127.0.0.1", "--port", "{port}", "--strictPort"]);
                        options.Add(new RunOption($"npm run {script.Name}", "npm", args.ToArray()));
                    }
            if (options.Count == 0)
                throw new InvalidOperationException("No runnable scripts were found in package.json. Add a dev or start script first.");
            var vite = json.RootElement.ToString().Contains("\"vite\"", StringComparison.Ordinal);
            return new(directory, name, "Node.js", vite ? 5173 : 3000, options);
        }
        var webProjects = System.IO.Directory.EnumerateFiles(directory, "*.csproj")
            .Where(path => new FileInfo(path).Length < 1024 * 1024 && File.ReadAllText(path).Contains("Microsoft.NET.Sdk.Web", StringComparison.Ordinal))
            .Select(path => new RunOption($"dotnet run · {Path.GetFileNameWithoutExtension(path)}", "dotnet",
                ["run", "--project", path, "--no-launch-profile", "--", "--urls", "http://127.0.0.1:{port}"]))
            .ToArray();
        if (webProjects.Length > 0) return new(directory, name, "ASP.NET Core", 5000, webProjects);
        if (File.Exists(Path.Combine(directory, "manage.py")))
            return new(directory, name, "Django", 8000, [new("Django development server", "python", ["manage.py", "runserver", "127.0.0.1:{port}", "--noreload"])]);
        if (File.Exists(Path.Combine(directory, "artisan")))
            return new(directory, name, "Laravel", 8000, [new("php artisan serve", "php", ["artisan", "serve", "--host=127.0.0.1", "--port={port}"])]);
        if (File.Exists(Path.Combine(directory, "index.php")))
            return new(directory, name, "PHP", 8000, [new("PHP development server", "php", ["-S", "127.0.0.1:{port}", "-t", directory])]);
        if (File.Exists(Path.Combine(directory, "index.html")))
            return new(directory, name, "Static website", 8080, [new("Static website · Python 3", "static", [directory, "{port}"])]);
        throw new InvalidOperationException("Choose a folder with package.json, a web .csproj, manage.py, artisan, index.php, or index.html. You can also connect an app already running on a local port.");
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9:_-]{0,99}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SafeScript();
}

internal static class ExecutableLocator
{
    public static string? Find(params string[] names)
    {
        foreach (var name in names)
            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var path = Path.Combine(directory.Trim('"'), name + (OperatingSystem.IsWindows() && !Path.HasExtension(name) ? ".exe" : ""));
                if (File.Exists(path)) return path;
            }
        return null;
    }
}

internal sealed class ProjectRunner : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private WindowsProcessJob? _windowsJob;
    public event Action<string>? OutputReceived;
    public event Action<int>? Exited;
    public bool IsRunning { get { try { return _process is { HasExited: false }; } catch (InvalidOperationException) { return false; } } }

    public static ProcessStartInfo BuildStartInfo(LocalProject project, RunOption option, int port)
    {
        if (!project.Options.Contains(option)) throw new InvalidOperationException("Choose a command from this project.");
        if (port is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "Use a port between 1024 and 65535.");
        var info = new ProcessStartInfo
        {
            WorkingDirectory = project.Directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (option.Runtime == "npm")
        {
            info.FileName = ExecutableLocator.Find("node") ?? throw new FileNotFoundException("Install Node.js and npm, then reopen Linkora Connect.");
            var nodeDirectory = Path.GetDirectoryName(info.FileName)!;
            var candidates = new List<string> { Path.Combine(nodeDirectory, "node_modules", "npm", "bin", "npm-cli.js"), Path.GetFullPath(Path.Combine(nodeDirectory, "..", "lib", "node_modules", "npm", "bin", "npm-cli.js")), "/usr/share/nodejs/npm/bin/npm-cli.js" };
            var npm = ExecutableLocator.Find(OperatingSystem.IsWindows() ? "npm.cmd" : "npm");
            if (npm is not null && !OperatingSystem.IsWindows())
                candidates.Insert(0, File.ResolveLinkTarget(npm, returnFinalTarget: true)?.FullName ?? npm);
            var cli = candidates.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("npm was not found with Node.js. Install npm, then try again.");
            info.ArgumentList.Add(cli);
        }
        else if (option.Runtime is "python" or "static")
        {
            var virtualEnvironment = Path.Combine(project.Directory, ".venv", OperatingSystem.IsWindows() ? "Scripts" : "bin", OperatingSystem.IsWindows() ? "python.exe" : "python");
            info.FileName = File.Exists(virtualEnvironment) ? virtualEnvironment :
                ExecutableLocator.Find(OperatingSystem.IsWindows() ? "python" : "python3", "python") ?? throw new FileNotFoundException("Install Python 3 to run this project, then reopen Linkora Connect.");
        }
        else
            info.FileName = ExecutableLocator.Find(option.Runtime) ?? throw new FileNotFoundException($"Install {option.Runtime} to run this project, then reopen Linkora Connect.");
        if (option.Runtime == "static")
        {
            info.ArgumentList.Add("-c"); info.ArgumentList.Add(StaticSiteServer.Python);
        }
        foreach (var argument in option.Arguments)
            info.ArgumentList.Add(argument.Replace("{port}", port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        info.Environment["PORT"] = port.ToString(CultureInfo.InvariantCulture);
        info.Environment["HOST"] = "127.0.0.1";
        info.Environment["BROWSER"] = "none";
        info.Environment["PYTHONUNBUFFERED"] = "1";
        // Provider/device credentials belong to Connect, never to a project process.
        foreach (var key in info.Environment.Keys.Where(key => key.StartsWith("LINKORA_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        return info;
    }

    public async Task StartAsync(LocalProject project, RunOption option, int port, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (IsRunning) throw new InvalidOperationException("Stop the current project before starting another one.");
            if (OperatingSystem.IsWindows()) { _windowsJob?.Dispose(); _windowsJob = null; }
            _process?.Dispose();
            var process = new Process { StartInfo = BuildStartInfo(project, option, port), EnableRaisingEvents = true };
            process.OutputDataReceived += (_, args) => { if (args.Data is { } line) OutputReceived?.Invoke(line); };
            process.ErrorDataReceived += (_, args) => { if (args.Data is { } line) OutputReceived?.Invoke(line); };
            WindowsProcessJob? processJob = null;
            process.Exited += (_, _) =>
            {
                if (OperatingSystem.IsWindows()) processJob?.Dispose();
                if (!ReferenceEquals(_process, process)) return;
                try { Exited?.Invoke(process.ExitCode); } catch (InvalidOperationException) { }
            };
            _process = process;
            try
            {
                if (!process.Start()) throw new InvalidOperationException("The project process could not start.");
                if (OperatingSystem.IsWindows()) _windowsJob = processJob = WindowsProcessJob.Attach(process);
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            catch
            {
                _process = null;
                if (OperatingSystem.IsWindows()) { _windowsJob?.Dispose(); _windowsJob = null; }
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                process.Dispose(); throw;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var process = _process;
            _process = null;
            if (OperatingSystem.IsWindows()) { _windowsJob?.Dispose(); _windowsJob = null; }
            if (process is null) return;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    // WaitForExitAsync additionally waits for inherited stdout handles;
                    // those handles can remain open after npm's parent exits on Windows.
                    if (!await Task.Run(() => process.WaitForExit(10000)))
                        throw new TimeoutException("The project did not stop within ten seconds.");
                }
            }
            catch (InvalidOperationException) { }
            finally { process.Dispose(); }
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync() { await StopAsync(); _gate.Dispose(); }
}
