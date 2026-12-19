using System.Text;
using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Core.Filtering;

namespace WurthFrance.PrefectGateway.UnitTests.Filtering;

public class PrefectActionRewriterTests
{
    private static JsonObject Create(string json, string user = "alice") =>
        JsonNode.Parse(PrefectActionRewriter.RewriteCreateFlowRun(Encoding.UTF8.GetBytes(json), user))!.AsObject();

    private const string RunId = "6b7edc73-41c6-4c63-9239-d06f862245ed";

    private static StateChangeRequest SetState(string json, string user = "alice") =>
        PrefectActionRewriter.RewriteSetFlowRunState(Encoding.UTF8.GetBytes(json), Guid.Parse(RunId), user);

    private static JsonObject Cancel(string json)
    {
        var change = SetState(json);
        Assert.Equal(FlowRunStateChange.Cancel, change.Kind);
        return JsonNode.Parse(change.Body)!.AsObject();
    }

    private static string[] Tags(JsonObject body) => body["tags"]!.AsArray().Select(t => t!.GetValue<string>()).ToArray();

    // ---------------- create_flow_run ----------------

    /// <summary>Corps envoyé par run_deployment() du client Python 3.9.1 (valeurs par défaut).</summary>
    private const string PythonClientBody = """
        {
          "parameters": {"day": "2026-12-18", "nested": {"a": [1, 2]}},
          "context": {},
          "state": {"type": "SCHEDULED", "name": "Scheduled", "message": null,
                    "state_details": {"scheduled_time": "2026-12-18T21:05:33.860333Z", "traceparent": null}, "data": null},
          "tags": [],
          "name": null,
          "idempotency_key": null,
          "parent_task_run_id": null,
          "job_variables": null,
          "labels": {}
        }
        """;

    [Fact]
    public void Python_client_body_is_accepted_and_rebuilt()
    {
        var body = Create(PythonClientBody);

        Assert.Equal("2026-12-18", body["parameters"]!["day"]!.GetValue<string>());
        Assert.Equal(2, body["parameters"]!["nested"]!["a"]!.AsArray().Count);
        Assert.Equal("SCHEDULED", body["state"]!["type"]!.GetValue<string>());
        Assert.Equal("2026-12-18T21:05:33.860333Z", body["state"]!["state_details"]!["scheduled_time"]!.GetValue<string>());
        Assert.Equal(["gw-user:alice"], Tags(body));

        // Les champs neutres ne sont pas retransmis.
        foreach (var removed in new[] { "context", "parent_task_run_id", "job_variables", "labels", "work_queue_name" })
            Assert.False(body.ContainsKey(removed), removed);
    }

    [Fact]
    public void Empty_body_creates_a_tagged_run()
    {
        var body = Create("{}", "bob");

        Assert.Equal(["gw-user:bob"], Tags(body));
        Assert.Single(body);
    }

