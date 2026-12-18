using System.Text.Json;
using System.Text.Json.Nodes;

namespace WurthFrance.PrefectGateway.Core.Filtering;

/// <summary>
/// Valide et reconstruit les corps des actions (lancer, annuler) avant de les transmettre à Prefect.
///
/// Principe : liste blanche. Seuls les champs nécessaires à l'action sont conservés ; les champs
/// dangereux ne sont acceptés que vides (le client Python les envoie à null) ; tout le reste
/// est refusé. Les états sont reconstruits par la gateway, jamais transmis tels quels.
/// </summary>
public static class PrefectActionRewriter
{
    /// <summary>Préfixe des tags posés par la gateway pour tracer l'auteur d'un run.</summary>
    public const string UserTagPrefix = "gw-user:";

    /// <summary>Label de télémétrie ajouté par le client Python quand OpenTelemetry est actif.</summary>
    public const string TraceparentLabel = "__OTEL_TRACEPARENT";

    private const int MaxNameLength = 200;
    private const int MaxTags = 50;
    private const int MaxTagLength = 200;
    private const int MaxMessageLength = 1000;

    /// <summary>
    /// Corps de <c>POST deployments/{id}/create_flow_run</c>.
    /// Conservés : parameters, name, tags (+ tag d'auteur), idempotency_key, état SCHEDULED (avec scheduled_time),
    /// enforce_parameter_schema (seulement true), label de télémétrie.
    /// Acceptés seulement vides : job_variables, work_queue_name, parent_task_run_id, context, labels (hors télémétrie),
    /// empirical_policy, infrastructure_document_id.
    /// </summary>
    public static byte[] RewriteCreateFlowRun(ReadOnlySpan<byte> body, string userId)
    {
        var source = JsonBodies.ParseObject(body);
        var result = new JsonObject();

        foreach (var (key, value) in source)
        {
            switch (key)
            {
                case "parameters":
                    if (value is not (null or JsonObject))
                        throw Reject("'parameters' must be an object.");
                    if (value is not null)
                        result["parameters"] = value.DeepClone();
                    break;

                case "name":
                    if (value is not null)
                        result["name"] = ReadString(value, "name", MaxNameLength);
                    break;

                case "idempotency_key":
                    if (value is not null)
                        result["idempotency_key"] = ReadString(value, "idempotency_key", MaxNameLength);
                    break;

                case "tags":
                    // traité après la boucle
                    break;

                case "state":
                    if (value is not null)
                        result["state"] = RebuildState(value, expectedType: "SCHEDULED", keepScheduledTime: true);
                    break;

                case "enforce_parameter_schema":
                    // On peut renforcer la validation des paramètres, pas la désactiver.
                    if (value is not null && !(value is JsonValue v && v.TryGetValue<bool>(out var b) && b))
                        throw Reject("'enforce_parameter_schema' can only be true.");
                    if (value is not null)
                        result["enforce_parameter_schema"] = true;
                    break;

                case "labels":
                    var labels = RebuildLabels(value);
                    if (labels is not null)
                        result["labels"] = labels;
                    break;

                // Champs dangereux : modifient l'infrastructure, la file, la parenté ou la politique d'exécution.
                case "job_variables":
                case "work_queue_name":
                case "parent_task_run_id":
                case "context":
                case "empirical_policy":
                case "infrastructure_document_id":
                    if (!IsEmpty(value))
                        throw Reject($"'{key}' cannot be set through PrefectGateway.");
                    break;

                default:
                    throw Reject($"Unexpected field '{key}'.");
            }
        }

        result["tags"] = BuildTags(source["tags"], userId);
        return JsonSerializer.SerializeToUtf8Bytes(result);
    }

    /// <summary>
    /// Corps de <c>POST flow_runs/{id}/set_state</c> : seule l'annulation est permise
    /// (état CANCELLING, sans force). L'état transmis est reconstruit.
    /// Le client Python renseigne state_details.flow_run_id (accepté s'il désigne <paramref name="flowRunId"/>)
    /// et state_details.transition_id (UUID d'idempotence, conservé).
    /// </summary>
    public static byte[] RewriteCancelFlowRun(ReadOnlySpan<byte> body, Guid flowRunId)
    {
        var source = JsonBodies.ParseObject(body);
        var result = new JsonObject();

        foreach (var (key, value) in source)
        {
            switch (key)
            {
                case "state":
                    break; // traité après la boucle
                case "force":
                    // force=true contournerait les règles d'orchestration de Prefect.
                    if (value is not null && !(value is JsonValue v && v.TryGetValue<bool>(out var force) && !force))
                        throw Reject("'force' is not allowed.");
                    break;
                default:
                    throw Reject($"Unexpected field '{key}'.");
            }
        }

        var state = source["state"] ?? throw Reject("'state' is required.");
        result["state"] = RebuildState(state, expectedType: "CANCELLING", keepScheduledTime: false, flowRunId);
        result["force"] = false;
        return JsonSerializer.SerializeToUtf8Bytes(result);
    }

