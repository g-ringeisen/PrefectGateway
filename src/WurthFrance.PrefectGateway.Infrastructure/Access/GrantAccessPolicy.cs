using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;

namespace WurthFrance.PrefectGateway.Infrastructure.Access;

/// <summary>
/// Droits déclarés en configuration (Gateway:Workspaces:{id}:Grants), résolus contre la liste
/// des déploiements de Prefect, mise en cache par workspace.
/// </summary>
public sealed class GrantAccessPolicy(
    IOptionsMonitor<GatewayOptions> options,
    PrefectAdminClient prefect,
    TimeProvider timeProvider) : IAccessPolicy
{
    private readonly ConcurrentDictionary<string, CacheEntry> _deployments = new(StringComparer.Ordinal);

    public ValueTask<bool> CanAccessWorkspaceAsync(GatewayUser user, PrefectWorkspace workspace, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(GetGrants(workspace.Id).Any(g => g.AppliesTo(user)));

    public async ValueTask<AccessScope> GetScopeAsync(GatewayUser user, PrefectWorkspace workspace, CancellationToken cancellationToken = default)
    {
        var grants = GetGrants(workspace.Id);
        if (!grants.Any(g => g.AppliesTo(user)))
            return AccessScope.Empty;

        var deployments = await GetDeploymentsAsync(workspace, cancellationToken);
        return AccessScopeBuilder.Build(user, grants, deployments);
    }

    private IReadOnlyList<DeploymentGrant> GetGrants(string workspaceId)
    {
        if (!options.CurrentValue.Workspaces.TryGetValue(workspaceId, out var ws))
            return [];
        return ws.Grants.Select(ToGrant).ToList();
    }

    internal static DeploymentGrant ToGrant(GrantOptions grant)
    {
        var actions = DeploymentAction.None;
        foreach (var action in grant.Actions)
            actions |= Enum.Parse<DeploymentAction>(action, ignoreCase: true);
        if (actions == DeploymentAction.None)
            actions = DeploymentAction.View;

        return new DeploymentGrant(
            grant.Principals,
            new DeploymentSelector(
                grant.Deployments.All,
                grant.Deployments.Tags.ToHashSet(StringComparer.Ordinal),
                grant.Deployments.Names.ToHashSet(StringComparer.Ordinal),
                grant.Deployments.Ids.ToHashSet()),
            actions | DeploymentAction.View);
    }

    /// <summary>
    /// Liste des déploiements du workspace, partagée entre utilisateurs, rafraîchie après expiration.
    /// Un seul appel à Prefect par workspace à la fois (les requêtes concurrentes attendent le même résultat).
    /// </summary>
    private async Task<IReadOnlyList<DeploymentInfo>> GetDeploymentsAsync(PrefectWorkspace workspace, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var ttl = TimeSpan.FromSeconds(Math.Max(0, options.CurrentValue.Access.DeploymentCacheSeconds));

        var entry = _deployments.AddOrUpdate(
            workspace.Id,
            _ => CacheEntry.Start(prefect, workspace, now),
            (_, existing) => existing.IsFresh(now, ttl) ? existing : CacheEntry.Start(prefect, workspace, now));

        try
        {
            return await entry.Task.WaitAsync(cancellationToken);
        }
        catch when (entry.Task.IsFaulted)
        {
            // Ne pas garder un échec en cache : la prochaine requête retentera.
            _deployments.TryRemove(new KeyValuePair<string, CacheEntry>(workspace.Id, entry));
            throw;
        }
    }

    private sealed record CacheEntry(DateTimeOffset StartedAt, Task<IReadOnlyList<DeploymentInfo>> Task)
    {
        public static CacheEntry Start(PrefectAdminClient prefect, PrefectWorkspace workspace, DateTimeOffset now) =>
            new(now, prefect.ListDeploymentsAsync(workspace, CancellationToken.None));

        public bool IsFresh(DateTimeOffset now, TimeSpan ttl) =>
            !Task.IsFaulted && (!Task.IsCompleted || now - StartedAt < ttl);
    }
}
