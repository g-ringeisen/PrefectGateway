namespace WurthFrance.PrefectGateway.Core.Routing;

/// <summary>
/// Catalogue des routes Prefect exposées par la gateway.
/// Ajouter une route ici l'ouvre à tous les utilisateurs ayant accès au workspace :
/// chaque ajout doit préciser son traitement et être couvert par un test.
/// </summary>
public static class PrefectRoutes
{
    private const string Deployment = "Deployment not found.";
    private const string Flow = "Flow not found.";
    private const string FlowRun = "Flow run not found.";
    private const string TaskRun = "Task run not found.";
    private const string Artifact = "Artifact not found.";

    public static RouteCatalog CreateDefault() => new(
    [
        // --- Technique : nécessaires au client Python `prefect` (aucune donnée métier) ---
        new("health", "GET", "health", RouteHandling.Passthrough),
        new("hello", "GET", "hello", RouteHandling.Passthrough),
        new("admin.version", "GET", "admin/version", RouteHandling.Passthrough),
        new("csrf-token", "GET", "csrf-token", RouteHandling.Passthrough),

        // --- Déploiements ---
        new("deployments.filter", "POST", "deployments/filter", RouteHandling.ScopedList),
        new("deployments.count", "POST", "deployments/count", RouteHandling.ScopedList),
        new("deployments.paginate", "POST", "deployments/paginate", RouteHandling.ScopedList),
        new("deployments.read", "GET", "deployments/{id:uuid}", RouteHandling.PathDeployment, Deployment),
        new("deployments.read-by-name", "GET", "deployments/name/{flow}/{deployment}", RouteHandling.ResponseDeployment, Deployment),
        new("deployments.create-flow-run", "POST", "deployments/{id:uuid}/create_flow_run", RouteHandling.RunDeployment, Deployment),
        new("deployments.pause", "POST", "deployments/{id:uuid}/pause_deployment", RouteHandling.PauseDeployment, Deployment),
        new("deployments.resume", "POST", "deployments/{id:uuid}/resume_deployment", RouteHandling.PauseDeployment, Deployment),

        // --- Flux ---
        new("flows.filter", "POST", "flows/filter", RouteHandling.ScopedList),
        new("flows.count", "POST", "flows/count", RouteHandling.ScopedList),
        new("flows.paginate", "POST", "flows/paginate", RouteHandling.ScopedList),
        new("flows.read", "GET", "flows/{id:uuid}", RouteHandling.PathFlow, Flow),
        new("flows.read-by-name", "GET", "flows/name/{name}", RouteHandling.ResponseFlow, Flow),

        // --- Flow runs ---
        new("flow_runs.filter", "POST", "flow_runs/filter", RouteHandling.ScopedList),
        new("flow_runs.count", "POST", "flow_runs/count", RouteHandling.ScopedList),
        new("flow_runs.paginate", "POST", "flow_runs/paginate", RouteHandling.ScopedList),
        new("flow_runs.read", "GET", "flow_runs/{id:uuid}", RouteHandling.ResponseFlowRun, FlowRun),
        new("flow_runs.graph", "GET", "flow_runs/{id:uuid}/graph-v2", RouteHandling.PathFlowRun, FlowRun),
        new("flow_runs.logs-download", "GET", "flow_runs/{id:uuid}/logs/download", RouteHandling.PathFlowRun, FlowRun),
        new("flow_runs.set-state", "POST", "flow_runs/{id:uuid}/set_state", RouteHandling.SetFlowRunState, FlowRun),

        // --- Task runs ---
        new("task_runs.filter", "POST", "task_runs/filter", RouteHandling.ScopedList),
        new("task_runs.count", "POST", "task_runs/count", RouteHandling.ScopedList),
        new("task_runs.paginate", "POST", "task_runs/paginate", RouteHandling.ScopedList),
        new("task_runs.read", "GET", "task_runs/{id:uuid}", RouteHandling.ResponseOwnedByFlowRun, TaskRun),

        // --- Logs ---
        new("logs.filter", "POST", "logs/filter", RouteHandling.ScopedLogs),

        // --- Artefacts ---
        new("artifacts.filter", "POST", "artifacts/filter", RouteHandling.ScopedList),
        new("artifacts.count", "POST", "artifacts/count", RouteHandling.ScopedList),
        new("artifacts.latest-filter", "POST", "artifacts/latest/filter", RouteHandling.ScopedList),
        new("artifacts.latest-count", "POST", "artifacts/latest/count", RouteHandling.ScopedList),
        new("artifacts.read", "GET", "artifacts/{id:uuid}", RouteHandling.ResponseOwnedByFlowRun, Artifact),
        new("artifacts.read-latest", "GET", "artifacts/{key}/latest", RouteHandling.ResponseOwnedByFlowRun, Artifact),
    ]);
}
