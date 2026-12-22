using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Matrice commune aux deux entrées de la gateway (voir docs/architecture.md) :
/// - "proxy" : le client Python, en HTTP, avec une clé API (GatewayProxyHandler) ;
/// - "ui"    : l'interface web, en mémoire (GuardedPrefectClient).
/// Chaque scénario est joué par les deux entrées et doit donner exactement le même résultat :
/// même code HTTP, même message, mêmes objets visibles. Un écart = une entrée qui contourne ou
/// interprète la garde différemment.
///
/// Nouveau scénario de droits : l'ajouter ici plutôt que dans un test propre à une entrée.
/// Données : voir PrefectTestData et GatewayFactory.
/// </summary>
[Collection(PrefectCollection.Name)]
public sealed class EntryParityTests : IDisposable
{
    public const string Proxy = "proxy";
    public const string Ui = "ui";
    public static TheoryData<string> Entries => [Proxy, Ui];

    /// <summary>Mêmes utilisateurs pour les deux entrées : identité de la clé API = identité de l'UI.</summary>
    private static readonly Dictionary<string, (string ApiKey, GatewayUser User)> Users = new()
    {
        ["alice"] = (GatewayFactory.AliceKey, new GatewayUser("alice", "Alice", new HashSet<string> { "finance" })),
        ["carol"] = (GatewayFactory.CarolKey, new GatewayUser("carol", "Carol", new HashSet<string>())),
        ["dave"] = (GatewayFactory.DaveKey, new GatewayUser("dave", "Dave", new HashSet<string>())),
    };

    private readonly PrefectServerFixture _prefect;
    private readonly GatewayFactory _factory;
    private PrefectTestData D => _prefect.Data;

    public EntryParityTests(PrefectServerFixture prefect)
    {
        _prefect = prefect;
        _factory = new GatewayFactory(prefect);
    }

    public void Dispose() => _factory.Dispose();

    private void RequirePrefect() => Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

    private sealed record Result(int StatusCode, JsonElement Body)
    {
        public string? Detail => Body.GetProperty("detail").GetString();
    }

    /// <summary>Envoie la même requête Prefect par l'entrée choisie.</summary>
    private async Task<Result> SendAsync(string entry, string user, HttpMethod method, string path,
        object? body = null, string workspace = "test")
    {
        int status;
        byte[] content;

        if (entry == Ui)
        {
            var client = _factory.Services.GetRequiredService<GuardedPrefectClient>();
            var response = await client.SendAsync(Users[user].User, workspace, method, path, body, CancellationToken.None);
            (status, content) = (response.StatusCode, response.Body);
        }
        else
        {
            using var client = _factory.CreateClientWithKey(Users[user].ApiKey);
            using var request = new HttpRequestMessage(method, $"/api/workspaces/{workspace}/{path}");
            if (body is not null)
                request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request);
            (status, content) = ((int)response.StatusCode, await response.Content.ReadAsByteArrayAsync());
        }

