using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Core.Identity;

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
    RunPeriod Period,
    string? MineUserId,
    string Sort,
    int Page,
    int PageSize)
{
    /// <summary>Pastilles d'état du tableau de bord (clés de <see cref="RunStatus"/>) ; remplacent <see cref="States"/>.</summary>
    public IReadOnlyList<string> Statuses { get; init; } = [];

    /// <summary>Fuseau de l'utilisateur, pour « Aujourd'hui ».</summary>
    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Utc;

    /// <summary>
    /// Tableau de bord : une période qui déborde sur l'avenir (aujourd'hui, une plage) s'arrête à maintenant, sauf avec la
    /// pastille « Planifiées ». Les exécutions à venir noieraient sinon les récentes.
    /// </summary>
    public bool UpcomingOnlyIfScheduled { get; init; }

    public static readonly RunPeriod DefaultPeriod = RunPeriod.LastWeek;
    public const string DefaultSort = "newest";

    /// <summary>
    /// Tri par début réel, à défaut date prévue (« Mes exécutions » du tableau de bord) : une exécution planifiée pour
    /// plus tard puis annulée ne reste pas devant celles lancées depuis. Hors du menu de tri.
    /// </summary>
    public const string StartedSort = "started";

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
    /// Corps de flow_runs/paginate. La période porte sur la date prévue, comme dans l'interface Prefect
    /// (une durée passée s'arrête à maintenant : les runs à venir n'y figurent pas) ; « Toutes les dates » : sans borne.
    /// </summary>
    public JsonObject ToPaginateBody(DateTimeOffset now)
    {
        var body = ToFilterBody(now);
        body["page"] = Math.Max(1, Page);
        body["limit"] = PageSize;
        body["sort"] = Sort == StartedSort ? "START_TIME_DESC" : Sorts.FirstOrDefault(s => s.Key == Sort).PrefectSort ?? Sorts[0].PrefectSort;
        return body;
    }

    /// <summary>
    /// Les critères seuls, sans tri ni pagination : corps de flow_runs/count. Avec la pastille « Planifiées », une durée passée
    /// s'étend d'autant vers l'avenir (24 dernières heures → et 24 prochaines), sinon les exécutions à venir n'y seraient pas.
    /// </summary>
    public JsonObject ToFilterBody(DateTimeOffset now)
    {
        var flowRuns = new JsonObject();

        var search = Search.Trim();
        if (search.Length > 0)
            flowRuns["name"] = new JsonObject { ["like_"] = search };

        var states = States.Where(StateTypes.Contains).Distinct().ToArray();
        if (states.Length > 0)
            flowRuns["state"] = new JsonObject { ["type"] = new JsonObject { ["any_"] = ToArray(states) } };
        if (RunStatus.ToStateFilter(Statuses) is { } statusFilter)
            flowRuns["state"] = statusFilter;

        if (MineUserId is not null)
            flowRuns["created_by"] = new JsonObject { ["id_"] = ToArray([PrefectCreator.IdFor(MineUserId).ToString()]) };

        var tags = Tags.Distinct().ToList();
        if (tags.Count > 0)
            flowRuns["tags"] = new JsonObject { ["all_"] = ToArray(tags) };

        if (Period.Window(now, Zone) is ({ } after, { } before))
        {
            var scheduled = Statuses.Contains(RunStatus.ScheduledKey);
            if (scheduled && Period.Kind == RunPeriodKind.Past)
                before += before - after;
            else if (!scheduled && UpcomingOnlyIfScheduled && after < now && before > now)
                before = now;
            flowRuns["expected_start_time"] = new JsonObject
            {
                ["after_"] = after.ToUniversalTime().ToString("O"),
                ["before_"] = before.ToUniversalTime().ToString("O"),
            };
        }

        var body = new JsonObject();
        if (flowRuns.Count > 0)
            body["flow_runs"] = flowRuns;
        if (DeploymentIds.Count > 0)
            body["deployments"] = new JsonObject { ["id"] = new JsonObject { ["any_"] = ToArray(DeploymentIds.Distinct().Select(id => id.ToString())) } };
        return body;
    }

    private static JsonArray ToArray(IEnumerable<string> values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
}
