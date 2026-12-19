using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;

namespace WurthFrance.PrefectGateway.Core.Access;

/// <summary>
/// Décide ce qu'un utilisateur peut faire dans un workspace.
/// </summary>
public interface IAccessPolicy
{
    /// <summary>
    /// L'utilisateur a-t-il au moins un droit sur ce workspace ? Ne contacte pas Prefect :
    /// sert à décider si le workspace existe pour lui (sinon 404) et à lister ses workspaces.
    /// </summary>
    ValueTask<bool> CanAccessWorkspaceAsync(GatewayUser user, PrefectWorkspace workspace, CancellationToken cancellationToken = default);

    /// <summary>
    /// Portée effective : déploiements (et flux associés) visibles, lançables, annulables, dont l'état peut être forcé.
    /// Peut interroger Prefect (avec cache) pour résoudre les sélecteurs (tags, noms).
    /// </summary>
    ValueTask<AccessScope> GetScopeAsync(GatewayUser user, PrefectWorkspace workspace, CancellationToken cancellationToken = default);
}

/// <summary>
/// Vérifie l'appartenance de flow runs à des déploiements, avec les droits admin du workspace.
/// Sert aux routes dont la donnée n'indique pas directement son déploiement (logs, artefacts, task runs…).
/// </summary>
public interface IFlowRunOwnership
{
    /// <summary>Renvoie le sous-ensemble de <paramref name="flowRunIds"/> appartenant à <paramref name="deploymentIds"/>.</summary>
    ValueTask<IReadOnlySet<Guid>> FilterByDeploymentsAsync(
        PrefectWorkspace workspace,
        IReadOnlyCollection<Guid> flowRunIds,
        IReadOnlySet<Guid> deploymentIds,
        CancellationToken cancellationToken = default);

    /// <summary>Déploiement et type d'état courant d'un flow run, null s'il n'existe pas.</summary>
    ValueTask<FlowRunSummary?> FindAsync(PrefectWorkspace workspace, Guid flowRunId, CancellationToken cancellationToken = default);
}

/// <summary>Ce que la garde lit d'un flow run pour décider d'un changement d'état.</summary>
/// <param name="StateType">Type d'état Prefect courant : SCHEDULED, RUNNING, COMPLETED…</param>
public sealed record FlowRunSummary(Guid Id, Guid? DeploymentId, string? StateType)
{
    /// <summary>États terminaux de Prefect : le run ne s'exécute plus.</summary>
    public bool IsFinal => StateType is "COMPLETED" or "FAILED" or "CRASHED" or "CANCELLED";
}

/// <summary>
/// Échec d'un appel admin vers Prefect pendant la résolution des droits :
/// la gateway ne peut pas décider, elle refuse (502).
/// </summary>
public sealed class PrefectAdminException(string message, Exception? inner = null) : Exception(message, inner);
