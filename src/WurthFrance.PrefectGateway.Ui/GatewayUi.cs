using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.Ui;

/// <summary>Options de l'interface fournies par l'hôte.</summary>
public sealed class GatewayUiOptions
{
    /// <summary>URL de connexion (OIDC ou Windows) ; null si la connexion par compte d'entreprise n'est pas configurée.</summary>
    public string? LoginUrl { get; set; }

    /// <summary>URL de déconnexion (POST) ; null si non disponible.</summary>
    public string? LogoutUrl { get; set; }
}

public static class GatewayUi
{
    public static IServiceCollection AddGatewayUi(this IServiceCollection services, Action<GatewayUiOptions> configure)
    {
        var options = new GatewayUiOptions();
        configure(options);
        services.AddSingleton(options);

        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddCascadingAuthenticationState();

        // Une instance par circuit (par onglet ouvert).
        services.AddScoped<PrefectApi>();
        services.AddScoped<BrowserSettings>();
        services.AddScoped<ToastService>();
        services.AddScoped<LiveUpdates>();
        return services;
    }

    /// <summary>Pages de l'interface. À appeler après l'authentification et l'antiforgery.</summary>
    public static void MapGatewayUi(this WebApplication app)
    {
        app.MapStaticAssets();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    }
}
