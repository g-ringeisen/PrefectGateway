using System;
using System.Collections.Generic;
using System.Text;
using WurthFrance.Web.PrefectGateway.Models;

namespace WurthFrance.Web.PrefectGateway.Services;

public interface IPrefectApiPermissionService
{
    /// <summary>
    /// Retourne les permissions effectives d'un utilisateur sur un workspace donné,
    /// ou null si l'utilisateur n'est pas membre du workspace.
    /// </summary>
    Task<PrefectApiPermission?> GetEffectivePermissionsAsync(
        Guid accountId, Guid workspaceId, CancellationToken cancellationToken = default);
}
