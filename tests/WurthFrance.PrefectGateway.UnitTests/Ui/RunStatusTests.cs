using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class RunStatusTests
{
    [Fact]
    public void Every_state_type_belongs_to_exactly_one_status() =>
        Assert.Equal(RunQuery.StateTypes.Order(), RunStatus.All.SelectMany(s => s.Types).Order());

    [Theory]
    [InlineData("failed", """{"type":{"any_":["FAILED","CRASHED"]}}""")]
    [InlineData("late", """{"name":{"any_":["Late"]},"operator":"or_"}""")]
    [InlineData("pending", """{"type":{"any_":["PENDING","PAUSED"]}}""")]
    [InlineData("scheduled", """{"type":{"any_":["SCHEDULED"]},"name":{"not_any_":["Late"]},"operator":"and_"}""")]
    [InlineData("failed,late", """{"type":{"any_":["FAILED","CRASHED"]},"name":{"any_":["Late"]},"operator":"or_"}""")]
    [InlineData("late,scheduled", """{"type":{"any_":["SCHEDULED"]}}""")]
    [InlineData("failed,scheduled", """{"type":{"any_":["FAILED","CRASHED","SCHEDULED"]},"name":{"not_any_":["Late"]},"operator":"and_"}""")]
    public void Statuses_become_a_prefect_state_filter(string keys, string expected)
    {
        var filter = RunStatus.ToStateFilter(keys.Split(','));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), filter), filter?.ToJsonString());
    }

    [Fact]
    public void Default_list_shows_failed_and_late() =>
        Assert.Equal(["En échec", "En retard"], RunStatus.All.Where(s => RunStatus.DefaultKeys.Contains(s.Key)).Select(s => s.Label));

    [Fact]
    public void No_or_unknown_status_means_no_filter()
    {
        Assert.Null(RunStatus.ToStateFilter([]));
        Assert.Null(RunStatus.ToStateFilter(["bogus"]));
    }

    [Theory]
    [InlineData("scheduled", "2026-12-22")] // regarde aussi 24 h en avant
    [InlineData("failed", "2026-12-21")]
    public void Only_scheduled_extends_the_period_to_the_future(string status, string expectedEnd)
    {
        var now = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
        var query = new RunQuery("", [], [], [], RunPeriod.LastDay, null, RunQuery.DefaultSort, 1, 10) { Statuses = [status] };

        var range = query.ToFilterBody(now)["flow_runs"]!["expected_start_time"]!;

        Assert.StartsWith("2026-12-20T08", range["after_"]!.GetValue<string>());
        Assert.StartsWith(expectedEnd + "T08", range["before_"]!.GetValue<string>());
    }

    [Fact]
    public void Count_body_has_the_criteria_but_no_paging()
    {
        var query = new RunQuery("", [], [], ["sftp"], RunPeriod.LastDay, null, RunQuery.DefaultSort, 2, 10) { Statuses = ["failed"] };

        var body = query.ToFilterBody(DateTimeOffset.UnixEpoch);

        Assert.Equal(["flow_runs"], body.Select(p => p.Key));
        Assert.Equal(["expected_start_time", "state", "tags"], body["flow_runs"]!.AsObject().Select(p => p.Key).Order());
    }
}
