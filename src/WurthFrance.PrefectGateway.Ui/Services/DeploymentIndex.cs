namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Ce qu'il faut d'un déploiement pour le chercher et le trier par nom.</summary>
public sealed record DeploymentIndexEntry(Guid Id, string Name, string FlowName, IReadOnlyList<string> Tags);

/// <summary>Les déploiements d'une page, dans l'ordre d'affichage, le total et le nombre de pages.</summary>
public sealed record DeploymentIndexPage(IReadOnlyList<Guid> Ids, int Count, int Pages, int Page);

/// <summary>
/// Liste légère des déploiements visibles, pour le tri par nom de la page Flux. Le tri par nom de Prefect ne départage pas
/// les homonymes (deux flux peuvent avoir chacun un déploiement « daily ») : d'une page à l'autre, certains reviennent et
/// d'autres n'apparaissent jamais. L'ordre est donc calculé ici : nom, puis flux, puis id.
/// </summary>
public sealed class DeploymentIndex(IEnumerable<DeploymentIndexEntry> entries)
{
    private static readonly StringComparer ByName = StringComparer.CurrentCultureIgnoreCase;

    private readonly List<DeploymentIndexEntry> sorted =
        entries.OrderBy(e => e.Name, ByName).ThenBy(e => e.FlowName, ByName).ThenBy(e => e.Id).ToList();

    /// <summary>Mêmes critères que <see cref="DeploymentQuery.ToPaginateBody"/>. Une page au-delà de la dernière donne la dernière.</summary>
    public DeploymentIndexPage GetPage(DeploymentQuery query)
    {
        var search = query.Search.Trim();
        var matches = sorted
            .Where(e => search.Length == 0
                        || e.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || e.FlowName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Where(e => query.Tags.All(e.Tags.Contains))
            .Select(e => e.Id)
            .ToList();
        if (query.Sort == DeploymentQuery.NameDescendingSort)
            matches.Reverse();

        var pages = (matches.Count + query.PageSize - 1) / query.PageSize;
        var page = Math.Clamp(query.Page, 1, Math.Max(1, pages));
        return new DeploymentIndexPage(
            matches.Skip((page - 1) * query.PageSize).Take(query.PageSize).ToList(), matches.Count, pages, page);
    }
}
