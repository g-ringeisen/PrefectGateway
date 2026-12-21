using System.Text.Json.Nodes;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Pastille d'état du tableau de bord : un regroupement d'états Prefect, à la fois compteur et filtre de la liste.
/// Les pastilles couvrent tous les états sans se recouvrir.
/// « En retard » est un cas à part : pour Prefect, c'est un état de type SCHEDULED nommé « Late ».
/// « Planifiées » aussi : c'est la seule qui regarde vers l'avenir (voir <see cref="RunQuery.ToFilterBody"/>).
/// </summary>
/// <param name="Key">Clé dans l'URL.</param>
/// <param name="Tone">Teinte de la charte (variables --pg-state-{teinte}-bar).</param>
/// <param name="Types">Types d'état Prefect regroupés (SCHEDULED : hors « Late »). Vide pour « En retard ».</param>
public sealed record RunStatus(string Key, string Label, string Icon, string Tone, IReadOnlyList<string> Types)
{
    public const string ScheduledKey = "scheduled";
    private const string LateKey = "late";
    private const string LateName = "Late";

    /// <summary>États listés quand aucune pastille n'est choisie : ce qui demande une action.</summary>
    public static readonly IReadOnlyList<string> DefaultKeys = ["failed", LateKey];

    /// <summary>Pastilles, dans l'ordre d'affichage : d'abord ce qui demande une action, l'avenir en dernier.</summary>
    public static readonly IReadOnlyList<RunStatus> All =
    [
        new("failed", "En échec", "x", "failed", ["FAILED", "CRASHED"]),
        new(LateKey, "En retard", "triangle-alert", "scheduled", []),
        new(ScheduledKey, "Planifiées", "clock", "scheduled", ["SCHEDULED"]),
        new("pending", "En attente", "hourglass", "pending", ["PENDING", "PAUSED"]),
        new("running", "En cours", "loader", "running", ["RUNNING", "CANCELLING"]),
        new("completed", "Terminées", "check", "completed", ["COMPLETED"]),
        new("cancelled", "Annulées", "ban", "cancelled", ["CANCELLED"]),
    ];

    /// <summary>
    /// Filtre Prefect <c>flow_runs.state</c> des pastilles choisies (l'une OU l'autre), null si aucune ne l'est.
    /// </summary>
    public static JsonObject? ToStateFilter(IEnumerable<string> keys)
    {
        var chosen = All.Where(s => keys.Contains(s.Key)).ToList();
        if (chosen.Count == 0)
            return null;

        var types = chosen.SelectMany(s => s.Types).ToArray();
        var late = chosen.Any(s => s.Key == LateKey);
        var filter = new JsonObject();
        if (types.Length > 0)
            filter["type"] = new JsonObject { ["any_"] = ToArray(types) };

        if (late && !types.Contains("SCHEDULED"))
        {
            // « Late » en plus des types choisis.
            filter["name"] = new JsonObject { ["any_"] = ToArray([LateName]) };
            filter["operator"] = "or_";
        }
        else if (!late && types.Contains("SCHEDULED"))
        {
            // SCHEDULED, sauf « Late » (qu'aucun autre type ne porte).
            filter["name"] = new JsonObject { ["not_any_"] = ToArray([LateName]) };
            filter["operator"] = "and_";
        }
        return filter;
    }

    private static JsonArray ToArray(string[] values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
}
