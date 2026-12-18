using System.Collections.Concurrent;
using WurthFrance.Web.PrefectGateway.Models;

namespace WurthFrance.Web.PrefectGateway.Services.Impl
{
    
    internal record PrefectWorkspaceRole(Guid Id, string Name, PrefectApiPermission Permissions);

    internal record PrefectWorkspaceMembership(Guid AccountId, Guid WorkspaceId, Guid RoleId);

    public class InMemoryRbacService : IGatewayAccountService, IPrefectWorkspaceService, IPrefectApiPermissionService
    {
        private readonly ConcurrentDictionary<Guid, GatewayAccount>         _accounts = new();
        private readonly ConcurrentDictionary<Guid, PrefectWorkspace>       _workspaces = new();
        private readonly ConcurrentDictionary<Guid, PrefectWorkspaceRole>   _roles = new();
        private readonly ConcurrentBag<PrefectWorkspaceMembership>          _memberships = [];

        public InMemoryRbacService()
        {
            PrefectWorkspaceRole viewerRole = new(new("beb989e3-2d01-4095-a656-7b8aea3520dc"), "Viewer", PrefectApiPermission.AllRead);
            PrefectWorkspaceRole editorRole = new(new("225aef78-44aa-4f0e-bbb4-893fb520d6eb"), "Editor", PrefectApiPermission.AllRead);
            PrefectWorkspaceRole adminRole  = new(new("c07fa7bc-f2ef-463c-b6fc-eaf6864bffd8"), "Admin", PrefectApiPermission.AllRead);

            GatewayAccount demoAccount = new()
            {
                Id = new("c456cd79-14f7-4aa3-8e23-540c7fbda6ae"),
                Name = "Demo Account",
            };

            GatewayAccount adminAccount = new()
            {
                Id = new("e7389b59-8a6b-4dfd-aabf-61635a6957b6"),
                Name = "Demo Account",
            };

            PrefectWorkspace workspace = new()
            {
                Id = new("cb5dfb0c-db33-4fa2-b738-5bd586404031"),
                Name = "Demo Workspace",
                ApiBaseUrl = "http://localhost:4200/api",
                AuthString = "admin:pass"
            };

            _roles.TryAdd(viewerRole.Id, viewerRole);
            _roles.TryAdd(editorRole.Id, editorRole);
            _roles.TryAdd(adminRole.Id, adminRole);

            _accounts.TryAdd(demoAccount.Id, demoAccount);
            _accounts.TryAdd(adminAccount.Id, adminAccount);

            _workspaces.TryAdd(workspace.Id, workspace);

            _memberships.Add(new(demoAccount.Id, workspace.Id, viewerRole.Id));
            _memberships.Add(new(adminAccount.Id, workspace.Id, adminRole.Id));
        }
        
        public Task<IGatewayAccount?> GetAccountAsync(Guid accountId, CancellationToken cancellationToken)
        {
            _accounts.TryGetValue(accountId, out GatewayAccount? account);
            return Task.FromResult<IGatewayAccount?>(account);
        }

        public Task<PrefectApiPermission?> GetEffectivePermissionsAsync(Guid accountId, Guid workspaceId, CancellationToken cancellationToken = default)
        {
            Guid roleId = _memberships.FirstOrDefault(m => m.AccountId == accountId && m.WorkspaceId == workspaceId)?.RoleId ?? Guid.Empty;
            _roles.TryGetValue(roleId, out PrefectWorkspaceRole? role);
            return Task.FromResult(role?.Permissions);
        }

        public Task<IPrefectWorkspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default)
        {
            _workspaces.TryGetValue(workspaceId, out PrefectWorkspace? workspace);
            return Task.FromResult<IPrefectWorkspace?>(workspace);
        }

        public Task<IGatewayAccount?> ResolveAccountAsync(string apikeyOrIdentifier, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public Task<IGatewayAccount?> ResolveAccountAsync(string username, string passord, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }
    }
}
