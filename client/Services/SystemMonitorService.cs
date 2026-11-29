using System.Diagnostics;
using System.Net.NetworkInformation;
using BelfProctor.Models;
using BelfProctor.Services.WorkTracking;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BelfProctor.Services;

/// <summary>
/// Polling monitor that is compatible with Native AOT on Windows, Linux and
/// macOS. It deliberately avoids WMI and reflection-driven management APIs.
/// </summary>
public sealed class SystemMonitorService : ISystemMonitorService
{
    private static readonly HashSet<int> IgnoredPorts = [53, 80, 123, 443, 1900, 5228, 5353];
    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "idle", "system", "registry", "svchost", "runtimebroker", "conhost",
        "csrss", "services", "lsass", "smss", "wininit", "fontdrvhost",
        "kernel_task", "launchd", "WindowServer", "systemd", "kthreadd",
    };

    private readonly ILogger<SystemMonitorService> _logger;
    private readonly ProctorSettings _settings;
    private readonly object _eventsLock = new();
    private readonly List<SystemEvent> _recentEvents = [];
    private CancellationTokenSource? _lifetime;
    private Task[] _tasks = [];

    public SystemMonitorService(
        ILogger<SystemMonitorService> logger,
        IOptions<ProctorSettings> settings)
    {
        _logger = logger;
        _settings = settings.Value;
    }

    public event EventHandler<SystemEvent>? SystemEventOccurred;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_lifetime is not null) return Task.CompletedTask;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var tasks = new List<Task>();
        if (_settings.MonitorProcesses) tasks.Add(Task.Run(() => MonitorProcessesAsync(_lifetime.Token)));
        if (_settings.MonitorUSB) tasks.Add(Task.Run(() => MonitorVolumesAsync(_lifetime.Token)));
        if (_settings.MonitorNetwork) tasks.Add(Task.Run(() => MonitorNetworkAsync(_lifetime.Token)));
        if (OperatingSystem.IsWindows()) tasks.Add(Task.Run(() => MonitorForegroundWindowAsync(_lifetime.Token)));
        _tasks = tasks.ToArray();
        _logger.LogInformation(
            "Native AOT system monitoring started on {OperatingSystem}",
            System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var lifetime = Interlocked.Exchange(ref _lifetime, null);
        if (lifetime is null) return;
        lifetime.Cancel();
        try { await Task.WhenAll(_tasks).WaitAsync(cancellationToken); }
        catch (OperationCanceledException) { }
        finally
        {
            lifetime.Dispose();
            _tasks = [];
        }
        _logger.LogInformation("System monitoring stopped");
    }

    public Task<List<SystemEvent>> GetRecentEventsAsync(TimeSpan timeSpan)
    {
        var cutoff = DateTime.UtcNow - timeSpan;
        lock (_eventsLock)
        {
            return Task.FromResult(_recentEvents
                .Where(item => item.Timestamp >= cutoff)
                .OrderByDescending(item => item.Timestamp)
                .ToList());
        }
    }

    private async Task MonitorProcessesAsync(CancellationToken cancellationToken)
    {
        var previous = SnapshotProcesses();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var current = SnapshotProcesses();
            foreach (var process in current)
            {
                if (!previous.ContainsKey(process.Key))
                    EmitProcess(SystemEventType.ProcessStarted, process.Key, process.Value);
            }
            foreach (var process in previous)
            {
                if (!current.ContainsKey(process.Key))
                    EmitProcess(SystemEventType.ProcessStopped, process.Key, process.Value);
            }
            previous = current;
        }
    }

    private async Task MonitorVolumesAsync(CancellationToken cancellationToken)
    {
        var previous = SnapshotExternalVolumes();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var current = SnapshotExternalVolumes();
            foreach (var volume in current.Except(previous, StringComparer.Ordinal))
                Emit(new SystemEvent
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = SystemEventType.USBConnected,
                    Description = $"External volume connected: {volume}",
                    DeviceId = volume,
                });
            foreach (var volume in previous.Except(current, StringComparer.Ordinal))
                Emit(new SystemEvent
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = SystemEventType.USBDisconnected,
                    Description = $"External volume disconnected: {volume}",
                    DeviceId = volume,
                });
            previous = current;
        }
    }

    private async Task MonitorNetworkAsync(CancellationToken cancellationToken)
    {
        var previous = SnapshotNetworkConnections();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var current = SnapshotNetworkConnections();
            foreach (var endpoint in current.Except(previous, StringComparer.Ordinal))
                Emit(new SystemEvent
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = SystemEventType.NetworkConnection,
                    Description = "Network connection established",
                    NetworkAddress = endpoint,
                });
            foreach (var endpoint in previous.Except(current, StringComparer.Ordinal))
                Emit(new SystemEvent
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = SystemEventType.NetworkDisconnection,
                    Description = "Network connection closed",
                    NetworkAddress = endpoint,
                });
            previous = current;
        }
    }

    private async Task MonitorForegroundWindowAsync(CancellationToken cancellationToken)
    {
        string? previousTitle = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var snapshot = ForegroundWindowSnapshot.Capture();
            if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.WindowTitle) ||
                snapshot.WindowTitle == previousTitle) continue;
            previousTitle = snapshot.WindowTitle;
            Emit(new SystemEvent
            {
                Timestamp = DateTime.UtcNow,
                EventType = SystemEventType.AppUsage,
                Description = $"User opened: {snapshot.WindowTitle}",
                ProcessName = snapshot.ProcessName,
                AdditionalData = new Dictionary<string, object>
                {
                    ["WindowTitle"] = snapshot.WindowTitle,
                    ["ProcessId"] = snapshot.ProcessId,
                },
            });
        }
    }

    private static Dictionary<int, string> SnapshotProcesses()
    {
        var result = new Dictionary<int, string>();
        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch { return result; }
        foreach (var process in processes)
        {
            try { result[process.Id] = process.ProcessName; }
            catch { }
            finally { process.Dispose(); }
        }
        return result;
    }

    private static HashSet<string> SnapshotExternalVolumes()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                var root = drive.RootDirectory.FullName;
                var external = drive.DriveType == DriveType.Removable ||
                    (OperatingSystem.IsMacOS() && root.StartsWith("/Volumes/", StringComparison.Ordinal)) ||
                    (OperatingSystem.IsLinux() &&
                        (root.StartsWith("/media/", StringComparison.Ordinal) ||
                         root.StartsWith("/run/media/", StringComparison.Ordinal)));
                if (external && drive.IsReady) result.Add(root);
            }
        }
        catch { }
        return result;
    }

    private static HashSet<string> SnapshotNetworkConnections()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var connection in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
            {
                if (connection.State != TcpState.Established ||
                    IPAddressIsLoopback(connection.RemoteEndPoint.Address) ||
                    IgnoredPorts.Contains(connection.RemoteEndPoint.Port)) continue;
                result.Add(connection.RemoteEndPoint.ToString());
            }
        }
        catch { }
        return result;
    }

    private static bool IPAddressIsLoopback(System.Net.IPAddress address) =>
        System.Net.IPAddress.IsLoopback(address);

    private void EmitProcess(SystemEventType eventType, int processId, string processName)
    {
        var normalized = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(processName)
            : processName;
        if (string.IsNullOrWhiteSpace(normalized) || IgnoredProcesses.Contains(normalized)) return;
        Emit(new SystemEvent
        {
            Timestamp = DateTime.UtcNow,
            EventType = eventType,
            Description = $"Process {(eventType == SystemEventType.ProcessStarted ? "started" : "stopped")}: {processName}",
            ProcessName = processName,
            AdditionalData = new Dictionary<string, object> { ["ProcessId"] = processId },
        });
    }

    private void Emit(SystemEvent systemEvent)
    {
        lock (_eventsLock)
        {
            _recentEvents.Add(systemEvent);
            if (_recentEvents.Count > 500) _recentEvents.RemoveRange(0, 100);
        }
        SystemEventOccurred?.Invoke(this, systemEvent);
    }
}
