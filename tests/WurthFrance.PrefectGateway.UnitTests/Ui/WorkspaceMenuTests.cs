using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class WorkspaceMenuTests
{
    [Fact]
    public void Home_is_the_dashboard() => Assert.Equal("ui/prod%20fr/dashboard", WorkspaceMenu.HomeUrl("prod fr"));

    [Theory]
    [InlineData("ui/local/flows", "ui/prod/flows")]
    [InlineData("ui/local/runs?period=30d&tag=sftp", "ui/prod/runs")]
    [InlineData("ui/local/dashboard", "ui/prod/dashboard")]
    [InlineData("ui/local/runs/6f1c2a1e-0000-0000-0000-000000000000", "ui/prod/runs")] // détail → liste
    [InlineData("ui/local/inconnu", "ui/prod/dashboard")]
    [InlineData("api-keys", "ui/prod/dashboard")]
    [InlineData("", "ui/prod/dashboard")]
    public void Switching_workspace_keeps_the_current_menu(string current, string expected) =>
        Assert.Equal(expected, WorkspaceMenu.SwitchUrl("prod", current));
}
