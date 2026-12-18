using System.Text.Json;
using System.Text.Json.Nodes;

namespace WurthFrance.PrefectGateway.Core.Filtering;

/// <summary>Corps de requête refusé (JSON invalide, structure inattendue, critère obligatoire absent).</summary>
public sealed class FilterRejectedException(string detail) : Exception(detail)
{
    public string Detail { get; } = detail;
}

/// <summary>
/// Réécrit les corps des requêtes de filtrage Prefect pour les restreindre à la portée de l'utilisateur.
///
/// Prefect combine toujours en ET les filtres de premier niveau (flows, flow_runs, deployments…),
/// via des sous-requêtes EXISTS. Restreindre "deployments" suffit donc à restreindre le résultat,
/// à condition de neutraliser le seul levier de contournement : le champ "operator" du filtre
/// lui-même ("or_" transformerait notre contrainte en simple alternative). On le force à "and_".
///
/// Le corps réécrit est re-sérialisé : Prefect ne voit jamais le JSON d'origine
/// (pas de clés dupliquées ni d'astuce d'encodage qui lui parviendrait).
/// </summary>
public static class PrefectFilterRewriter
{
    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 32,
        AllowDuplicateProperties = false,
    };

    /// <summary>
    /// Routes de liste (deployments, flows, flow_runs, task_runs, artifacts) :
    /// <c>deployments.id.any_</c> = (any_ demandé ∩ autorisés) ou autorisés ; <c>deployments.operator</c> = and_.
    /// </summary>
    public static byte[] RestrictToDeployments(ReadOnlySpan<byte> body, IReadOnlySet<Guid> allowedDeployments)
    {
        var root = ParseObject(body);

        var deployments = GetOrCreateObject(root, "deployments");
        deployments["operator"] = "and_";

        var id = GetOrCreateObject(deployments, "id");
        var requested = ReadGuidList(id, "any_", "deployments.id.any_");
        var effective = requested is null
            ? allowedDeployments.ToList()
            : requested.Where(allowedDeployments.Contains).Distinct().ToList();
        id["any_"] = ToJsonArray(effective);
        // not_any_ est conservé : il ne peut que restreindre davantage.

        return Serialize(root);
    }

    /// <summary>
    /// <c>logs/filter</c> : n'a pas de filtre "deployments". On exige <c>logs.flow_run_id.any_</c>
    /// (liste explicite de runs) et l'appelant le remplace par le sous-ensemble autorisé.
    /// </summary>
    public static IReadOnlyList<Guid> ReadRequiredLogFlowRunIds(ReadOnlySpan<byte> body, int maxRuns)
    {
        var root = ParseObject(body);
        var logs = root["logs"] as JsonObject
            ?? throw new FilterRejectedException("logs/filter requires logs.flow_run_id.any_ (explicit list of flow run ids).");
        var flowRunId = logs["flow_run_id"] as JsonObject
            ?? throw new FilterRejectedException("logs/filter requires logs.flow_run_id.any_ (explicit list of flow run ids).");
        var ids = ReadGuidList(flowRunId, "any_", "logs.flow_run_id.any_")
            ?? throw new FilterRejectedException("logs/filter requires logs.flow_run_id.any_ (explicit list of flow run ids).");

        var distinct = ids.Distinct().ToList();
        if (distinct.Count > maxRuns)
            throw new FilterRejectedException($"logs.flow_run_id.any_ is limited to {maxRuns} flow runs.");
        return distinct;
    }

    /// <summary>
    /// Restreint <c>logs.flow_run_id</c> aux runs autorisés et force <c>logs.operator</c> = and_.
    /// <c>is_null_</c> est retiré (logs sans run = hors de toute portée).
    /// </summary>
    public static byte[] RestrictLogsToFlowRuns(ReadOnlySpan<byte> body, IReadOnlyCollection<Guid> allowedFlowRuns)
    {
        var root = ParseObject(body);
        var logs = GetOrCreateObject(root, "logs");
        logs["operator"] = "and_";

        var flowRunId = GetOrCreateObject(logs, "flow_run_id");
        flowRunId.Remove("is_null_");
        flowRunId["any_"] = ToJsonArray(allowedFlowRuns);

        return Serialize(root);
    }

    /// <summary>Lit une propriété Guid d'un objet JSON de réponse (ex. "deployment_id"), null si absente ou nulle.</summary>
    public static Guid? ReadGuidProperty(ReadOnlySpan<byte> json, string propertyName)
    {
        var root = ParseObject(json);
        return root[propertyName] is JsonValue value
               && value.TryGetValue<string>(out var text)
               && Guid.TryParse(text, out var guid)
            ? guid
            : null;
    }

    private static JsonObject ParseObject(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
            return new JsonObject(NodeOptions);

        JsonNode? node;
        try
        {
            // Clés dupliquées refusées : ambiguës, on ne devine pas laquelle Prefect retiendrait.
            node = JsonNode.Parse(body, NodeOptions, DocumentOptions);
            // JsonObject matérialise ses propriétés à la demande : on force la lecture
            // pour que toute anomalie soit levée ici.
            if (node is JsonObject materialized)
                _ = materialized.Count;
        }
        catch (JsonException)
        {
            throw new FilterRejectedException("Request body must be valid JSON without duplicate keys.");
        }
        catch (ArgumentException)
        {
            throw new FilterRejectedException("Request body must be valid JSON without duplicate keys.");
        }

        return node switch
        {
            null => new JsonObject(NodeOptions),
            JsonObject obj => obj,
            _ => throw new FilterRejectedException("Request body must be a JSON object."),
        };
    }

    private static JsonObject GetOrCreateObject(JsonObject parent, string name)
    {
        switch (parent[name])
        {
            case null:
                var created = new JsonObject(NodeOptions);
                parent[name] = created;
                return created;
            case JsonObject existing:
                return existing;
            default:
                throw new FilterRejectedException($"'{name}' must be an object.");
        }
    }

    private static List<Guid>? ReadGuidList(JsonObject parent, string name, string path)
    {
        switch (parent[name])
        {
            case null:
                return null;
            case JsonArray array:
                var result = new List<Guid>(array.Count);
                foreach (var item in array)
                {
                    if (item is not JsonValue v || !v.TryGetValue<string>(out var s) || !Guid.TryParse(s, out var g))
                        throw new FilterRejectedException($"'{path}' must be a list of UUIDs.");
                    result.Add(g);
                }
                return result;
            default:
                throw new FilterRejectedException($"'{path}' must be a list of UUIDs.");
        }
    }

    private static JsonArray ToJsonArray(IEnumerable<Guid> ids) =>
        new(ids.Select(id => (JsonNode)JsonValue.Create(id.ToString("D"))!).ToArray());

    private static byte[] Serialize(JsonObject root) => JsonSerializer.SerializeToUtf8Bytes(root);
}
