using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Linkora.Local.Services;
using Xunit;

namespace Linkora.Connect.Tests;

public sealed class ApiTests
{
    [Fact]
    public async Task BrowserDeviceContractUsesNewNameWithoutLeakingTheBearerTokenIntoPayloads()
    {
        using var handler = new CaptureHandler();
        using var api = new LinkoraApiClient(handler);
        api.SetAccessToken("unit-test-device-value");
        handler.Data = new { deviceCode = "fixture-device", userCode = "ABCD-EFGH", verificationUrl = "https://linkora.top/desktop/authorize", expiresIn = 600, pollInterval = 3 };
        var start = await api.StartDeviceAsync(TestContext.Current.CancellationToken);
        Assert.Equal("fixture-device", start.DeviceCode);
        Assert.Equal("/api/desktop/device/start", handler.Path);
        Assert.Equal("Bearer unit-test-device-value", handler.Authorization);
        Assert.Contains("Linkora Connect", handler.Body);
        Assert.DoesNotContain("unit-test-device-value", handler.Body);
        handler.Data = new { status = "APPROVED", accessToken = "fixture-approved-value" };
        var result = await api.PollDeviceAsync(start.DeviceCode, TestContext.Current.CancellationToken);
        Assert.Equal("APPROVED", result.Status);
        Assert.Contains("fixture-device", handler.Body);
    }
    [Fact]
    public async Task UsesExistingCreateAndReconnectContracts()
    {
        using var handler = new CaptureHandler(); using var api = new LinkoraApiClient(handler);
        handler.Data = new { token = "fixture-tunnel" };
        Assert.Equal("fixture-tunnel", (await api.CreateTunnelAsync("subdomain-id", "http://127.0.0.1:3000", TestContext.Current.CancellationToken)).Token);
        Assert.Equal("/api/tunnels", handler.Path);
        handler.Data = new { tunnelToken = "fixture-reconnect" };
        Assert.Equal("fixture-reconnect", (await api.ConnectTunnelAsync("tunnel-id", "http://127.0.0.1:3000", TestContext.Current.CancellationToken)).TunnelToken);
        Assert.Equal("/api/desktop/tunnels/tunnel-id/connect", handler.Path);
    }
    [Fact]
    public async Task PermissionErrorsKeepTheirHttpStatus()
    {
        using var handler = new CaptureHandler { Status = HttpStatusCode.Forbidden };
        using var api = new LinkoraApiClient(handler);
        var error = await Assert.ThrowsAsync<LinkoraApiException>(() => api.GetSessionAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
    }
    private sealed class CaptureHandler : HttpMessageHandler
    {
        public object Data { get; set; } = new { };
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Path { get; private set; } = "";
        public string Body { get; private set; } = "";
        public string Authorization { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Path = request.RequestUri!.AbsolutePath;
            Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Authorization = request.Headers.Authorization?.ToString() ?? "";
            return new HttpResponseMessage(Status) { Content = JsonContent.Create(new { success = Status == HttpStatusCode.OK, data = Data, error = "Fixture permission denied" }) };
        }
    }
}