    /// <summary>
    /// Reconstruit un état : type imposé, nom et message éventuels, et dans state_details
    /// seulement scheduled_time (si demandé) et traceparent. Tout autre détail non vide est refusé.
    /// </summary>
    private static JsonObject RebuildState(JsonNode state, string expectedType, bool keepScheduledTime, Guid? flowRunId = null)
    {
        if (state is not JsonObject obj)
            throw Reject("'state' must be an object.");

        var type = obj["type"] is JsonValue t && t.TryGetValue<string>(out var s) ? s : null;
        if (!string.Equals(type, expectedType, StringComparison.Ordinal))
            throw Reject($"Only a {expectedType} state is allowed.");

        var rebuilt = new JsonObject { ["type"] = expectedType };

        foreach (var (key, value) in obj)
        {
            switch (key)
            {
                case "type":
                    break;
                case "name":
                    if (value is not null)
                        rebuilt["name"] = ReadString(value, "state.name", MaxNameLength);
                    break;
                case "message":
                    if (value is not null)
                        rebuilt["message"] = ReadString(value, "state.message", MaxMessageLength);
                    break;
                case "timestamp":
                    break; // fixé par Prefect
                case "data":
                    if (!IsEmpty(value))
                        throw Reject("'state.data' is not allowed.");
                    break;
                case "state_details":
                    var details = RebuildStateDetails(value, keepScheduledTime, flowRunId);
                    if (details.Count > 0)
                        rebuilt["state_details"] = details;
                    break;
                default:
                    throw Reject($"Unexpected field 'state.{key}'.");
            }
        }

        return rebuilt;
    }

    private static JsonObject RebuildStateDetails(JsonNode? value, bool keepScheduledTime, Guid? flowRunId)
    {
        var rebuilt = new JsonObject();
        if (value is null)
            return rebuilt;
        if (value is not JsonObject details)
            throw Reject("'state.state_details' must be an object.");

        foreach (var (key, item) in details)
        {
            if (key == "scheduled_time" && keepScheduledTime)
            {
                if (item is not null)
                {
                    var text = ReadString(item, "state.state_details.scheduled_time", 64);
                    if (!DateTimeOffset.TryParse(text, out _))
                        throw Reject("'state.state_details.scheduled_time' must be a date-time.");
                    rebuilt["scheduled_time"] = text;
                }
            }
            else if (key == "flow_run_id" && flowRunId is { } expectedRun)
            {
                // Le client y met l'id du run visé ; un autre id est une tentative de confusion.
                if (item is not null)
                {
                    if (ReadGuid(item, "state.state_details.flow_run_id") != expectedRun)
                        throw Reject("'state.state_details.flow_run_id' must match the flow run being cancelled.");
                    rebuilt["flow_run_id"] = expectedRun.ToString();
                }
            }
            else if (key == "transition_id" && flowRunId is not null)
            {
                if (item is not null)
                    rebuilt["transition_id"] = ReadGuid(item, "state.state_details.transition_id").ToString();
            }
            else if (key == "traceparent")
            {
                if (item is not null)
                    rebuilt["traceparent"] = ReadString(item, "state.state_details.traceparent", 200);
            }
            // Le client Python envoie de nombreux détails à leur valeur par défaut :
            // tolérés s'ils sont vides, refusés sinon (ex. un flow_run_id ou un cache_key forgé).
            else if (!IsEmpty(item))
            {
                throw Reject($"'state.state_details.{key}' is not allowed.");
            }
        }

        return rebuilt;
    }

    private static JsonObject? RebuildLabels(JsonNode? value)
    {
        if (value is null)
            return null;
        if (value is not JsonObject labels)
            throw Reject("'labels' must be an object.");

        JsonObject? rebuilt = null;
        foreach (var (key, item) in labels)
        {
            if (key != TraceparentLabel)
                throw Reject($"Label '{key}' cannot be set through PrefectGateway.");
            if (item is not null)
                (rebuilt ??= new JsonObject())[key] = ReadString(item, $"labels.{key}", 200);
        }
        return rebuilt;
    }

    private static JsonArray BuildTags(JsonNode? value, string userId)
    {
        var tags = new List<string>();
        if (value is not null)
        {
            if (value is not JsonArray array)
                throw Reject("'tags' must be a list of strings.");
            foreach (var item in array)
            {
                var tag = ReadString(item, "tags", MaxTagLength);
                // Le tag d'auteur est réservé à la gateway : un client ne peut pas usurper un autre utilisateur.
                if (tag.StartsWith(UserTagPrefix, StringComparison.OrdinalIgnoreCase))
                    throw Reject($"Tags starting with '{UserTagPrefix}' are reserved.");
                if (!tags.Contains(tag, StringComparer.Ordinal))
                    tags.Add(tag);
            }
        }

        if (tags.Count >= MaxTags)
            throw Reject($"At most {MaxTags - 1} tags are allowed.");

        tags.Add(UserTagPrefix + userId);
        return new JsonArray(tags.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
    }

    private static Guid ReadGuid(JsonNode? node, string path) =>
        Guid.TryParseExact(ReadString(node, path, 36), "D", out var id)
            ? id
            : throw Reject($"'{path}' must be a UUID.");

    private static string ReadString(JsonNode? node, string path, int maxLength)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
            throw Reject($"'{path}' must be a string.");
        if (text.Length > maxLength)
            throw Reject($"'{path}' is limited to {maxLength} characters.");
        return text;
    }

    /// <summary>null, false, chaîne vide, objet ou liste vide : valeurs « neutres » envoyées par défaut par le client.</summary>
    private static bool IsEmpty(JsonNode? node) => node switch
    {
        null => true,
        JsonObject o => o.Count == 0,
        JsonArray a => a.Count == 0,
        JsonValue v when v.TryGetValue<bool>(out var b) => !b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length == 0,
        _ => false,
    };

    private static FilterRejectedException Reject(string detail) => new(detail);
}
