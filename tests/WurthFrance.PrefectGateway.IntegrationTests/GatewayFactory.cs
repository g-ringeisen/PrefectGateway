using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Gateway en mémoire configurée avec :
/// - "test"           : le serveur Prefect de la fixture (ou une URL injoignable sans Docker), ouvert à alice ;
/// - "misconfigured"  : même serveur, mauvaise auth string ;
/// - "down"           : serveur injoignable.
/// </summary>
public sealed class GatewayFactory(PrefectServerFixture prefect) : WebApplicationFactory<Program>
{
    public static readonly string AliceKey = ApiKeyFormat.Generate();
    public static readonly string BobKey = ApiKeyFormat.Generate();
    public static readonly string ExpiredKey = ApiKeyFormat.Generate();

    private const string Unreachable = "http://127.0.0.1:9/api";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var prefectUrl = prefect.ApiUrl?.AbsoluteUri ?? Unreachable;
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gateway:Workspaces:test:ApiUrl"] = prefectUrl,
                ["Gateway:Workspaces:test:AuthString"] = prefect.AuthString,
                ["Gateway:Workspaces:test:AllowedPrincipals:0"] = "user:alice",

                ["Gateway:Workspaces:misconfigured:ApiUrl"] = prefectUrl,
                ["Gateway:Workspaces:misconfigured:AuthString"] = "admin:wrong-password",
                ["Gateway:Workspaces:misconfigured:AllowedPrincipals:0"] = "user:alice",

                ["Gateway:Workspaces:down:ApiUrl"] = Unreachable,
                ["Gateway:Workspaces:down:AllowedPrincipals:0"] = "user:alice",

                ["Gateway:ApiKeys:0:Id"] = "alice-key",
                ["Gateway:ApiKeys:0:UserId"] = "alice",
                ["Gateway:ApiKeys:0:Hash"] = ApiKeyFormat.Hash(AliceKey),

                ["Gateway:ApiKeys:1:Id"] = "bob-key",
                ["Gateway:ApiKeys:1:UserId"] = "bob",
                ["Gateway:ApiKeys:1:Hash"] = ApiKeyFormat.Hash(BobKey),

                ["Gateway:ApiKeys:2:Id"] = "alice-expired",
                ["Gateway:ApiKeys:2:UserId"] = "alice",
                ["Gateway:ApiKeys:2:Hash"] = ApiKeyFormat.Hash(ExpiredKey),
                ["Gateway:ApiKeys:2:ExpiresAt"] = "2020-01-01T00:00:00Z",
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
