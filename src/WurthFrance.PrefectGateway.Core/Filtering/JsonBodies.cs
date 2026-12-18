using System.Text.Json;
using System.Text.Json.Nodes;

namespace WurthFrance.PrefectGateway.Core.Filtering;

/// <summary>
/// Analyse stricte des corps JSON reçus des clients : objet attendu, pas de clé dupliquée,
/// pas de commentaire ni de virgule finale, profondeur limitée. Toute anomalie lève
/// <see cref="FilterRejectedException"/> (422) plutôt que de laisser Prefect interpréter.
/// </summary>
internal static class JsonBodies
{
    public static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 32,
        AllowDuplicateProperties = false,
    };

    public static JsonObject ParseObject(ReadOnlySpan<byte> body)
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
}