        return new Result(status, content.Length == 0 ? default : JsonDocument.Parse(content).RootElement.Clone());
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Lists_are_restricted_to_the_user_scope(string entry)
    {
        RequirePrefect();

        // Tentative d'élargissement : demander un déploiement interdit en "or_".
        var result = await SendAsync(entry, "alice", HttpMethod.Post, "deployments/filter",
            new { deployments = new { @operator = "or_", id = new { any_ = new[] { D.Internal, D.FinanceDaily } } } });

        Assert.Equal(200, result.StatusCode);
        Assert.Equal([D.FinanceDaily], result.Body.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Paginated_runs_are_restricted_to_the_user_scope(string entry)
    {
        RequirePrefect();

        // Corps de la page Runs (RunQuery) : demander un déploiement interdit ne l'ouvre pas.
        var result = await SendAsync(entry, "alice", HttpMethod.Post, "flow_runs/paginate", new
        {
            page = 1,
            limit = 200,
            sort = "EXPECTED_START_TIME_DESC",
            deployments = new { id = new { any_ = new[] { D.Internal, D.FinanceDaily } } },
        });

        Assert.Equal(200, result.StatusCode);
        var ids = result.Body.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(D.RunDaily, ids);
        Assert.DoesNotContain(D.RunInternal, ids);
        Assert.Equal(ids.Count, result.Body.GetProperty("count").GetInt32());
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Paginated_deployments_are_restricted_to_the_user_scope(string entry)
    {
        RequirePrefect();

        async Task<(Guid[] Ids, int Count, int Pages)> PageAsync(DeploymentQuery query)
        {
            var result = await SendAsync(entry, "alice", HttpMethod.Post, "deployments/paginate", query.ToPaginateBody());
            Assert.Equal(200, result.StatusCode);
            return (result.Body.GetProperty("results").EnumerateArray().Select(d => d.GetProperty("id").GetGuid()).ToArray(),
                result.Body.GetProperty("count").GetInt32(), result.Body.GetProperty("pages").GetInt32());
        }

        // Corps de la page Flux (DeploymentQuery). Le flux Etl contient aussi Internal, hors de la portée d'alice : ni listé, ni compté.
        var query = new DeploymentQuery(D.EtlFlowName, [], DeploymentQuery.DefaultSort, 1, 1);
        var first = await PageAsync(query);
        Assert.Equal([D.FinanceDaily], first.Ids);
        Assert.Equal((2, 2), (first.Count, first.Pages));
        Assert.Equal([D.FinanceMonthly], (await PageAsync(query with { Page = 2 })).Ids);

        Assert.Equal([D.FinanceMonthly], (await PageAsync(query with { Search = "MONTH", PageSize = 25 })).Ids);
        Assert.Equal([D.FinanceMonthly], (await PageAsync(query with { Search = "", Tags = [D.FinanceTag, "other"], PageSize = 25 })).Ids);
        Assert.Empty((await PageAsync(query with { Search = "internal", PageSize = 25 })).Ids);
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Objects_outside_scope_are_not_found(string entry)
    {
        RequirePrefect();

        var result = await SendAsync(entry, "alice", HttpMethod.Get, $"deployments/{D.Payroll}");

        Assert.Equal(404, result.StatusCode);
        Assert.Equal("Deployment not found.", result.Detail);
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Responses_are_checked_after_the_call(string entry)
    {
        RequirePrefect();

        // Un run se lit par son id : la gateway vérifie dans la réponse qu'il appartient à un déploiement autorisé.
        Assert.Equal(200, (await SendAsync(entry, "alice", HttpMethod.Get, $"flow_runs/{D.RunDaily}")).StatusCode);

        var hidden = await SendAsync(entry, "alice", HttpMethod.Get, $"flow_runs/{D.RunPayroll}");
        Assert.Equal(404, hidden.StatusCode);
        Assert.Equal("Flow run not found.", hidden.Detail);
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Launch_requires_the_run_right_and_records_the_user(string entry)
    {
        RequirePrefect();

        var forbidden = await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsViewOnly}/create_flow_run", new { });
        Assert.Equal(403, forbidden.StatusCode);
        Assert.Equal("You are not allowed to run this deployment.", forbidden.Detail);

        var launched = await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsLaunch}/create_flow_run", new { });
        Assert.Equal(201, launched.StatusCode);
        Assert.Equal("dave", launched.Body.GetProperty("created_by").GetProperty("display_value").GetString());

        // « Mes exécutions » le retrouve pour dave, pas pour un autre utilisateur.
        var runId = launched.Body.GetProperty("id").GetGuid();
        async Task<bool> IsMineAsync(string mine)
        {
            var query = new RunQuery("", [], [D.OpsLaunch], [], RunPeriod.LastWeek, mine, RunQuery.DefaultSort, 1, 200);
            var page = await SendAsync(entry, "dave", HttpMethod.Post, "flow_runs/paginate", query.ToPaginateBody(DateTimeOffset.UtcNow.AddMinutes(1)));
            Assert.Equal(200, page.StatusCode);
            return page.Body.GetProperty("results").EnumerateArray().Any(r => r.GetProperty("id").GetGuid() == runId);
        }
        Assert.True(await IsMineAsync("dave"));
        Assert.False(await IsMineAsync("alice"));
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task Pause_and_resume_require_the_run_right(string entry)
    {
        RequirePrefect();

        var forbidden = await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsViewOnly}/pause_deployment");
        Assert.Equal(403, forbidden.StatusCode);
        Assert.Equal("You are not allowed to pause or resume this deployment.", forbidden.Detail);

        var hidden = await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsHidden}/pause_deployment");
        Assert.Equal(404, hidden.StatusCode);

        try
        {
            Assert.Equal(200, (await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsLaunch}/pause_deployment")).StatusCode);
            var paused = await SendAsync(entry, "dave", HttpMethod.Get, $"deployments/{D.OpsLaunch}");
            Assert.True(paused.Body.GetProperty("paused").GetBoolean());
        }
        finally
        {
            Assert.Equal(200, (await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsLaunch}/resume_deployment")).StatusCode);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(Entries))]
    public async Task State_changes_require_the_matching_right(string entry)
    {
        RequirePrefect();
        var launched = await SendAsync(entry, "dave", HttpMethod.Post, $"deployments/{D.OpsRunOnly}/create_flow_run", new { });
        var runId = launched.Body.GetProperty("id").GetGuid();

        // run-only : ni annulation ni état forcé (403) ; le retry est permis mais le run n'est pas terminé (409).
        var cancel = await SendAsync(entry, "dave", HttpMethod.Post, $"flow_runs/{runId}/set_state", new { state = new { type = "CANCELLING" } });
        Assert.Equal(403, cancel.StatusCode);
        Assert.Equal("You are not allowed to cancel this flow run.", cancel.Detail);

        var forced = await SendAsync(entry, "dave", HttpMethod.Post, $"flow_runs/{runId}/set_state", new { state = new { type = "COMPLETED" } });
        Assert.Equal(403, forced.StatusCode);
        Assert.Equal("You are not allowed to change the state of this flow run.", forced.Detail);

        var retry = await SendAsync(entry, "dave", HttpMethod.Post, $"flow_runs/{runId}/set_state",
            new { state = new { type = "SCHEDULED", name = "AwaitingRetry" }, force = true });
        Assert.Equal(409, retry.StatusCode);
        Assert.Equal("Only a finished flow run can be retried or have its state changed.", retry.Detail);

        // Run invisible : même 404 quelle que soit l'action.
        var hidden = await SendAsync(entry, "dave", HttpMethod.Post, $"flow_runs/{D.RunOpsHidden}/set_state", new { state = new { type = "COMPLETED" } });
        Assert.Equal(404, hidden.StatusCode);
        Assert.Equal("Flow run not found.", hidden.Detail);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Routes_outside_the_catalog_are_refused(string entry)
    {
        var result = await SendAsync(entry, "alice", HttpMethod.Delete, $"deployments/{Guid.NewGuid()}");

        Assert.Equal(403, result.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Unknown_workspaces_and_users_without_rights_get_not_found(string entry)
    {
        var unknown = await SendAsync(entry, "alice", HttpMethod.Post, "deployments/filter", new { }, workspace: "nope");
        Assert.Equal(404, unknown.StatusCode);
        Assert.Equal("Workspace not found.", unknown.Detail);

        var noRights = await SendAsync(entry, "carol", HttpMethod.Post, "deployments/filter", new { });
        Assert.Equal(404, noRights.StatusCode);
        Assert.Equal("Workspace not found.", noRights.Detail);
    }
}
