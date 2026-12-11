// Класс: ProctorWorker
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BelfProctor.Models;
using BelfProctor.Services;
using Timer = System.Threading.Timer;
using System.IO;

namespace BelfProctor;

public class ProctorWorker : BackgroundService
{
    private readonly ILogger<ProctorWorker> _logger;
    private readonly ProctorSettings _settings;
    private readonly IScreenshotService _screenshotService;
    private readonly ISystemMonitorService _systemMonitorService;
    private readonly IDataTransmissionService _dataTransmissionService;
    private readonly IPolicyService _policyService;
    private readonly SystemEventPolicyPipeline _eventPipeline;
    private readonly IReportingService _reportingService;
    private readonly IStabilityService _stabilityService;
    private readonly IActivityMonitorService _activityMonitorService;
    private readonly bool _canCaptureInteractiveSession;
    private bool _activityMonitorStarted;
    private Timer? _dirListingTimer;
    private Timer? _heartbeatTimer;
    private Timer? _activityReportTimer;
    private int _consecutiveHeartbeatFailures;

    public ProctorWorker(
        ILogger<ProctorWorker> logger,
        IOptions<ProctorSettings> settings,
        IScreenshotService screenshotService,
        ISystemMonitorService systemMonitorService,
        IDataTransmissionService dataTransmissionService,
        IPolicyService policyService,
        IReportingService reportingService,
        IStabilityService stabilityService,
        IActivityMonitorService activityMonitorService)
    {
        _logger = logger;
        _settings = settings.Value;
        _screenshotService = screenshotService;
        _systemMonitorService = systemMonitorService;
        _dataTransmissionService = dataTransmissionService;
        _policyService = policyService;
        _eventPipeline = new SystemEventPolicyPipeline(policyService, dataTransmissionService);
        _reportingService = reportingService;
        _stabilityService = stabilityService;
        _activityMonitorService = activityMonitorService;
        _canCaptureInteractiveSession = !OperatingSystem.IsWindows() ||
            (Environment.UserInteractive && System.Diagnostics.Process.GetCurrentProcess().SessionId != 0);
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("BelfProctor service starting...");
        
        try
        {
            // Инициализация директорий
            await InitializeDirectories();
            
            // Запуск мониторинга стабильности
            await _stabilityService.StartAsync(cancellationToken);
            
            // Запуск системного мониторинга
            _systemMonitorService.SystemEventOccurred += OnSystemEventOccurred;
            await _systemMonitorService.StartAsync(cancellationToken);
            if (_canCaptureInteractiveSession)
            {
                await _activityMonitorService.StartAsync(cancellationToken);
                _activityMonitorStarted = true;
                _activityMonitorService.ActivityChanged += OnActivityChanged;
            }
            else
            {
                _logger.LogInformation(
                    "Interactive capture is delegated to the employee session agent");
            }

            var directoryInterval = Math.Max(
                ServerConnection.MinimumDirectoryIntervalMs(_settings),
                _settings.DirectoryListingIntervalMs);
            // Directory reports are large and not needed during boot. Waiting one
            // complete interval avoids a fleet-wide startup upload burst.
            _dirListingTimer = new Timer(async _ => await GenerateDirectoryListing(), null,
                TimeSpan.FromMilliseconds(directoryInterval),
                TimeSpan.FromMilliseconds(directoryInterval));
            
            // Загрузка политик безопасности
            await _policyService.LoadPoliciesAsync();
            
            _logger.LogInformation("BelfProctor service started successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start BelfProctor service");
            throw;
        }

        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Stagger startup so a fleet of PCs powering on together (e.g. at 08:00)
        // does not hit the server in one synchronized burst. Spread the first
        // tick of each periodic task across a random window. Configurable via
        // MaxStartupJitterMs (set to 0 to fire immediately — used by tests).
        var jitterMaxMs = Math.Max(0, _settings.MaxStartupJitterMs);
        var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, jitterMaxMs + 1));

        var screenshotLoop = _canCaptureInteractiveSession
            ? RunScreenshotLoop(stoppingToken, jitter)
            : Task.CompletedTask;

        // Heartbeat with adaptive interval
        _heartbeatTimer = new Timer(async _ => await SendHeartbeat(), null, jitter, Timeout.InfiniteTimeSpan);

        // State changes are sent immediately; this is only a freshness snapshot.
        // Five minutes keeps the 15-minute UI freshness window without spending
        // one Worker request per minute per device.
        if (_canCaptureInteractiveSession)
        {
            _activityReportTimer = new Timer(async _ => await SendActivitySnapshot(), null,
                jitter, TimeSpan.FromMinutes(5));
        }

        var policyInterval = Math.Max(
            ServerConnection.MinimumPolicyIntervalMs(_settings),
            _settings.PolicyUpdateIntervalMs);
        var policyUpdateTimer = new Timer(async _ => await UpdatePolicies(), null,
            jitter, TimeSpan.FromMilliseconds(policyInterval));

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(1000, stoppingToken);
            }
        }
        finally
        {
            try { await screenshotLoop; } catch { }
            policyUpdateTimer?.Dispose();
        }
    }

    private async Task RunScreenshotLoop(CancellationToken ct, TimeSpan startupJitter)
    {
        // Enforce a floor of 5 minutes. Values < 300 000 ms (e.g. a stale 10 000 saved
        // to AppData by a previous setIntervals command) would otherwise cause a burst
        // of screenshots every few seconds right after startup.
        var interval = _settings.ScreenshotIntervalMs >= 300000 ? _settings.ScreenshotIntervalMs : 300000;
        var timer = new System.Threading.PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        // Stagger the first (heaviest) capture across the startup window too.
        if (startupJitter > TimeSpan.Zero)
        {
            try { await Task.Delay(startupJitter, ct); }
            catch (OperationCanceledException) { return; }
        }
        // Немедленный снимок при старте
        await TakeScreenshot();
        while (await timer.WaitForNextTickAsync(ct))
        {
            await TakeScreenshot();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("BelfProctor service stopping...");
        
        _heartbeatTimer?.Dispose();
        _heartbeatTimer = null;
        _activityReportTimer?.Dispose();
        _activityReportTimer = null;
        _dirListingTimer?.Dispose();
        _dirListingTimer = null;
        _systemMonitorService.SystemEventOccurred -= OnSystemEventOccurred;
        await _systemMonitorService.StopAsync(cancellationToken);
        await _stabilityService.StopAsync(cancellationToken);
        if (_activityMonitorStarted)
        {
            _activityMonitorService.ActivityChanged -= OnActivityChanged;
            await _activityMonitorService.StopAsync(cancellationToken);
            _activityMonitorStarted = false;
        }
        
        _logger.LogInformation("BelfProctor service stopped");
        await base.StopAsync(cancellationToken);
    }

    private async Task InitializeDirectories()
    {
        await Task.Run(() =>
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            var screenshotPath = _settings.ScreenshotPath;
            var logPath = _settings.LogPath;
            var reportsPath = _settings.ReportsPath;

            if (string.IsNullOrWhiteSpace(screenshotPath))
            {
                screenshotPath = Path.Combine(localAppData, "BelfProctor", "Screenshots");
                _settings.ScreenshotPath = screenshotPath;
            }

            if (string.IsNullOrWhiteSpace(logPath))
            {
                logPath = Path.Combine(localAppData, "BelfProctor", "Logs");
                _settings.LogPath = logPath;
            }

            if (string.IsNullOrWhiteSpace(reportsPath))
            {
                reportsPath = Path.Combine(localAppData, "BelfProctor", "Reports");
                _settings.ReportsPath = reportsPath;
            }

            var directories = new[]
            {
                Environment.ExpandEnvironmentVariables(screenshotPath),
                Environment.ExpandEnvironmentVariables(logPath),
                Environment.ExpandEnvironmentVariables(reportsPath)
            };

            foreach (var directory in directories)
            {
                if (string.IsNullOrWhiteSpace(directory))
                {
                    _logger.LogError("Directory path is empty. Please configure paths in appsettings.json");
                    continue;
                }

                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                    _logger.LogInformation("Created directory: {Directory}", directory);
                }
            }
        });
    }

    private async Task TakeScreenshot()
    {
        try
        {
            await _screenshotService.CaptureScreenshotAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to take screenshot");
        }
    }

    private async Task SendHeartbeat()
    {
        try
        {
            var success = await _dataTransmissionService.SendHeartbeatAsync();
            _consecutiveHeartbeatFailures = success
                ? 0
                : Math.Min(_consecutiveHeartbeatFailures + 1, 5);
            var configuredInterval = Math.Max(
                ServerConnection.MinimumHeartbeatIntervalMs(_settings),
                _settings.HeartbeatIntervalMs);
            var interval = CalculateHeartbeatDelayMs(
                success,
                configuredInterval,
                _consecutiveHeartbeatFailures,
                Random.Shared.NextDouble() * 0.1);

            _heartbeatTimer?.Change(interval, Timeout.Infinite);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send heartbeat");
            _consecutiveHeartbeatFailures = Math.Min(_consecutiveHeartbeatFailures + 1, 5);
            var configuredInterval = Math.Max(
                ServerConnection.MinimumHeartbeatIntervalMs(_settings),
                _settings.HeartbeatIntervalMs);
            var interval = CalculateHeartbeatDelayMs(
                false,
                configuredInterval,
                _consecutiveHeartbeatFailures,
                Random.Shared.NextDouble() * 0.1);
            _heartbeatTimer?.Change(interval, Timeout.Infinite);
        }
    }

    internal static int CalculateHeartbeatDelayMs(
        bool success,
        int configuredIntervalMs,
        int consecutiveFailures,
        double positiveJitterFraction = 0)
    {
        var baseIntervalMs = Math.Max(60_000, configuredIntervalMs);
        if (success) return baseIntervalMs;

        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 4);
        var backoffMs = Math.Min(15 * 60_000, baseIntervalMs * (1 << exponent));
        var jitter = Math.Clamp(positiveJitterFraction, 0, 0.1);
        return Math.Min(15 * 60_000, (int)Math.Round(backoffMs * (1 + jitter)));
    }

    private async Task UpdatePolicies()
    {
        try
        {
            if (!_canCaptureInteractiveSession || _activityMonitorService.IsUserActive)
            {
                await _policyService.UpdatePoliciesFromServerAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update policies");
        }
    }

    private async Task GenerateDirectoryListing()
    {
        try
        {
            if (!_canCaptureInteractiveSession || _activityMonitorService.IsUserActive)
            {
                await _reportingService.GenerateDirectoryListingReportAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate directory listing");
        }
    }

    private void OnActivityChanged(object? sender, bool isActive)
    {
        _ = Task.Run(async () => await SendActivitySnapshot());
    }

    private async Task SendActivitySnapshot()
    {
        var isActive = _activityMonitorService.IsUserActive;
        var ms = (long)_activityMonitorService.ActiveElapsed.TotalMilliseconds;
        var ims = (long)_activityMonitorService.InactiveElapsed.TotalMilliseconds;
        try
        {
            await _dataTransmissionService.SendActivityAsync(isActive, ms, ims);
        }
        catch (Exception ex)
        {
            // Transient — the next snapshot retries. Log (not silent) at debug
            // so it's diagnosable without spamming on every network blip.
            _logger.LogDebug(ex, "Failed to send activity snapshot");
        }
    }

    private void OnSystemEventOccurred(object? sender, SystemEvent e)
    {
        // Event handler is void; launch the send as a self-contained Task that
        // logs its own failures, so a transmission error can't become an
        // unobserved exception or silently drop the event [C-C5].
        _ = SendSystemEventSafeAsync(e);
    }

    private async Task SendSystemEventSafeAsync(SystemEvent e)
    {
        try
        {
            await _eventPipeline.ProcessAsync(e);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send system event {EventType}", e.EventType);
        }
    }
}
