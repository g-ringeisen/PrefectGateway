using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WurthFrance.PrefectGateway.IntegrationTests;

[Collection(PrefectCollection.Name)]
public sealed class GatewayTests : IDisposable
{
    private readonly PrefectServerFixture _prefect;
    private readonly GatewayFactory _factory;

    public GatewayTests(PrefectServerFixture prefect)
    {
        _prefect = prefect;
        _factory = new GatewayFactory(prefect);
    }

    public void Dispose() => _factory.Dispose();

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("detail").GetString();
    }

    // ---------- Sans Prefect : authentification, workspaces, catalogue ----------

    [Fact]
    public async Task Gateway_liveness_probe_is_anonymous()
    {
        var response = await _factory.CreateClient().GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("pgw_this_key_does_not_exist_0000000000000")]
    [InlineData("not-a-gateway-key")]
    public async Task Missing_or_invalid_key_returns_401_in_prefect_format(string? key)
    {
        var response = await _factory.CreateClientWithKey(key).GetAsync("/api/workspaces/test/admin/version");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(string.IsNullOrEmpty(await DetailAsync(response)));
    }

    [Fact]
    public async Task Expired_key_returns_401()
    {
        var response = await _factory.CreateClientWithKey(GatewayFactory.ExpiredKey).GetAsync("/api/workspaces/test/admin/version");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("API key expired.", await DetailAsync(response));
    }

    [Fact]
    public async Task Basic_auth_is_not_accepted()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String("admin:pass"u8.ToArray()));

        var response = await client.GetAsync("/api/workspaces/test/admin/version");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("test")]          // existe mais carol n'y a aucun droit
    [InlineData("does-not-exist")]
    public async Task Inaccessible_and_unknown_workspaces_look_the_same(string workspace)
    {
        var response = await _factory.CreateClientWithKey(GatewayFactory.CarolKey).GetAsync($"/api/workspaces/{workspace}/admin/version");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Workspace not found.", await DetailAsync(response));
    }

    [Theory]
    [InlineData("GET", "admin/settings")]
    [InlineData("POST", "block_documents/filter")]
    [InlineData("POST", "variables/filter")]
    [InlineData("POST", "deployments/")]
    [InlineData("POST", "flow_runs/history")]
    [InlineData("DELETE", "admin/version")]
    public async Task Routes_outside_the_catalog_are_refused(string method, string path)
    {
        var client = _factory.CreateClientWithKey(GatewayFactory.AliceKey);
        var request = new HttpRequestMessage(new HttpMethod(method), $"/api/workspaces/test/{path}");
        if (method != "GET" && method != "DELETE")
            request.Content = JsonContent.Create(new { });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("This Prefect API route is not exposed by PrefectGateway.", await DetailAsync(response));
    }

    [Fact]
    public async Task Encoded_slash_is_rejected()
    {
        var response = await _factory.CreateClientWithKey(GatewayFactory.AliceKey).GetAsync("/api/workspaces/test/admin%2Fversion");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unreachable_prefect_returns_502()
    {
        var response = await _factory.CreateClientWithKey(GatewayFactory.AliceKey).GetAsync("/api/workspaces/down/admin/version");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("Prefect server unavailable.", await DetailAsync(response));
    }

    [Fact]
    public async Task Scoped_route_fails_closed_when_rights_cannot_be_resolved()
    {
        var response = await _factory.CreateClientWithKey(GatewayFactory.AliceKey)
            .PostAsJsonAsync("/api/workspaces/down/deployments/filter", new { });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("PrefectGateway could not resolve access rights.", await DetailAsync(response));
    }

    [Fact]
    public async Task Me_lists_only_accessible_workspaces()
    {
        var alice = await _factory.CreateClientWithKey(GatewayFactory.AliceKey).GetFromJsonAsync<JsonElement>("/gateway/me");
        var bob = await _factory.CreateClientWithKey(GatewayFactory.BobKey).GetFromJsonAsync<JsonElement>("/gateway/me");
        var carol = await _factory.CreateClientWithKey(GatewayFactory.CarolKey).GetFromJsonAsync<JsonElement>("/gateway/me");

        Assert.Equal("alice", alice.GetProperty("id").GetString());
        Assert.Equal(3, alice.GetProperty("workspaces").GetArrayLength());
        Assert.Equal(1, bob.GetProperty("workspaces").GetArrayLength());
        Assert.Equal(0, carol.GetProperty("workspaces").GetArrayLength());
    }

    // ---------- Avec un vrai Prefect ----------

    [SkippableFact]
    public async Task Test_prefect_server_requires_its_auth_string()
    {
        Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

        using var direct = new HttpClient();
        var response = await direct.GetAsync(new Uri(_prefect.ApiUrl!, "admin/version"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task Allowed_user_reads_prefect_version_through_the_gateway()
    {
        Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

        var response = await _factory.CreateClientWithKey(GatewayFactory.AliceKey).GetAsync("/api/workspaces/test/admin/version");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var version = await response.Content.ReadFromJsonAsync<string>();
        Assert.StartsWith("3.", version);
    }

    [SkippableFact]
    public async Task Allowed_user_reaches_prefect_health()
    {
        Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

        var response = await _factory.CreateClientWithKey(GatewayFactory.AliceKey).GetAsync("/api/workspaces/test/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [SkippableFact]
    public async Task Wrong_auth_string_is_reported_as_gateway_error_not_user_error()
    {
        Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

        var response = await _factory.CreateClientWithKey(GatewayFactory.AliceKey).GetAsync("/api/workspaces/misconfigured/admin/version");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("PrefectGateway could not authenticate to the Prefect server.", await DetailAsync(response));
    }
}
