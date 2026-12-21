using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Host.Http;

namespace WurthFrance.PrefectGateway.Host.Authentication;

/// <summary>Section "Authentication:Oidc". Sans elle ni "Authentication:Windows" : clés API seulement.</summary>
public sealed class OidcOptions
{
    public const string SectionName = "Authentication:Oidc";

    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Claim servant d'identifiant utilisateur ("user:..." dans les règles d'accès).</summary>
    public string UserIdClaim { get; set; } = "preferred_username";

    public string DisplayNameClaim { get; set; } = "name";

    /// <summary>Claim des groupes (Entra ID : "groups", contient les object IDs).</summary>
    public string GroupsClaim { get; set; } = "groups";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(ClientId);
}

public static class AuthenticationSetup
{
    /// <summary>Schéma par défaut : choisit le cookie de connexion ou la clé API selon la requête.</summary>
    public const string GatewayScheme = "Gateway";

    /// <summary>Header exigé sur les requêtes modifiantes authentifiées par cookie (protection CSRF).</summary>
    public const string CsrfHeaderName = "X-PrefectGateway-Request";

    /// <summary>Vrai si une connexion à l'interface est configurée (OIDC ou Windows).</summary>
    public static bool IsLoginEnabled(IConfiguration configuration) =>
        configuration.GetSection(OidcOptions.SectionName).Get<OidcOptions>()?.IsEnabled == true
        || configuration.GetSection(WindowsOptions.SectionName).Get<WindowsOptions>()?.Enabled == true;

    public static IServiceCollection AddGatewayAuthentication(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var oidc = configuration.GetSection(OidcOptions.SectionName).Get<OidcOptions>() ?? new OidcOptions();
        services.AddSingleton(oidc);

        var windows = configuration.GetSection(WindowsOptions.SectionName).Get<WindowsOptions>() ?? new WindowsOptions();
        if (windows.Enabled && oidc.IsEnabled)
        {
            throw new InvalidOperationException(
                $"{OidcOptions.SectionName} et {WindowsOptions.SectionName} sont exclusifs : n'en configurer qu'un.");
        }
        if (windows.Enabled && !OperatingSystem.IsWindows())
            throw new InvalidOperationException($"{WindowsOptions.SectionName} n'est pris en charge que sur un serveur Windows.");
        services.AddSingleton(windows);
        var cookieEnabled = oidc.IsEnabled || windows.Enabled;

        var developmentUser = configuration.GetSection(DevelopmentUserOptions.SectionName).Get<DevelopmentUserOptions>()
                              ?? new DevelopmentUserOptions();
        if (developmentUser.IsEnabled && !environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                $"{DevelopmentUserOptions.SectionName} n'est permis qu'en environnement Development.");
        }
        services.AddSingleton(developmentUser);

