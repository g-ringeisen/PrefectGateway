using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace WurthFrance.PrefectGateway.IntegrationTests;

/// <summary>
/// Fournit un vrai serveur Prefect protégé par une auth string :
/// 1. si PREFECTGW_TEST_PREFECT_URL est défini (cf. tests/local-prefect.runsettings) et répond,
///    on l'utilise avec PREFECTGW_TEST_PREFECT_AUTH (défaut "admin:pass") ;
/// 2. sinon on démarre un conteneur Prefect via Testcontainers ;
/// 3. sans Docker, les tests qui ont besoin de Prefect sont ignorés (les autres tournent).
/// </summary>
public sealed class PrefectServerFixture : IAsyncLifetime
{
    public const string PrefectImage = "prefecthq/prefect:3.9.1-python3.12";

    private IContainer? _container;

    public Uri? ApiUrl { get; private set; }
    public string AuthString { get; private set; } = "admin:pass";
    public string? SkipReason { get; private set; }

    /// <summary>Données de test créées dans Prefect (vides si Prefect est indisponible).</summary>
    public PrefectTestData Data { get; } = new();

    public async Task InitializeAsync()
    {
        await StartPrefectAsync();
        if (ApiUrl is not null)
            await Data.SeedAsync(ApiUrl, AuthString);
    }

    private async Task StartPrefectAsync()
    {
        var url = Environment.GetEnvironmentVariable("PREFECTGW_TEST_PREFECT_URL");
        if (!string.IsNullOrWhiteSpace(url))
        {
            var auth = Environment.GetEnvironmentVariable("PREFECTGW_TEST_PREFECT_AUTH") ?? AuthString;
            var candidate = new Uri(url.TrimEnd('/') + "/");
            if (await RespondsAsync(candidate))
            {
                ApiUrl = candidate;
                AuthString = auth;
                return;
            }
            // Prefect local non démarré : on tente Docker, puis on ignore les tests.
        }

        try
        {
            _container = new ContainerBuilder(PrefectImage)
                .WithCommand("prefect", "server", "start", "--host", "0.0.0.0")
                .WithEnvironment("PREFECT_SERVER_API_AUTH_STRING", AuthString)
                .WithPortBinding(4200, assignRandomHostPort: true)
                .WithWaitStrategy(Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(r => r.ForPort(4200).ForPath("/api/health")))
                .Build();

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await _container.StartAsync(timeout.Token);
            ApiUrl = new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(4200)}/api/");
        }
        catch (Exception ex)
        {
            SkipReason = $"Pas de serveur Prefect de test : ni Prefect local ({url ?? "PREFECTGW_TEST_PREFECT_URL non défini"}), ni Docker ({ex.GetType().Name}).";
        }
    }

    private static async Task<bool> RespondsAsync(Uri apiUrl)
    {
        try
        {
            using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var response = await probe.GetAsync(new Uri(apiUrl, "health"));
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PrefectCollection : ICollectionFixture<PrefectServerFixture>
{
    public const string Name = "Prefect";
}
