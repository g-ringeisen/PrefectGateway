using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Authorization;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Ce que l'interface peut demander à Prefect, au nom de l'utilisateur connecté.
/// Chaque appel passe par <see cref="GuardedPrefectClient"/>, donc par la même garde que le proxy :
/// l'interface ne voit et ne fait que ce que le client Python verrait et ferait avec les mêmes droits.
/// Une instance par circuit Blazor (scoped).
/// </summary>
public sealed class PrefectApi(
    GuardedPrefectClient client,
    AuthenticationStateProvider authentication,
    IWorkspaceStore workspaces,
    IAccessPolicy accessPolicy)
{
    /// <summary>Limite de Prefect par page (PREFECT_API_DEFAULT_LIMIT).</summary>
    private const int PageSize = 200;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    // ---------- Gateway ----------

    public async Task<GatewayUser> GetUserAsync()
    {
        var state = await authentication.GetAuthenticationStateAsync();
        return GatewayUser.FromPrincipal(state.User) ?? throw new PrefectApiException(401, "Authentication required.");
    }

    /// <summary>Workspaces où l'utilisateur a au moins un droit.</summary>
    public async Task<IReadOnlyList<WorkspaceSummary>> GetWorkspacesAsync(CancellationToken ct = default)
    {
        var user = await GetUserAsync();
        var result = new List<WorkspaceSummary>();
        foreach (var workspace in await workspaces.ListAsync(ct))
        {
            if (await accessPolicy.CanAccessWorkspaceAsync(user, workspace, ct))
                result.Add(new WorkspaceSummary(workspace.Id, workspace.Name));
        }
        return result;
    }

    /// <summary>
    /// Déploiements que l'utilisateur peut lancer. Sert seulement à afficher ou non le bouton « Lancer » :
    /// la garde revérifie le droit au moment du lancement.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> GetRunnableDeploymentsAsync(string workspaceId, CancellationToken ct = default)
    {
        var user = await GetUserAsync();
        var workspace = await workspaces.FindAsync(workspaceId, ct);
        if (workspace is null || !await accessPolicy.CanAccessWorkspaceAsync(user, workspace, ct))
            throw new PrefectApiException(404, "Workspace not found.");
        try
        {
            return (await accessPolicy.GetScopeAsync(user, workspace, ct)).RunnableDeployments;
        }
        catch (PrefectAdminException)
        {
            throw new PrefectApiException(502, "PrefectGateway could not resolve access rights.");
        }
    }

    // ---------- Prefect ----------

    public Task<List<Deployment>> GetDeploymentsAsync(string workspaceId, CancellationToken ct = default) =>
        PostAsync<List<Deployment>>(workspaceId, "deployments/filter",
            new { sort = "NAME_ASC", offset = 0, limit = PageSize }, ct);

    public async Task<List<Flow>> GetFlowsAsync(string workspaceId, IEnumerable<Guid> flowIds, CancellationToken ct = default)
    {
        var ids = flowIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];
        return await PostAsync<List<Flow>>(workspaceId, "flows/filter",
            new { flows = new { id = new { any_ = ids } }, sort = "NAME_ASC", offset = 0, limit = PageSize }, ct);
    }

    /// <summary>Dernier run de chacun des déploiements donnés (un seul appel à Prefect).</summary>
    public async Task<Dictionary<Guid, FlowRun>> GetLatestRunsAsync(
        string workspaceId, IEnumerable<Guid> deploymentIds, CancellationToken ct = default)
    {
        var ids = deploymentIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];

        var runs = await PostAsync<List<FlowRun>>(workspaceId, "flow_runs/filter", new
        {
            deployments = new { id = new { any_ = ids } },
            sort = "EXPECTED_START_TIME_DESC",
            offset = 0,
            limit = PageSize,
        }, ct);

        // Triés du plus récent au plus ancien : on garde le premier de chaque déploiement.
        var latest = new Dictionary<Guid, FlowRun>();
        foreach (var run in runs)
        {
            if (run.DeploymentId is { } id)
                latest.TryAdd(id, run);
        }
        return latest;
    }

    /// <summary>Lance un run du déploiement, maintenant ou à la date donnée.</summary>
    public Task<FlowRun> CreateFlowRunAsync(
        string workspaceId, Guid deploymentId, JsonObject parameters, DateTimeOffset? scheduledTime, CancellationToken ct = default)
    {
        var body = new JsonObject { ["parameters"] = parameters };
        if (scheduledTime is { } at)
        {
            body["state"] = new JsonObject
            {
                ["type"] = "SCHEDULED",
                ["state_details"] = new JsonObject { ["scheduled_time"] = at.ToUniversalTime().ToString("O") },
            };
        }
        return PostAsync<FlowRun>(workspaceId, $"deployments/{deploymentId}/create_flow_run", body, ct);
    }

    private async Task<T> PostAsync<T>(string workspaceId, string path, object body, CancellationToken ct)
    {
        var user = await GetUserAsync();
        var response = await client.SendAsync(user, workspaceId, HttpMethod.Post, path, body, ct);
        if (!response.IsSuccess)
            throw new PrefectApiException(response.StatusCode, ReadDetail(response.Body) ?? $"HTTP {response.StatusCode}");

        return JsonSerializer.Deserialize<T>(response.Body, Json)
               ?? throw new PrefectApiException(502, "Empty response from Prefect.");
    }

    /// <summary>"detail" d'une erreur Prefect : chaîne, ou liste d'erreurs de validation ({loc, msg}).</summary>
    internal static string? ReadDetail(byte[] body)
    {
        try
        {
            var detail = JsonNode.Parse(body)?["detail"];
            if (detail is JsonValue value && value.TryGetValue<string>(out var text))
                return text;
            if (detail is JsonArray errors)
            {
                var parts = errors
                    .Select(e => (Message: e?["msg"]?.GetValue<string>(), Location: e?["loc"] as JsonArray))
                    .Where(e => e.Message is not null)
                    .Select(e =>
                    {
                        var location = string.Join('.', (e.Location ?? []).Select(l => l?.ToString()).Where(l => l != "body"));
                        return location.Length > 0 ? $"{location} : {e.Message}" : e.Message;
                    })
                    .ToList();
                return parts.Count > 0 ? string.Join(" ; ", parts) : null;
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }
}
