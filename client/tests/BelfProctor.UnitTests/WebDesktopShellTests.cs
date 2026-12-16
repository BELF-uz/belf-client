using System.Reflection;
using System.Text.RegularExpressions;
using BelfProctor.Services.Platform;
using BelfProctor.UI;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class WebDesktopShellTests
{
    [Theory]
    [InlineData("http://localhost:3000/api", "http://localhost:3000/")]
    [InlineData("https://belf.example.com:8443/api/", "https://belf.example.com:8443/")]
    public void FrontendUriUsesConfiguredServerOrigin(string serverUrl, string expected)
    {
        Assert.Equal(expected, WebDesktopShell.BuildFrontendUri(serverUrl).AbsoluteUri);
    }

    [Fact]
    public void FrontendUriRejectsUnsupportedScheme()
    {
        Assert.Throws<InvalidOperationException>(() =>
            WebDesktopShell.BuildFrontendUri("file:///C:/BELF"));
    }

    [Fact]
    public void ClientAccessProofMatchesSharedWorkerVector()
    {
        const string clientId = "client-test";
        const long timestamp = 1_797_441_600_000;
        const string nonce = "00112233445566778899aabbccddeeff";
        const string key = "0123456789abcdef0123456789abcdef";

        Assert.Equal(
            "belf-web-bootstrap-v1\nclient-test\n1797441600000\n00112233445566778899aabbccddeeff\nhttps://cloud.belf.uz",
            ClientAccessProof.Canonical(clientId, timestamp, nonce, "https://cloud.belf.uz/api"));
        Assert.Equal(
            "697b6010613cbc6a422374d8aba53454237be0024349a3cfece37c28b15ada43",
            ClientAccessProof.Sign(clientId, timestamp, nonce, "https://cloud.belf.uz/api", key));
    }

    [Theory]
    [InlineData(ClientAccessProof.BootstrapPath, "https://cloud.belf.uz/api/client-access/bootstrap")]
    [InlineData(ClientAccessProof.RefreshPath, "https://cloud.belf.uz/api/client-access/refresh")]
    [InlineData(ClientAccessProof.TicketPath, "https://cloud.belf.uz/api/client-access/ticket")]
    public void ClientAccessRequestAllowsOnlyClientAccessEndpoints(string path, string expected)
    {
        var request = ClientAccessProof.CreateRequest(
            "https://cloud.belf.uz/api",
            path,
            "client-test",
            "0123456789abcdef0123456789abcdef",
            1_797_441_600_000,
            "00112233445566778899aabbccddeeff");

        Assert.Equal("POST", request.Method);
        Assert.Equal(expected, request.Uri.AbsoluteUri);
        Assert.Equal("client-test", request.Headers[ClientAccessProof.ClientIdHeader]);
        Assert.Equal("1797441600000", request.Headers[ClientAccessProof.TimestampHeader]);
    }

    [Fact]
    public void ClientAccessRequestCreatesLowerCaseNonceAndSignatureWithoutRawKey()
    {
        const string key = "0123456789abcdef0123456789abcdef";
        var request = ClientAccessProof.CreateRequest(
            "https://cloud.belf.uz/api",
            ClientAccessProof.BootstrapPath,
            "client-test",
            key);

        Assert.Matches(new Regex("^[0-9a-f]{32}$"), request.Headers[ClientAccessProof.NonceHeader]);
        Assert.Matches(new Regex("^[0-9a-f]{64}$"), request.Headers[ClientAccessProof.SignatureHeader]);
        Assert.DoesNotContain(key, request.Uri.AbsoluteUri, StringComparison.Ordinal);
        Assert.DoesNotContain(key, string.Join("\n", request.Headers.Select(pair => $"{pair.Key}:{pair.Value}")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/auth/session")]
    [InlineData("/api/client-access/bootstrap/")]
    [InlineData("https://evil.example/api/client-access/bootstrap")]
    public void ClientAccessRequestRejectsEveryOtherPathOrOrigin(string path)
    {
        Assert.Throws<InvalidOperationException>(() => ClientAccessProof.CreateRequest(
            "https://cloud.belf.uz/api",
            path,
            "client-test",
            "0123456789abcdef0123456789abcdef"));
    }

    [Theory]
    [InlineData("", "0123456789abcdef0123456789abcdef")]
    [InlineData("client-test", "")]
    [InlineData("client/test", "0123456789abcdef0123456789abcdef")]
    [InlineData("client-test", "too-short")]
    public void ClientAccessRequestRejectsMissingOrInvalidDeviceMaterial(string clientId, string key)
    {
        Assert.Throws<InvalidOperationException>(() => ClientAccessProof.CreateRequest(
            "https://cloud.belf.uz/api",
            ClientAccessProof.BootstrapPath,
            clientId,
            key));
    }

    [Theory]
    [InlineData("file:///C:/BELF")]
    [InlineData("ftp://cloud.belf.uz/api")]
    [InlineData("not a URL")]
    public void ClientAccessRequestRejectsUnsupportedOrInvalidServerOrigin(string serverUrl)
    {
        Assert.Throws<InvalidOperationException>(() => ClientAccessProof.CreateRequest(
            serverUrl,
            ClientAccessProof.BootstrapPath,
            "client-test",
            "0123456789abcdef0123456789abcdef"));
    }

    [Fact]
    public void DesktopLaunchContextRoundTripsWithoutExposingPlaintextSecret()
    {
        const string key = "0123456789abcdef0123456789abcdef";
        var original = new DesktopLaunchContext(
            new Uri("https://cloud.belf.uz/workspace"),
            new Uri("https://cloud.belf.uz/api"),
            "client-test",
            key);
        using var writer = new StringWriter();

        original.Write(writer);
        var wire = writer.ToString();
        var decoded = DesktopLaunchContext.Read(new StringReader(wire));

        Assert.Equal("https://cloud.belf.uz/", decoded.FrontendUri.AbsoluteUri);
        Assert.Equal("https://cloud.belf.uz/", decoded.ServerUri.AbsoluteUri);
        Assert.Equal("client-test", decoded.ClientId);
        Assert.Equal(key, decoded.EncryptionKey);
        Assert.DoesNotContain(key, wire, StringComparison.Ordinal);
        Assert.DoesNotContain(key, original.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("BELF-DESKTOP-0\n")]
    [InlineData("BELF-DESKTOP-1\nnot-base64\n")]
    public void DesktopLaunchContextRejectsMalformedInput(string wire)
    {
        Assert.Throws<InvalidOperationException>(() =>
            DesktopLaunchContext.Read(new StringReader(wire)));
    }

    [Fact]
    public void DesktopCompanionUsesPrivateStdinAndNoSecretArguments()
    {
        var start = WebDesktopShell.CreateDesktopStartInfo(Path.GetFullPath("/opt/belf-client"));

        Assert.False(start.UseShellExecute);
        Assert.True(start.RedirectStandardInput);
        Assert.Empty(start.ArgumentList);
        Assert.True(Path.IsPathFullyQualified(start.FileName));
        Assert.True(Path.IsPathFullyQualified(start.WorkingDirectory));
    }

    [Fact]
    public void DesktopShellHasNoSystemBrowserFallback()
    {
        var fallback = typeof(WebDesktopShell).GetMethod(
            "OpenSystemBrowser",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.Null(fallback);
    }
}