    [Fact]
    public void Client_tags_are_kept_deduplicated_and_the_author_tag_is_appended()
    {
        var body = Create("""{"tags": ["daily", "manual", "daily"], "name": "my-run", "idempotency_key": "k1"}""");

        Assert.Equal(["daily", "manual", "gw-user:alice"], Tags(body));
        Assert.Equal("my-run", body["name"]!.GetValue<string>());
        Assert.Equal("k1", body["idempotency_key"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{"tags": ["gw-user:bob"]}""")]              // usurpation de l'auteur
    [InlineData("""{"tags": ["GW-USER:bob"]}""")]
    [InlineData("""{"job_variables": {"image": "evil:latest"}}""")]
    [InlineData("""{"job_variables": {"command": "rm -rf /"}}""")]
    [InlineData("""{"work_queue_name": "admin-queue"}""")]
    [InlineData("""{"parent_task_run_id": "aaaaaaaa-0000-0000-0000-000000000001"}""")]
    [InlineData("""{"context": {"x": 1}}""")]
    [InlineData("""{"empirical_policy": {"retries": 100}}""")]
    [InlineData("""{"infrastructure_document_id": "aaaaaaaa-0000-0000-0000-000000000001"}""")]
    [InlineData("""{"enforce_parameter_schema": false}""")]    // désactiver la validation des paramètres
    [InlineData("""{"labels": {"team": "x"}}""")]
    [InlineData("""{"state": {"type": "RUNNING"}}""")]         // créer un run dans un état forgé
    [InlineData("""{"state": {"type": "COMPLETED"}}""")]
    [InlineData("""{"state": {"type": "scheduled"}}""")]       // casse
    [InlineData("""{"state": {"type": "SCHEDULED", "data": {"x": 1}}}""")]
    [InlineData("""{"state": {"type": "SCHEDULED", "state_details": {"flow_run_id": "aaaaaaaa-0000-0000-0000-000000000001"}}}""")]
    [InlineData("""{"state": {"type": "SCHEDULED", "state_details": {"scheduled_time": "not-a-date"}}}""")]
    [InlineData("""{"state": {"type": "SCHEDULED", "extra": 1}}""")]
    [InlineData("""{"unknown_field": 1}""")]
    [InlineData("""{"parameters": [1, 2]}""")]
    [InlineData("""{"tags": "daily"}""")]
    [InlineData("""{"tags": [1]}""")]
    [InlineData("""{"name": 42}""")]
    [InlineData("""{"tags": [], "tags": ["gw-user:bob"]}""")]  // clé dupliquée
    public void Dangerous_or_unexpected_create_fields_are_rejected(string json)
    {
        Assert.Throws<FilterRejectedException>(() => Create(json));
    }

    [Fact]
    public void Enforcing_parameter_schema_is_allowed()
    {
        Assert.True(Create("""{"enforce_parameter_schema": true}""")["enforce_parameter_schema"]!.GetValue<bool>());
    }

    [Fact]
    public void Telemetry_label_is_kept()
    {
        var body = Create("""{"labels": {"__OTEL_TRACEPARENT": "00-abc-def-01"}}""");

        Assert.Equal("00-abc-def-01", body["labels"]!["__OTEL_TRACEPARENT"]!.GetValue<string>());
    }

    [Fact]
    public void Too_many_tags_are_rejected()
    {
        var tags = string.Join(",", Enumerable.Range(0, 60).Select(i => $"\"t{i}\""));

        Assert.Throws<FilterRejectedException>(() => Create($"{{\"tags\": [{tags}]}}"));
    }

    // ---------------- set_state (annulation) ----------------

    /// <summary>
    /// Corps envoyé par set_flow_run_state(id, State(type=CANCELLING)) (CLI "prefect flow-run cancel") :
    /// state_details complet, flow_run_id = run visé, transition_id aléatoire.
    /// </summary>
    private const string PythonCancelBody = """
        {
          "state": {"type": "CANCELLING", "name": "Cancelling", "message": "Cancelled from the CLI", "data": null,
                    "state_details": {"flow_run_id": "6b7edc73-41c6-4c63-9239-d06f862245ed", "task_run_id": null, "child_flow_run_id": null,
                                      "scheduled_time": null, "cache_key": null, "cache_expiration": null,
                                      "deferred": false, "untrackable_result": false, "pause_timeout": null,
                                      "pause_reschedule": false, "pause_key": null, "run_input_keyset": null,
                                      "refresh_cache": null, "retriable": null, "transition_id": "0f8fad5b-d9cb-469f-a165-70867728950e",
                                      "task_parameters_id": null, "traceparent": null}},
          "force": false
        }
        """;

    [Fact]
    public void Python_cancel_body_is_accepted_and_rebuilt()
    {
        var body = Cancel(PythonCancelBody);

        Assert.Equal("CANCELLING", body["state"]!["type"]!.GetValue<string>());
        Assert.Equal("Cancelled from the CLI", body["state"]!["message"]!.GetValue<string>());
        Assert.False(body["force"]!.GetValue<bool>());
        var details = body["state"]!["state_details"]!.AsObject();
        Assert.Equal(RunId, details["flow_run_id"]!.GetValue<string>());
        Assert.Equal("0f8fad5b-d9cb-469f-a165-70867728950e", details["transition_id"]!.GetValue<string>());
        Assert.Equal(2, details.Count); // les détails vides ne sont pas retransmis
    }

    [Fact]
    public void Minimal_cancel_body_is_accepted()
    {
        var body = Cancel("""{"state": {"type": "CANCELLING"}}""");

        Assert.Equal("CANCELLING", body["state"]!["type"]!.GetValue<string>());
        Assert.False(body["force"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"state": null}""")]
    [InlineData("""{"state": {"type": "CANCELLING"}, "force": true}""")]
    [InlineData("""{"state": {"type": "CANCELLING"}, "force": "yes"}""")]
    [InlineData("""{"state": {"type": "CANCELLING", "state_details": {"scheduled_time": "2026-12-18T00:00:00Z"}}}""")]
    [InlineData("""{"state": {"type": "CANCELLING", "state_details": {"deferred": true}}}""")]
    [InlineData("""{"state": {"type": "CANCELLING", "data": "x"}}""")]
    [InlineData("""{"state": {"type": "CANCELLING"}, "extra": 1}""")]
    [InlineData("""{"state": {"type": "CANCELLING", "state_details": {"flow_run_id": "aaaaaaaa-0000-0000-0000-000000000001"}}}""")] // autre run
    [InlineData("""{"state": {"type": "CANCELLING", "state_details": {"flow_run_id": "not-a-uuid"}}}""")]
    [InlineData("""{"state": {"type": "CANCELLING", "state_details": {"transition_id": "x"}}}""")]
    [InlineData("""{"state": {"type": "CANCELLING", "state_details": {"task_run_id": "aaaaaaaa-0000-0000-0000-000000000001"}}}""")]
    public void Malformed_cancellation_is_rejected(string json)
    {
        Assert.Throws<FilterRejectedException>(() => SetState(json));
    }

    // ---------------- set_state (retry, état forcé) ----------------

    [Fact]
    public void Retry_is_forced_and_signed_with_the_gateway_user()
    {
        // Corps de l'interface Prefect (bouton Retry).
        var change = SetState("""{"state": {"type": "SCHEDULED", "name": "AwaitingRetry", "message": "Retry from the UI"}, "force": true}""", "gautier");
        var body = JsonNode.Parse(change.Body)!.AsObject();

        Assert.Equal(FlowRunStateChange.Retry, change.Kind);
        Assert.Equal("SCHEDULED", body["state"]!["type"]!.GetValue<string>());
        Assert.Equal("AwaitingRetry", body["state"]!["name"]!.GetValue<string>());
        Assert.Equal("Retry from the UI (Retry par gautier via PrefectGateway)", body["state"]!["message"]!.GetValue<string>());
        Assert.True(body["force"]!.GetValue<bool>());
    }

    [Fact]
    public void Retry_keeps_a_scheduled_time()
    {
        var change = SetState("""{"state": {"type": "SCHEDULED", "name": "AwaitingRetry", "state_details": {"scheduled_time": "2026-12-20T08:00:00Z"}}}""");
        var body = JsonNode.Parse(change.Body)!.AsObject();

        Assert.Equal("2026-12-20T08:00:00Z", body["state"]!["state_details"]!["scheduled_time"]!.GetValue<string>());
        Assert.Equal("Retry par alice via PrefectGateway", body["state"]!["message"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("COMPLETED")]
    [InlineData("FAILED")]
    [InlineData("CANCELLED")]
    [InlineData("CRASHED")]
    public void Terminal_states_are_forced_and_signed(string type)
    {
        var change = SetState($$"""{"state": {"type": "{{type}}", "message": "Relancé à la main"}, "force": false}""", "gautier");
        var body = JsonNode.Parse(change.Body)!.AsObject();

        Assert.Equal(FlowRunStateChange.ForceState, change.Kind);
        Assert.Equal(type, body["state"]!["type"]!.GetValue<string>());
        Assert.Equal("Relancé à la main (État forcé par gautier via PrefectGateway)", body["state"]!["message"]!.GetValue<string>());
        Assert.True(body["force"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("""{"state": {"type": "SCHEDULED"}}""")]                          // replanifier sans retry
    [InlineData("""{"state": {"type": "SCHEDULED", "name": "Late"}}""")]
    [InlineData("""{"state": {"type": "RUNNING"}}""")]
    [InlineData("""{"state": {"type": "PENDING"}}""")]
    [InlineData("""{"state": {"type": "PAUSED"}}""")]
    [InlineData("""{"state": {"type": "completed"}}""")]
    [InlineData("""{"state": {"type": "COMPLETED", "data": {"result": 1}}}""")]  // résultat forgé
    [InlineData("""{"state": {"type": "COMPLETED", "state_details": {"scheduled_time": "2026-12-18T00:00:00Z"}}}""")]
    [InlineData("""{"state": {"type": "FAILED"}, "force": "yes"}""")]
    public void Other_state_changes_are_rejected(string json)
    {
        Assert.Throws<FilterRejectedException>(() => SetState(json));
    }
}
