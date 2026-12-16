using BelfProctor.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BelfProctor.Services;

/// <summary>
/// Captures data that must come from the logged-in employee's Windows session.
/// It runs in the hidden --session-agent process and is independent from the UI.
/// </summary>
public sealed class InteractiveTrackingWorker : BackgroundService
{
    private readonly ILogger<InteractiveTrackingWorker> _logger;
    private readonly ProctorSettings _settings;
    private readonly IScreenshotService _screenshots;
    private readonly IActivityMonitorService _activity;
    private readonly IDataTransmissionService _transmission;
    private bool _activityStarted;

    public InteractiveTrackingWorker(
        ILogger<InteractiveTrackingWorker> logger,
        IOptions<ProctorSettings> settings,
        IScreenshotService screenshots,
        IActivityMonitorService activity,
        IDataTransmissionService transmission)
    {
        _logger = logger;
        _settings = settings.Value;
        _screenshots = screenshots;
        _activity = activity;
        _transmission = transmission;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await _activity.StartAsync(cancellationToken);
        _activityStarted = true;
        _activity.ActivityChanged += OnActivityChanged;
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var jitterMaxMs = Math.Max(0, _settings.MaxStartupJitterMs);
        var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, jitterMaxMs + 1));

        await Task.WhenAll(
            RunScreenshotLoopAsync(jitter, stoppingToken),
            RunActivityLoopAsync(jitter, stoppingToken));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _activity.ActivityChanged -= OnActivityChanged;
        await base.StopAsync(cancellationToken);
        if (_activityStarted)
        {
            await _activity.StopAsync(cancellationToken);
            _activityStarted = false;
        }
    }

    private async Task RunScreenshotLoopAsync(TimeSpan jitter, CancellationToken cancellationToken)
    {
        if (!await WaitForJitterAsync(jitter, cancellationToken)) return;

        await CaptureAndSendScreenshotAsync();
        var intervalMs = _settings.ScreenshotIntervalMs >= 300_000
            ? _settings.ScreenshotIntervalMs
            : 300_000;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                await CaptureAndSendScreenshotAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task RunActivityLoopAsync(TimeSpan jitter, CancellationToken cancellationToken)
    {
        if (!await WaitForJitterAsync(jitter, cancellationToken)) return;

        await SendActivityAsync();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                await SendActivityAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task CaptureAndSendScreenshotAsync()
    {
        try
        {
            await _screenshots.CaptureScreenshotAsync();
        }
        catch (Exception error)
        {
            _logger.LogError(error, "Interactive screenshot capture failed");
        }
    }

    private async Task SendActivityAsync()
    {
        try
        {
            await _transmission.SendActivityAsync(
                _activity.IsUserActive,
                (long)_activity.ActiveElapsed.TotalMilliseconds,
                (long)_activity.InactiveElapsed.TotalMilliseconds);
        }
        catch (Exception error)
        {
            _logger.LogDebug(error, "Interactive activity transmission failed");
        }
    }

    private void OnActivityChanged(object? sender, bool isActive) =>
        _ = SendActivityAsync();

    private static async Task<bool> WaitForJitterAsync(
        TimeSpan jitter,
        CancellationToken cancellationToken)
    {
        if (jitter <= TimeSpan.Zero) return true;
        try
        {
            await Task.Delay(jitter, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
