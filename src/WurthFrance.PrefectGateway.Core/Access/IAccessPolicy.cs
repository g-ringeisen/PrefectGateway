using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;

namespace WurthFrance.PrefectGateway.Core.Access;

/// <summary>
/// Décide ce qu'un utilisateur peut faire. Phase 1 : uniquement l'accès au workspace.
/// Les phases suivantes y ajouteront les portées (déploiements, runs possédés…) et les actions.
/// </summary>
public interface IAccessPolicy
{
    ValueTask<bool> CanAccessWorkspaceAsync(GatewayUser user, PrefectWorkspace workspace, CancellationToken cancellationToken = default);
}
