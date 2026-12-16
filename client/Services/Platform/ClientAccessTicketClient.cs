using System.Globalization;
using System.Text.Json;

namespace BelfProctor.Services.Platform;

public sealed record ClientAccessTicket(string Token, DateTimeOffset ExpiresAt);

public sealed class ClientAccessTicketException : Exception
{
    public ClientAccessTicketException(string message) : base(message)
    {
    }
}

public sealed class ClientAccessTicketClient
{
    private const int MaximumResponseLength = 16_384;
    private static readonly TimeSpan MaximumTicketLifetime = TimeSpan.FromSeconds(60);
    private readonly HttpClient _httpClient;
    private readonly DesktopLaunchContext _context;
    private readonly Func<DateTimeOffset> _now;

    public ClientAccessTicketClient(
        HttpClient httpClient,
        DesktopLaunchContext context,
        Func<DateTimeOffset>? now = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<ClientAccessTicket> IssueAsync(CancellationToken cancellationToken = default)
    {
        var now = _now().ToUniversalTime();
        var proof = ClientAccessProof.CreateRequest(
            _context.ServerUri.AbsoluteUri,
            ClientAccessProof.TicketPath,
            _context.ClientId,
            _context.EncryptionKey,
            now.ToUnixTimeMilliseconds(),
            Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))
                .ToLowerInvariant());

        using var request = new HttpRequestMessage(HttpMethod.Post, proof.Uri);
        request.Headers.Accept.ParseAdd("application/json");
        foreach (var header in proof.Headers)
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);

        try
        {
            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new ClientAccessTicketException("BELF отклонил подпись этого устройства.");

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (body.Length is 0 or > MaximumResponseLength)
                throw new ClientAccessTicketException("BELF вернул некорректный ticket.");

            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            var token = root.TryGetProperty("ticket", out var ticketElement)
                ? ticketElement.GetString()
                : null;
            var expiresAtText = root.TryGetProperty("expiresAt", out var expiryElement)
                ? expiryElement.GetString()
                : null;
            if (
                string.IsNullOrEmpty(token)
                || token.Length > 8_192
                || token.Any(char.IsWhiteSpace)
                || token.Any(char.IsControl)
                || !DateTimeOffset.TryParse(
                    expiresAtText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var expiresAt)
                || expiresAt <= now
                || expiresAt > now.Add(MaximumTicketLifetime))
            {
                throw new ClientAccessTicketException("BELF вернул некорректный ticket.");
            }

            return new ClientAccessTicket(token, expiresAt);
        }
        catch (ClientAccessTicketException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ClientAccessTicketException("BELF не ответил вовремя.");
        }
        catch (Exception)
        {
            throw new ClientAccessTicketException("Не удалось подтвердить BELF Client.");
        }
    }
}
