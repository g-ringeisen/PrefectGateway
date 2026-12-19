using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Le chemin en mémoire de l'interface web (<see cref="GuardedPrefectClient"/>) applique la même garde
/// que le proxy : mêmes filtrages, mêmes refus. Données : voir PrefectTestData et GatewayFactory.
/// </summary>
[Collection(PrefectCollection.Name)]
public sealed class GuardedPrefectClientTests : IDisposable
{
    private static readonly GatewayUser Alice = new("alice", "Alice", new HashSet<string> { "finance" });
    private static readonly GatewayUser Carol = new("carol", "Carol", new HashSet<string>());
    private static readonly GatewayUser Dave = new("dave", "Dave", new HashSet<string>());

    private readonly PrefectServerFixture _prefect;
    private readonly GatewayFactory _factory;
    private PrefectTestData D => _prefect.Data;

    public GuardedPrefectClientTests(PrefectServerFixture prefect)
    {
        _prefect = prefect;
        _factory = new GatewayFactory(prefect);
    }

    public void Dispose() => _factory.Dispose();

    private void RequirePrefect() => Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

    private GuardedPrefectClient Client => _factory.Services.GetRequiredService<GuardedPrefectClient>();

    private Task<PrefectResponse> SendAsync(GatewayUser user, HttpMethod method, string path, object? body = null) =>
        Client.SendAsync(user, "test", method, path, body, CancellationToken.None);

    private static string? Detail(PrefectResponse response) =>
        JsonDocument.Parse(response.Body).RootElement.GetProperty("detail").GetString();

    [SkippableFact]
    public async Task Lists_are_restricted_to_the_user_scope()
    {
        RequirePrefect();

        // Tentative d'élargissement identique à celle du test du proxy.
        var response = await SendAsync(Alice, HttpMethod.Post, "deployments/filter",
            new { deployments = new { @operator = "or_", id = new { any_ = new[] { D.Internal, D.FinanceDaily } } } });

        Assert.Equal(200, response.StatusCode);
        var ids = JsonDocument.Parse(response.Body).RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetGuid());
        Assert.Equal([D.FinanceDaily], ids);
    }

    [SkippableFact]
    public async Task Objects_outside_scope_are_not_found()
    {
        RequirePrefect();

        var response = await SendAsync(Alice, HttpMethod.Get, $"deployments/{D.Payroll}");

        Assert.Equal(404, response.StatusCode);
        Assert.Equal("Deployment not found.", Detail(response));
    }

    [SkippableFact]
    public async Task Response_checks_apply_too()
    {
        RequirePrefect();

        Assert.Equal(200, (await SendAsync(Alice, HttpMethod.Get, $"flow_runs/{D.RunDaily}")).StatusCode);
        Assert.Equal(404, (await SendAsync(Alice, HttpMethod.Get, $"flow_runs/{D.RunPayroll}")).StatusCode);
    }

    [SkippableFact]
    public async Task Launch_requires_the_run_right()
    {
        RequirePrefect();

        var forbidden = await SendAsync(Dave, HttpMethod.Post, $"deployments/{D.OpsViewOnly}/create_flow_run", new { });
        Assert.Equal(403, forbidden.StatusCode);
        Assert.Equal("You are not allowed to run this deployment.", Detail(forbidden));

        var launched = await SendAsync(Dave, HttpMethod.Post, $"deployments/{D.OpsLaunch}/create_flow_run", new { });
        Assert.Equal(201, launched.StatusCode);
        var tags = JsonDocument.Parse(launched.Body).RootElement.GetProperty("tags").EnumerateArray().Select(t => t.GetString());
        Assert.Contains("gw-user:dave", tags);
    }

    [Fact]
    public async Task Routes_outside_the_catalog_and_unknown_workspaces_are_refused()
    {
        Assert.Equal(403, (await SendAsync(Alice, HttpMethod.Delete, $"deployments/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(404, (await Client.SendAsync(Carol, "test", HttpMethod.Post, "deployments/filter", new { }, CancellationToken.None)).StatusCode);
    }
}
