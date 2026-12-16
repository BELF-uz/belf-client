using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

const string SaasWebUrl = "https://cloud.belf.uz";
const string SaasApiUrl = "https://cloud.belf.uz";
const string SaasSupabaseUrl = "https://uxvsybswaxxkqrwjqmnt.supabase.co";

try
{
    var options = ParseArguments(args);
    var configureOnly = options.ContainsKey("configure-only");
    var serviceOnly = options.ContainsKey("service-only");
    var payload = Path.GetFullPath(GetOption(options, "payload") ?? Path.Combine(AppContext.BaseDirectory, "payload"));
    var installRoot = Path.GetFullPath(GetOption(options, "install-root") ?? DefaultInstallRoot());
    Directory.CreateDirectory(installRoot);

    if (!configureOnly && !serviceOnly)
    {
        if (!Directory.Exists(payload)) throw new DirectoryNotFoundException($"Payload не найден: {payload}");
        CopyDirectory(payload, installRoot);
    }

    if (!serviceOnly)
    {
        var mode = ReadMode(options);
        var endpoints = ReadEndpoints(mode, options);
        Console.WriteLine($"Настройка BELF Client ({mode}) в {installRoot}");
        var configurationPath = Path.Combine(installRoot, "appsettings.json");
        var existingIdentity = ReadIdentity(configurationPath);
        WriteConfiguration(
            configurationPath,
            mode,
            endpoints,
            existingIdentity.ClientId,
            existingIdentity.EncryptionKey);
    }

    var executable = Path.Combine(installRoot, OperatingSystem.IsWindows() ? "BELF.Client.exe" : "BELF.Client");
    if (!File.Exists(executable)) throw new FileNotFoundException("BELF.Client отсутствует в payload.", executable);
    if (!OperatingSystem.IsWindows())
    {
        MakeExecutable(executable);
        MakeExecutable(Path.Combine(installRoot, "BELF.Desktop"));
        MakeExecutable(Path.Combine(installRoot, "BELF.ActivationBootstrap"));
        MakeExecutable(Path.Combine(installRoot, "BELF.Desktop.app", "Contents", "MacOS", "BELF.Desktop"));
    }

    if (!options.ContainsKey("no-service")) InstallService(executable, installRoot);
    Console.WriteLine(serviceOnly
        ? "Служба BELF Client зарегистрирована."
        : "BELF Client установлен и настроен.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Установка BELF Client не выполнена: {error.Message}");
    return 1;
}

static Dictionary<string, string?> ParseArguments(string[] args)
{
    var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    for (var index = 0; index < args.Length; index++)
    {
        var current = args[index];
        if (!current.StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Неизвестный аргумент: {current}");
        var name = current[2..];
        if (name is "no-service" or "unattended" or "configure-only" or "service-only")
        {
            result[name] = null;
            continue;
        }
        if (++index >= args.Length) throw new ArgumentException($"Для --{name} требуется значение.");
        result[name] = args[index];
    }
    return result;
}

static string ReadMode(IReadOnlyDictionary<string, string?> options)
{
    var configured = GetOption(options, "mode")?.Trim().ToLowerInvariant();
    if (configured is "saas" or "cloud") return "SaaS";
    if (configured is "self" or "selfhosted" or "self-hosted") return "SelfHosted";
    if (options.ContainsKey("unattended"))
        throw new ArgumentException("Для автоматической установки укажите --mode saas или --mode self.");

    Console.WriteLine("Выберите конфигурацию:");
    Console.WriteLine("  1 — BELF Cloud (SaaS)");
    Console.WriteLine("  2 — Собственный сервер (Self-hosted)");
    Console.Write("Ваш выбор [1/2]: ");
    return Console.ReadLine()?.Trim() == "2" ? "SelfHosted" : "SaaS";
}

static Endpoints ReadEndpoints(string mode, IReadOnlyDictionary<string, string?> options)
{
    if (mode == "SaaS") return new Endpoints(SaasWebUrl, SaasApiUrl, SaasSupabaseUrl);

    var server = GetOption(options, "server-url");
    if (string.IsNullOrWhiteSpace(server) && !options.ContainsKey("unattended"))
    {
        Console.Write("Адрес Self-hosted сервера (например https://belf.company.uz): ");
        server = Console.ReadLine();
    }
    var web = NormalizeHttpUrl(GetOption(options, "web-url") ?? server, "WebUI");
    var api = NormalizeHttpUrl(GetOption(options, "api-url") ?? server, "API");
    var supabase = GetOption(options, "supabase-url");
    if (!string.IsNullOrWhiteSpace(supabase)) supabase = NormalizeHttpUrl(supabase, "Supabase");
    return new Endpoints(web, api, supabase ?? string.Empty);
}

static string NormalizeHttpUrl(string? value, string name)
{
    if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        throw new ArgumentException($"Некорректный {name} URL: {value}");
    return uri.AbsoluteUri.TrimEnd('/');
}

static string? GetOption(IReadOnlyDictionary<string, string?> options, string name) =>
    options.TryGetValue(name, out var value) ? value : null;

static void MakeExecutable(string path)
{
    if (!File.Exists(path)) return;
    File.SetUnixFileMode(path,
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
}

static string DefaultInstallRoot()
{
    if (OperatingSystem.IsWindows())
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BELF Client");
    if (OperatingSystem.IsMacOS()) return "/Library/Application Support/BELF Client";
    return "/opt/belf-client";
}

static (string ClientId, string EncryptionKey) ReadIdentity(string path)
{
    try
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var settings = document.RootElement.GetProperty("ProctorSettings");
        var clientId = settings.TryGetProperty("ClientId", out var id) ? id.GetString() : null;
        var key = settings.TryGetProperty("EncryptionKey", out var encryption) ? encryption.GetString() : null;
        return (
            string.IsNullOrWhiteSpace(clientId) ? Guid.NewGuid().ToString("D") : clientId,
            string.IsNullOrWhiteSpace(key) ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : key);
    }
    catch
    {
        return (Guid.NewGuid().ToString("D"), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }
}

static void CopyDirectory(string source, string destination)
{
    foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(source, directory);
        Directory.CreateDirectory(Path.Combine(destination, relative));
    }
    foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(source, file);
        var target = Path.Combine(destination, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, true);
    }
}

