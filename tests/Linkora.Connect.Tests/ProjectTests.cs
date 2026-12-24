using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Linkora.Local;
using Linkora.Local.Services;
using Xunit;

namespace Linkora.Connect.Tests;

public sealed class ProjectTests
{
    [Fact]
    public void DetectsNodeScriptsInUsefulOrderWithoutRunningThem()
    {
        using var folder = new TestFolder();
        folder.Write("package.json", """{"scripts":{"build":"vite build","start":"node server.js","dev":"vite","bad;script":"echo bad"},"devDependencies":{"vite":"*"}}""");
        var project = ProjectInspector.Inspect(folder.Path);
        Assert.Equal("Node.js", project.Kind);
        Assert.Equal(5173, project.SuggestedPort);
        Assert.Equal(["npm run dev", "npm run start", "npm run build"], project.Options.Select(x => x.Label));
    }
    [Theory]
    [InlineData("index.html", "Static website", "static")]
    [InlineData("index.php", "PHP", "php")]
    [InlineData("artisan", "Laravel", "php")]
    [InlineData("manage.py", "Django", "python")]
    [InlineData("Web.csproj", "ASP.NET Core", "dotnet")]
    public void DetectsSupportedProjectTypes(string file, string kind, string runtime)
    {
        using var folder = new TestFolder();
        folder.Write(file, file.EndsWith(".csproj", StringComparison.Ordinal) ? "<Project Sdk=\"Microsoft.NET.Sdk.Web\"/>" : "test");
        var project = ProjectInspector.Inspect(folder.Path);
        Assert.Equal(kind, project.Kind);
        Assert.Equal(runtime, Assert.Single(project.Options).Runtime);
    }
    [Fact]
    public void EmptyFoldersAndMissingScriptsGiveActionableErrors()
    {
        using var folder = new TestFolder();
        Assert.Throws<InvalidOperationException>(() => ProjectInspector.Inspect(folder.Path));
        folder.Write("package.json", "{}");
        Assert.Contains("dev or start", Assert.Throws<InvalidOperationException>(() => ProjectInspector.Inspect(folder.Path)).Message);
    }
    [Fact]
    public void ArgumentsRemainSeparateEvenForFoldersWithSpaces()
    {
        using var folder = new TestFolder();
        folder.Write("index.html", "hello");
        var project = ProjectInspector.Inspect(folder.Path);
        var info = ProjectRunner.BuildStartInfo(project, project.Options[0], 8765);
        Assert.False(info.UseShellExecute);
        Assert.Contains(folder.Path, info.ArgumentList);
        Assert.Contains("127.0.0.1", StaticSiteServer.Python);
        Assert.Contains("8765", info.ArgumentList);
        Assert.Equal("8765", info.Environment["PORT"]);
    }
    [Fact]
    public void RejectsCommandsNotFromTheSelectedProjectAndInvalidPorts()
    {
        using var folder = new TestFolder(); folder.Write("index.html", "hello");
        var project = ProjectInspector.Inspect(folder.Path);
        Assert.Throws<InvalidOperationException>(() => ProjectRunner.BuildStartInfo(project, new RunOption("unrelated", "python", []), 8080));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProjectRunner.BuildStartInfo(project, project.Options[0], 22));
    }
    [Theory]
    [InlineData("http://127.0.0.1:3000", true)]
    [InlineData("https://localhost:8443/path", true)]
    [InlineData("http://[::1]:8080", true)]
    [InlineData("http://127.0.0.1:22", false)]
    [InlineData("http://192.168.1.1:3000", false)]
    [InlineData("http://localhost.evil.example:3000", false)]
    [InlineData("http://user:secret@localhost:3000", false)]
    [InlineData("file:///etc/passwd", false)]
    public void OnlyPublishesLoopbackHttpUrls(string url, bool expected) => Assert.Equal(expected, MainWindow.TryLocalUrl(url, out _));
    [Theory]
    [InlineData("https://linkora.top/desktop/authorize?code=ABC", true)]
    [InlineData("https://evil.example/", false)]
    [InlineData("http://linkora.top/", false)]
    [InlineData("https://linkora.top.evil.example/", false)]
    [InlineData("https://evil@linkora.top/", false)]
    public void BrowserApprovalStaysOnLinkora(string url, bool expected) => Assert.Equal(expected, MainWindow.IsTrustedApprovalUrl(url));
    [Fact]
    public void StartupEscapesDesktopEntryFieldCodes()
    {
        var quoted = StartupRegistration.EscapeExec("/home/me/50% projects/Linkora.Local");
        Assert.StartsWith("\"", quoted); Assert.Contains("50%% projects", quoted);
        Assert.Throws<InvalidOperationException>(() => StartupRegistration.EscapeExec("/tmp/bad\nExec=other"));
    }
    [Fact]
    public async Task StartsNodeProjectServesHttpAndStopsItsChildProcess()
    {
        using var folder = new TestFolder();
        var port = FreePort();
        folder.Write("package.json", """{"scripts":{"dev":"node parent.js"}}""");
        folder.Write("parent.js", "const {spawn}=require('node:child_process'); const p=spawn(process.execPath,['child.js'],{stdio:'inherit'}); setInterval(()=>{},1000);");
        folder.Write("child.js", "require('node:http').createServer((q,s)=>s.end('Linkora runner OK')).listen(Number(process.env.PORT),'127.0.0.1',()=>console.log('child ready'));");
        var project = ProjectInspector.Inspect(folder.Path);
        var messages = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var runner = new ProjectRunner();
        runner.OutputReceived += messages.Enqueue;
        await runner.StartAsync(project, project.Options[0], port, TestContext.Current.CancellationToken);
        try
        {
            await WaitUntil(async () => await ResponseContains(port, "Linkora runner OK"));
            Assert.True(runner.IsRunning);
            await Assert.ThrowsAsync<InvalidOperationException>(() => runner.StartAsync(project, project.Options[0], port, TestContext.Current.CancellationToken));
        }
        finally { await runner.StopAsync(); }
        await WaitUntil(async () => !await ResponseContains(port, "Linkora runner OK"));
        Assert.False(runner.IsRunning);
        Assert.Contains(messages, text => text.Contains("child ready", StringComparison.Ordinal));
    }
    [Fact]
    public async Task StaticServerServesAssetsButHidesSecretsAndDirectoryListings()
    {
        using var folder = new TestFolder();
        folder.Write("index.html", "Hello safe static site"); folder.Write(".env", "PRIVATE_VALUE");
        folder.Write("secret.key", "PRIVATE_VALUE");
        Directory.CreateDirectory(System.IO.Path.Combine(folder.Path, "empty"));
        var project = ProjectInspector.Inspect(folder.Path); var port = FreePort();
        await using var runner = new ProjectRunner();
        await runner.StartAsync(project, project.Options[0], port, TestContext.Current.CancellationToken);
        await WaitUntil(async () => await ResponseContains(port, "Hello safe static site"));
        using var http = new HttpClient();
        foreach (var path in new[] { "/.env", "/secret.key", "/empty/", "/%2eenv" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{port}{path}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task DiscoversLocalApiWithoutCallingItTheConnectProcess()
    {
        using var folder = new TestFolder(); var port = FreePort();
        folder.Write("package.json", """{"scripts":{"dev":"node server.js"}}""");
        folder.Write("server.js", "require('node:http').createServer((q,s)=>{s.setHeader('Content-Type','application/json');s.end('{\"ok\":true}');}).listen(Number(process.env.PORT),'127.0.0.1');");
        var project = ProjectInspector.Inspect(folder.Path);
        await using var runner = new ProjectRunner();
        await runner.StartAsync(project, project.Options[0], port, TestContext.Current.CancellationToken);
        await WaitUntil(async () => await ResponseContains(port, "ok"));
        using var discovery = new PortDiscoveryService();
        var services = await discovery.DiscoverAsync(TestContext.Current.CancellationToken);
        var api = Assert.Single(services, service => service.Port == port);
        Assert.DoesNotContain("Linkora.Local", api.Name);
        Assert.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), api.Name);
    }

    internal static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port;
    }
    internal static async Task<bool> ResponseContains(int port, string value)
    {
        try { using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(500) }; return (await http.GetStringAsync($"http://127.0.0.1:{port}")).Contains(value, StringComparison.Ordinal); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }
    internal static async Task WaitUntil(Func<Task<bool>> check)
    {
        for (var i = 0; i < 100; i++) { if (await check()) return; await Task.Delay(100); }
        Assert.Fail("Timed out waiting for the test project.");
    }
}

internal sealed class TestFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Linkora Connect tests", Guid.NewGuid().ToString("N"));
    public TestFolder() => Directory.CreateDirectory(Path);
    public void Write(string file, string value) => File.WriteAllText(System.IO.Path.Combine(Path, file), value);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}
