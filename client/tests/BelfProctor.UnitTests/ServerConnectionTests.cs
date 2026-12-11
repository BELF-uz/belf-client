using BelfProctor.Models;
using BelfProctor.Services;
using Xunit;

namespace BelfProctor.UnitTests;

public class ServerConnectionTests
{
    [Theory]
    [InlineData("https://cloud.belf.uz/api", "SaaS")]
    [InlineData("http://192.168.1.20:3000/api", "SelfHosted")]
    [InlineData("http://localhost:3000/api", "SelfHosted")]
    public void AutoModeInfersDeploymentFromEndpoint(string serverUrl, string expected)
    {
        var settings = new ProctorSettings
        {
            ServerUrl = serverUrl,
            ConnectionMode = ServerConnection.AutoMode,
        };

        Assert.Equal(expected, ServerConnection.ResolveKind(settings).ToString());
    }

    [Fact]
    public void ExplicitModeOverridesEndpointInference()
    {
        var settings = new ProctorSettings
        {
            ServerUrl = "https://self.example.test/api",
            ConnectionMode = ServerConnection.SelfHostedMode,
        };

        Assert.Equal(BelfConnectionKind.SelfHosted, ServerConnection.ResolveKind(settings));
        Assert.True(ServerConnection.AllowsLanDiscovery(settings));
    }

    [Fact]
    public void SaaSUsesQuotaSafeCadenceAndOnlyConfiguredSocket()
    {
        var settings = new ProctorSettings
        {
            ServerUrl = "https://cloud.belf.uz/api",
            ConnectionMode = ServerConnection.SaaSMode,
            ClientId = "client-1",
        };

        Assert.Equal(300_000, ServerConnection.MinimumHeartbeatIntervalMs(settings));
        Assert.Equal(900_000, ServerConnection.MinimumPolicyIntervalMs(settings));
        Assert.Equal(3_600_000, ServerConnection.MinimumDirectoryIntervalMs(settings));
        var candidates = ServerConnection.BuildWebSocketCandidates(settings, "/ws", settings.ClientId);
        Assert.Single(candidates);
        Assert.Equal("wss://cloud.belf.uz/ws?clientId=client-1", candidates[0].AbsoluteUri);
    }

    [Fact]
    public void SelfHostedKeepsLanCadenceAndFallbackSockets()
    {
        var settings = new ProctorSettings
        {
            ServerUrl = "http://192.168.1.20:3000/api",
            ConnectionMode = ServerConnection.SelfHostedMode,
            ClientId = "client-1",
        };

        Assert.Equal(60_000, ServerConnection.MinimumHeartbeatIntervalMs(settings));
        Assert.Equal(300_000, ServerConnection.MinimumPolicyIntervalMs(settings));
        Assert.Equal(600_000, ServerConnection.MinimumDirectoryIntervalMs(settings));
        var candidates = ServerConnection.BuildWebSocketCandidates(settings, "/ws", settings.ClientId);
        Assert.Contains(candidates, uri => uri.AbsoluteUri == "ws://192.168.1.20:3000/ws?clientId=client-1");
        Assert.Contains(candidates, uri => uri.AbsoluteUri == "ws://localhost:3000/ws?clientId=client-1");
        Assert.Contains(candidates, uri => uri.AbsoluteUri == "ws://localhost:8080/ws?clientId=client-1");
    }
}
