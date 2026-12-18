using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Jeu de données créé dans Prefect (avec l'auth string admin) pour tester la portée.
/// Les noms et tags sont suffixés pour que plusieurs exécutions cohabitent sur un même serveur.
///
///   flux Etl : déploiements FinanceDaily, FinanceMonthly (tag Finance) et Internal (sans tag)
///   flux Hr  : déploiement Payroll (tag Hr)
///   runs     : RunDaily (FinanceDaily), RunInternal (Internal), RunPayroll (Payroll), RunAdhoc (Etl, sans déploiement)
///   + logs, task runs et artefacts sur RunDaily et RunInternal.
///   flux Ops : déploiements OpsLaunch, OpsRunOnly, OpsViewOnly, OpsHidden + RunOpsHidden
///              (réservés aux tests d'actions, droits de dave uniquement : ils ne changent pas la portée d'alice et bob).
///
/// Droits configurés dans GatewayFactory : alice voit le tag Finance, bob voit "Hr/Payroll" par nom.
/// </summary>
public sealed class PrefectTestData
{
    public string Suffix { get; } = Guid.NewGuid().ToString("N")[..8];

    public string FinanceTag => $"gwt-finance-{Suffix}";
    public string HrTag => $"gwt-hr-{Suffix}";
    public string EtlFlowName => $"gwt-etl-{Suffix}";
    public string HrFlowName => $"gwt-hr-{Suffix}";
    public string ArtifactKeyDaily => $"gwt-report-daily-{Suffix}";
    public string ArtifactKeyInternal => $"gwt-report-internal-{Suffix}";
    public string OpsFlowName => $"gwt-ops-{Suffix}";

    public Guid EtlFlow { get; private set; }
    public Guid HrFlow { get; private set; }
    public Guid FinanceDaily { get; private set; }
    public Guid FinanceMonthly { get; private set; }
    public Guid Internal { get; private set; }
    public Guid Payroll { get; private set; }
    public Guid RunDaily { get; private set; }
    public Guid RunInternal { get; private set; }
    public Guid RunPayroll { get; private set; }
    public Guid RunAdhoc { get; private set; }
    public Guid TaskRunDaily { get; private set; }
    public Guid TaskRunInternal { get; private set; }
    public Guid ArtifactDaily { get; private set; }
    public Guid ArtifactInternal { get; private set; }
    public Guid OpsFlow { get; private set; }
    public Guid OpsLaunch { get; private set; }
    public Guid OpsRunOnly { get; private set; }
    public Guid OpsViewOnly { get; private set; }
    public Guid OpsHidden { get; private set; }
    public Guid RunOpsHidden { get; private set; }

    public async Task SeedAsync(Uri apiUrl, string authString)
    {
        using var client = new HttpClient { BaseAddress = apiUrl };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(authString)));

        async Task<Guid> Create(string path, object body)
        {
            using var response = await client.PostAsJsonAsync(path, body);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Seed {path} : {(int)response.StatusCode} {text}");
            return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
        }

        EtlFlow = await Create("flows/", new { name = EtlFlowName });
        HrFlow = await Create("flows/", new { name = HrFlowName });

        FinanceDaily = await Create("deployments/", new { name = "daily", flow_id = EtlFlow, tags = new[] { FinanceTag } });
        FinanceMonthly = await Create("deployments/", new { name = "monthly", flow_id = EtlFlow, tags = new[] { FinanceTag, "other" } });
        Internal = await Create("deployments/", new { name = "internal", flow_id = EtlFlow, tags = Array.Empty<string>() });
        Payroll = await Create("deployments/", new { name = "payroll", flow_id = HrFlow, tags = new[] { HrTag } });

        RunDaily = await Create($"deployments/{FinanceDaily}/create_flow_run", new { });
        RunInternal = await Create($"deployments/{Internal}/create_flow_run", new { });
        RunPayroll = await Create($"deployments/{Payroll}/create_flow_run", new { });
        RunAdhoc = await Create("flow_runs/", new { flow_id = EtlFlow, name = $"adhoc-{Suffix}" });

        TaskRunDaily = await Create("task_runs/", new { flow_run_id = RunDaily, task_key = "extract", dynamic_key = "0", name = "extract-0" });
        TaskRunInternal = await Create("task_runs/", new { flow_run_id = RunInternal, task_key = "extract", dynamic_key = "0", name = "extract-0" });

        ArtifactDaily = await Create("artifacts/", new { key = ArtifactKeyDaily, type = "markdown", data = "# daily", flow_run_id = RunDaily });
        ArtifactInternal = await Create("artifacts/", new { key = ArtifactKeyInternal, type = "markdown", data = "# internal", flow_run_id = RunInternal });

        // Schéma de paramètres : Prefect l'exige pour accepter des paramètres quand il en impose la validation.
        var schema = new { type = "object", properties = new { day = new { type = "string" } } };
        OpsFlow = await Create("flows/", new { name = OpsFlowName });
        OpsLaunch = await Create("deployments/", new { name = "launch", flow_id = OpsFlow, parameter_openapi_schema = schema });
        OpsRunOnly = await Create("deployments/", new { name = "run-only", flow_id = OpsFlow, parameter_openapi_schema = schema });
        OpsViewOnly = await Create("deployments/", new { name = "view-only", flow_id = OpsFlow, parameter_openapi_schema = schema });
        OpsHidden = await Create("deployments/", new { name = "hidden", flow_id = OpsFlow, parameter_openapi_schema = schema });
        RunOpsHidden = await Create($"deployments/{OpsHidden}/create_flow_run", new { });

        var now = DateTimeOffset.UtcNow;
        using var logs = await client.PostAsJsonAsync("logs/", new object[]
        {
            new { name = "gwt", level = 20, message = $"log-daily-{Suffix}", timestamp = now, flow_run_id = RunDaily },
            new { name = "gwt", level = 20, message = $"log-internal-{Suffix}", timestamp = now, flow_run_id = RunInternal },
            new { name = "gwt", level = 20, message = $"log-adhoc-{Suffix}", timestamp = now, flow_run_id = RunAdhoc },
        });
        logs.EnsureSuccessStatusCode();
    }
}
