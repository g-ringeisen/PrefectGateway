using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Gateway en mémoire configurée avec :
/// - "test"           : le serveur Prefect de la fixture (ou une URL injoignable sans Docker) ;
///                      alice (groupe finance) voit le tag Finance, bob voit "Hr/payroll" par nom ;
/// - "misconfigured"  : même serveur, mauvaise auth string (alice voit tout) ;
/// - "down"           : serveur injoignable (alice voit tout).
/// dave a des droits gradués sur le flux Ops : launch (Run + Cancel + ChangeState), run-only (Run), view-only (View).
/// carol a une clé valide mais aucun droit.
/// </summary>
public sealed class GatewayFactory(PrefectServerFixture prefect) : WebApplicationFactory<Program>
{
    public static readonly string AliceKey = ApiKeyFormat.Generate();
    public static readonly string BobKey = ApiKeyFormat.Generate();
    public static readonly string CarolKey = ApiKeyFormat.Generate();
    public static readonly string ExpiredKey = ApiKeyFormat.Generate();
    public static readonly string DaveKey = ApiKeyFormat.Generate();

    private const string Unreachable = "http://127.0.0.1:9/api";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var prefectUrl = prefect.ApiUrl?.AbsoluteUri ?? Unreachable;
            var data = prefect.Data;
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gateway:Access:DeploymentCacheSeconds"] = "0",

                ["Gateway:Workspaces:test:ApiUrl"] = prefectUrl,
                ["Gateway:Workspaces:test:AuthString"] = prefect.AuthString,
                ["Gateway:Workspaces:test:Grants:0:Principals:0"] = "group:finance",
                ["Gateway:Workspaces:test:Grants:0:Deployments:Tags:0"] = data.FinanceTag,
                ["Gateway:Workspaces:test:Grants:1:Principals:0"] = "user:bob",
                ["Gateway:Workspaces:test:Grants:1:Deployments:Names:0"] = $"{data.HrFlowName}/payroll",
                ["Gateway:Workspaces:test:Grants:2:Principals:0"] = "user:dave",
                ["Gateway:Workspaces:test:Grants:2:Deployments:Names:0"] = $"{data.OpsFlowName}/launch",
                ["Gateway:Workspaces:test:Grants:2:Actions:0"] = "Run",
                ["Gateway:Workspaces:test:Grants:2:Actions:1"] = "Cancel",
                ["Gateway:Workspaces:test:Grants:2:Actions:2"] = "ChangeState",
                ["Gateway:Workspaces:test:Grants:3:Principals:0"] = "user:dave",
                ["Gateway:Workspaces:test:Grants:3:Deployments:Ids:0"] = data.OpsRunOnly.ToString(),
                ["Gateway:Workspaces:test:Grants:3:Actions:0"] = "Run",
                ["Gateway:Workspaces:test:Grants:4:Principals:0"] = "user:dave",
                ["Gateway:Workspaces:test:Grants:4:Deployments:Names:0"] = $"{data.OpsFlowName}/view-only",

                ["Gateway:Workspaces:misconfigured:ApiUrl"] = prefectUrl,
                ["Gateway:Workspaces:misconfigured:AuthString"] = "admin:wrong-password",
                ["Gateway:Workspaces:misconfigured:Grants:0:Principals:0"] = "user:alice",
                ["Gateway:Workspaces:misconfigured:Grants:0:Deployments:All"] = "true",

                ["Gateway:Workspaces:down:ApiUrl"] = Unreachable,
                ["Gateway:Workspaces:down:Grants:0:Principals:0"] = "user:alice",
                ["Gateway:Workspaces:down:Grants:0:Deployments:All"] = "true",

                ["Gateway:ApiKeys:0:Id"] = "alice-key",
                ["Gateway:ApiKeys:0:UserId"] = "alice",
                ["Gateway:ApiKeys:0:Groups:0"] = "finance",
                ["Gateway:ApiKeys:0:Hash"] = ApiKeyFormat.Hash(AliceKey),

                ["Gateway:ApiKeys:1:Id"] = "bob-key",
                ["Gateway:ApiKeys:1:UserId"] = "bob",
                ["Gateway:ApiKeys:1:Hash"] = ApiKeyFormat.Hash(BobKey),

                ["Gateway:ApiKeys:2:Id"] = "carol-key",
                ["Gateway:ApiKeys:2:UserId"] = "carol",
                ["Gateway:ApiKeys:2:Hash"] = ApiKeyFormat.Hash(CarolKey),

                ["Gateway:ApiKeys:3:Id"] = "alice-expired",
                ["Gateway:ApiKeys:3:UserId"] = "alice",
                ["Gateway:ApiKeys:3:Hash"] = ApiKeyFormat.Hash(ExpiredKey),
                ["Gateway:ApiKeys:3:ExpiresAt"] = "2020-01-01T00:00:00Z",

                ["Gateway:ApiKeys:4:Id"] = "dave-key",
                ["Gateway:ApiKeys:4:UserId"] = "dave",
                ["Gateway:ApiKeys:4:Hash"] = ApiKeyFormat.Hash(DaveKey),
            });
        });
    }

    public HttpClient CreateClientWithKey(string? apiKey)
    {
        var client = CreateClient();
        if (apiKey is not null)
            client.DefaultRequestHeaders.Authorization = new("Bearer", apiKey);
        return client;
    }
}