        var builder = services.AddAuthentication(GatewayScheme)
            .AddPolicyScheme(GatewayScheme, "Cookie de connexion ou clé API", options =>
            {
                options.ForwardDefaultSelector = context =>
                    // Le navigateur peut renvoyer son header Negotiate/NTLM après la connexion : ce n'est pas une clé API.
                    context.Request.Headers.Authorization.Count > 0
                        && !(windows.Enabled && WindowsAuthentication.IsWindowsHeader(context.Request.Headers.Authorization.ToString()))
                        ? ApiKeyAuthenticationHandler.SchemeName
                    : cookieEnabled ? CookieAuthenticationDefaults.AuthenticationScheme
                    : developmentUser.IsEnabled ? DevelopmentUserAuthenticationHandler.SchemeName
                    : ApiKeyAuthenticationHandler.SchemeName;
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { });

        if (developmentUser.IsEnabled)
        {
            builder.AddScheme<AuthenticationSchemeOptions, DevelopmentUserAuthenticationHandler>(
                DevelopmentUserAuthenticationHandler.SchemeName, _ => { });
        }

        if (cookieEnabled)
        {
            builder.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.Cookie.Name = ".PrefectGateway.Auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.SlidingExpiration = true;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                // Pas de redirection vers la page de login pour les appels d'API.
                options.Events.OnRedirectToLogin = ctx => IsApiCall(ctx.Request)
                    ? PrefectErrors.WriteAsync(ctx.HttpContext, StatusCodes.Status401Unauthorized, "Authentication required.")
                    : DefaultRedirect(ctx);
                options.Events.OnRedirectToAccessDenied = ctx =>
                    PrefectErrors.WriteAsync(ctx.HttpContext, StatusCodes.Status403Forbidden, "Forbidden.");
            });
        }

        if (windows.Enabled)
        {
            // Kestrel : négociation par ce handler. IIS : il délègue à l'authentification Windows d'IIS.
            builder.AddNegotiate();
            // Sous IIS, ne pas poser d'office l'identité Windows brute (sans claims gateway) sur les requêtes.
            services.Configure<IISServerOptions>(options => options.AutomaticAuthentication = false);
        }

        if (oidc.IsEnabled)
        {
            builder.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.Authority = oidc.Authority;
                options.ClientId = oidc.ClientId;
                options.ClientSecret = oidc.ClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.MapInboundClaims = false;
                options.SaveTokens = false;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Events.OnTokenValidated = ctx =>
                {
                    AddGatewayClaims(ctx.Principal!, oidc);
                    return Task.CompletedTask;
                };
            });
        }

        services.AddAuthorization();
        return services;
    }

    /// <summary>Traduit les claims du fournisseur OIDC en claims gateway (pgw:*).</summary>
    private static void AddGatewayClaims(ClaimsPrincipal principal, OidcOptions oidc)
    {
        var source = principal.Identity as ClaimsIdentity
            ?? throw new InvalidOperationException("Identité OIDC inattendue.");

        var userId = principal.FindFirst(oidc.UserIdClaim)?.Value
            ?? throw new InvalidOperationException($"Le jeton OIDC ne contient pas le claim '{oidc.UserIdClaim}'.");

        var claims = new List<Claim>
        {
            new(GatewayClaimTypes.UserId, userId),
            new(GatewayClaimTypes.DisplayName, principal.FindFirst(oidc.DisplayNameClaim)?.Value ?? userId),
        };
        claims.AddRange(principal.FindAll(oidc.GroupsClaim).Select(c => new Claim(GatewayClaimTypes.Group, c.Value)));

        // On ne garde que les claims gateway (+ sub/sid pour la déconnexion) : cookie plus petit.
        var kept = source.Claims.Where(c => c.Type is "sub" or "sid").ToList();
        foreach (var claim in source.Claims.ToList())
            source.RemoveClaim(claim);
        source.AddClaims(kept);
        source.AddClaims(claims);
    }

    private static bool IsApiCall(HttpRequest request) =>
        request.Path.StartsWithSegments("/api") || request.Path.StartsWithSegments("/gateway/api")
        || request.Path.StartsWithSegments("/gateway/uploads");

    private static Task DefaultRedirect(RedirectContext<CookieAuthenticationOptions> ctx)
    {
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Une requête modifiante authentifiée par cookie doit porter le header CSRF :
    /// un site tiers ne peut pas l'ajouter sans pré-vol CORS (refusé).
    /// Les clés API ne sont pas concernées (pas envoyées automatiquement par le navigateur).
    /// </summary>
    public static bool PassesCsrfCheck(HttpContext context)
    {
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) || HttpMethods.IsOptions(context.Request.Method))
            return true;
        // Exemption limitée aux clés API ; tout autre mode (cookie) doit porter le header.
        if (context.User.Identity?.AuthenticationType == ApiKeyAuthenticationHandler.SchemeName)
            return true;
        return context.Request.Headers.ContainsKey(CsrfHeaderName);
    }
}
