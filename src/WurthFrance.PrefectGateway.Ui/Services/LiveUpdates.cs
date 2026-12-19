using Microsoft.JSInterop;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Mise à jour des pages pendant qu'elles sont ouvertes, sur le modèle de l'interface Prefect :
/// - rafraîchissement régulier (<see cref="Every"/>), suspendu quand l'onglet est caché ;
/// - rafraîchissement immédiat quand l'utilisateur revient sur l'onglet ;
/// - horloge à la seconde (<see cref="Ticked"/>) pour faire défiler les dates relatives (« il y a 5 secondes »).
/// La visibilité de l'onglet vient du navigateur (wwwroot/app.js, pg.watchVisibility).
/// Une instance par circuit Blazor (scoped), démarrée par la mise en page (Layout/MainLayout.razor).
/// </summary>
public sealed class LiveUpdates(IJSRuntime js) : IAsyncDisposable
{
    private readonly CancellationTokenSource _disposed = new();
    private DotNetObjectReference<LiveUpdates>? _reference;

    /// <summary>L'onglet est affiché. Vrai tant que le navigateur n'a rien dit (avant le démarrage).</summary>
    public bool IsVisible { get; private set; } = true;

    /// <summary>L'onglet redevient visible : les rafraîchissements en cours se déclenchent aussitôt.</summary>
    public event Action? BecameVisible;

    /// <summary>Chaque seconde, quand l'onglet est visible.</summary>
    public event Action? Ticked;

    public async Task StartAsync()
    {
        if (_reference is not null)
            return;
        _reference = DotNetObjectReference.Create(this);
        await js.InvokeVoidAsync("pg.watchVisibility", _reference);
        _ = TickAsync();
    }

    [JSInvokable]
    public void OnVisibilityChanged(bool visible)
    {
        var wasVisible = IsVisible;
        IsVisible = visible;
        if (visible && !wasVisible)
            BecameVisible?.Invoke();
    }

    /// <summary>
    /// Appelle <paramref name="refresh"/> toutes les <paramref name="interval"/> tant que l'onglet est visible,
    /// et tout de suite quand il le redevient. À libérer (Dispose) quand la page se ferme.
    /// <paramref name="refresh"/> doit passer par InvokeAsync du composant et gérer ses propres erreurs.
    /// </summary>
    public IDisposable Every(TimeSpan interval, Func<Task> refresh) => new RefreshLoop(this, interval, refresh);

    private async Task TickAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(_disposed.Token))
            {
                if (IsVisible)
                    Ticked?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            // circuit fermé
        }
    }

    public ValueTask DisposeAsync()
    {
        _disposed.Cancel();
        _reference?.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class RefreshLoop : IDisposable
    {
        private readonly LiveUpdates _owner;
        private readonly CancellationTokenSource _stopped = new();
        private readonly SemaphoreSlim _wake = new(0, 1);

        public RefreshLoop(LiveUpdates owner, TimeSpan interval, Func<Task> refresh)
        {
            _owner = owner;
            owner.BecameVisible += Wake;
            _ = RunAsync(interval, refresh);
        }

        private void Wake()
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
                // réveil déjà demandé
            }
        }

        private async Task RunAsync(TimeSpan interval, Func<Task> refresh)
        {
            try
            {
                while (true)
                {
                    // Attend la fin de l'intervalle, ou un retour sur l'onglet.
                    await _wake.WaitAsync(interval, _stopped.Token);
                    if (!_owner.IsVisible)
                        continue;
                    try
                    {
                        await refresh();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // La page garde son affichage ; le prochain tour réessaiera.
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // page fermée
            }
        }

        public void Dispose()
        {
            _owner.BecameVisible -= Wake;
            _stopped.Cancel();
        }
    }
}
