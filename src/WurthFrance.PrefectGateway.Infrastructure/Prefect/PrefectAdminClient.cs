using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Workspaces;

namespace WurthFrance.PrefectGateway.Infrastructure.Prefect;

/// <summary>
/// Appels de la gateway elle-même vers Prefect, avec l'auth string admin du workspace.
/// Sert uniquement à résoudre les droits : jamais exposé tel quel aux utilisateurs.
/// </summary>
public sealed class PrefectAdminClient(IHttpClientFactory httpClientFactory) : IFlowRunOwnership
{
    public const string HttpClientName = "PrefectAdmin";

    /// <summary>Taille de page maximale acceptée par Prefect (PREFECT_API_DEFAULT_LIMIT).</summary>
    private const int PageSize = 200;

    /// <summary>Tous les déploiements du workspace, avec le nom de leur flux.</summary>
    public async Task<IReadOnlyList<DeploymentInfo>> ListDeploymentsAsync(PrefectWorkspace workspace, CancellationToken cancellationToken)
    {
        var deployments = new List<DeploymentDto>();
        for (var offset = 0; ; offset += PageSize)
        {
            var page = await PostAsync<List<DeploymentDto>>(workspace, "deployments/filter",
                new { limit = PageSize, offset, sort = "CREATED_DESC" }, cancellationToken);
            deployments.AddRange(page);
            if (page.Count < PageSize)
                break;
        }

        var flowNames = new Dictionary<Guid, string>();
        foreach (var chunk in deployments.Select(d => d.FlowId).Distinct().Chunk(PageSize))
        {
            var flows = await PostAsync<List<FlowDto>>(workspace, "flows/filter",
                new { limit = PageSize, flows = new { id = new { any_ = chunk } } }, cancellationToken);
            foreach (var flow in flows)
                flowNames[flow.Id] = flow.Name;
        }

        return deployments
            .Select(d => new DeploymentInfo(
                d.Id,
                d.Name,
                d.FlowId,
                flowNames.GetValueOrDefault(d.FlowId, ""),
                (d.Tags ?? []).ToHashSet(StringComparer.Ordinal)))
            .ToList();
    }

    public async ValueTask<IReadOnlySet<Guid>> FilterByDeploymentsAsync(
        PrefectWorkspace workspace,
        IReadOnlyCollection<Guid> flowRunIds,
        IReadOnlySet<Guid> deploymentIds,
        CancellationToken cancellationToken = default)
    {
        var result = new HashSet<Guid>();
        if (flowRunIds.Count == 0 || deploymentIds.Count == 0)
            return result;

        foreach (var chunk in flowRunIds.Distinct().Chunk(PageSize))
        {
            var runs = await PostAsync<List<FlowRunDto>>(workspace, "flow_runs/filter", new
            {
                limit = PageSize,
                flow_runs = new { id = new { any_ = chunk } },
                deployments = new { id = new { any_ = deploymentIds } },
            }, cancellationToken);

            // Double vérification côté gateway, indépendante du filtre Prefect.
            foreach (var run in runs)
            {
                if (run.DeploymentId is { } d && deploymentIds.Contains(d) && chunk.Contains(run.Id))
                    result.Add(run.Id);
            }
        }

        return result;
    }

    public async ValueTask<FlowRunSummary?> FindAsync(PrefectWorkspace workspace, Guid flowRunId, CancellationToken cancellationToken = default)
    {
        var runs = await PostAsync<List<FlowRunDto>>(workspace, "flow_runs/filter", new
        {
            limit = 1,
            flow_runs = new { id = new { any_ = new[] { flowRunId } } },
        }, cancellationToken);
        return runs.FirstOrDefault(r => r.Id == flowRunId) is { } run
            ? new FlowRunSummary(run.Id, run.DeploymentId, run.StateType)
            : null;
    }

    private async Task<T> PostAsync<T>(PrefectWorkspace workspace, string path, object body, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(workspace.ApiBaseUrl.AbsoluteUri + path))
        {
            Content = JsonContent.Create(body),
        };
        if (!string.IsNullOrEmpty(workspace.AuthString))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(workspace.AuthString)));
        }

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new PrefectAdminException(
                    $"Prefect a répondu {(int)response.StatusCode} sur {path} (workspace {workspace.Id}).");
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                   ?? throw new PrefectAdminException($"Réponse vide de Prefect sur {path} (workspace {workspace.Id}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Réseau, délai dépassé ou réponse illisible : une seule erreur pour l'appelant.
            throw new PrefectAdminException($"Appel admin {path} impossible (workspace {workspace.Id}) : {ex.Message}", ex);
        }
    }

    private sealed record DeploymentDto(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("flow_id")] Guid FlowId,
        [property: JsonPropertyName("tags")] List<string>? Tags);

    private sealed record FlowDto(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("name")] string Name);

    private sealed record FlowRunDto(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("deployment_id")] Guid? DeploymentId,
        [property: JsonPropertyName("state_type")] string? StateType = null);
}
