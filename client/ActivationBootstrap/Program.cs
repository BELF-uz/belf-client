using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Belf.ActivationBootstrap;

static string Required(IReadOnlyDictionary<string, string> options, string name) =>
    options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
        ? value : throw new ArgumentException($"Missing required option --{name}.");

static string ReadSecret()
{
    if (Console.IsInputRedirected) return (Console.ReadLine() ?? "").Trim();
    var chars = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace && chars.Count > 0) chars.RemoveAt(chars.Count - 1);
        else if (!char.IsControl(key.KeyChar)) chars.Add(key.KeyChar);
    }
    Console.WriteLine();
    return new string(chars.ToArray());
}

var options = args.Chunk(2).Where(pair => pair.Length == 2 && pair[0].StartsWith("--"))
    .ToDictionary(pair => pair[0][2..], pair => pair[1], StringComparer.OrdinalIgnoreCase);
try
{
    if (options.TryGetValue("rollback-module", out var rollbackModule))
    {
        var rolledBack = await new ModulePackageInstaller().RollbackAsync(
            rollbackModule, Required(options, "install-root"));
        Console.WriteLine($"Модуль {rolledBack.ModuleId} возвращён на версию {rolledBack.Version}.");
        return 0;
    }
    if (options.TryGetValue("disable-module", out var disableModule))
    {
        await new ModulePackageInstaller().SetEnabledAsync(
            disableModule, Required(options, "install-root"), false);
        Console.WriteLine($"Модуль {disableModule} отключён без удаления данных.");
        return 0;
    }
    if (options.TryGetValue("enable-module", out var enableModule))
    {
        await new ModulePackageInstaller().SetEnabledAsync(
            enableModule, Required(options, "install-root"), true);
        Console.WriteLine($"Модуль {enableModule} включён.");
        return 0;
    }
    var activationUrl = new Uri(Required(options, "activation-url"));
    var clientId = Required(options, "client-id");
    var ownership = Required(options, "ownership").ToUpperInvariant();
    if (ownership is not ("CORPORATE" or "PERSONAL")) throw new ArgumentException("Ownership must be CORPORATE or PERSONAL.");
    var publicKeyPath = Required(options, "public-key");
    var staging = Required(options, "staging");
    var installRoot = Required(options, "install-root");
    var clientVersionRaw = Required(options, "client-version");
    if (!Version.TryParse(clientVersionRaw, out var clientVersion)) throw new ArgumentException("Client version is invalid.");
    Console.Write("Лицензионный ключ компании: ");
    var licenseKey = ReadSecret();
    if (licenseKey.Length < 8) throw new ArgumentException("License key is invalid.");

    using var rsa = RSA.Create();
    rsa.ImportFromPem(await File.ReadAllTextAsync(publicKeyPath));
    using var http = new HttpClient { BaseAddress = activationUrl, Timeout = TimeSpan.FromMinutes(10) };
    var request = new ActivationRequest(licenseKey, clientId, ownership,
        RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture.ToString(), "1.0.0");
    var result = await new ActivationClient(http, rsa, clientVersion).ActivateAndStageAsync(request, staging);
    var installed = await new ModulePackageInstaller().InstallAsync(result, installRoot);
    Console.WriteLine($"Активация выполнена. Модулей установлено: {installed.Count}.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Активация не выполнена: {error.Message}");
    return 1;
}
