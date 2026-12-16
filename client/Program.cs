using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BelfProctor.Services;
using BelfProctor.Models;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using BelfProctor.Services.WorkTracking;
using BelfProctor.Services.Clipboard;

namespace BelfProctor;

public class Program
{
    public static async Task Main(string[] args)
    {
        // Immediate debug logging to verify process start
        try
        {
            var debugDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BelfProctor");
            if (!Directory.Exists(debugDir)) Directory.CreateDirectory(debugDir);
            File.AppendAllText(Path.Combine(debugDir, "startup_log.txt"), $"{DateTime.Now}: Process started. Args: {string.Join(" ", args)}\n");
        }
        catch { }

        // The installer shortcuts remain stable at the install root, so dispatch
        // interactive launches to the same version as the service.
        if ((args.Length == 0 || args.Contains("--desktop") || args.Contains("--session-agent") ||
             args.Contains("--clipboard-agent")) &&
            TryLaunchActiveVersion(args)) return;

        // Elevation handoff: when the unprivileged process needs to install the
        // service it relaunches itself with this arg under UAC. Do the install
        // and exit — the freshly-created service will start the worker.
        if (args.Contains("--install-service"))
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                using var currentProc = Process.GetCurrentProcess();
                var exePath = currentProc.MainModule?.FileName
                    ?? Path.Combine(AppContext.BaseDirectory, GetExecutableName());
                ServiceInstaller.EnsureInstalled(exePath);
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BelfProctor", "startup_log.txt"), $"{DateTime.Now}: --install-service failed: {ex.Message}\n"); } catch { }
            }
            return;
        }

        try
        {
            var isClipboardProcess = args.Contains("--clipboard-agent");
            var isSessionAgent = args.Contains("--session-agent");

            // Mutex to prevent multiple instances.
            // Global\ requires SeCreateGlobalPrivilege — services have it, but
            // a non-admin user-mode launch (HKCU\Run, double-click) does not and
            // gets UnauthorizedAccessException. Fall back to a session-local
            // mutex in that case so the agent still runs.
            Mutex? mutex = null;
            bool createdNew = true;
            try
            {
                var prefix = OperatingSystem.IsWindows() ? "Global\\" : string.Empty;
                var mutexName = isClipboardProcess
                    ? (OperatingSystem.IsWindows() ? "Local\\" : string.Empty) + "BELF Clipboard Metadata Agent"
                    : isSessionAgent
                        ? (OperatingSystem.IsWindows() ? "Local\\" : string.Empty) + "BELF Employee Session Agent"
                        : prefix + (args.Contains("--desktop") ? "BELF Desktop" : "BELF Client Agent");
                mutex = new Mutex(false, mutexName, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                var mutexName = isClipboardProcess
                    ? "Local\\BELF Clipboard Metadata Agent"
                    : isSessionAgent
                        ? "Local\\BELF Employee Session Agent"
                        : args.Contains("--desktop") ? "Local\\BELF Desktop" : "Local\\BELF Client Agent";
                try { mutex = new Mutex(false, mutexName, out createdNew); }
                catch { mutex = null; createdNew = true; }
            }
            catch (Exception)
            {
                mutex = null;
                createdNew = true;
            }
            using var _mutexGuard = mutex;

            if (!createdNew)
            {
                if (isClipboardProcess || isSessionAgent) return;
                if (args.Contains("--auto-start"))
                {
                    try { File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BelfProctor", "startup_log.txt"), $"{DateTime.Now}: Exiting - Instance already running.\n"); } catch { }
                    return;
                }

                if (args.Contains("--config-ui"))
                {
                    ShowMessage("Агент BELF уже запущен. Измените подключение через установщик.");
                    return;
                }
                ShowMessage("Агент BELF уже запущен.");
                return;
            }

            // Fix for running from Registry/Startup where CWD might be System32
            var baseDir = AppContext.BaseDirectory;
            Directory.SetCurrentDirectory(baseDir);
            
            try { File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BelfProctor", "startup_log.txt"), $"{DateTime.Now}: BaseDir set to {baseDir}\n"); } catch { }

            var builder = Host.CreateApplicationBuilder(args);
            
            // Ensure AppData directory exists
            var localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BelfProctor");
            if (!Directory.Exists(localAppData)) Directory.CreateDirectory(localAppData);
            
            var appDataConfig = Path.Combine(localAppData, "appsettings.json");
            var baseConfig = Path.Combine(baseDir, "appsettings.json");

            // Explicitly load config from BaseDirectory and AppData
            builder.Configuration.SetBasePath(baseDir);
            builder.Configuration.AddJsonFile(baseConfig, optional: true, reloadOnChange: true);
            builder.Configuration.AddJsonFile(appDataConfig, optional: true, reloadOnChange: true);

            if (OperatingSystem.IsWindows() && !isSessionAgent)
                builder.Services.AddWindowsService(options => options.ServiceName = ServiceInstaller.ServiceName);
            
            var section = builder.Configuration.GetSection("ProctorSettings");
            var clientIdStr = section["ClientId"] ?? string.Empty;
            var encryptionKeyStr = section["EncryptionKey"] ?? string.Empty;
            var apiUrlStr = FirstNotEmpty(section["ApiUrl"], section["ServerUrl"]);
            var webUrlStr = FirstNotEmpty(section["WebUrl"], apiUrlStr);
            var supabaseUrlStr = section["SupabaseUrl"] ?? string.Empty;
            var deploymentModeStr = section["DeploymentMode"] ?? "SelfHosted";
            
            bool isAutoStart = args.Contains("--auto-start");
            bool isDesktop = args.Contains("--desktop");
            bool isBackground = isAutoStart || isSessionAgent;
            bool needsConfig = string.IsNullOrWhiteSpace(apiUrlStr) ||
                               string.IsNullOrWhiteSpace(clientIdStr) ||
                               string.IsNullOrWhiteSpace(encryptionKeyStr) ||
                               args.Contains("--config-ui");

            // Log config status
            try { File.AppendAllText(Path.Combine(localAppData, "startup_log.txt"), $"{DateTime.Now}: AutoStart={isAutoStart}, SessionAgent={isSessionAgent}, NeedsConfig={needsConfig}, ClientId={clientIdStr}\n"); } catch { }

            // Sanitize numeric values that may be stored as "300000.0" strings
            var overrides = new Dictionary<string, string?>();
            void SanitizeInt(string name, int fallback)
            {
                var raw = section[name];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    overrides[$"ProctorSettings:{name}"] = fallback.ToString(CultureInfo.InvariantCulture);
                    return;
                }
                var s = raw.Trim();
                if (s.EndsWith(".0")) s = s.Substring(0, s.Length - 2);
                if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv))
                {
                    iv = fallback;
                }
                overrides[$"ProctorSettings:{name}"] = iv.ToString(CultureInfo.InvariantCulture);
            }
            SanitizeInt("ScreenshotIntervalMs", 300000);
            SanitizeInt("ScreenshotQuality", 75);
            SanitizeInt("HeartbeatIntervalMs", 60000);
            SanitizeInt("PolicyUpdateIntervalMs", 300000);
            SanitizeInt("DirectoryListingIntervalMs", 600000);
            SanitizeInt("MaxScreenshotAge", 7);
            SanitizeInt("ScreenshotRetentionMinutes", 60);
            SanitizeInt("InactivityThresholdMinutes", 3);
            if (overrides.Count > 0)
            {
                builder.Configuration.AddInMemoryCollection(overrides);
            }
            int GetOverride(string key, int fallback) =>
                overrides.TryGetValue(key, out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

            FeatureSettings ReadFeatures(IConfigurationSection parent)
            {
                var features = parent.GetSection("Features");
                bool GetFeature(string key, bool fallback)
                {
                    var raw = features[key];
                    return bool.TryParse(raw, out var parsed) ? parsed : fallback;
                }
                return new FeatureSettings
                {
                    UpdateV2 = GetFeature("UpdateV2", true),
                    WorkTracking = GetFeature("WorkTracking", true),
                    ProjectMapping = GetFeature("ProjectMapping", true),
                    LiveView = GetFeature("LiveView", true),
                    RulesClassifier = GetFeature("RulesClassifier", true),
                    BrowserActivity = GetFeature("BrowserActivity", false),
                };
            }

            if (isClipboardProcess)
            {
                // Clipboard updates belong to an interactive logon session, never Session 0.
                if (!OperatingSystem.IsWindows() || !createdNew || !Environment.UserInteractive ||
                    Process.GetCurrentProcess().SessionId == 0 ||
                    !bool.TryParse(section["MonitorClipboard"], out var enabled) || !enabled ||
                    string.IsNullOrWhiteSpace(clientIdStr) || string.IsNullOrWhiteSpace(apiUrlStr) ||
                    string.IsNullOrWhiteSpace(section["EncryptionKey"])) return;
                var clipboardSettings = new ProctorSettings
                {
                    ClientId = clientIdStr,
                    DeploymentMode = deploymentModeStr,
                    WebUrl = webUrlStr,
                    ApiUrl = apiUrlStr,
                    SupabaseUrl = supabaseUrlStr,
                    ServerUrl = apiUrlStr,
                    ConnectionMode = section["ConnectionMode"] ?? deploymentModeStr,
                    EncryptionKey = section["EncryptionKey"]!,
                    LogPath = Path.Combine(localAppData, "ClipboardAgent", "Logs"),
                    MonitorClipboard = true,
                };
                using var clipboardAgent = new ClipboardAgentContext(clipboardSettings);
                clipboardAgent.Run();
                return;
            }

            // If auto-start and config missing, we can't run.
            if (isBackground && needsConfig)
            {
                 // Log why we are exiting
                 File.AppendAllText(Path.Combine(localAppData, "startup_log.txt"), $"{DateTime.Now}: Auto-start failed. Missing config. BaseDir: {baseDir}\n");
                 return;
            }

            if (needsConfig)
            {
                if (Environment.UserInteractive)
                    ShowMessage("Подключение BELF не настроено. Запустите установщик и выберите SaaS или Self-hosted.");
                return;
            }

            if (isAutoStart && OperatingSystem.IsWindows())
                EnsureWindowsSessionAgentAutoStart();

            // Final check before running services
            builder.Configuration.AddJsonFile(appDataConfig, optional: true, reloadOnChange: true);

            if (isDesktop)
            {
                // The interactive shell never owns monitoring. A hidden
                // session agent captures user activity and the system service
                // owns heartbeat/system telemetry, so closing UI is harmless.
                var desktopSettings = new ProctorSettings
                {
                    DeploymentMode = deploymentModeStr,
                    WebUrl = webUrlStr,
                    ApiUrl = apiUrlStr,
                    SupabaseUrl = supabaseUrlStr,
                    ServerUrl = apiUrlStr,
                    ClientId = clientIdStr,
                    EncryptionKey = encryptionKeyStr,
                    MonitorClipboard = bool.TryParse(section["MonitorClipboard"], out var clipboardEnabled) && clipboardEnabled,
                };
                if (string.IsNullOrWhiteSpace(desktopSettings.WebUrl))
                {
                    ShowMessage("Сначала администратор должен настроить подключение BELF через установщик.");
                    return;
                }
                if (OperatingSystem.IsWindows() && Environment.UserInteractive &&
                    Process.GetCurrentProcess().SessionId != 0)
                {
                    StartCompanion("--session-agent", localAppData);
                    if (desktopSettings.MonitorClipboard)
                        StartCompanion("--clipboard-agent", localAppData);
                }
                UI.WebDesktopShell.Run(desktopSettings);
                return;
            }

            if (isSessionAgent &&
                (!OperatingSystem.IsWindows() || !Environment.UserInteractive ||
                 Process.GetCurrentProcess().SessionId == 0))
            {
                return;
            }

            // Build strongly-typed sanitized settings to avoid binder Int32 failures on "300000.0"
            var sanitizedSection = builder.Configuration.GetSection("ProctorSettings");
            var settings = new ProctorSettings
            {
                ClientId = sanitizedSection["ClientId"] ?? string.Empty,
                DeploymentMode = deploymentModeStr,
                WebUrl = webUrlStr,
                ApiUrl = apiUrlStr,
                SupabaseUrl = supabaseUrlStr,
                ServerUrl = apiUrlStr,
                ConnectionMode = sanitizedSection["ConnectionMode"] ?? deploymentModeStr,
                ScreenshotIntervalMs = GetOverride("ProctorSettings:ScreenshotIntervalMs", 300000),
                ScreenshotQuality = GetOverride("ProctorSettings:ScreenshotQuality", 75),
                HeartbeatIntervalMs = GetOverride("ProctorSettings:HeartbeatIntervalMs", 60000),
                PolicyUpdateIntervalMs = GetOverride("ProctorSettings:PolicyUpdateIntervalMs", 300000),
                DirectoryListingIntervalMs = GetOverride("ProctorSettings:DirectoryListingIntervalMs", 600000),
                MaxScreenshotAge = GetOverride("ProctorSettings:MaxScreenshotAge", 7),
                ScreenshotRetentionMinutes = GetOverride("ProctorSettings:ScreenshotRetentionMinutes", 60),
                InactivityThresholdMinutes = GetOverride("ProctorSettings:InactivityThresholdMinutes", 3),
                EncryptionKey = sanitizedSection["EncryptionKey"] ?? string.Empty,
                ScreenshotPath = ResolveDataPath(sanitizedSection["ScreenshotPath"], "Screenshots"),
                LogPath = ResolveDataPath(sanitizedSection["LogPath"], "Logs"),
                ReportsPath = ResolveDataPath(sanitizedSection["ReportsPath"], "Reports"),
                MonitorUSB = bool.TryParse(sanitizedSection["MonitorUSB"], out var usbVal2) ? usbVal2 : true,
                MonitorClipboard = bool.TryParse(sanitizedSection["MonitorClipboard"], out var clipboardVal2) && clipboardVal2,
                MonitorProcesses = bool.TryParse(sanitizedSection["MonitorProcesses"], out var procVal2) ? procVal2 : true,
                MonitorNetwork = bool.TryParse(sanitizedSection["MonitorNetwork"], out var netVal2) ? netVal2 : true,
                RunOnStartup = bool.TryParse(sanitizedSection["RunOnStartup"], out var runVal2) ? runVal2 : true,
                Features = ReadFeatures(sanitizedSection),
            };
            builder.Services.AddSingleton<IOptions<ProctorSettings>>(Options.Create(settings));

            builder.Services.AddSingleton<IScreenshotService, ScreenshotService>();
            builder.Services.AddSingleton<IActivityMonitorService, ActivityMonitorService>();
            builder.Services.AddSingleton<IDataTransmissionService, DataTransmissionService>();

            if (isSessionAgent)
            {
                builder.Services.AddHostedService<InteractiveTrackingWorker>();
                builder.Services.AddHostedService<WorkTrackingService>();
                builder.Services.AddHostedService<BrowserActivityService>();
            }
            else
            {
                builder.Services.AddSingleton<ISystemMonitorService, SystemMonitorService>();
                builder.Services.AddSingleton<IPolicyService, PolicyService>();
                builder.Services.AddSingleton<IReportingService, ReportingService>();
                builder.Services.AddSingleton<IStabilityService, StabilityService>();
                builder.Services.AddSingleton<StreamingService>();
                builder.Services.AddSingleton<CommandHandler>();

                builder.Services.AddHostedService<ProctorWorker>();
                if (!OperatingSystem.IsWindows())
                {
                    builder.Services.AddHostedService<WorkTrackingService>();
                    builder.Services.AddHostedService<BrowserActivityService>();
                }
                builder.Services.AddHostedService<CommandChannelWorker>();
                builder.Services.AddHostedService<ClientLogUploadWorker>();
                builder.Services.AddHostedService<PcSessionService>();
            }

            var fileLoggerProvider = new RollingFileLoggerProvider(Options.Create(settings));
            builder.Services.AddLogging(logging =>
            {
                logging.AddConsole();
                if (OperatingSystem.IsWindows() && !isSessionAgent) logging.AddEventLog();
                logging.AddProvider(fileLoggerProvider);
            });

            var host = builder.Build();
            await host.RunAsync();
        }
        catch (Exception ex)
        {
            try
            {
                var logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BelfProctor", "crash_log.txt");
                File.AppendAllText(logPath, $"{DateTime.Now}: Critical Crash: {ex}\n");
            }
            catch { }
        }
    }

    private static string FirstNotEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static void StartCompanion(string argument, string localAppData)
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return;
            var start = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(argument);
            Process.Start(start)?.Dispose();
        }
        catch (Exception error)
        {
            try
            {
                File.AppendAllText(Path.Combine(localAppData, "startup_log.txt"),
                    $"{DateTime.UtcNow:o}: {argument} start failed: {error.Message}\n");
            }
            catch { }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureWindowsSessionAgentAutoStart()
    {
        try
        {
            var currentDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var parent = Directory.GetParent(currentDir);
            var installRoot = parent?.Name.Equals("versions", StringComparison.OrdinalIgnoreCase) == true
                ? parent.Parent?.FullName ?? currentDir
                : currentDir;
            var launcher = Path.Combine(installRoot, GetExecutableName());
            if (!File.Exists(launcher)) launcher = Environment.ProcessPath ?? launcher;

            using var runKey = Registry.LocalMachine.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                writable: true);
            runKey?.SetValue(
                "BELF Employee Session Agent",
                BuildSessionAgentCommand(launcher),
                RegistryValueKind.String);
        }
        catch
        {
            // The installer also writes this value. A service-side repair is
            // best-effort; a restricted registry policy must not stop the
            // system service itself.
        }
    }

    internal static string BuildSessionAgentCommand(string launcher) =>
        $"\"{launcher}\" --session-agent";

    private static string ResolveDataPath(string? configuredPath, string leaf)
    {
        var expanded = Environment.ExpandEnvironmentVariables(configuredPath ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(expanded) && !expanded.Contains('%')) return expanded;
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BelfProctor",
            leaf);
    }

    private static string GetExecutableName() =>
        OperatingSystem.IsWindows() ? "BELF.Client.exe" : "BELF.Client";

    private static void ShowMessage(string message)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine(message);
            return;
        }
        try { MessageBox(IntPtr.Zero, message, "BELF", 0x00000040); }
        catch { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr window, string text, string caption, uint type);

    private static bool TryLaunchActiveVersion(string[] args)
    {
        try
        {
            var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            if (Directory.GetParent(root)?.Name.Equals("versions", StringComparison.OrdinalIgnoreCase) == true)
                return false;
            var pointer = Path.Combine(root, "active-version.txt");
            if (!File.Exists(pointer)) return false;
            var version = File.ReadAllText(pointer).Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+\.\d+\.\d+(\.\d+)?$"))
                return false;
            var target = Path.Combine(root, "versions", version, GetExecutableName());
            if (!File.Exists(target))
                return false;
            var start = new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)! };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            return Process.Start(start) is not null;
        }
        catch { return false; }
    }

}
