using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Lancement, annulation, retry et état forcé de runs contre un vrai Prefect (voir PrefectTestData, flux Ops) :
/// dave peut tout faire sur "launch" (Run, Cancel, ChangeState), seulement lancer "run-only", seulement voir "view-only" ;
/// "hidden" lui est invisible.
/// </summary>
[Collection(PrefectCollection.Name)]
public sealed class ActionTests : IDisposable
{
    private readonly PrefectServerFixture _prefect;
    private readonly GatewayFactory _factory;
    private PrefectTestData D => _prefect.Data;

    public ActionTests(PrefectServerFixture prefect)
    {
        _prefect = prefect;
        _factory = new GatewayFactory(prefect);
    }

    public void Dispose() => _factory.Dispose();

    private void RequirePrefect() => Skip.If(_prefect.SkipReason is not null, _prefect.SkipReason);

    private HttpClient Dave => _factory.CreateClientWithKey(GatewayFactory.DaveKey);

    private static string Url(string path) => $"/api/workspaces/test/{path}";

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string json) =>
        client.PostAsync(Url(path), new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    /// <summary>Lecture directe sur Prefect avec l'auth string admin, pour vérifier l'effet réel d'une action.</summary>
    private async Task<JsonElement> ReadRunAsAdminAsync(Guid runId)
    {
        using var admin = new HttpClient { BaseAddress = _prefect.ApiUrl };
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(_prefect.AuthString)));
        return await admin.GetFromJsonAsync<JsonElement>($"flow_runs/{runId}");
    }

    private async Task<Guid> LaunchAsync(Guid deploymentId)
    {
        var response = await PostAsync(Dave, $"deployments/{deploymentId}/create_flow_run", "{}");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>Corps de run_deployment() du client Python 3.9.1, champs dangereux à leur valeur par défaut.</summary>
    private static string PythonRunBody(string? extraTag = null) => Json(new
    {
        parameters = new { day = "2026-12-18" },
        context = new { },
        state = new
        {
            type = "SCHEDULED", name = "Scheduled", message = (string?)null, data = (object?)null,
            state_details = new { scheduled_time = DateTimeOffset.UtcNow.ToString("O"), traceparent = (string?)null },
        },
        tags = extraTag is null ? Array.Empty<string>() : [extraTag],
        name = (string?)null,
        idempotency_key = (string?)null,
        parent_task_run_id = (Guid?)null,
        job_variables = (object?)null,
        labels = new { },
    });

    // ---------------- Lancement ----------------

    [SkippableFact]
    public async Task Run_is_created_with_its_author_and_requested_parameters()
    {
        RequirePrefect();

        var response = await PostAsync(Dave, $"deployments/{D.OpsLaunch}/create_flow_run", PythonRunBody("manual"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var run = await ReadRunAsAdminAsync((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Equal(D.OpsLaunch, run.GetProperty("deployment_id").GetGuid());
        Assert.Equal("2026-12-18", run.GetProperty("parameters").GetProperty("day").GetString());
        Assert.Equal("SCHEDULED", run.GetProperty("state_type").GetString());
        var tags = run.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToArray();
        Assert.Contains("manual", tags);
        Assert.DoesNotContain(tags, t => t!.StartsWith("gw-user:"));
        Assert.Equal("dave", run.GetProperty("created_by").GetProperty("display_value").GetString());
    }

    [SkippableFact]
    public async Task Client_cannot_forge_the_author_with_headers()
    {
        RequirePrefect();
        using var client = _factory.CreateClientWithKey(GatewayFactory.DaveKey);
        foreach (var (name, value) in PrefectCreator.HeadersFor("alice"))
            client.DefaultRequestHeaders.Add(name, value);

        var response = await PostAsync(client, $"deployments/{D.OpsLaunch}/create_flow_run", "{}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var createdBy = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created_by");
        Assert.Equal("dave", createdBy.GetProperty("display_value").GetString());
        Assert.Equal(PrefectCreator.IdFor("dave"), createdBy.GetProperty("id").GetGuid());
    }

    [SkippableFact]
    public async Task Run_permission_is_checked_per_deployment()
    {
        RequirePrefect();

        // Droit Run seul : suffisant pour lancer.
        await LaunchAsync(D.OpsRunOnly);

        // Visible sans droit Run : 403 explicite.
        var viewOnly = await PostAsync(Dave, $"deployments/{D.OpsViewOnly}/create_flow_run", "{}");
        Assert.Equal(HttpStatusCode.Forbidden, viewOnly.StatusCode);
        Assert.Equal("You are not allowed to run this deployment.", await DetailAsync(viewOnly));

        // Invisible ou inexistant : même 404.
        foreach (var id in new[] { D.OpsHidden, D.FinanceDaily, Guid.NewGuid() })
        {
            var hidden = await PostAsync(Dave, $"deployments/{id}/create_flow_run", "{}");
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            Assert.Equal("Deployment not found.", await DetailAsync(hidden));
        }

        // alice voit FinanceDaily mais n'a que View.
        var alice = await PostAsync(_factory.CreateClientWithKey(GatewayFactory.AliceKey),
            $"deployments/{D.FinanceDaily}/create_flow_run", "{}");
        Assert.Equal(HttpStatusCode.Forbidden, alice.StatusCode);
    }

    [SkippableFact]
    public async Task Dangerous_run_options_are_refused_before_reaching_prefect()
    {
        RequirePrefect();

        foreach (var body in new[]
                 {
                     Json(new { job_variables = new { image = "evil:latest" } }),
                     Json(new { work_queue_name = "admin-queue" }),
                     Json(new { tags = new[] { "gw-user:alice" } }),
                     Json(new { state = new { type = "RUNNING" } }),
                     Json(new { enforce_parameter_schema = false }),
                 })
        {
            var response = await PostAsync(Dave, $"deployments/{D.OpsLaunch}/create_flow_run", body);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
    }

    [SkippableFact]
    public async Task Prefect_still_validates_parameters()
    {
        RequirePrefect();

        var response = await PostAsync(Dave, $"deployments/{D.OpsLaunch}/create_flow_run",
            Json(new { parameters = new { day = 42 } }));

        Assert.False(response.IsSuccessStatusCode);
        Assert.InRange((int)response.StatusCode, 400, 499);
    }

    // ---------------- Annulation ----------------

    [SkippableFact]
    public async Task Granted_run_can_be_cancelled()
    {
        RequirePrefect();
        var runId = await LaunchAsync(D.OpsLaunch);

        // Forme envoyée par la CLI "prefect flow-run cancel" : flow_run_id = run visé, transition_id aléatoire.
        var response = await PostAsync(Dave, $"flow_runs/{runId}/set_state", Json(new
        {
            state = new
            {
                type = "CANCELLING", name = "Cancelling", message = "stop", data = (object?)null,
                state_details = new { flow_run_id = runId, task_run_id = (Guid?)null, transition_id = Guid.NewGuid(), deferred = false },
            },
            force = false,
        }));

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        // Run planifié sans infrastructure : Prefect répond REJECT mais passe directement le run à CANCELLED.
        // Run en cours : ACCEPT, état CANCELLING, puis le worker termine l'infrastructure.
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(result.GetProperty("status").GetString(), new[] { "ACCEPT", "REJECT" });
        Assert.Contains((await ReadRunAsAdminAsync(runId)).GetProperty("state_type").GetString(), new[] { "CANCELLING", "CANCELLED" });

        // Une seconde annulation est sans effet (ABORT : état terminal).
        var again = await PostAsync(Dave, $"flow_runs/{runId}/set_state", Json(new { state = new { type = "CANCELLING" } }));
        Assert.True(again.IsSuccessStatusCode);
        Assert.Equal("CANCELLED", (await ReadRunAsAdminAsync(runId)).GetProperty("state_type").GetString());
    }

    [SkippableFact]
    public async Task Only_allowed_state_changes_reach_prefect()
    {
        RequirePrefect();
        var runId = await LaunchAsync(D.OpsLaunch);

        // Corps refusés quel que soit l'état du run (422).
        foreach (var body in new[]
                 {
                     Json(new { state = new { type = "CANCELLING", state_details = new { flow_run_id = D.RunOpsHidden } } }),
                     Json(new { state = new { type = "CANCELLING" }, force = true }),
                     Json(new { state = new { type = "RUNNING" } }),
                     Json(new { state = new { type = "SCHEDULED" } }),
                 })
        {
            var response = await PostAsync(Dave, $"flow_runs/{runId}/set_state", body);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }

        // Retry et état forcé d'un run pas encore terminé (409) : la gateway ne force jamais un run vivant.
        foreach (var body in new[]
                 {
                     Json(new { state = new { type = "COMPLETED" }, force = true }),
                     Json(new { state = new { type = "SCHEDULED", name = "AwaitingRetry" }, force = true }),
                 })
        {
            var response = await PostAsync(Dave, $"flow_runs/{runId}/set_state", body);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }

        Assert.Equal("SCHEDULED", (await ReadRunAsAdminAsync(runId)).GetProperty("state_type").GetString());
    }

    /// <summary>Lance un run de "launch" puis l'annule : run terminé (CANCELLED) sans worker.</summary>
    private async Task<Guid> FinishedRunAsync()
    {
        var runId = await LaunchAsync(D.OpsLaunch);
        var cancel = await PostAsync(Dave, $"flow_runs/{runId}/set_state", Json(new { state = new { type = "CANCELLING" } }));
        Assert.True(cancel.IsSuccessStatusCode);
        Assert.Equal("CANCELLED", (await ReadRunAsAdminAsync(runId)).GetProperty("state_type").GetString());
        return runId;
    }

    [SkippableFact]
    public async Task Finished_run_can_be_retried()
    {
        RequirePrefect();
        var runId = await FinishedRunAsync();

        // Corps du bouton Retry de l'interface Prefect.
        var response = await PostAsync(Dave, $"flow_runs/{runId}/set_state", Json(new
        {
            state = new { type = "SCHEDULED", name = "AwaitingRetry", message = "Retry from the UI" },
            force = true,
        }));

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal("ACCEPT", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var run = await ReadRunAsAdminAsync(runId);
        Assert.Equal("SCHEDULED", run.GetProperty("state_type").GetString());
        Assert.Equal("AwaitingRetry", run.GetProperty("state_name").GetString());
        Assert.Equal("Retry from the UI (Retry par dave via PrefectGateway)", run.GetProperty("state").GetProperty("message").GetString());
    }

    [SkippableFact]
    public async Task Finished_run_state_can_be_forced()
    {
        RequirePrefect();
        var runId = await FinishedRunAsync();

        var response = await PostAsync(Dave, $"flow_runs/{runId}/set_state", Json(new { state = new { type = "COMPLETED", message = "Traité à la main" } }));

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var run = await ReadRunAsAdminAsync(runId);
        Assert.Equal("COMPLETED", run.GetProperty("state_type").GetString());
        Assert.Equal("Traité à la main (État forcé par dave via PrefectGateway)", run.GetProperty("state").GetProperty("message").GetString());
    }

    [SkippableFact]
    public async Task Cancel_permission_is_checked_per_deployment()
    {
        RequirePrefect();
        var cancelBody = Json(new { state = new { type = "CANCELLING" } });

        // Run sans Cancel : dave voit le run qu'il a lancé mais ne peut pas l'annuler.
        var runOnly = await LaunchAsync(D.OpsRunOnly);
        var forbidden = await PostAsync(Dave, $"flow_runs/{runOnly}/set_state", cancelBody);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("You are not allowed to cancel this flow run.", await DetailAsync(forbidden));

        // Run invisible, run sans déploiement, run inexistant : même 404.
        foreach (var id in new[] { D.RunOpsHidden, D.RunAdhoc, Guid.NewGuid() })
        {
            var hidden = await PostAsync(Dave, $"flow_runs/{id}/set_state", cancelBody);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            Assert.Equal("Flow run not found.", await DetailAsync(hidden));
        }

        Assert.Equal("SCHEDULED", (await ReadRunAsAdminAsync(runOnly)).GetProperty("state_type").GetString());
        Assert.Equal("SCHEDULED", (await ReadRunAsAdminAsync(D.RunOpsHidden)).GetProperty("state_type").GetString());
    }
}
