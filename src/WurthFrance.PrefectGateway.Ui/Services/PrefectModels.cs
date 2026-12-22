using System.Text.Json.Nodes;

namespace WurthFrance.PrefectGateway.Ui.Services;

// Objets Prefect lus par l'interface : seulement les champs affichés.
// Les noms JSON de Prefect (snake_case) sont convertis automatiquement (voir PrefectApi.Json).

public sealed record Deployment(
    Guid Id,
    string Name,
    Guid FlowId,
    string? Description,
    List<string>? Tags,
    bool Paused,
    List<DeploymentSchedule>? Schedules,
    JsonObject? ParameterOpenapiSchema,
    JsonObject? Parameters,
    string? Version = null,
    string? WorkPoolName = null,
    string? WorkQueueName = null,
    string? Status = null,
    DateTimeOffset? Created = null,
    DateTimeOffset? Updated = null);

/// <summary>Planification d'un déploiement ; <see cref="Schedule"/> contient "cron", "interval" ou "rrule".</summary>
public sealed record DeploymentSchedule(bool? Active, JsonObject? Schedule);

/// <summary>Page de déploiements renvoyée par deployments/paginate : ceux de la page, le total et le nombre de pages.</summary>
public sealed record DeploymentPage(List<Deployment> Results, int Count, int Pages, int Page);

public sealed record Flow(Guid Id, string Name);

public sealed record FlowRun(
    Guid Id,
    string Name,
    Guid? DeploymentId,
    string? StateType,
    string? StateName,
    DateTimeOffset? StartTime,
    DateTimeOffset? ExpectedStartTime,
    double? TotalRunTime = null,
    List<string>? Tags = null,
    double? EstimatedRunTime = null,
    RunCreator? CreatedBy = null,
    bool? AutoScheduled = null,
    Guid? FlowId = null,
    JsonObject? Parameters = null,
    DateTimeOffset? EndTime = null,
    int? RunCount = null,
    string? WorkQueueName = null,
    string? WorkPoolName = null,
    RunState? State = null);

/// <summary>Page de runs renvoyée par flow_runs/paginate : les runs de la page, le total et le nombre de pages.</summary>
public sealed record FlowRunPage(List<FlowRun> Results, int Count, int Pages, int Page);

/// <summary>État courant d'un run : seul le message (raison d'un échec, d'une annulation…) est lu ici.</summary>
public sealed record RunState(string? Message);

/// <summary>
/// Ligne de log d'un run. <see cref="Level"/> suit les niveaux Python (10 DEBUG, 20 INFO, 30 WARNING, 40 ERROR, 50 CRITICAL),
/// <see cref="Name"/> est le nom du logger (« prefect.flow_runs », « prefect.task_runs »…).
/// </summary>
public sealed record LogEntry(Guid Id, DateTimeOffset Timestamp, int Level, string? Message, string? Name, Guid? TaskRunId);

/// <summary>
/// Task run d'un run (chronologie des tâches, étiquette des logs). <see cref="TaskKey"/> est commune aux exécutions d'une même tâche,
/// <see cref="DynamicKey"/> les distingue. <see cref="FlowRunRunCount"/> : tentative du run qui l'a exécuté (0 tant qu'il n'a pas démarré).
/// </summary>
public sealed record TaskRun(
    Guid Id,
    string Name,
    string? TaskKey = null,
    string? DynamicKey = null,
    string? StateType = null,
    string? StateName = null,
    DateTimeOffset? StartTime = null,
    DateTimeOffset? EndTime = null,
    DateTimeOffset? ExpectedStartTime = null,
    int? FlowRunRunCount = null);

/// <summary>Réponse de Prefect à un changement d'état : "ACCEPT", "REJECT", "ABORT" ou "WAIT".</summary>
public sealed record OrchestrationResult(string? Status, JsonObject? Details);

/// <summary>
/// Origine d'un run selon Prefect ("created_by") : <see cref="Type"/> vaut "SCHEDULE", "AUTOMATION" (aussi pour un utilisateur
/// de la gateway, voir <see cref="WurthFrance.PrefectGateway.Core.Identity.PrefectCreator"/>), "USER"…,
/// <see cref="DisplayValue"/> est le nom lisible (planification, automatisation, utilisateur Prefect Cloud).
/// </summary>
public sealed record RunCreator(Guid? Id, string? Type, string? DisplayValue);

/// <summary>
/// Artefact produit par un run. <see cref="Type"/> : "markdown", "table", "link", "progress", "image"…
/// <see cref="Data"/> : texte markdown, URL, pourcentage ou tableau selon le type.
/// </summary>
public sealed record Artifact(
    Guid Id,
    string? Key,
    string? Type,
    string? Description,
    JsonNode? Data,
    Guid? FlowRunId,
    DateTimeOffset? Created);

/// <summary>Workspace accessible à l'utilisateur.</summary>
public sealed record WorkspaceSummary(string Id, string Name);

/// <summary>Erreur d'un appel : statut HTTP et message "detail" (format Prefect).</summary>
public sealed class PrefectApiException(int statusCode, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
}
