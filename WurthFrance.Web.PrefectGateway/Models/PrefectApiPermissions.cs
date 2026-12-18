using System;
using System.Collections.Generic;
using System.Text;

namespace WurthFrance.Web.PrefectGateway.Models;

[Flags]
public enum PrefectApiPermission : long
{
    None = 0,

    FlowsRead = 1L << 0,
    FlowsWrite = 1L << 1,

    DeploymentsRead = 1L << 2,
    DeploymentsWrite = 1L << 3,
    DeploymentsTrigger = 1L << 4, // create_flow_run, resume/pause deployment

    FlowRunsRead = 1L << 5,
    FlowRunsWrite = 1L << 6, // set_state, update, delete
    FlowRunsCancel = 1L << 7,

    TaskRunsRead = 1L << 8,
    TaskRunsWrite = 1L << 9,

    WorkPoolsRead = 1L << 10,
    WorkPoolsWrite = 1L << 11,

    BlocksRead = 1L << 12, // sans secrets
    BlocksReadSecrets = 1L << 13, // include_secrets=true, très sensible
    BlocksWrite = 1L << 14,

    VariablesRead = 1L << 15,
    VariablesWrite = 1L << 16,

    AutomationsRead = 1L << 17,
    AutomationsWrite = 1L << 18,

    ArtifactsRead = 1L << 19,
    ArtifactsWrite = 1L << 20,

    WorkspaceManage = 1L << 21, // gérer les membres/rôles du workspace

    // Rôles composites pratiques
    AllRead = FlowsRead | DeploymentsRead | FlowRunsRead | TaskRunsRead
            | WorkPoolsRead | BlocksRead | VariablesRead | AutomationsRead | ArtifactsRead,

    AllWrite = FlowsWrite | DeploymentsWrite | DeploymentsTrigger | FlowRunsWrite | FlowRunsCancel
             | TaskRunsWrite | WorkPoolsWrite | BlocksWrite | VariablesWrite | AutomationsWrite | ArtifactsWrite,

    All = AllRead | AllWrite | BlocksReadSecrets | WorkspaceManage
}

public class PrefectApiPermissions
{
    // Suffixes considérés comme "lecture" même en HTTP POST (Prefect utilise
    // POST pour ses requêtes de filtrage/agrégation).
    private static readonly string[] ReadSuffixesOnPost =
    {
        "filter", "count", "paginate", "history", "graph", "graph-v2",
        "concurrency_status", "schedules", "next-runs", "count-deployments",
        "count-task-runs", "validate"
    };

    // (préfixe de ressource) -> (permission lecture, permission écriture)
    private static readonly (string Prefix, PrefectApiPermission Read, PrefectApiPermission Write)[] ResourceMap =
    {
        ("flows",             PrefectApiPermission.FlowsRead,       PrefectApiPermission.FlowsWrite),
        ("flow_runs",         PrefectApiPermission.FlowRunsRead,    PrefectApiPermission.FlowRunsWrite),
        ("flow_run_states",   PrefectApiPermission.FlowRunsRead,    PrefectApiPermission.None),
        ("task_runs",         PrefectApiPermission.TaskRunsRead,    PrefectApiPermission.TaskRunsWrite),
        ("task_run_states",   PrefectApiPermission.TaskRunsRead,    PrefectApiPermission.None),
        ("deployments",       PrefectApiPermission.DeploymentsRead, PrefectApiPermission.DeploymentsWrite),
        ("work_pools",        PrefectApiPermission.WorkPoolsRead,   PrefectApiPermission.WorkPoolsWrite),
        ("work_queues",       PrefectApiPermission.WorkPoolsRead,   PrefectApiPermission.WorkPoolsWrite),
        ("block_types",       PrefectApiPermission.BlocksRead,      PrefectApiPermission.BlocksWrite),
        ("block_documents",   PrefectApiPermission.BlocksRead,      PrefectApiPermission.BlocksWrite),
        ("block_schemas",     PrefectApiPermission.BlocksRead,      PrefectApiPermission.BlocksWrite),
        ("variables",         PrefectApiPermission.VariablesRead,   PrefectApiPermission.VariablesWrite),
        ("automations",       PrefectApiPermission.AutomationsRead, PrefectApiPermission.AutomationsWrite),
        ("artifacts",         PrefectApiPermission.ArtifactsRead,   PrefectApiPermission.ArtifactsWrite),
        ("concurrency_limits",PrefectApiPermission.WorkPoolsRead,   PrefectApiPermission.WorkPoolsWrite),
        ("events",            PrefectApiPermission.AllRead,         PrefectApiPermission.None),
        ("logs",              PrefectApiPermission.FlowRunsRead,    PrefectApiPermission.None),
        ("task_workers",      PrefectApiPermission.TaskRunsRead,    PrefectApiPermission.None),
    };

    // Actions explicitement identifiées comme "déclenchement" plutôt que simple écriture.
    private static readonly string[] TriggerSuffixes =
    {
        "create_flow_run", "resume", "resume_deployment", "pause_deployment",
        "set_state", "bulk_set_state", "schedule"
    };

    private static readonly string[] CancelSuffixes = { "cancel", "delete" };

    public static PrefectApiPermission? Resolve(string httpMethod, string path)
    {
        var segments = (path ?? string.Empty).Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;

        var resource = segments[0].Equals("v2", StringComparison.OrdinalIgnoreCase) && segments.Length > 1
            ? segments[1]
            : segments[0];

        var entry = ResourceMap.FirstOrDefault(r =>
            r.Prefix.Equals(resource, StringComparison.OrdinalIgnoreCase));

        if (entry.Prefix is null) return null; // ressource inconnue -> à bloquer par défaut

        var lastSegment = segments[^1];
        var isGetLike = HttpMethods.IsGet(httpMethod) || HttpMethods.IsHead(httpMethod);
        var isReadPost = HttpMethods.IsPost(httpMethod)
            && ReadSuffixesOnPost.Any(s => lastSegment.Equals(s, StringComparison.OrdinalIgnoreCase));

        if (isGetLike || isReadPost)
            return entry.Read;

        // Cas spécifiques nécessitant une permission dédiée
        if (resource == "deployments" && TriggerSuffixes.Any(s => path!.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return PrefectApiPermission.DeploymentsTrigger;

        if (resource == "flow_runs" && CancelSuffixes.Any(s => lastSegment.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return PrefectApiPermission.FlowRunsCancel;

        // Lecture de blocks avec secrets (query string include_secrets=true)
        if (resource is "block_documents" or "block_types" && path!.Contains("include_secrets=true", StringComparison.OrdinalIgnoreCase))
            return PrefectApiPermission.BlocksReadSecrets;

        // Défaut : écriture
        return entry.Write;
    }
}