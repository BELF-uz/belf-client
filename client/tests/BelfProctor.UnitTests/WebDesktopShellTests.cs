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
        Assert.Equal(expected, BelfWebDesktopWindow.BuildFrontendUri(serverUrl).AbsoluteUri);
    }

    [Fact]
    public void FrontendUriRejectsUnsupportedScheme()
    {
        Assert.Throws<InvalidOperationException>(() =>
            BelfWebDesktopWindow.BuildFrontendUri("file:///C:/BELF"));
    }
}
