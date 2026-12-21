using System.Text.Json.Nodes;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Critères de la liste des flux (page Flux), traduits en corps de <c>POST deployments/paginate</c> :
/// filtrage, tri et pagination sont faits par Prefect, comme pour les runs (<see cref="RunQuery"/>).
/// La garde restreint ensuite le filtre aux déploiements visibles de l'utilisateur.
/// Exception : pour les tris par nom, la page est découpée par <see cref="DeploymentIndex"/>.
/// </summary>
public sealed record DeploymentQuery(string Search, IReadOnlyList<string> Tags, string Sort, int Page, int PageSize)
{
    public const string DefaultSort = "name";
    public const string NameDescendingSort = "name-desc";

    /// <summary>Tris proposés (clé dans l'URL → libellé, tri Prefect).</summary>
    public static readonly IReadOnlyList<(string Key, string Label, string PrefectSort)> Sorts =
    [
        (DefaultSort, "A → Z", "NAME_ASC"),
        (NameDescendingSort, "Z → A", "NAME_DESC"),
        ("created", "Créés récemment", "CREATED_DESC"),
        ("updated", "Modifiés récemment", "UPDATED_DESC"),
    ];

    /// <summary>Tri par nom : l'ordre vient de <see cref="DeploymentIndex"/>, pas de Prefect.</summary>
    public bool SortsByName => Sort is DefaultSort or NameDescendingSort;

    /// <summary>Un critère réduit la liste (hors tri et pagination).</summary>
    public bool HasFilters => Search.Trim().Length > 0 || Tags.Count > 0;

    /// <summary>Corps de deployments/paginate. La recherche porte sur le nom du déploiement ou du flux Prefect ; tous les tags sont exigés.</summary>
    public JsonObject ToPaginateBody()
    {
        var deployments = new JsonObject();

        var search = Search.Trim();
        if (search.Length > 0)
            deployments["flow_or_deployment_name"] = new JsonObject { ["like_"] = search };
        if (Tags.Count > 0)
            deployments["tags"] = new JsonObject { ["all_"] = new JsonArray(Tags.Distinct().Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()) };

        var body = new JsonObject
        {
            ["page"] = Math.Max(1, Page),
            ["limit"] = PageSize,
            ["sort"] = Sorts.FirstOrDefault(s => s.Key == Sort).PrefectSort ?? Sorts[0].PrefectSort,
        };
        if (deployments.Count > 0)
            body["deployments"] = deployments;
        return body;
    }
}
