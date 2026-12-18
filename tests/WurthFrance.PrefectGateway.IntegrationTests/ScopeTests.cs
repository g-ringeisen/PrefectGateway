using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Portée des lectures contre un vrai Prefect (voir PrefectTestData) :
/// alice voit FinanceDaily et FinanceMonthly (flux Etl) ; bob voit Payroll (flux Hr).
/// Internal (flux Etl, sans tag) et le run ad hoc (sans déploiement) ne sont visibles par personne.
/// </summary>
[Collection(PrefectCollection.Name)]
public sealed class ScopeTests : IDisposable
{
    private readonly PrefectServerFixture _prefect;
    private readonly GatewayFactory _factory;
    private PrefectTestData D => _prefect.Data;

    public ScopeTests(PrefectServerFixture prefect)
    {
        _prefect = prefect;
        _factory = new GatewayFactory(prefect);
    }

    public void Dispose() => _factory.Dispose();

    private void RequirePrefect() => Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

    private HttpClient Alice => _factory.CreateClientWithKey(GatewayFactory.AliceKey);
    private HttpClient Bob => _factory.CreateClientWithKey(GatewayFactory.BobKey);

    private static string Url(string path) => $"/api/workspaces/test/{path}";

    private static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, string json) =>
        await client.PostAsync(Url(path), new StringContent(json, Encoding.UTF8, "application/json"));

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static async Task<Guid[]> IdsAsync(HttpResponseMessage response, string property = "id")
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = json.ValueKind == JsonValueKind.Array ? json : json.GetProperty("results");
        return items.EnumerateArray().Select(e => e.GetProperty(property).GetGuid()).Order().ToArray();
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    // ---------------- Déploiements ----------------

    [SkippableFact]
    public async Task Deployments_filter_returns_only_granted_deployments()
    {
        RequirePrefect();

        Assert.Equal(new[] { D.FinanceDaily, D.FinanceMonthly }.Order(), await IdsAsync(await PostJsonAsync(Alice, "deployments/filter", "{}")));
        Assert.Equal([D.Payroll], await IdsAsync(await PostJsonAsync(Bob, "deployments/filter", "{}")));
    }

    [SkippableFact]
    public async Task Deployments_filter_cannot_be_widened_by_the_client()
    {
        RequirePrefect();

        // Tentatives : demander un id interdit, passer en "or_", ajouter un critère toujours vrai.
        var json = Json(new { deployments = new { @operator = "or_", id = new { any_ = new[] { D.Internal, D.Payroll } }, name = new { like_ = "%" } } });

        Assert.Empty(await IdsAsync(await PostJsonAsync(Alice, "deployments/filter", json)));
    }

    [SkippableFact]
    public async Task Deployments_count_and_paginate_are_scoped()
    {
        RequirePrefect();

        var count = await PostJsonAsync(Alice, "deployments/count", "{}");
        Assert.Equal(2, await count.Content.ReadFromJsonAsync<int>());

        Assert.Equal(new[] { D.FinanceDaily, D.FinanceMonthly }.Order(), await IdsAsync(await PostJsonAsync(Alice, "deployments/paginate", "{}")));
    }

    [SkippableFact]
    public async Task Deployment_by_id_or_name_is_hidden_outside_scope()
    {
        RequirePrefect();

        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"deployments/{D.FinanceDaily}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"deployments/name/{D.EtlFlowName}/daily"))).StatusCode);

        foreach (var path in new[]
                 {
                     $"deployments/{D.Internal}",
                     $"deployments/{Guid.NewGuid()}", // inexistant : même réponse
                     $"deployments/name/{D.EtlFlowName}/internal",
                     $"deployments/name/{D.HrFlowName}/payroll",
                 })
        {
            var response = await Alice.GetAsync(Url(path));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("Deployment not found.", await DetailAsync(response));
        }
    }

    // ---------------- Flux ----------------

    [SkippableFact]
    public async Task Flows_are_visible_through_a_granted_deployment_only()
    {
        RequirePrefect();

        Assert.Equal([D.EtlFlow], await IdsAsync(await PostJsonAsync(Alice, "flows/filter", "{}")));
        Assert.Equal([D.HrFlow], await IdsAsync(await PostJsonAsync(Bob, "flows/filter", "{}")));

        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"flows/{D.EtlFlow}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"flows/name/{D.EtlFlowName}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync(Url($"flows/{D.HrFlow}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync(Url($"flows/name/{D.HrFlowName}"))).StatusCode);
    }

    // ---------------- Flow runs ----------------

    [SkippableFact]
    public async Task Flow_runs_are_limited_to_granted_deployments()
    {
        RequirePrefect();

        Assert.Equal([D.RunDaily], await IdsAsync(await PostJsonAsync(Alice, "flow_runs/filter", "{}")));
        Assert.Equal([D.RunPayroll], await IdsAsync(await PostJsonAsync(Bob, "flow_runs/filter", "{}")));

        // Demander explicitement des runs interdits (même flux, autre déploiement / sans déploiement).
        var json = Json(new { flow_runs = new { id = new { any_ = new[] { D.RunInternal, D.RunAdhoc } } }, flows = new { id = new { any_ = new[] { D.EtlFlow } } } });
        Assert.Empty(await IdsAsync(await PostJsonAsync(Alice, "flow_runs/filter", json)));

        var count = await PostJsonAsync(Alice, "flow_runs/count", "{}");
        Assert.Equal(1, await count.Content.ReadFromJsonAsync<int>());
    }

    [SkippableFact]
    public async Task Flow_run_details_are_hidden_outside_scope()
    {
        RequirePrefect();

        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"flow_runs/{D.RunDaily}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"flow_runs/{D.RunDaily}/graph-v2"))).StatusCode);

        foreach (var path in new[]
                 {
                     $"flow_runs/{D.RunInternal}", $"flow_runs/{D.RunAdhoc}", $"flow_runs/{D.RunPayroll}",
                     $"flow_runs/{D.RunInternal}/graph-v2", $"flow_runs/{D.RunAdhoc}/logs/download",
                 })
        {
            var response = await Alice.GetAsync(Url(path));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("Flow run not found.", await DetailAsync(response));
        }
    }

    [SkippableFact]
    public async Task Response_check_works_even_if_the_client_asks_for_compression()
    {
        RequirePrefect();

        var request = new HttpRequestMessage(HttpMethod.Get, Url($"flow_runs/{D.RunDaily}"));
        request.Headers.AcceptEncoding.ParseAdd("gzip, br");

        var response = await Alice.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(D.RunDaily, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
    }

    // ---------------- Task runs ----------------

    [SkippableFact]
    public async Task Task_runs_follow_their_flow_run()
    {
        RequirePrefect();

        Assert.Equal([D.TaskRunDaily], await IdsAsync(await PostJsonAsync(Alice, "task_runs/filter", "{}")));
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"task_runs/{D.TaskRunDaily}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync(Url($"task_runs/{D.TaskRunInternal}"))).StatusCode);
    }

    // ---------------- Logs ----------------

    [SkippableFact]
    public async Task Logs_are_returned_only_for_granted_runs()
    {
        RequirePrefect();

        var json = Json(new { logs = new { @operator = "or_", flow_run_id = new { any_ = new[] { D.RunDaily, D.RunInternal, D.RunAdhoc } }, level = new { ge_ = 0 } } });
        var response = await PostJsonAsync(Alice, "logs/filter", json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var messages = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Select(l => l.GetProperty("message").GetString()!).ToArray();
        Assert.Equal([$"log-daily-{D.Suffix}"], messages);
    }

    [SkippableFact]
    public async Task Logs_without_explicit_runs_are_refused()
    {
        RequirePrefect();

        var response = await PostJsonAsync(Alice, "logs/filter", """{"logs": {"level": {"ge_": 0}}}""");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [SkippableFact]
    public async Task Logs_of_forbidden_runs_only_give_an_empty_list()
    {
        RequirePrefect();

        var response = await PostJsonAsync(Alice, "logs/filter", Json(new { logs = new { flow_run_id = new { any_ = new[] { D.RunInternal } } } }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength());
    }

    // ---------------- Artefacts ----------------

    [SkippableFact]
    public async Task Artifacts_follow_their_flow_run()
    {
        RequirePrefect();

        Assert.Equal([D.ArtifactDaily], await IdsAsync(await PostJsonAsync(Alice, "artifacts/filter", "{}")));
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"artifacts/{D.ArtifactDaily}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Alice.GetAsync(Url($"artifacts/{D.ArtifactKeyDaily}/latest"))).StatusCode);

        var hidden = await Alice.GetAsync(Url($"artifacts/{D.ArtifactInternal}"));
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal("Artifact not found.", await DetailAsync(hidden));
        Assert.Equal(HttpStatusCode.NotFound, (await Alice.GetAsync(Url($"artifacts/{D.ArtifactKeyInternal}/latest"))).StatusCode);

        var latest = await PostJsonAsync(Alice, "artifacts/latest/filter", "{}");
        Assert.Equal([D.ArtifactDaily], await IdsAsync(latest, "latest_id"));
    }

    // ---------------- Corps de requête ----------------

    [SkippableFact]
    public async Task Malformed_filter_body_is_refused_before_reaching_prefect()
    {
        RequirePrefect();

        // Construit à la main : un sérialiseur ne produirait jamais de clé dupliquée.
        var duplicate = await PostJsonAsync(Alice, "deployments/filter",
            "{\"deployments\": {\"id\": {\"any_\": [\"" + D.FinanceDaily + "\"]}}, \"deployments\": {}}");
        var notJson = await PostJsonAsync(Alice, "deployments/filter", "not json");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, notJson.StatusCode);
    }
}
