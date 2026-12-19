using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace WurthFrance.PrefectGateway.Ui.Services;

public enum ThemePreference { Light, Dark, System }

/// <summary>
/// Réglages qui vivent dans le navigateur : fuseau horaire (les dates sont affichées à l'heure locale de
/// l'utilisateur, pas du serveur), thème et menu réduit (mémorisés dans localStorage).
/// Lus une fois au démarrage du circuit par la mise en page (wwwroot/app.js, objet window.pg).
/// </summary>
public sealed class BrowserSettings(IJSRuntime js)
{
    public bool IsLoaded { get; private set; }
    public TimeZoneInfo TimeZone { get; private set; } = TimeZoneInfo.Local;
    public ThemePreference Theme { get; private set; } = ThemePreference.System;
    public bool SidebarCollapsed { get; private set; }

    public async Task LoadAsync()
    {
        var settings = await js.InvokeAsync<Snapshot>("pg.read");
        if (TimeZoneInfo.TryFindSystemTimeZoneById(settings.TimeZone ?? "", out var zone))
            TimeZone = zone;
        Theme = settings.Theme switch
        {
            "light" => ThemePreference.Light,
            "dark" => ThemePreference.Dark,
            _ => ThemePreference.System,
        };
        SidebarCollapsed = settings.SidebarCollapsed;
        IsLoaded = true;
    }

    public async Task SetThemeAsync(ThemePreference theme)
    {
        Theme = theme;
        await js.InvokeVoidAsync("pg.setTheme", theme.ToString().ToLowerInvariant());
    }

    public async Task SetSidebarCollapsedAsync(bool collapsed)
    {
        SidebarCollapsed = collapsed;
        await js.InvokeVoidAsync("pg.setSidebarCollapsed", collapsed);
    }

    /// <summary>Fait défiler l'élément jusqu'en bas (suivi du log d'un run).</summary>
    public ValueTask ScrollToEndAsync(ElementReference element) => js.InvokeVoidAsync("pg.scrollToEnd", element);

    /// <summary>Fait télécharger un fichier texte par le navigateur.</summary>
    public ValueTask DownloadTextAsync(string fileName, string text) => js.InvokeVoidAsync("pg.download", fileName, text);

    private sealed record Snapshot(string? TimeZone, string? Theme, bool SidebarCollapsed);
}
