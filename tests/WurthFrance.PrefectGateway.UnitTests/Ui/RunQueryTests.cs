using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class RunQueryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 18, 0, 0, TimeSpan.Zero);

    private static RunQuery Query(
        string search = "", string[]? states = null, Guid[]? deployments = null, string[]? tags = null,
        string period = "7d", string? mine = null, string sort = RunQuery.DefaultSort, int page = 1, int size = 25) =>
        new(search, states ?? [], deployments ?? [], tags ?? [], RunPeriod.Parse(period)!, mine, sort, page, size);

    [Fact]
    public void Default_query_covers_the_last_seven_days_newest_first()
    {
        var body = Query().ToPaginateBody(Now);

        Assert.Equal(1, body["page"]!.GetValue<int>());
        Assert.Equal(25, body["limit"]!.GetValue<int>());
        Assert.Equal("EXPECTED_START_TIME_DESC", body["sort"]!.GetValue<string>());
        var range = body["flow_runs"]!["expected_start_time"]!;
        Assert.Equal("2026-12-12T18:00:00.0000000+00:00", range["after_"]!.GetValue<string>());
        Assert.Equal("2026-12-19T18:00:00.0000000+00:00", range["before_"]!.GetValue<string>());
        Assert.Null(body["deployments"]);
        Assert.False(Query().HasFilters);
    }

    [Fact]
    public void All_dates_has_no_range_and_no_flow_run_filter()
    {
        var body = Query(period: "all").ToPaginateBody(Now);

        Assert.Null(body["flow_runs"]);
        Assert.True(Query(period: "all").HasFilters);
    }

    [Fact]
    public void Criteria_become_prefect_filters()
    {
        var deployment = Guid.NewGuid();
        var body = Query(search: "  nightly ", states: ["FAILED", "CRASHED", "BOGUS"], deployments: [deployment],
            tags: ["sftp"], mine: "gautier", sort: "name", page: 3, size: 10).ToPaginateBody(Now);

        var runs = body["flow_runs"]!;
        Assert.Equal("nightly", runs["name"]!["like_"]!.GetValue<string>());
        Assert.Equal(["FAILED", "CRASHED"], Strings(runs["state"]!["type"]!["any_"]));
        Assert.Equal(["sftp"], Strings(runs["tags"]!["all_"]));
        Assert.Equal([PrefectCreator.IdFor("gautier").ToString()], Strings(runs["created_by"]!["id_"]));
        Assert.Equal([deployment.ToString()], Strings(body["deployments"]!["id"]!["any_"]));
        Assert.Equal("NAME_ASC", body["sort"]!.GetValue<string>());
        Assert.Equal(3, body["page"]!.GetValue<int>());
        Assert.Equal(10, body["limit"]!.GetValue<int>());
    }

    [Fact]
    public void Unknown_sort_falls_back_to_newest() =>
        Assert.Equal("EXPECTED_START_TIME_DESC", Query(sort: "bogus").ToPaginateBody(Now)["sort"]!.GetValue<string>());

    [Fact]
    public void Started_sort_uses_the_actual_start() =>
        Assert.Equal("START_TIME_DESC", Query(sort: RunQuery.StartedSort).ToPaginateBody(Now)["sort"]!.GetValue<string>());

    private static string[] Strings(JsonNode? array) => array!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
}
