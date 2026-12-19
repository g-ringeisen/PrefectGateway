using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.Core.Access;

/// <summary>Un déploiement tel que vu par le moteur de droits.</summary>
public sealed record DeploymentInfo(Guid Id, string Name, Guid FlowId, string FlowName, IReadOnlySet<string> Tags)
{
    /// <summary>Nom complet Prefect : "flux/déploiement".</summary>
    public string FullName => $"{FlowName}/{Name}";
}

/// <summary>Sélection de déploiements. Un déploiement est retenu s'il correspond à au moins un critère.</summary>
public sealed record DeploymentSelector(
    bool All,
    IReadOnlySet<string> Tags,
    IReadOnlySet<string> FullNames,
    IReadOnlySet<Guid> Ids)
{
    public bool Matches(DeploymentInfo deployment) =>
        All
        || Ids.Contains(deployment.Id)
        || FullNames.Contains(deployment.FullName)
        || deployment.Tags.Overlaps(Tags);
}

/// <summary>
/// Droit accordé à des principaux ("user:{id}", "group:{nom}") sur une sélection de déploiements.
/// </summary>
public sealed record DeploymentGrant(
    IReadOnlyList<string> Principals,
    DeploymentSelector Deployments,
    DeploymentAction Actions)
{
    public bool AppliesTo(GatewayUser user) => Principals.Any(p => PrincipalMatches(p, user));

    public static bool PrincipalMatches(string principal, GatewayUser user)
    {
        var parts = principal.Split(':', 2);
        if (parts.Length != 2 || parts[1].Length == 0)
            return false;

        return parts[0].ToLowerInvariant() switch
        {
            "user" => string.Equals(parts[1], user.Id, StringComparison.OrdinalIgnoreCase),
            "group" => user.Groups.Contains(parts[1]),
            _ => false,
        };
    }
}

public static class AccessScopeBuilder
{
    /// <summary>Calcule la portée d'un utilisateur à partir des droits et de la liste des déploiements.</summary>
    public static AccessScope Build(GatewayUser user, IEnumerable<DeploymentGrant> grants, IReadOnlyCollection<DeploymentInfo> deployments)
    {
        var applicable = grants.Where(g => g.AppliesTo(user)).ToList();
        if (applicable.Count == 0)
            return AccessScope.Empty;

        var view = new HashSet<Guid>();
        var flows = new HashSet<Guid>();
        var run = new HashSet<Guid>();
        var cancel = new HashSet<Guid>();
        var changeState = new HashSet<Guid>();

        foreach (var deployment in deployments)
        {
            var actions = DeploymentAction.None;
            foreach (var grant in applicable)
            {
                if (grant.Deployments.Matches(deployment))
                    actions |= grant.Actions;
            }

            if (actions == DeploymentAction.None)
                continue;

            // Agir sur un déploiement sans le voir n'aurait pas de sens : Run/Cancel/ChangeState impliquent View.
            view.Add(deployment.Id);
            flows.Add(deployment.FlowId);
            if (actions.HasFlag(DeploymentAction.Run))
                run.Add(deployment.Id);
            if (actions.HasFlag(DeploymentAction.Cancel))
                cancel.Add(deployment.Id);
            if (actions.HasFlag(DeploymentAction.ChangeState))
                changeState.Add(deployment.Id);
        }

        return new AccessScope(view, flows, run, cancel, changeState);
    }
}
