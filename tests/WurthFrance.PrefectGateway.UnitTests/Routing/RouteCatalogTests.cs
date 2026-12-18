using WurthFrance.PrefectGateway.Core.Routing;

namespace WurthFrance.PrefectGateway.UnitTests.Routing;

public class RouteCatalogTests
{
    private static readonly RouteCatalog Catalog = new(
    [
        new("admin.version", "GET", "admin/version", RouteHandling.Passthrough),
        new("deployment.read", "GET", "deployments/{id:uuid}", RouteHandling.Passthrough),
        new("deployment.by-name", "GET", "deployments/name/{flow}/{deployment}", RouteHandling.Passthrough),
        new("flow.any", "GET", "flows/{id}", RouteHandling.Passthrough),
        new("flow.literal", "GET", "flows/filter", RouteHandling.Passthrough),
    ]);

    [Theory]
    [InlineData("admin/version")]
    [InlineData("/admin/version")]
    [InlineData("admin/version/")]
    public void Matches_literal_route_with_or_without_surrounding_slashes(string path)
    {
        var result = Catalog.Match("GET", path);

        Assert.Equal(RouteMatchStatus.Matched, result.Status);
        Assert.Equal("admin.version", result.Rule!.Name);
        Assert.Equal("admin/version", result.EncodedPath);
    }

    [Fact]
    public void Method_must_match()
    {
        Assert.Equal(RouteMatchStatus.NotExposed, Catalog.Match("POST", "admin/version").Status);
        Assert.Equal(RouteMatchStatus.Matched, Catalog.Match("get", "admin/version").Status);
    }

    [Theory]
    [InlineData("admin/settings")]
    [InlineData("admin")]
    [InlineData("admin/version/extra")]
    [InlineData("Admin/Version")] // Prefect est sensible à la casse
    [InlineData("flow_runs/filter")]
    public void Unknown_routes_are_not_exposed(string path)
    {
        Assert.Equal(RouteMatchStatus.NotExposed, Catalog.Match("GET", path).Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("admin//version")]
    [InlineData("admin/./version")]
    [InlineData("admin/../admin/version")]
    [InlineData("admin%2Fversion")]
    [InlineData("admin\\version")]
    [InlineData("admin/version?x=1")]
    [InlineData("admin/version\n")]
    public void Suspicious_paths_are_rejected(string? path)
    {
        Assert.Equal(RouteMatchStatus.InvalidPath, Catalog.Match("GET", path).Status);
    }

    [Fact]
    public void Uuid_constraint_is_enforced()
    {
        var id = "6f1c2b8e-2f0a-4c1e-9b7e-1d2c3b4a5f60";

        var ok = Catalog.Match("GET", $"deployments/{id}");
        Assert.Equal(RouteMatchStatus.Matched, ok.Status);
        Assert.Equal(id, ok.Values!["id"]);

        Assert.Equal(RouteMatchStatus.NotExposed, Catalog.Match("GET", "deployments/not-a-uuid").Status);
    }

    [Fact]
    public void Literal_segments_win_over_parameters()
    {
        Assert.Equal("flow.literal", Catalog.Match("GET", "flows/filter").Rule!.Name);
        Assert.Equal("flow.any", Catalog.Match("GET", "flows/something").Rule!.Name);
    }

    [Fact]
    public void Parameters_are_reencoded_for_forwarding()
    {
        var result = Catalog.Match("GET", "deployments/name/my flow/http:evil");

        Assert.Equal(RouteMatchStatus.Matched, result.Status);
        Assert.Equal("my flow", result.Values!["flow"]);
        Assert.Equal("deployments/name/my%20flow/http%3Aevil", result.EncodedPath);
    }

    [Fact]
    public void Duplicate_rules_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new RouteCatalog(
        [
            new("a", "GET", "health", RouteHandling.Passthrough),
            new("b", "GET", "health", RouteHandling.Passthrough),
        ]));
    }

    [Fact]
    public void Default_catalog_exposes_only_technical_routes()
    {
        var names = PrefectRoutes.CreateDefault().Rules.Select(r => r.Name).Order().ToArray();

        Assert.Equal(["admin.version", "csrf-token", "health", "hello"], names);
    }
}
