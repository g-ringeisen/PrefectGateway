using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Identity;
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
                AllowedPrincipals = ["user:alice", "group:etl-users", "malformed"],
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
    public async Task Access_is_granted_by_user_or_group_and_denied_otherwise()
    {
        var stores = CreateStores(SampleOptions());
        var ws = (await stores.FindAsync("prod"))!;

        Assert.True(await stores.CanAccessWorkspaceAsync(User("alice"), ws));
        Assert.True(await stores.CanAccessWorkspaceAsync(User("ALICE"), ws));
        Assert.True(await stores.CanAccessWorkspaceAsync(User("bob", "ETL-Users"), ws));
        Assert.False(await stores.CanAccessWorkspaceAsync(User("bob", "other"), ws));
        Assert.False(await stores.CanAccessWorkspaceAsync(User("malformed"), ws));
    }

    [Fact]
    public async Task Workspace_without_principals_is_closed()
    {
        var options = SampleOptions();
        options.Workspaces["prod"].AllowedPrincipals.Clear();
        var stores = CreateStores(options);

        Assert.False(await stores.CanAccessWorkspaceAsync(User("alice"), (await stores.FindAsync("prod"))!));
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
                ["Bad Id"] = new WorkspaceOptions { ApiUrl = "ftp://x", AuthString = "nocolon" },
            },
            ApiKeys = [new ApiKeyOptions { Id = "k", UserId = "", Hash = "abc" }],
        };

        var result = new GatewayOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Equal(5, result.Failures!.Count());
    }

    [Fact]
    public void Validator_accepts_sample_configuration()
    {
        Assert.True(new GatewayOptionsValidator().Validate(null, SampleOptions()).Succeeded);
    }

    private sealed class StaticOptionsMonitor(GatewayOptions value) : IOptionsMonitor<GatewayOptions>
    {
        public GatewayOptions CurrentValue => value;
        public GatewayOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<GatewayOptions, string?> listener) => null;
    }
}
