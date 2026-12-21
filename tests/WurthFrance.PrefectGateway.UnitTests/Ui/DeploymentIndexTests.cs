using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class DeploymentIndexTests
{
    private static DeploymentIndexEntry Entry(string name, string flow, params string[] tags) => new(Guid.NewGuid(), name, flow, tags);

    private static DeploymentQuery Query(string search = "", string[]? tags = null, string sort = DeploymentQuery.DefaultSort, int page = 1, int size = 10) =>
        new(search, tags ?? [], sort, page, size);

    [Theory]
    [InlineData(DeploymentQuery.DefaultSort)]
    [InlineData(DeploymentQuery.NameDescendingSort)]
    public void Homonyms_appear_exactly_once_across_pages(string sort)
    {
        // Même nom et même flux pour certains : seul l'id les départage. L'ordre de lecture change à chaque appel.
        var entries = Enumerable.Range(0, 43).Select(i => Entry("daily", $"flow-{i % 5}")).ToList();

        var seen = Enumerable.Range(1, 5).SelectMany(page =>
            new DeploymentIndex(entries.OrderBy(_ => Random.Shared.Next())).GetPage(Query(sort: sort, page: page)).Ids).ToList();

        Assert.Equal(43, seen.Count);
        Assert.Equal(entries.Select(e => e.Id).Order(), seen.Order());
    }

    [Fact]
    public void Sorted_by_name_then_flow_ignoring_case()
    {
        var b = Entry("beta", "x");
        var a2 = Entry("Alpha", "two");
        var a1 = Entry("alpha", "one");
        var index = new DeploymentIndex([b, a2, a1]);

        Assert.Equal([a1.Id, a2.Id, b.Id], index.GetPage(Query()).Ids);
        Assert.Equal([b.Id, a2.Id, a1.Id], index.GetPage(Query(sort: DeploymentQuery.NameDescendingSort)).Ids);
    }

    [Fact]
    public void Search_covers_both_names_and_all_tags_are_required()
    {
        var byName = Entry("Nightly", "etl", "sftp", "prod");
        var byFlow = Entry("daily", "nightly-load", "sftp");
        var index = new DeploymentIndex([byName, byFlow, Entry("other", "etl", "nightly")]);

        Assert.Equal([byFlow.Id, byName.Id], index.GetPage(Query(" NIGHT ")).Ids);
        Assert.Equal([byName.Id], index.GetPage(Query("night", ["sftp", "prod"])).Ids);
    }

    [Fact]
    public void Page_beyond_the_last_is_the_last()
    {
        var index = new DeploymentIndex(Enumerable.Range(0, 12).Select(i => Entry($"d{i:00}", "f")));

        var page = index.GetPage(Query(page: 99));
        Assert.Equal((2, 12, 2, 2), (page.Ids.Count, page.Count, page.Pages, page.Page));

        var none = index.GetPage(Query("zzz", page: 3));
        Assert.Equal((0, 0, 0, 1), (none.Ids.Count, none.Count, none.Pages, none.Page));
    }
}
