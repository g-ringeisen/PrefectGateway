using System.Text;
using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Core.Filtering;

namespace WurthFrance.PrefectGateway.UnitTests.Filtering;

public class PrefectFilterRewriterTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid B = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid Forbidden = Guid.Parse("ffffffff-0000-0000-0000-000000000009");
    private static readonly IReadOnlySet<Guid> Allowed = new HashSet<Guid> { A, B };

    /// <summary>Substitue les jetons @A, @B, @F (interdit) et @IDS dans un JSON de test.</summary>
    private static string J(string json, string ids = "") => json
        .Replace("@A", A.ToString()).Replace("@B", B.ToString())
        .Replace("@F", Forbidden.ToString()).Replace("@IDS", ids);

    private static JsonObject Restrict(string json) =>
        JsonNode.Parse(PrefectFilterRewriter.RestrictToDeployments(Encoding.UTF8.GetBytes(json), Allowed))!.AsObject();

    private static Guid[] AnyIds(JsonObject root) =>
        root["deployments"]!["id"]!["any_"]!.AsArray().Select(n => Guid.Parse(n!.GetValue<string>())).ToArray();

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"deployments": null}""")]
    [InlineData("""{"deployments": {}}""")]
    [InlineData("""{"deployments": {"id": null}}""")]
    public void Without_client_constraint_the_allowed_set_is_injected(string json)
    {
        var root = Restrict(json);

        Assert.Equal(new[] { A, B }.Order(), AnyIds(root).Order());
        Assert.Equal("and_", root["deployments"]!["operator"]!.GetValue<string>());
    }

    [Fact]
    public void Client_ids_are_intersected_with_the_allowed_set()
    {
        var root = Restrict(J("""{"deployments": {"id": {"any_": ["@A", "@F"]}}}"""));

        Assert.Equal([A], AnyIds(root));
    }

    [Fact]
    public void Only_forbidden_ids_give_an_empty_list_not_the_full_set()
    {
        var root = Restrict(J("""{"deployments": {"id": {"any_": ["@F"]}}}"""));

        Assert.Empty(AnyIds(root));
    }

    [Fact]
    public void Or_operator_cannot_turn_the_constraint_into_an_alternative()
    {
        var root = Restrict("""{"deployments": {"operator": "or_", "name": {"like_": "%"}}}""");

        Assert.Equal("and_", root["deployments"]!["operator"]!.GetValue<string>());
        Assert.Equal(2, AnyIds(root).Length);
        Assert.NotNull(root["deployments"]!["name"]); // les autres critères restent (ils ne font que restreindre)
    }

    [Fact]
    public void Not_any_is_kept_because_it_can_only_restrict()
    {
        var root = Restrict(J("""{"deployments": {"id": {"not_any_": ["@A"]}}}"""));

        Assert.Equal(A.ToString(), root["deployments"]!["id"]!["not_any_"]![0]!.GetValue<string>());
        Assert.Equal(2, AnyIds(root).Length);
    }

    [Fact]
    public void Other_top_level_filters_and_paging_are_preserved()
    {
        var root = Restrict("""{"limit": 10, "offset": 5, "sort": "ID_DESC", "flow_runs": {"state": {"type": {"any_": ["FAILED"]}}}}""");

        Assert.Equal(10, root["limit"]!.GetValue<int>());
        Assert.Equal("ID_DESC", root["sort"]!.GetValue<string>());
        Assert.NotNull(root["flow_runs"]);
        Assert.Equal(2, AnyIds(root).Length);
    }

    [Fact]
    public void Empty_allowed_set_injects_an_empty_list()
    {
        var bytes = PrefectFilterRewriter.RestrictToDeployments("{}"u8, new HashSet<Guid>());
        var root = JsonNode.Parse(bytes)!.AsObject();

        Assert.Empty(root["deployments"]!["id"]!["any_"]!.AsArray());
    }

    [Theory]
    [InlineData("""{"deployments": {"id": {"any_": ["a"]}}, "deployments": {}}""")] // clé dupliquée
    [InlineData("""[1, 2]""")]                                                   // pas un objet
    [InlineData("""{"deployments": "all"}""")]                                   // mauvais type
    [InlineData("""{"deployments": {"id": "x"}}""")]
    [InlineData("""{"deployments": {"id": {"any_": "x"}}}""")]
    [InlineData("""{"deployments": {"id": {"any_": ["not-a-uuid"]}}}""")]
    [InlineData("""{"deployments": {"id": {"any_": [null]}}}""")]
    [InlineData("""{"a": 1,}""")]                                                // virgule finale
    [InlineData("""{"a": 1} // commentaire""")]
    [InlineData("""{"a": """)]                                                   // tronqué
    public void Ambiguous_or_malformed_bodies_are_rejected(string json)
    {
        Assert.Throws<FilterRejectedException>(() =>
            PrefectFilterRewriter.RestrictToDeployments(Encoding.UTF8.GetBytes(json), Allowed));
    }

    [Fact]
    public void Case_variant_keys_do_not_replace_the_injected_filter()
    {
        // Prefect est sensible à la casse et refuse les clés inconnues : "Deployments" ne peut pas
        // servir de filtre alternatif. On vérifie surtout que notre clé "deployments" est bien posée.
        var root = Restrict("""{"Deployments": {"operator": "or_"}}""");

        Assert.Equal(2, AnyIds(root).Length);
        Assert.Equal("and_", root["deployments"]!["operator"]!.GetValue<string>());
    }

    [Fact]
    public void Deep_nesting_is_rejected()
    {
        var json = string.Concat(Enumerable.Repeat("{\"a\":", 40)) + "1" + new string('}', 40);

        Assert.Throws<FilterRejectedException>(() =>
            PrefectFilterRewriter.RestrictToDeployments(Encoding.UTF8.GetBytes(json), Allowed));
    }

    // ----- logs/filter -----

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"logs": {}}""")]
    [InlineData("""{"logs": {"flow_run_id": {}}}""")]
    [InlineData("""{"logs": {"flow_run_id": {"is_null_": true}}}""")]
    [InlineData("""{"logs": {"task_run_id": {"any_": ["aaaaaaaa-0000-0000-0000-000000000001"]}}}""")]
    [InlineData("""{"logs": {"level": {"ge_": 0}}}""")]
    public void Logs_without_explicit_flow_runs_are_rejected(string json)
    {
        Assert.Throws<FilterRejectedException>(() =>
            PrefectFilterRewriter.ReadRequiredLogFlowRunIds(Encoding.UTF8.GetBytes(json), 200));
    }

    [Fact]
    public void Logs_flow_run_list_is_bounded()
    {
        var ids = string.Join(",", Enumerable.Range(0, 3).Select(_ => $"\"{Guid.NewGuid()}\""));

        Assert.Throws<FilterRejectedException>(() =>
            PrefectFilterRewriter.ReadRequiredLogFlowRunIds(Encoding.UTF8.GetBytes(J("""{"logs": {"flow_run_id": {"any_": [@IDS]}}}""", ids)), 2));
    }

    [Fact]
    public void Logs_are_restricted_to_allowed_runs_with_and_operator()
    {
        var json = J("""{"logs": {"operator": "or_", "flow_run_id": {"any_": ["@A", "@F"], "is_null_": true}, "level": {"ge_": 0}}, "limit": 50}""");
        var requested = PrefectFilterRewriter.ReadRequiredLogFlowRunIds(Encoding.UTF8.GetBytes(json), 200);

        var root = JsonNode.Parse(PrefectFilterRewriter.RestrictLogsToFlowRuns(Encoding.UTF8.GetBytes(json), [A]))!.AsObject();
        var logs = root["logs"]!;

        Assert.Equal([A, Forbidden], requested);
        Assert.Equal("and_", logs["operator"]!.GetValue<string>());
        Assert.Equal(A.ToString(), logs["flow_run_id"]!["any_"]![0]!.GetValue<string>());
        Assert.Single(logs["flow_run_id"]!["any_"]!.AsArray());
        Assert.Null(logs["flow_run_id"]!["is_null_"]);
        Assert.NotNull(logs["level"]);
        Assert.Equal(50, root["limit"]!.GetValue<int>());
    }

    // ----- lecture de réponses -----

    [Fact]
    public void Reads_guid_property_from_response()
    {
        Assert.Equal(A, PrefectFilterRewriter.ReadGuidProperty(Encoding.UTF8.GetBytes(J("""{"deployment_id": "@A"}""")), "deployment_id"));
        Assert.Null(PrefectFilterRewriter.ReadGuidProperty("""{"deployment_id": null}"""u8, "deployment_id"));
        Assert.Null(PrefectFilterRewriter.ReadGuidProperty("""{"other": 1}"""u8, "deployment_id"));
        Assert.Null(PrefectFilterRewriter.ReadGuidProperty("""{"deployment_id": 42}"""u8, "deployment_id"));
    }
}
