using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BelfProctor.Services.Platform;

public sealed record ClientAccessRequest(
    Uri Uri,
    string Method,
    IReadOnlyDictionary<string, string> Headers);

public static class ClientAccessProof
{
    public const string BootstrapPath = "/api/client-access/bootstrap";
    public const string RefreshPath = "/api/client-access/refresh";
    public const string TicketPath = "/api/client-access/ticket";
    public const string ClientIdHeader = "X-Belf-Client-Id";
    public const string TimestampHeader = "X-Belf-Client-Timestamp";
    public const string NonceHeader = "X-Belf-Client-Nonce";
    public const string SignatureHeader = "X-Belf-Client-Signature";

    private const string Prefix = "belf-web-bootstrap-v1";
    private static readonly Regex ClientIdPattern = new(
        "^[A-Za-z0-9._-]{1,80}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex NoncePattern = new(
        "^[0-9a-f]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static void ValidateConfiguration(
        string serverUrl,
        string clientId,
        string encryptionKey)
    {
        _ = NormalizeOrigin(serverUrl);
        ValidateClientId(clientId);
        ValidateEncryptionKey(encryptionKey);
    }

    public static string Canonical(
        string clientId,
        long timestampMilliseconds,
        string nonce,
        string serverUrl)
    {
        ValidateClientId(clientId);
        ValidateTimestamp(timestampMilliseconds);
        ValidateNonce(nonce);
        var origin = OriginText(NormalizeOrigin(serverUrl));
        return string.Join(
            '\n',
            Prefix,
            clientId,
            timestampMilliseconds.ToString(CultureInfo.InvariantCulture),
            nonce,
            origin);
    }

    public static string Sign(
        string clientId,
        long timestampMilliseconds,
        string nonce,
        string serverUrl,
        string encryptionKey)
    {
        ValidateEncryptionKey(encryptionKey);
        var keyBytes = Encoding.UTF8.GetBytes(encryptionKey);
        var canonicalBytes = Encoding.UTF8.GetBytes(
            Canonical(clientId, timestampMilliseconds, nonce, serverUrl));
        var signature = HMACSHA256.HashData(keyBytes, canonicalBytes);
        return Convert.ToHexString(signature).ToLowerInvariant();
    }

    public static ClientAccessRequest CreateRequest(
        string serverUrl,
        string path,
        string clientId,
        string encryptionKey)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        return CreateRequest(serverUrl, path, clientId, encryptionKey, timestamp, nonce);
    }

    public static ClientAccessRequest CreateRequest(
        string serverUrl,
        string path,
        string clientId,
        string encryptionKey,
        long timestampMilliseconds,
        string nonce)
    {
        if (path is not (BootstrapPath or RefreshPath or TicketPath))
            throw new InvalidOperationException("Недопустимый путь клиентского доступа BELF.");

        var origin = NormalizeOrigin(serverUrl);
        var signature = Sign(clientId, timestampMilliseconds, nonce, serverUrl, encryptionKey);
        var requestUri = new Uri(origin, path);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ClientIdHeader] = clientId,
            [TimestampHeader] = timestampMilliseconds.ToString(CultureInfo.InvariantCulture),
            [NonceHeader] = nonce,
            [SignatureHeader] = signature,
        };
        return new ClientAccessRequest(requestUri, "POST", headers);
    }

    public static Uri NormalizeOrigin(string serverUrl)
    {
        if (!Uri.TryCreate(serverUrl?.Trim(), UriKind.Absolute, out var configured) ||
            configured.Scheme is not ("http" or "https") ||
            string.IsNullOrWhiteSpace(configured.Host) ||
            !string.IsNullOrEmpty(configured.UserInfo))
        {
            throw new InvalidOperationException("Некорректный адрес сервера BELF.");
        }

        var builder = new UriBuilder(configured.Scheme, configured.Host)
        {
            Port = configured.IsDefaultPort ? -1 : configured.Port,
            Path = "/",
            Query = string.Empty,
            Fragment = string.Empty,
        };
        return builder.Uri;
    }

    private static string OriginText(Uri origin) => origin.GetLeftPart(UriPartial.Authority);

    private static void ValidateClientId(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId) || !ClientIdPattern.IsMatch(clientId))
            throw new InvalidOperationException("ClientId для входа в платформу не настроен.");
    }

    private static void ValidateTimestamp(long timestampMilliseconds)
    {
        if (timestampMilliseconds is < 1_000_000_000_000 or > 9_999_999_999_999)
            throw new InvalidOperationException("Некорректное время подписи BELF Client.");
    }

    private static void ValidateNonce(string nonce)
    {
        if (string.IsNullOrEmpty(nonce) || !NoncePattern.IsMatch(nonce))
            throw new InvalidOperationException("Некорректный nonce BELF Client.");
    }

    private static void ValidateEncryptionKey(string encryptionKey)
    {
        var byteCount = string.IsNullOrEmpty(encryptionKey)
            ? 0
            : Encoding.UTF8.GetByteCount(encryptionKey);
        if (byteCount is < 16 or > 256)
            throw new InvalidOperationException("Ключ устройства для входа в платформу не настроен.");
    }
}
