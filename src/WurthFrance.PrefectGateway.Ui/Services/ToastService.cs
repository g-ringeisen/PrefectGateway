namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Notification affichée quelques secondes en bas à droite (ex. « Run lancé »).</summary>
public sealed record Toast(Guid Id, string Title, string? Description);

/// <summary>Notifications de l'utilisateur courant (une instance par circuit). Affichées par le composant Toaster.</summary>
public sealed class ToastService
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(5);

    private readonly List<Toast> _toasts = [];

    public IReadOnlyList<Toast> Toasts => _toasts;

    public event Action? Changed;

    public void ShowSuccess(string title, string? description = null)
    {
        var toast = new Toast(Guid.NewGuid(), title, description);
        _toasts.Add(toast);
        Changed?.Invoke();
        _ = RemoveLaterAsync(toast);
    }

    public void Dismiss(Guid id)
    {
        if (_toasts.RemoveAll(t => t.Id == id) > 0)
            Changed?.Invoke();
    }

    private async Task RemoveLaterAsync(Toast toast)
    {
        await Task.Delay(Duration);
        Dismiss(toast.Id);
    }
}
