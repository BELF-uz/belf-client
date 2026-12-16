using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BelfProctor.Services.Platform;

public static class PhotinoBridgeProtocol
{
    public const string TicketRequestType = "belf-client-access-ticket-request";
    public const string TicketResponseType = "belf-client-access-ticket-response";
    public const string TicketErrorType = "belf-client-access-ticket-error";

    public static string CreateBridgeSecret()
    {
        var value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return value.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryReadTicketRequest(
        string message,
        string expectedBridgeSecret,
        out string requestId)
    {
        requestId = string.Empty;
        if (!ValidBridgeSecret(expectedBridgeSecret) || string.IsNullOrEmpty(message) || message.Length > 4_096)
            return false;

        try
        {
            using var document = JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 3)
                return false;

            if (
                root.GetProperty("type").GetString() != TicketRequestType
                || root.GetProperty("requestId").GetString() is not { } parsedRequestId
                || !Guid.TryParseExact(parsedRequestId, "D", out _)
                || root.GetProperty("bridgeSecret").GetString() is not { } suppliedSecret
                || !FixedTimeEquals(suppliedSecret, expectedBridgeSecret))
            {
                return false;
            }

            requestId = parsedRequestId;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
    }

    public static string CreateTicketResponse(string requestId, ClientAccessTicket ticket)
    {
        ValidateRequestId(requestId);
        ArgumentNullException.ThrowIfNull(ticket);
        return WriteResponse(writer =>
        {
            writer.WriteString("type", TicketResponseType);
            writer.WriteString("requestId", requestId);
            writer.WriteString("ticket", ticket.Token);
            writer.WriteString(
                "expiresAt",
                ticket.ExpiresAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        });
    }

    public static string CreateTicketErrorResponse(string requestId)
    {
        ValidateRequestId(requestId);
        return WriteResponse(writer =>
        {
            writer.WriteString("type", TicketErrorType);
            writer.WriteString("requestId", requestId);
            writer.WriteString("code", "BELF_CLIENT_TICKET_FAILED");
        });
    }

    public static Uri BuildBootstrapUri(
        Uri frontendUri,
        ClientAccessTicket ticket,
        string bridgeSecret)
    {
        ArgumentNullException.ThrowIfNull(frontendUri);
        ArgumentNullException.ThrowIfNull(ticket);
        if (!ValidBridgeSecret(bridgeSecret))
            throw new InvalidOperationException("Некорректный bridge secret BELF.");

        var origin = ClientAccessProof.NormalizeOrigin(frontendUri.AbsoluteUri);
        var fragment = $"belf-client-ticket={Uri.EscapeDataString(ticket.Token)}" +
            $"&belf-client-bridge={Uri.EscapeDataString(bridgeSecret)}";
        return new UriBuilder(origin) { Fragment = fragment }.Uri;
    }

    private static string WriteResponse(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static bool FixedTimeEquals(string supplied, string expected)
    {
        var suppliedBytes = Encoding.ASCII.GetBytes(supplied);
        var expectedBytes = Encoding.ASCII.GetBytes(expected);
        return suppliedBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
    }

    private static bool ValidBridgeSecret(string value) =>
        value.Length == 43
        && value.All(character =>
            character is >= 'A' and <= 'Z'
            or >= 'a' and <= 'z'
            or >= '0' and <= '9'
            or '-' or '_');

    private static void ValidateRequestId(string requestId)
    {
        if (!Guid.TryParseExact(requestId, "D", out _))
            throw new InvalidOperationException("Некорректный request id BELF.");
    }
}
