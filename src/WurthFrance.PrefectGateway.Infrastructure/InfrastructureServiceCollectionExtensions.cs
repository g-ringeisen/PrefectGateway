using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Guard;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Routing;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Infrastructure.Access;
using WurthFrance.PrefectGateway.Infrastructure.Auditing;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;
using WurthFrance.PrefectGateway.Infrastructure.Uploads;

namespace WurthFrance.PrefectGateway.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddGatewayInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GatewayOptions>()
            .Bind(configuration.GetSection(GatewayOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GatewayOptions>, GatewayOptionsValidator>();

        services.AddSingleton<ConfigurationStores>();
        services.AddSingleton<IWorkspaceStore>(sp => sp.GetRequiredService<ConfigurationStores>());
        services.AddSingleton<IApiKeyStore>(sp => sp.GetRequiredService<ConfigurationStores>());
        services.AddSingleton<IAuditSink, LoggerAuditSink>();

        services.AddHttpClient(PrefectAdminClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            });
        services.AddSingleton<PrefectAdminClient>();
        services.AddSingleton<IFlowRunOwnership>(sp => sp.GetRequiredService<PrefectAdminClient>());
        services.AddSingleton<IAccessPolicy, GrantAccessPolicy>();

        // La garde, partagée par le proxy (client Python) et l'interface web.
        services.AddSingleton(PrefectRoutes.CreateDefault());
        services.AddSingleton<PrefectRequestGuard>();

        // Appels en mémoire de l'interface web, au nom de l'utilisateur, à travers la garde.
        services.AddHttpClient(GuardedPrefectClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(100))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            });
        services.AddSingleton<GuardedPrefectClient>();

        // Fichiers envoyés depuis la fenêtre de lancement (dossier partagé avec les workers).
        services.AddSingleton<UploadStorage>();

        return services;
    }
}
