using BelfProctor.Services;
using Xunit;

namespace BelfProctor.UnitTests;

public sealed class ServiceInstallerTests
{
    [Theory]
    [InlineData(@"C:\Program Files\BELF Client\BELF.Client.exe")]
    [InlineData(@"C:\Программы\BELF Клиент\BELF.Client.exe")]
    public void SessionAgentAutoStartPreservesExecutablePath(string executable)
    {
        Assert.Equal(
            $"\"{executable}\" --session-agent",
            Program.BuildSessionAgentCommand(executable));
    }

    [Theory]
    [InlineData(@"C:\Program Files\BELF Client\BELF.Client.exe")]
    [InlineData(@"C:\Программы\BELF Клиент\BELF.Client.exe")]
    [InlineData(@"D:\Company Apps (x64)\BELF Client\BELF.Client.exe")]
    [InlineData(@"C:\BELF\BELF.Client.exe")]
    public void CreateServiceRunsBackgroundWorkerIndependentlyFromDesktopUi(string executable)
    {
        var startInfo = ServiceInstaller.CreateServiceStartInfo(executable);

        Assert.False(startInfo.UseShellExecute);
        Assert.Equal("sc.exe", startInfo.FileName);
        Assert.Empty(startInfo.Arguments);
        Assert.DoesNotContain("--desktop", startInfo.ArgumentList);
        Assert.Equal(new[]
        {
            "create", "BELFClientAgent",
            "binPath=", $"\"{executable}\" --auto-start",
            "start=", "auto", "obj=", "LocalSystem",
            "DisplayName=", "BELF Client Agent",
        }, startInfo.ArgumentList);
    }
}
