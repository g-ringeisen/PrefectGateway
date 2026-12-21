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
    public async Task<IReadOnlySet<Guid>> GetRunnableDeploymentsAsync(string workspaceId, CancellationToken ct = default) =>
        (await GetScopeAsync(workspaceId, ct)).RunnableDeployments;

    /// <summary>
    /// Déploiements dont l'utilisateur peut annuler les runs. Sert seulement à afficher ou non le bouton « Annuler » :
    /// la garde revérifie le droit au moment de l'annulation.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> GetCancellableDeploymentsAsync(string workspaceId, CancellationToken ct = default) =>
        (await GetScopeAsync(workspaceId, ct)).CancellableDeployments;

    /// <summary>
    /// Déploiements dont l'utilisateur peut forcer l'état des runs terminés. Sert seulement à afficher ou non
    /// le bouton « Changer l'état » : la garde revérifie le droit.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> GetStateChangeableDeploymentsAsync(string workspaceId, CancellationToken ct = default) =>
        (await GetScopeAsync(workspaceId, ct)).StateChangeableDeployments;

    private async Task<AccessScope> GetScopeAsync(string workspaceId, CancellationToken ct)
    {
        var user = await GetUserAsync();
        var workspace = await workspaces.FindAsync(workspaceId, ct);
        if (workspace is null || !await accessPolicy.CanAccessWorkspaceAsync(user, workspace, ct))
            throw new PrefectApiException(404, "Workspace not found.");
        try
        {
            return await accessPolicy.GetScopeAsync(user, workspace, ct);
        }
        catch (PrefectAdminException)
        {
            throw new PrefectApiException(502, "PrefectGateway could not resolve access rights.");
        }
    }

    // ---------- Prefect ----------

    /// <summary>
    /// Tous les déploiements visibles, triés par nom (noms, tags et choix des filtres). Lus par pages de 200, du plus récent
    /// au plus ancien : contrairement au nom, la date de création départage les déploiements d'une page à l'autre.
    /// Pour une liste paginée : <see cref="GetDeploymentPageAsync"/>.
    /// </summary>
    public async Task<List<Deployment>> GetDeploymentsAsync(string workspaceId, CancellationToken ct = default)
    {
        var all = await ReadAllAsync(offset => PostAsync<List<Deployment>>(workspaceId, "deployments/filter",
            new { sort = "CREATED_DESC", offset, limit = PageSize }, ct), PageSize);
        // Un déploiement créé pendant la lecture décale les pages : le même peut être lu deux fois.
        return all.DistinctBy(d => d.Id).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Une page de déploiements selon les critères de la liste des flux (filtrés, triés et paginés par Prefect).</summary>
    public Task<DeploymentPage> GetDeploymentPageAsync(string workspaceId, DeploymentQuery query, CancellationToken ct = default) =>
        PostAsync<DeploymentPage>(workspaceId, "deployments/paginate", query.ToPaginateBody(), ct);

    /// <summary>Les déploiements donnés (200 au plus), dans l'ordre demandé ; ceux qui n'existent plus sont absents.</summary>
    public async Task<List<Deployment>> GetDeploymentsByIdAsync(string workspaceId, IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return [];
        var found = (await PostAsync<List<Deployment>>(workspaceId, "deployments/filter",
            new { deployments = new { id = new { any_ = ids } }, offset = 0, limit = PageSize }, ct)).ToDictionary(d => d.Id);
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    public async Task<List<Flow>> GetFlowsAsync(string workspaceId, IEnumerable<Guid> flowIds, CancellationToken ct = default)
    {
        var result = new List<Flow>();
        foreach (var ids in flowIds.Distinct().Chunk(PageSize))
        {
            result.AddRange(await PostAsync<List<Flow>>(workspaceId, "flows/filter",
                new { flows = new { id = new { any_ = ids } }, sort = "NAME_ASC", offset = 0, limit = PageSize }, ct));
        }
        return result;
    }

    /// <summary>Lit une liste page par page (<paramref name="readPage"/> reçoit la position), jusqu'à une page incomplète.</summary>
    internal static async Task<List<T>> ReadAllAsync<T>(Func<int, Task<List<T>>> readPage, int pageSize)
    {
        var result = new List<T>();
        while (true)
        {
            var page = await readPage(result.Count);
            result.AddRange(page);
            if (page.Count < pageSize)
                return result;
        }
    }

    /// <summary>
    /// Derniers runs déjà partis ou attendus (date prévue passée) de chacun des déploiements donnés,
    /// du plus récent au plus ancien : alimente la colonne « Activité » (comme l'interface Prefect).
    /// Un appel par déploiement, en parallèle, pour qu'un déploiement très actif n'éclipse pas les autres.
    /// </summary>
    public async Task<Dictionary<Guid, List<FlowRun>>> GetRecentRunsAsync(
        string workspaceId, IEnumerable<Guid> deploymentIds, int count, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var calls = deploymentIds.Distinct().Select(async id => (Id: id, Runs: await PostAsync<List<FlowRun>>(workspaceId, "flow_runs/filter", new
        {
            deployments = new { id = new { any_ = new[] { id } } },
            flow_runs = new { expected_start_time = new { before_ = now } },
            sort = "EXPECTED_START_TIME_DESC",
            offset = 0,
            limit = count,
        }, ct)));
        return (await Task.WhenAll(calls)).ToDictionary(r => r.Id, r => r.Runs);
    }

    public Task<Deployment> GetDeploymentAsync(string workspaceId, Guid deploymentId, CancellationToken ct = default) =>
        SendAsync<Deployment>(workspaceId, HttpMethod.Get, $"deployments/{deploymentId}", null, ct);

    public Task<Flow> GetFlowAsync(string workspaceId, Guid flowId, CancellationToken ct = default) =>
        SendAsync<Flow>(workspaceId, HttpMethod.Get, $"flows/{flowId}", null, ct);

    /// <summary>Une page de runs selon les critères de la liste des runs (filtrés, triés et paginés par Prefect).</summary>
    public Task<FlowRunPage> GetFlowRunPageAsync(string workspaceId, RunQuery query, CancellationToken ct = default) =>
        PostAsync<FlowRunPage>(workspaceId, "flow_runs/paginate", query.ToPaginateBody(DateTimeOffset.UtcNow), ct);

    /// <summary>Nombre de runs par pastille d'état (clé de <see cref="RunStatus"/>) : un appel par pastille, en parallèle.</summary>
    public async Task<Dictionary<string, int>> CountFlowRunsByStatusAsync(string workspaceId, RunQuery query, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var calls = RunStatus.All.Select(async status => (status.Key, Count: await PostAsync<int>(
            workspaceId, "flow_runs/count", (query with { Statuses = [status.Key] }).ToFilterBody(now), ct)));
        return (await Task.WhenAll(calls)).ToDictionary(c => c.Key, c => c.Count);
    }

    public Task<FlowRun> GetFlowRunAsync(string workspaceId, Guid flowRunId, CancellationToken ct = default) =>
        SendAsync<FlowRun>(workspaceId, HttpMethod.Get, $"flow_runs/{flowRunId}", null, ct);

    /// <summary>
    /// Logs du run, du plus ancien au plus récent, à partir de la position <paramref name="offset"/>
    /// (les logs déjà lus sont sautés : sert au suivi d'un run en cours). Au plus <paramref name="max"/> lignes,
    /// lues par pages de 200.
    /// </summary>
    public async Task<List<LogEntry>> GetLogsAsync(string workspaceId, Guid flowRunId, int offset, int max, CancellationToken ct = default)
    {
        var result = new List<LogEntry>();
        while (result.Count < max)
        {
            var page = await PostAsync<List<LogEntry>>(workspaceId, "logs/filter", new
            {
                logs = new { flow_run_id = new { any_ = new[] { flowRunId } } },
                sort = "TIMESTAMP_ASC",
                offset = offset + result.Count,
                limit = Math.Min(PageSize, max - result.Count),
            }, ct);
            result.AddRange(page);
            if (page.Count < PageSize)
                break;
        }
        return result;
    }

    /// <summary>Tâches du run, toutes tentatives confondues, dans l'ordre de démarrage ; au plus <paramref name="max"/>, par pages de 200.</summary>
    public async Task<List<TaskRun>> GetTaskRunsAsync(string workspaceId, Guid flowRunId, int max, CancellationToken ct = default)
    {
        var result = new Dictionary<Guid, TaskRun>(); // une tâche peut changer de page entre deux appels
        for (var offset = 0; offset < max; offset += PageSize)
        {
            var page = await PostAsync<List<TaskRun>>(workspaceId, "task_runs/filter", new
            {
                flow_runs = new { id = new { any_ = new[] { flowRunId } } },
                sort = "EXPECTED_START_TIME_ASC",
                offset,
                limit = Math.Min(PageSize, max - offset),
            }, ct);
            foreach (var task in page)
                result[task.Id] = task;
            if (page.Count < PageSize)
                break;
        }
        return [.. result.Values];
    }

    /// <summary>Noms des task runs donnés (étiquette de leurs logs), en un appel.</summary>
    public async Task<Dictionary<Guid, string>> GetTaskRunNamesAsync(string workspaceId, IEnumerable<Guid> taskRunIds, CancellationToken ct = default)
    {
        var ids = taskRunIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];
        var taskRuns = await PostAsync<List<TaskRun>>(workspaceId, "task_runs/filter", new
        {
            task_runs = new { id = new { any_ = ids } },
            offset = 0,
            limit = PageSize,
        }, ct);
        return taskRuns.ToDictionary(t => t.Id, t => t.Name);
    }

    /// <summary>
    /// Demande l'annulation du run (état CANCELLING, droit Cancel). Renvoie null si Prefect l'accepte,
    /// sinon la raison du refus (run déjà terminé…).
    /// </summary>
    public Task<string?> CancelFlowRunAsync(string workspaceId, Guid flowRunId, CancellationToken ct = default) =>
        SetFlowRunStateAsync(workspaceId, flowRunId, new { state = new { type = "CANCELLING", name = "Cancelling" }, force = false }, ct);

    /// <summary>
    /// Nouvelle tentative d'un run terminé (droit Run) : le même run repasse en « AwaitingRetry », avec les mêmes paramètres.
    /// Renvoie null si Prefect l'accepte, sinon la raison du refus.
    /// </summary>
    public Task<string?> RetryFlowRunAsync(string workspaceId, Guid flowRunId, CancellationToken ct = default) =>
        SetFlowRunStateAsync(workspaceId, flowRunId,
            new { state = new { type = "SCHEDULED", name = "AwaitingRetry" }, force = true }, ct);

    /// <summary>
    /// Force l'état terminal d'un run terminé (droit ChangeState) : COMPLETED, FAILED, CANCELLED ou CRASHED.
    /// La gateway ajoute l'utilisateur au message. Renvoie null si Prefect l'accepte, sinon la raison du refus.
    /// </summary>
    public Task<string?> ForceFlowRunStateAsync(string workspaceId, Guid flowRunId, string stateType, string reason, CancellationToken ct = default) =>
        SetFlowRunStateAsync(workspaceId, flowRunId, new
        {
            state = new { type = stateType, name = stateType[..1] + stateType[1..].ToLowerInvariant(), message = reason },
            force = true,
        }, ct);

    private async Task<string?> SetFlowRunStateAsync(string workspaceId, Guid flowRunId, object body, CancellationToken ct)
    {
        var result = await PostAsync<OrchestrationResult>(workspaceId, $"flow_runs/{flowRunId}/set_state", body, ct);
        if (result.Status == "ACCEPT")
            return null;
        return result.Details?["reason"]?.GetValue<string>() ?? $"Prefect a répondu {result.Status}.";
    }

    /// <summary>Prochains runs planifiés du déploiement, du plus proche au plus lointain.</summary>
    public Task<List<FlowRun>> GetUpcomingRunsAsync(string workspaceId, Guid deploymentId, int limit, CancellationToken ct = default) =>
        PostAsync<List<FlowRun>>(workspaceId, "flow_runs/filter", new
        {
            deployments = new { id = new { any_ = new[] { deploymentId } } },
            flow_runs = new { state = new { type = new { any_ = new[] { "SCHEDULED" } } } },
            sort = "EXPECTED_START_TIME_ASC",
            offset = 0,
            limit,
        }, ct);

    /// <summary>Runs passés ou en cours du déploiement (tout sauf les planifiés), du plus récent au plus ancien.</summary>
    public Task<List<FlowRun>> GetPastRunsAsync(string workspaceId, Guid deploymentId, int limit, CancellationToken ct = default) =>
        PostAsync<List<FlowRun>>(workspaceId, "flow_runs/filter", new
        {
            deployments = new { id = new { any_ = new[] { deploymentId } } },
            flow_runs = new { state = new { type = new { not_any_ = new[] { "SCHEDULED" } } } },
            sort = "EXPECTED_START_TIME_DESC",
            offset = 0,
            limit,
        }, ct);

    /// <summary>
    /// Artefacts du dernier run du déploiement qui en a produit (vide s'il n'y en a aucun).
    /// Les 50 derniers artefacts suffisent à trouver ce run.
    /// </summary>
    public async Task<List<Artifact>> GetLatestRunArtifactsAsync(string workspaceId, Guid deploymentId, CancellationToken ct = default)
    {
        var artifacts = await PostAsync<List<Artifact>>(workspaceId, "artifacts/filter", new
        {
            deployments = new { id = new { any_ = new[] { deploymentId } } },
            sort = "CREATED_DESC",
            offset = 0,
            limit = 50,
        }, ct);

        artifacts.RemoveAll(a => !ArtifactContent.IsDisplayable(a));
        var runId = artifacts.FirstOrDefault(a => a.FlowRunId is not null)?.FlowRunId;
        return artifacts.Where(a => a.FlowRunId == runId && runId is not null).OrderBy(a => a.Created).ToList();
    }

    /// <summary>
    /// Pour chaque déploiement donné, les artefacts de son dernier run qui en a produit.
    /// Deux appels à Prefect quel que soit le nombre de déploiements : les 200 artefacts les plus récents,
    /// puis les runs qui les ont produits (pour connaître leur déploiement).
    /// Un déploiement dont les derniers artefacts sont plus anciens que ces 200-là n'en affiche pas.
    /// </summary>
    public async Task<Dictionary<Guid, List<Artifact>>> GetLatestArtifactsByDeploymentAsync(
        string workspaceId, IEnumerable<Guid> deploymentIds, CancellationToken ct = default)
    {
        var ids = deploymentIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];

        var artifacts = await PostAsync<List<Artifact>>(workspaceId, "artifacts/filter", new
        {
            deployments = new { id = new { any_ = ids } },
            sort = "CREATED_DESC",
            offset = 0,
            limit = PageSize,
        }, ct);

        artifacts.RemoveAll(a => !ArtifactContent.IsDisplayable(a));
        var runIds = artifacts.Select(a => a.FlowRunId).OfType<Guid>().Distinct().ToArray();
        if (runIds.Length == 0)
            return [];
        var runs = await PostAsync<List<FlowRun>>(workspaceId, "flow_runs/filter", new
        {
            flow_runs = new { id = new { any_ = runIds } },
            offset = 0,
            limit = PageSize,
        }, ct);

        var deploymentOfRun = runs
            .Where(r => r.DeploymentId is not null)
            .ToDictionary(r => r.Id, r => r.DeploymentId!.Value);
        return LatestRunArtifactsByDeployment(artifacts, deploymentOfRun);
    }

    /// <summary>
    /// Regroupe des artefacts (du plus récent au plus ancien) par déploiement, en ne gardant que ceux du
    /// run le plus récent de chaque déploiement, dans leur ordre de création.
    /// </summary>
    internal static Dictionary<Guid, List<Artifact>> LatestRunArtifactsByDeployment(
        IEnumerable<Artifact> newestFirst, IReadOnlyDictionary<Guid, Guid> deploymentOfRun)
    {
        var latestRun = new Dictionary<Guid, Guid>(); // déploiement → run
        var byRun = new Dictionary<Guid, List<Artifact>>();
        foreach (var artifact in newestFirst)
        {
            if (artifact.FlowRunId is not { } runId || !deploymentOfRun.TryGetValue(runId, out var deploymentId))
                continue;
            latestRun.TryAdd(deploymentId, runId);
            if (latestRun[deploymentId] == runId)
                (byRun.TryGetValue(runId, out var list) ? list : byRun[runId] = []).Add(artifact);
        }
        return latestRun.ToDictionary(e => e.Key, e => Enumerable.Reverse(byRun[e.Value]).ToList());
    }

    /// <summary>Artefacts des runs donnés, regroupés par run, dans leur ordre de création (un seul appel).</summary>
    public async Task<Dictionary<Guid, List<Artifact>>> GetArtifactsByRunAsync(
        string workspaceId, IEnumerable<Guid> runIds, CancellationToken ct = default)
    {
        var ids = runIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];
        var artifacts = await PostAsync<List<Artifact>>(workspaceId, "artifacts/filter", new
        {
            flow_runs = new { id = new { any_ = ids } },
            sort = "CREATED_DESC",
            offset = 0,
            limit = PageSize,
        }, ct);
        return artifacts
            .Where(a => a.FlowRunId is not null && ArtifactContent.IsDisplayable(a))
            .GroupBy(a => a.FlowRunId!.Value)
            .ToDictionary(g => g.Key, g => g.Reverse().ToList());
    }

    /// <summary>Met en pause ou reprend la planification du déploiement (droit Run).</summary>
    public Task SetPausedAsync(string workspaceId, Guid deploymentId, bool paused, CancellationToken ct = default) =>
        SendAsync<JsonNode?>(workspaceId, HttpMethod.Post,
            $"deployments/{deploymentId}/{(paused ? "pause_deployment" : "resume_deployment")}", null, ct, allowEmpty: true);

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

    private Task<T> PostAsync<T>(string workspaceId, string path, object body, CancellationToken ct) =>
        SendAsync<T>(workspaceId, HttpMethod.Post, path, body, ct);

    /// <param name="allowEmpty">Réponse sans corps acceptée (actions) : renvoie alors default.</param>
    private async Task<T> SendAsync<T>(
        string workspaceId, HttpMethod method, string path, object? body, CancellationToken ct, bool allowEmpty = false)
    {
        var user = await GetUserAsync();
        var response = await client.SendAsync(user, workspaceId, method, path, body, ct);
        if (!response.IsSuccess)
            throw new PrefectApiException(response.StatusCode, ReadDetail(response.Body) ?? $"HTTP {response.StatusCode}");

        if (allowEmpty && response.Body.Length == 0)
            return default!;
        return JsonSerializer.Deserialize<T>(response.Body, Json)
               ?? (allowEmpty ? default! : throw new PrefectApiException(502, "Empty response from Prefect."));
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
