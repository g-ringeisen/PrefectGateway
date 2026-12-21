using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host;
using WurthFrance.PrefectGateway.Host.Authentication;
using WurthFrance.PrefectGateway.Host.Proxy;
using WurthFrance.PrefectGateway.Host.Uploads;
using WurthFrance.PrefectGateway.Infrastructure;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;
using WurthFrance.PrefectGateway.Ui;

// Outil d'administration : génère une clé API et l'entrée de configuration correspondante.
//   dotnet run --project src/WurthFrance.PrefectGateway.Host -- generate-api-key --user alice --id alice-laptop
if (args is ["generate-api-key", ..])
    return ApiKeyCommand.Run(args[1..]);

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddGatewayInfrastructure(builder.Configuration);
builder.Services.AddGatewayAuthentication(builder.Configuration, builder.Environment);

// Clés qui chiffrent les cookies de connexion et les sessions de l'interface. Les conserver dans un dossier
// permet de redémarrer la gateway sans déconnecter tout le monde (voir README, « Exploitation »).
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PrefectGateway");
var keysPath = builder.Configuration["Gateway:DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<PrefectHttpInvoker>();
builder.Services.AddSingleton<GatewayProxyHandler>();
builder.Services.AddHostedService<UploadCleanupService>();

// Interface web (Blazor Server) : appelle Prefect en mémoire, à travers la même garde que le proxy.
var loginEnabled = AuthenticationSetup.IsLoginEnabled(builder.Configuration);
builder.Services.AddGatewayUi(ui =>
{
    ui.LoginUrl = loginEnabled ? "/gateway/login" : null;
    ui.LogoutUrl = loginEnabled ? "/gateway/logout" : null;
});

var app = builder.Build();

app.UseSecurityHeaders();
app.UseBrandFiles();
app.UseWebSockets();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Sonde de vie de la gateway elle-même (anonyme, ne contacte pas Prefect).
app.MapGet("/healthz", () => Results.Text("ok"));

// --- API propre à la gateway (préfixe /gateway, distinct de l'API Prefect) ---
var gateway = app.MapGroup("/gateway");

gateway.MapGet("/me", async (HttpContext context, IWorkspaceStore workspaces, IAccessPolicy policy) =>
{
    var user = GatewayUser.FromPrincipal(context.User);
    if (user is null)
        return Results.Unauthorized();

    var accessible = new List<object>();
    foreach (var ws in await workspaces.ListAsync(context.RequestAborted))
    {
        if (await policy.CanAccessWorkspaceAsync(user, ws, context.RequestAborted))
            accessible.Add(new { id = ws.Id, name = ws.Name });
    }
    return Results.Ok(new { id = user.Id, name = user.DisplayName, groups = user.Groups, workspaces = accessible });
}).RequireAuthorization();

// Fichiers des paramètres de lancement (voir Uploads/UploadEndpoints.cs).
gateway.MapUploadEndpoints();

var oidc = app.Services.GetRequiredService<OidcOptions>();
if (oidc.IsEnabled)
{
    gateway.MapGet("/login", (string? returnUrl) => Results.Challenge(
        new AuthenticationProperties { RedirectUri = LocalUrl(returnUrl) }, [OpenIdConnectDefaults.AuthenticationScheme]));

    gateway.MapPost("/logout", () => Results.SignOut(
        new AuthenticationProperties { RedirectUri = "/" },
        [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]));
}
else if (app.Services.GetRequiredService<WindowsOptions>().Enabled)
{
    gateway.MapGet("/login", (HttpContext context, string? returnUrl, IOptionsMonitor<GatewayOptions> options) =>
        WindowsAuthentication.LoginAsync(context, LocalUrl(returnUrl), options));

    // Ferme la session de la gateway ; « Se connecter » en rouvre une avec le même compte Windows.
    gateway.MapPost("/logout", () => Results.SignOut(
        new AuthenticationProperties { RedirectUri = "/" }, [CookieAuthenticationDefaults.AuthenticationScheme]));
}

// --- API compatible Prefect : PREFECT_API_URL = https://<gateway>/api/workspaces/<workspace> ---
app.Map("/api/workspaces/{workspace}/{**path}",
        (HttpContext context, string workspace, string? path, GatewayProxyHandler handler) =>
            handler.HandleAsync(context, workspace, path))
    .RequireAuthorization();

// --- Interface web : toutes les autres pages ---
app.MapGatewayUi();

app.Run();
return 0;

// Page où revenir après la connexion : uniquement une adresse de la gateway (pas de redirection ouverte).
static string LocalUrl(string? returnUrl) =>
    returnUrl is not null && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//")
        ? returnUrl
        : "/";

public partial class Program;
