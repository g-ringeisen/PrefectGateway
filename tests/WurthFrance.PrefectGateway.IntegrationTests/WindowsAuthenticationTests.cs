using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Host.Authentication;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Connexion par compte Windows. La négociation est réelle (Kestrel, compte qui lance les tests) ;
/// aucun serveur Prefect n'est nécessaire.
/// </summary>
public sealed class WindowsAuthenticationTests
{
    private const string EveryoneSid = "S-1-1-0"; // « Tout le monde » : indépendant de la langue et du poste
    private static readonly string ApiKey = ApiKeyFormat.Generate();

    private sealed class WindowsFactory(bool withOidc = false) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            // UseSetting et non ConfigureAppConfiguration : ces valeurs sont lues avant la construction de l'application.
            builder.UseSetting("Authentication:Windows:Enabled", "true");
            if (withOidc)
            {
                builder.UseSetting("Authentication:Oidc:Authority", "https://login.example.test");
                builder.UseSetting("Authentication:Oidc:ClientId", "gateway");
            }
            builder.UseSetting("Gateway:Workspaces:test:ApiUrl", "http://127.0.0.1:9/api");
            builder.UseSetting("Gateway:Workspaces:test:Grants:0:Principals:0", $"group:{EveryoneSid}");
            builder.UseSetting("Gateway:Workspaces:test:Grants:0:Deployments:All", "true");
            builder.UseSetting("Gateway:ApiKeys:0:Id", "alice-key");
            builder.UseSetting("Gateway:ApiKeys:0:UserId", "alice");
            builder.UseSetting("Gateway:ApiKeys:0:Hash", ApiKeyFormat.Hash(ApiKey));
        }

        public HttpClient CreateKestrelClient(bool useWindowsAccount)
        {
            UseKestrel(0);
            StartServer();
            return new HttpClient(new HttpClientHandler { UseDefaultCredentials = useWindowsAccount, AllowAutoRedirect = false })
            {
                BaseAddress = ClientOptions.BaseAddress,
            };
        }
    }

    private static void SkipIfNotWindows() => Skip.IfNot(OperatingSystem.IsWindows(), "Authentification Windows.");

    [SkippableFact]
    public async Task Windows_account_opens_a_gateway_session()
    {
        SkipIfNotWindows();
        using var factory = new WindowsFactory();
        using var client = factory.CreateKestrelClient(useWindowsAccount: true);

        var login = await client.GetAsync("/gateway/login?returnUrl=%2Fgateway%2Fme");

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/gateway/me", login.Headers.Location?.OriginalString);

        var me = await client.GetFromJsonAsync<JsonElement>("/gateway/me");
#pragma warning disable CA1416 // test ignoré hors Windows
        Assert.Equal(WindowsIdentity.GetCurrent().Name, me.GetProperty("id").GetString());
#pragma warning restore CA1416
        Assert.Equal([EveryoneSid], me.GetProperty("groups").EnumerateArray().Select(g => g.GetString()));
        Assert.Equal(1, me.GetProperty("workspaces").GetArrayLength());
    }

    [SkippableTheory]
    [InlineData("//evil.test")]
    [InlineData("https://evil.test")]
    public async Task Login_never_redirects_outside_the_gateway(string returnUrl)
    {
        SkipIfNotWindows();
        using var factory = new WindowsFactory();
        using var client = factory.CreateKestrelClient(useWindowsAccount: true);

        var login = await client.GetAsync($"/gateway/login?returnUrl={Uri.EscapeDataString(returnUrl)}");

        Assert.Equal("/", login.Headers.Location?.OriginalString);
    }

    [SkippableFact]
    public async Task Login_without_account_asks_for_negotiation()
    {
        SkipIfNotWindows();
        using var factory = new WindowsFactory();
        using var client = factory.CreateKestrelClient(useWindowsAccount: false);

        var login = await client.GetAsync("/gateway/login");

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Contains(login.Headers.WwwAuthenticate, h => h.Scheme == "Negotiate");
        Assert.False(login.Headers.Contains("Set-Cookie"));
    }

    [SkippableFact]
    public async Task Windows_account_alone_does_not_open_the_api()
    {
        SkipIfNotWindows();
        using var factory = new WindowsFactory();
        using var client = factory.CreateKestrelClient(useWindowsAccount: true);

        var response = await client.GetAsync("/api/workspaces/test/admin/version");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(response.Headers.WwwAuthenticate, h => h.Scheme == "Negotiate");
    }

    [SkippableFact]
    public async Task Api_keys_still_work_next_to_windows_accounts()
    {
        SkipIfNotWindows();
        using var factory = new WindowsFactory();
        using var client = factory.CreateKestrelClient(useWindowsAccount: false);
        client.DefaultRequestHeaders.Authorization = new("Bearer", ApiKey);

        var me = await client.GetFromJsonAsync<JsonElement>("/gateway/me");

        Assert.Equal("alice", me.GetProperty("id").GetString());
    }

    [Fact]
    public void Oidc_and_windows_together_are_refused_at_startup()
    {
        using var factory = new WindowsFactory(withOidc: true);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("exclusifs", error.Message);
    }

    [Theory]
    [InlineData("Negotiate YII", true)]
    [InlineData("negotiate YII", true)]
    [InlineData("NTLM TlRM", true)]
    [InlineData("Bearer pgw_x", false)]
    [InlineData("Basic YTpi", false)]
    [InlineData("Negotiated x", false)]
    public void Windows_headers_are_told_apart_from_api_keys(string header, bool expected) =>
        Assert.Equal(expected, WindowsAuthentication.IsWindowsHeader(header));

    [Fact]
    public void Only_groups_used_in_grants_are_kept()
    {
        var principal = WindowsAuthentication.CreatePrincipal(
            @"WURTH\alice",
            [@"WURTH\ETL-Finance", @"WURTH\autre", @"SRV\etl-rh"],
            [@"group:WURTH\etl-finance", @"group:WURTH\etl-rh", @"user:WURTH\autre"]);

        Assert.Equal(@"WURTH\alice", principal.FindFirstValue(GatewayClaimTypes.UserId));
        Assert.Equal("alice", principal.FindFirstValue(GatewayClaimTypes.DisplayName));
        Assert.Equal([@"WURTH\ETL-Finance"], principal.FindAll(GatewayClaimTypes.Group).Select(c => c.Value));
    }
}
