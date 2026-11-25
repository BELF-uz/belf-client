using System.Text.Json;
using BelfProctor.Models;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;

namespace BelfProctor.Services.Modules.Proctoring;

/// <summary>
/// Employee-facing, read-only projection of the local monitoring policy.
/// Administrative configuration remains in the protected service window and server console.
/// </summary>
public sealed class ProctoringModuleService : IClientModuleService
{
    private static readonly string[] AllowedCommands =
        ["proctoring.status", "proctoring.notice"];

    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly ProctorSettings _settings;

    public ProctoringModuleService(
        BelfPlatformApi api,
        Func<EmployeeSession?> session,
        ProctorSettings settings)
    {
        _api = api;
        _session = session;
        _settings = settings;
    }

    public ClientModuleDescriptor Descriptor { get; } =
        new("proctoring", "Прокторинг", "shield-check", "/proctoring", true);

    public IReadOnlyCollection<string> Commands => AllowedCommands;

    public async Task<object?> ExecuteAsync(
        string command,
        JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        var session = _session() ?? throw new InvalidOperationException("Сначала войдите в BELF");
        return command switch
        {
            "proctoring.status" => BuildStatus(session),
            "proctoring.notice" => await _api.GetTeamMonitoringNoticeAsync(
                session.OrganizationSlug, cancellationToken),
            _ => throw new InvalidOperationException("Команда Proctoring не разрешена"),
        };
    }

    private object BuildStatus(EmployeeSession session) => new
    {
        DeviceId = _settings.ClientId,
        session.DeviceOwnership,
        ScreenshotCapture = new
        {
            Enabled = _settings.ScreenshotIntervalMs > 0,
            IntervalSeconds = Math.Max(0, _settings.ScreenshotIntervalMs / 1000),
            LocalRetentionMinutes = Math.Max(0, _settings.ScreenshotRetentionMinutes),
        },
        Activity = new
        {
            Processes = _settings.MonitorProcesses,
            Usb = _settings.MonitorUSB,
            Clipboard = _settings.MonitorClipboard,
            Network = _settings.MonitorNetwork,
            Browser = _settings.Features.BrowserActivity,
            WorkTracking = _settings.Features.WorkTracking,
        },
        LiveViewEnabled = _settings.Features.LiveView,
    };
}
