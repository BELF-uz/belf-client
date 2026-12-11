using System.Net;
using System.Net.Sockets;
using BelfProctor.Models;

namespace BelfProctor.Services;

internal enum BelfConnectionKind
{
    SaaS,
    SelfHosted,
}

/// <summary>
/// Keeps deployment-specific endpoint selection in one place. The agent binary
/// and transport protocol stay identical; only discovery and retry cadence vary.
/// </summary>
internal static class ServerConnection
{
    internal const int SelfHostedPort = 3000;
    internal const int LegacyLocalPort = 8080;
    internal const string AutoMode = "Auto";
    internal const string SaaSMode = "SaaS";
    internal const string SelfHostedMode = "SelfHosted";

    internal static BelfConnectionKind ResolveKind(ProctorSettings settings)
    {
        var mode = (settings.ConnectionMode ?? string.Empty).Trim();
        if (mode.Equals(SaaSMode, StringComparison.OrdinalIgnoreCase))
            return BelfConnectionKind.SaaS;
        if (mode.Equals(SelfHostedMode, StringComparison.OrdinalIgnoreCase)
            || mode.Equals("Self", StringComparison.OrdinalIgnoreCase))
            return BelfConnectionKind.SelfHosted;

        if (!Uri.TryCreate(settings.ServerUrl, UriKind.Absolute, out var uri))
            return BelfConnectionKind.SelfHosted;
        if (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || IsPrivateHost(uri.Host))
            return BelfConnectionKind.SelfHosted;
        return BelfConnectionKind.SaaS;
    }

    internal static bool AllowsLanDiscovery(ProctorSettings settings) =>
        ResolveKind(settings) == BelfConnectionKind.SelfHosted;

    internal static int MinimumHeartbeatIntervalMs(ProctorSettings settings) =>
        ResolveKind(settings) == BelfConnectionKind.SaaS ? 300_000 : 60_000;

    internal static int MinimumPolicyIntervalMs(ProctorSettings settings) =>
        ResolveKind(settings) == BelfConnectionKind.SaaS ? 900_000 : 300_000;

    internal static int MinimumDirectoryIntervalMs(ProctorSettings settings) =>
        ResolveKind(settings) == BelfConnectionKind.SaaS ? 3_600_000 : 600_000;

    internal static int MaximumSocketRetrySeconds(ProctorSettings settings) =>
        ResolveKind(settings) == BelfConnectionKind.SaaS ? 900 : 60;

    internal static string NormalizeApiBase(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        raw = raw.Trim();
        if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            raw = "http://" + raw;
        }

        if (!raw.EndsWith('/')) raw += "/";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return raw;

        var builder = new UriBuilder(uri);
        var path = (builder.Path ?? "/").Trim();
        if (string.IsNullOrWhiteSpace(path) || path == "/")
            builder.Path = "/api/";
        else if (path.TrimEnd('/').Equals("/api", StringComparison.OrdinalIgnoreCase))
            builder.Path = "/api/";
        return builder.Uri.ToString().TrimEnd('/') + "/";
    }

    internal static IReadOnlyList<Uri> BuildWebSocketCandidates(
        ProctorSettings settings,
        string socketPath,
        string clientId)
    {
        var candidates = new List<Uri>();
        if (Uri.TryCreate(settings.ServerUrl, UriKind.Absolute, out var configured))
        {
            AddCandidate(candidates, BuildSocketUri(configured, socketPath, clientId));
            if (AllowsLanDiscovery(settings) && configured.IsDefaultPort)
            {
                var alternate = new UriBuilder(configured) { Port = 8080 }.Uri;
                AddCandidate(candidates, BuildSocketUri(alternate, socketPath, clientId));
            }
        }

        if (AllowsLanDiscovery(settings))
        {
            AddCandidate(candidates, BuildSocketUri(
                new Uri($"http://localhost:{SelfHostedPort}"), socketPath, clientId));
            AddCandidate(candidates, BuildSocketUri(
                new Uri($"http://127.0.0.1:{SelfHostedPort}"), socketPath, clientId));
            // Keep the old development port as a last-resort compatibility
            // candidate. BELF Self installations use the nginx port above.
            AddCandidate(candidates, BuildSocketUri(
                new Uri($"http://localhost:{LegacyLocalPort}"), socketPath, clientId));
            AddCandidate(candidates, BuildSocketUri(
                new Uri($"http://127.0.0.1:{LegacyLocalPort}"), socketPath, clientId));
        }
        return candidates;
    }

    internal static Uri BuildSocketUri(Uri server, string socketPath, string clientId)
    {
        var builder = new UriBuilder(server)
        {
            Scheme = server.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
            Port = server.IsDefaultPort ? -1 : server.Port,
            Path = "/" + socketPath.Trim('/'),
            Query = $"clientId={Uri.EscapeDataString(clientId ?? string.Empty)}",
        };
        return builder.Uri;
    }

    private static void AddCandidate(List<Uri> candidates, Uri candidate)
    {
        if (!candidates.Any(existing =>
            existing.AbsoluteUri.Equals(candidate.AbsoluteUri, StringComparison.OrdinalIgnoreCase)))
        {
            candidates.Add(candidate);
        }
    }

    private static bool IsPrivateHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || !host.Contains('.'))
            return true;
        if (!IPAddress.TryParse(host, out var address)) return false;
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.GetAddressBytes()[0] is 0xfc or 0xfd;

        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || bytes[0] == 127
            || (bytes[0] == 169 && bytes[1] == 254)
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168);
    }
}
