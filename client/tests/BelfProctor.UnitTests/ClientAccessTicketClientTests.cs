using System.Net;
using System.Text;
using BelfProctor.Services.Platform;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class ClientAccessTicketClientTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-12-16T12:00:00Z");

    [Fact]
    public async Task IssueAsyncSignsExactTicketEndpointWithoutLeakingKey()
    {
        const string key = "0123456789abcdef0123456789abcdef";
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"ticket\":\"ticket-value\",\"expiresAt\":\"2026-12-16T12:00:30Z\"}",
                Encoding.UTF8,
                "application/json"),
        });
        using var http = new HttpClient(handler);
        var context = new DesktopLaunchContext(
            new Uri("https://cloud.belf.uz/"),
            new Uri("https://cloud.belf.uz/api"),
            "client-test",
            key);
        var client = new ClientAccessTicketClient(http, context, () => Now);

        var result = await client.IssueAsync();

        Assert.Equal("ticket-value", result.Token);
        Assert.Equal(Now.AddSeconds(30), result.ExpiresAt);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("https://cloud.belf.uz/api/client-access/ticket", handler.Uri?.AbsoluteUri);
        Assert.Equal("client-test", handler.Headers[ClientAccessProof.ClientIdHeader]);
        Assert.Matches("^[0-9a-f]{32}$", handler.Headers[ClientAccessProof.NonceHeader]);
        Assert.Matches("^[0-9a-f]{64}$", handler.Headers[ClientAccessProof.SignatureHeader]);
        Assert.DoesNotContain(key, handler.Uri?.AbsoluteUri ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(key, handler.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"ticket\":\"ticket-value\",\"expiresAt\":\"2026-12-16T11:59:59Z\"}")]
    [InlineData(HttpStatusCode.OK, "{\"ticket\":\"ticket-value\",\"expiresAt\":\"2026-12-16T12:02:00Z\"}")]
    public async Task IssueAsyncRejectsInvalidOrUntrustedResponses(HttpStatusCode status, string body)
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
        using var http = new HttpClient(handler);
        var context = new DesktopLaunchContext(
            new Uri("https://cloud.belf.uz/"),
            new Uri("https://cloud.belf.uz/"),
            "client-test",
            "0123456789abcdef0123456789abcdef");
        var client = new ClientAccessTicketClient(http, context, () => Now);

        await Assert.ThrowsAsync<ClientAccessTicketException>(() => client.IssueAsync());
    }

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public Uri? Uri { get; private set; }
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri;
            foreach (var header in request.Headers)
                Headers[header.Key] = string.Join(",", header.Value);
            Body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return response(request);
        }
    }
}
