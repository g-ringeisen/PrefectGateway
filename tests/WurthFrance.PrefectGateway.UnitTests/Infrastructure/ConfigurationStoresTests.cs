using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Infrastructure.Access;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;

namespace WurthFrance.PrefectGateway.UnitTests.Infrastructure;

public class ConfigurationStoresTests
{
    private static ConfigurationStores CreateStores(GatewayOptions options) =>
        new(new StaticOptionsMonitor(options));

    private static GatewayOptions SampleOptions() => new()
    {
        Workspaces =
        {
            ["prod"] = new WorkspaceOptions
            {
                ApiUrl = "http://prefect:4200/api",
                AuthString = "admin:secret",
                Grants =
                [
                    new GrantOptions { Principals = ["group:etl-users"], Deployments = new() { Tags = ["gw:etl"] }, Actions = ["View", "run"] },
                ],
            },
        },
        ApiKeys =
        [
            new ApiKeyOptions { Id = "alice-1", UserId = "alice", Hash = ApiKeyFormat.Hash("pgw_alice_key_for_tests_0000000000"), Groups = ["g1"] },
        ],
    };

    private static GatewayUser User(string id, params string[] groups) =>
        new(id, id, groups.ToHashSet(StringComparer.OrdinalIgnoreCase));

    [Fact]
    public async Task Workspace_url_is_normalized_with_trailing_slash()
    {
        var ws = await CreateStores(SampleOptions()).FindAsync("prod");

        Assert.NotNull(ws);
        Assert.Equal("http://prefect:4200/api/", ws.ApiBaseUrl.AbsoluteUri);
        Assert.DoesNotContain("secret", ws.ToString());
    }

    [Fact]
    public async Task Api_key_is_found_by_hash_only()
    {
        var stores = CreateStores(SampleOptions());

        var found = await stores.FindByHashAsync(ApiKeyFormat.Hash("pgw_alice_key_for_tests_0000000000"));
        Assert.NotNull(found);
        Assert.Equal("alice", found.UserId);
        Assert.Contains("g1", found.Groups);

        Assert.Null(await stores.FindByHashAsync(ApiKeyFormat.Hash("pgw_unknown")));
    }

    [Fact]
    public void Validator_reports_invalid_configuration()
    {
        var options = new GatewayOptions
        {
            Workspaces =
            {
                ["Bad Id"] = new WorkspaceOptions
                {
                    ApiUrl = "ftp://x",
                    AuthString = "nocolon",
                    Grants =
                    [
                        new GrantOptions { Principals = [], Deployments = new(), Actions = ["Delete"] },
                        new GrantOptions { Principals = ["alice", "role:x"], Deployments = new() { Names = ["no-slash"] } },
                    ],
                },
            },
            ApiKeys = [new ApiKeyOptions { Id = "k", UserId = "", Hash = "abc" }],
        };

        var result = new GatewayOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        // 3 workspace + 3 premier droit (principals, action, sélection) + 3 second (2 principals, nom) + 2 clé
        Assert.Equal(11, result.Failures!.Count());
    }

    [Fact]
    public void Validator_accepts_sample_configuration()
    {
        Assert.True(new GatewayOptionsValidator().Validate(null, SampleOptions()).Succeeded);
    }

    [Fact]
    public void Grant_options_are_mapped_and_imply_view()
    {
        var grant = GrantAccessPolicy.ToGrant(SampleOptions().Workspaces["prod"].Grants[0]);

        Assert.Equal(DeploymentAction.View | DeploymentAction.Run, grant.Actions);
        Assert.Contains("gw:etl", grant.Deployments.Tags);

        var viewOnly = GrantAccessPolicy.ToGrant(new GrantOptions { Principals = ["user:a"], Deployments = new() { All = true } });
        Assert.Equal(DeploymentAction.View, viewOnly.Actions);
    }

    private sealed class StaticOptionsMonitor(GatewayOptions value) : IOptionsMonitor<GatewayOptions>
    {
        public GatewayOptions CurrentValue => value;
        public GatewayOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<GatewayOptions, string?> listener) => null;
    }
}
