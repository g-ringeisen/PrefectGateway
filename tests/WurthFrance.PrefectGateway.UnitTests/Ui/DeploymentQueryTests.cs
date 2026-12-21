using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class DeploymentQueryTests
{
    [Fact]
    public void Default_query_has_no_filter()
    {
        var query = new DeploymentQuery("  ", [], DeploymentQuery.DefaultSort, 1, 25);

        Assert.Equal("""{"page":1,"limit":25,"sort":"NAME_ASC"}""", query.ToPaginateBody().ToJsonString());
        Assert.False(query.HasFilters);
    }

    [Fact]
    public void Criteria_become_prefect_filters()
    {
        var query = new DeploymentQuery(" etl ", ["sftp", "daily", "sftp"], "updated", 3, 10);

        var expected = JsonNode.Parse("""
            {"page":3,"limit":10,"sort":"UPDATED_DESC",
             "deployments":{"flow_or_deployment_name":{"like_":"etl"},"tags":{"all_":["sftp","daily"]}}}
            """);
        Assert.True(JsonNode.DeepEquals(expected, query.ToPaginateBody()));
        Assert.True(query.HasFilters);
    }

    [Fact]
    public void Unknown_sort_falls_back_to_name() =>
        Assert.Equal("NAME_ASC", new DeploymentQuery("", [], "bogus", 1, 25).ToPaginateBody()["sort"]!.GetValue<string>());

    [Theory]
    [InlineData(0, 1)]
    [InlineData(199, 1)]
    [InlineData(200, 2)] // page pleine : il faut demander la suivante pour savoir que c'est fini
    [InlineData(450, 3)]
    public async Task Lists_are_read_to_the_end(int count, int expectedCalls)
    {
        var source = Enumerable.Range(0, count).ToList();
        var calls = 0;

        var all = await PrefectApi.ReadAllAsync(offset =>
        {
            calls++;
            return Task.FromResult(source.Skip(offset).Take(200).ToList());
        }, 200);

        Assert.Equal(source, all);
        Assert.Equal(expectedCalls, calls);
    }
}
