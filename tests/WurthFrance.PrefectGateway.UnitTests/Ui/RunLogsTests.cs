using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class RunLogsTests
{
    [Theory]
    [InlineData(5, "TRACE")]
    [InlineData(10, "DEBUG")]
    [InlineData(20, "INFO")]
    [InlineData(25, "INFO")]
    [InlineData(30, "WARNING")]
    [InlineData(40, "ERROR")]
    [InlineData(50, "CRITICAL")]
    public void Level_label_follows_python_levels(int level, string expected) =>
        Assert.Equal(expected, RunLogs.LevelLabel(level));

    [Theory]
    [InlineData("COMPLETED", true)]
    [InlineData("FAILED", true)]
    [InlineData("CRASHED", true)]
    [InlineData("CANCELLED", true)]
    [InlineData("RUNNING", false)]
    [InlineData("CANCELLING", false)]
    [InlineData(null, false)]
    public void Final_states(string? state, bool expected) => Assert.Equal(expected, RunLogs.IsFinal(state));

    [Theory]
    [InlineData("SCHEDULED", true)]
    [InlineData("RUNNING", true)]
    [InlineData("CANCELLING", false)]
    [InlineData("COMPLETED", false)]
    public void Cancellable_states(string state, bool expected) => Assert.Equal(expected, RunLogs.CanCancel(state));

    [Fact]
    public void Text_export_uses_browser_time_zone_and_task_names()
    {
        var task = Guid.NewGuid();
        var logs = new[]
        {
            new LogEntry(Guid.NewGuid(), new DateTimeOffset(2026, 12, 19, 4, 13, 44, 120, TimeSpan.Zero), 20, "Début", "prefect.flow_runs", null),
            new LogEntry(Guid.NewGuid(), new DateTimeOffset(2026, 12, 19, 4, 13, 45, 0, TimeSpan.Zero), 40, "Boum", "prefect.task_runs", task),
        };
        var paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

        var text = RunLogs.ToText(logs, new Dictionary<Guid, string> { [task] = "charger-0" }, paris);

        Assert.Equal(
            "2026-12-19 05:13:44.120 | INFO     | prefect.flow_runs - Début\n" +
            "2026-12-19 05:13:45.000 | ERROR    | charger-0 - Boum\n",
            text);
    }
}
