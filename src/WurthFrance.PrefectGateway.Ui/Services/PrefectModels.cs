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
    JsonObject? Parameters);

/// <summary>Planification d'un déploiement ; <see cref="Schedule"/> contient "cron", "interval" ou "rrule".</summary>
public sealed record DeploymentSchedule(bool? Active, JsonObject? Schedule);

public sealed record Flow(Guid Id, string Name);

public sealed record FlowRun(
    Guid Id,
    string Name,
    Guid? DeploymentId,
    string? StateType,
    string? StateName,
    DateTimeOffset? StartTime,
    DateTimeOffset? ExpectedStartTime);

/// <summary>Workspace accessible à l'utilisateur.</summary>
public sealed record WorkspaceSummary(string Id, string Name);

/// <summary>Erreur d'un appel : statut HTTP et message "detail" (format Prefect).</summary>
public sealed class PrefectApiException(int statusCode, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
}
