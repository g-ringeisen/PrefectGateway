using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class LiveUpdatesTests
{
    // Every n'appelle pas le navigateur : pas besoin d'IJSRuntime.
    private static LiveUpdates Create() => new(null!);

    [Fact]
    public async Task Refreshes_regularly_while_the_tab_is_visible()
    {
        await using var live = Create();
        var count = 0;
        using (live.Every(TimeSpan.FromMilliseconds(20), () => { Interlocked.Increment(ref count); return Task.CompletedTask; }))
            await Task.Delay(300);

        Assert.True(count >= 3, $"{count} rafraîchissements");
    }

    [Fact]
    public async Task Pauses_while_hidden_and_refreshes_at_once_when_visible_again()
    {
        await using var live = Create();
        var count = 0;
        live.OnVisibilityChanged(false);
        using var loop = live.Every(TimeSpan.FromMinutes(10), () => { Interlocked.Increment(ref count); return Task.CompletedTask; });

        await Task.Delay(100);
        Assert.Equal(0, count);

        live.OnVisibilityChanged(true); // retour sur l'onglet : pas besoin d'attendre les 10 minutes
        await WaitUntil(() => count == 1);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task A_failing_refresh_does_not_stop_the_loop()
    {
        await using var live = Create();
        var count = 0;
        using (live.Every(TimeSpan.FromMilliseconds(20), () =>
               {
                   Interlocked.Increment(ref count);
                   throw new InvalidOperationException("Prefect indisponible");
               }))
            await WaitUntil(() => count >= 3);

        Assert.True(count >= 3);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(20);
    }
}
