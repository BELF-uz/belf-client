using System.Text.Json;
using BelfProctor.Models;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Modules.Proctoring;
using BelfProctor.Services.Platform;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class ProctoringModuleServiceTests
{
    [Fact]
    public async Task Status_MatchesWebViewBridgeContract()
    {
        using var api = new BelfPlatformApi("http://127.0.0.1:1");
        var settings = new ProctorSettings
        {
            ClientId = "device-42",
            ScreenshotIntervalMs = 120_000,
            ScreenshotRetentionMinutes = 45,
            MonitorProcesses = true,
            MonitorUSB = false,
            MonitorClipboard = true,
            MonitorNetwork = true,
            Features = new FeatureSettings
            {
                BrowserActivity = true,
                WorkTracking = true,
                LiveView = false,
            },
        };
        var service = new ProctoringModuleService(api, Session, settings);

        var result = await service.ExecuteAsync("proctoring.status", default);
        var json = JsonSerializer.SerializeToElement(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("device-42", json.GetProperty("deviceId").GetString());
        Assert.Equal("CORPORATE", json.GetProperty("deviceOwnership").GetString());
        Assert.True(json.GetProperty("screenshotCapture").GetProperty("enabled").GetBoolean());
        Assert.Equal(120, json.GetProperty("screenshotCapture").GetProperty("intervalSeconds").GetInt32());
        Assert.Equal(45, json.GetProperty("screenshotCapture").GetProperty("localRetentionMinutes").GetInt32());
        Assert.True(json.GetProperty("activity").GetProperty("processes").GetBoolean());
        Assert.False(json.GetProperty("activity").GetProperty("usb").GetBoolean());
        Assert.True(json.GetProperty("activity").GetProperty("clipboard").GetBoolean());
        Assert.True(json.GetProperty("activity").GetProperty("browser").GetBoolean());
        Assert.False(json.GetProperty("liveViewEnabled").GetBoolean());
    }

    [Fact]
    public async Task Bridge_RejectsMissingSessionAndUnknownCommands()
    {
        using var api = new BelfPlatformApi("http://127.0.0.1:1");
        var withoutSession = new ProctoringModuleService(api, () => null, new ProctorSettings());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            withoutSession.ExecuteAsync("proctoring.status", default));

        var withSession = new ProctoringModuleService(api, Session, new ProctorSettings());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            withSession.ExecuteAsync("proctoring.configure", default));
    }

    [Fact]
    public void Descriptor_AndCommands_AreStableForPackagedUi()
    {
        using var api = new BelfPlatformApi("http://127.0.0.1:1");
        var service = new ProctoringModuleService(api, Session, new ProctorSettings());

        Assert.Equal("proctoring", service.Descriptor.Id);
        Assert.Equal("/proctoring", service.Descriptor.Route);
        Assert.Equal(["proctoring.status", "proctoring.notice"], service.Commands);
    }

    private static EmployeeSession Session() => new(
        "token", "employee-1", "Employee", "employee@test.local", "MEMBER",
        "org-1", "Organization", "organization", "CORPORATE",
        new HashSet<string>(StringComparer.Ordinal) { "proctoring" },
        new LicenseLease(1, "license-1", "org-1", "organization",
            DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1),
            DateTimeOffset.UtcNow.AddDays(30), ["proctoring"]));
}
