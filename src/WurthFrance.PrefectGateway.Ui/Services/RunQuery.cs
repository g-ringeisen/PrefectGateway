using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Core.Filtering;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Critères de la liste des runs (page Runs), traduits en corps de <c>POST flow_runs/paginate</c> :
/// filtrage, tri et pagination sont faits par Prefect (le nombre de runs n'est pas borné).
/// La garde restreint ensuite le filtre aux déploiements visibles de l'utilisateur.
/// </summary>
public sealed record RunQuery(
    string Search,
    IReadOnlyList<string> States,
    IReadOnlyList<Guid> DeploymentIds,
    IReadOnlyList<string> Tags,
    string Period,
    string? MineUserId,
    string Sort,
    int Page,
    int PageSize)
{
    public const string DefaultPeriod = "7d";
    public const string DefaultSort = "newest";

    /// <summary>Périodes proposées (clé dans l'URL → libellé, durée ; null = toutes les dates, runs à venir compris).</summary>
    public static readonly IReadOnlyList<(string Key, string Label, TimeSpan? Span)> Periods =
    [
        ("24h", "24 dernières heures", TimeSpan.FromHours(24)),
        ("7d", "7 derniers jours", TimeSpan.FromDays(7)),
        ("30d", "30 derniers jours", TimeSpan.FromDays(30)),
        ("all", "Toutes les dates", null),
    ];

    /// <summary>Tris proposés (clé dans l'URL → libellé, tri Prefect).</summary>
    public static readonly IReadOnlyList<(string Key, string Label, string PrefectSort)> Sorts =
    [
        ("newest", "Plus récents", "EXPECTED_START_TIME_DESC"),
        ("oldest", "Plus anciens", "EXPECTED_START_TIME_ASC"),
        ("name", "A → Z", "NAME_ASC"),
        ("name-desc", "Z → A", "NAME_DESC"),
    ];

    /// <summary>Types d'état proposés dans le filtre, dans l'ordre d'affichage.</summary>
    public static readonly IReadOnlyList<string> StateTypes =
        ["SCHEDULED", "PENDING", "RUNNING", "PAUSED", "CANCELLING", "COMPLETED", "FAILED", "CRASHED", "CANCELLED"];

    /// <summary>Un critère réduit la liste (hors tri et pagination ; la période par défaut n'en est pas un).</summary>
    public bool HasFilters =>
        Search.Trim().Length > 0 || States.Count > 0 || DeploymentIds.Count > 0 || Tags.Count > 0
        || MineUserId is not null || Period != DefaultPeriod;

    /// <summary>
    /// Corps de flow_runs/paginate. Période : date prévue entre maintenant moins la durée et maintenant
    /// (comme l'interface Prefect : les runs à venir n'y figurent pas) ; « Toutes les dates » : sans borne.
    /// </summary>
    public JsonObject ToPaginateBody(DateTimeOffset now)
    {
        var flowRuns = new JsonObject();

        var search = Search.Trim();
        if (search.Length > 0)
            flowRuns["name"] = new JsonObject { ["like_"] = search };

        var states = States.Where(StateTypes.Contains).Distinct().ToArray();
        if (states.Length > 0)
            flowRuns["state"] = new JsonObject { ["type"] = new JsonObject { ["any_"] = ToArray(states) } };

        var tags = Tags.Distinct().ToList();
        if (MineUserId is not null)
            tags.Add(PrefectActionRewriter.UserTagPrefix + MineUserId);
        if (tags.Count > 0)
            flowRuns["tags"] = new JsonObject { ["all_"] = ToArray(tags) };

        if (Periods.FirstOrDefault(p => p.Key == Period).Span is { } span)
        {
            flowRuns["expected_start_time"] = new JsonObject
            {
                ["after_"] = (now - span).ToUniversalTime().ToString("O"),
                ["before_"] = now.ToUniversalTime().ToString("O"),
            };
        }

        var body = new JsonObject
        {
            ["page"] = Math.Max(1, Page),
            ["limit"] = PageSize,
            ["sort"] = Sorts.FirstOrDefault(s => s.Key == Sort).PrefectSort ?? Sorts[0].PrefectSort,
        };
        if (flowRuns.Count > 0)
            body["flow_runs"] = flowRuns;
        if (DeploymentIds.Count > 0)
            body["deployments"] = new JsonObject { ["id"] = new JsonObject { ["any_"] = ToArray(DeploymentIds.Distinct().Select(id => id.ToString())) } };
        return body;
    }

    private static JsonArray ToArray(IEnumerable<string> values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
}