static void WriteConfiguration(
    string path,
    string mode,
    Endpoints endpoints,
    string clientId,
    string encryptionKey)
{
    using var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None);
    using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
    {
        writer.WriteStartObject();
        writer.WriteStartObject("Logging");
        writer.WriteStartObject("LogLevel");
        writer.WriteString("Default", "Information");
        writer.WriteString("Microsoft.Hosting.Lifetime", "Information");
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartObject("ProctorSettings");
        writer.WriteString("DeploymentMode", mode);
        writer.WriteString("ConnectionMode", mode);
        writer.WriteString("WebUrl", endpoints.WebUrl);
        writer.WriteString("ApiUrl", endpoints.ApiUrl);
        writer.WriteString("SupabaseUrl", endpoints.SupabaseUrl);
        writer.WriteString("ServerUrl", endpoints.ApiUrl);
        writer.WriteString("ClientId", clientId);
        writer.WriteString("EncryptionKey", encryptionKey);
        writer.WriteNumber("ScreenshotIntervalMs", 300000);
        writer.WriteNumber("ScreenshotQuality", 75);
        writer.WriteString("ScreenshotPath", DataPath("Screenshots"));
        writer.WriteString("LogPath", DataPath("Logs"));
        writer.WriteString("ReportsPath", DataPath("Reports"));
        writer.WriteBoolean("MonitorUSB", true);
        writer.WriteBoolean("MonitorClipboard", false);
        writer.WriteBoolean("MonitorProcesses", true);
        writer.WriteBoolean("MonitorNetwork", true);
        writer.WriteNumber("HeartbeatIntervalMs", 60000);
        writer.WriteNumber("PolicyUpdateIntervalMs", 300000);
        writer.WriteNumber("DirectoryListingIntervalMs", 600000);
        writer.WriteStartObject("Features");
        writer.WriteBoolean("UpdateV2", OperatingSystem.IsWindows());
        writer.WriteBoolean("WorkTracking", true);
        writer.WriteBoolean("ProjectMapping", true);
        writer.WriteBoolean("LiveView", OperatingSystem.IsWindows());
        writer.WriteBoolean("RulesClassifier", true);
        writer.WriteBoolean("BrowserActivity", false);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
    stream.Flush(true);
    File.Move(path + ".tmp", path, true);
}

static string DataPath(string leaf)
{
    if (OperatingSystem.IsWindows()) return $"%LOCALAPPDATA%\\BelfProctor\\{leaf}";
    if (OperatingSystem.IsMacOS()) return $"/Library/Application Support/BELF Client/Data/{leaf}";
    return $"/var/lib/belf-client/{leaf}";
}

static void InstallService(string executable, string installRoot)
{
    if (OperatingSystem.IsWindows()) return; // NSIS owns the Windows service.
    if (OperatingSystem.IsLinux())
    {
        var unit = "[Unit]\nDescription=BELF Client Agent\nAfter=network-online.target\nWants=network-online.target\n\n" +
            "[Service]\nType=simple\n" +
            $"WorkingDirectory={installRoot}\nExecStart={executable} --auto-start\nRestart=always\nRestartSec=5\n" +
            "NoNewPrivileges=true\n\n[Install]\nWantedBy=multi-user.target\n";
        File.WriteAllText("/etc/systemd/system/belf-client.service", unit, new UTF8Encoding(false));
        Run("systemctl", false, "daemon-reload");
        Run("systemctl", false, "enable", "--now", "belf-client.service");
        return;
    }
    if (OperatingSystem.IsMacOS())
    {
        var plist = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
            "<plist version=\"1.0\"><dict>\n<key>Label</key><string>uz.belf.client</string>\n" +
            $"<key>ProgramArguments</key><array><string>{Xml(executable)}</string><string>--auto-start</string></array>\n" +
            $"<key>WorkingDirectory</key><string>{Xml(installRoot)}</string>\n" +
            "<key>RunAtLoad</key><true/><key>KeepAlive</key><true/>\n</dict></plist>\n";
        const string plistPath = "/Library/LaunchDaemons/uz.belf.client.plist";
        File.WriteAllText(plistPath, plist, new UTF8Encoding(false));
        Run("launchctl", true, "bootout", "system/uz.belf.client");
        Run("launchctl", false, "bootstrap", "system", plistPath);
    }
}

static string Xml(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

static void Run(string command, bool allowFailure, params string[] arguments)
{
    var start = new ProcessStartInfo(command) { UseShellExecute = false };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new InvalidOperationException($"Не удалось запустить {command}.");
    process.WaitForExit();
    if (!allowFailure && process.ExitCode != 0)
        throw new InvalidOperationException($"{command} завершился с кодом {process.ExitCode}.");
}

sealed record Endpoints(string WebUrl, string ApiUrl, string SupabaseUrl);
