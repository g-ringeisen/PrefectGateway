using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Infrastructure.Access;
using WurthFrance.PrefectGateway.Infrastructure.Auditing;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;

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

        return services;
    }
}
