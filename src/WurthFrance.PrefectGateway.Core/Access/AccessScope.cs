namespace WurthFrance.PrefectGateway.Core.Access;

/// <summary>Actions accordables sur un déploiement. Run et Cancel impliquent View.</summary>
[Flags]
public enum DeploymentAction
{
    None = 0,
    View = 1,
    Run = 2,
    Cancel = 4,
}

/// <summary>
/// Ce qu'un utilisateur peut voir et faire dans un workspace.
/// Tout est exprimé en déploiements : un flux est visible s'il a au moins un déploiement visible,
/// un run / ses logs / artefacts / task runs le sont si le déploiement du run l'est.
/// Les runs sans déploiement ne sont visibles par personne (point d'extension futur :
/// runs dont l'utilisateur est propriétaire, pour l'exécution locale).
/// </summary>
public sealed record AccessScope(
    IReadOnlySet<Guid> ViewableDeployments,
    IReadOnlySet<Guid> ViewableFlows,
    IReadOnlySet<Guid> RunnableDeployments,
    IReadOnlySet<Guid> CancellableDeployments)
{
    public static readonly AccessScope Empty = new(
        new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

    public bool CanView(Guid deploymentId) => ViewableDeployments.Contains(deploymentId);
}
