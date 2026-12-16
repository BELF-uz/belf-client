using System.Text.Json;
using BelfProctor.Services.Platform;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class PhotinoBridgeProtocolTests
{
    private const string RequestId = "11111111-1111-4111-8111-111111111111";
    private const string Secret = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    [Fact]
    public void AcceptsOnlyExactTicketRequestWithMatchingBridgeSecret()
    {
        var message = $$"""
            {"type":"belf-client-access-ticket-request","requestId":"{{RequestId}}","bridgeSecret":"{{Secret}}"}
            """;

        Assert.True(PhotinoBridgeProtocol.TryReadTicketRequest(message, Secret, out var requestId));
        Assert.Equal(RequestId, requestId);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not-json")]
    [InlineData("{\"type\":\"unknown\",\"requestId\":\"11111111-1111-4111-8111-111111111111\",\"bridgeSecret\":\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"}")]
    [InlineData("{\"type\":\"belf-client-access-ticket-request\",\"requestId\":\"11111111-1111-4111-8111-111111111111\",\"bridgeSecret\":\"BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB\"}")]
    [InlineData("{\"type\":\"belf-client-access-ticket-request\",\"requestId\":\"not-a-uuid\",\"bridgeSecret\":\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"}")]
    public void RejectsMalformedUnknownOrUnauthenticatedMessages(string message)
    {
        Assert.False(PhotinoBridgeProtocol.TryReadTicketRequest(message, Secret, out _));
    }

    [Fact]
    public void CreatesCorrelatedTicketResponseWithoutBridgeSecret()
    {
        var response = PhotinoBridgeProtocol.CreateTicketResponse(
            RequestId,
            new ClientAccessTicket(
                "ticket-value",
                DateTimeOffset.Parse("2026-12-16T12:00:30Z")));
        using var json = JsonDocument.Parse(response);
        var root = json.RootElement;

        Assert.Equal("belf-client-access-ticket-response", root.GetProperty("type").GetString());
        Assert.Equal(RequestId, root.GetProperty("requestId").GetString());
        Assert.Equal("ticket-value", root.GetProperty("ticket").GetString());
        Assert.Equal("2026-12-16T12:00:30.0000000+00:00", root.GetProperty("expiresAt").GetString());
        Assert.DoesNotContain("bridgeSecret", response, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedBridgeSecretIsStrongUrlSafeAndUnpadded()
    {
        var secret = PhotinoBridgeProtocol.CreateBridgeSecret();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", secret);
    }
}
