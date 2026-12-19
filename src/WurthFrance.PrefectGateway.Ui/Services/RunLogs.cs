using System.Globalization;
using System.Text;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Présentation des logs et des états d'un run (page de détail d'un run).</summary>
public static class RunLogs
{
    /// <summary>Nombre maximal de lignes chargées dans la page (au-delà, le log est tronqué).</summary>
    public const int MaxLines = 10_000;

    /// <summary>Niveaux proposés dans le filtre : valeur minimale et libellé.</summary>
    public static readonly IReadOnlyList<(int Level, string Label)> LevelFilters =
    [
        (0, "Tous les niveaux"),
        (20, "Info et plus"),
        (30, "Avertissements et erreurs"),
        (40, "Erreurs seulement"),
    ];

    /// <summary>Libellé court du niveau Python (10 DEBUG … 50 CRITICAL).</summary>
    public static string LevelLabel(int level) => level switch
    {
        >= 50 => "CRITICAL",
        >= 40 => "ERROR",
        >= 30 => "WARNING",
        >= 20 => "INFO",
        >= 10 => "DEBUG",
        _ => "TRACE",
    };

    /// <summary>Teinte de la charte (variables --pg-state-{teinte}-bar) pour le badge du niveau.</summary>
    public static string LevelTone(int level) => level switch
    {
        >= 40 => "failed",
        >= 30 => "scheduled",
        >= 20 => "running",
        _ => "pending",
    };

    /// <summary>États terminaux : le run n'évoluera plus (plus de suivi, plus d'annulation).</summary>
    public static bool IsFinal(string? stateType) =>
        stateType is "COMPLETED" or "FAILED" or "CRASHED" or "CANCELLED";

    /// <summary>États depuis lesquels Prefect accepte une annulation.</summary>
    public static bool CanCancel(string? stateType) =>
        stateType is "SCHEDULED" or "PENDING" or "RUNNING" or "PAUSED";

    /// <summary>Texte du log à télécharger : une ligne par entrée, horodatée dans le fuseau du navigateur.</summary>
    public static string ToText(IEnumerable<LogEntry> logs, IReadOnlyDictionary<Guid, string> taskNames, TimeZoneInfo zone)
    {
        var text = new StringBuilder();
        foreach (var log in logs)
        {
            text.Append(TimeZoneInfo.ConvertTime(log.Timestamp, zone).ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(" | ").Append(LevelLabel(log.Level).PadRight(8))
                .Append(" | ").Append(Source(log, taskNames))
                .Append(" - ").Append(log.Message)
                .Append('\n');
        }
        return text.ToString();
    }

    /// <summary>Origine d'une ligne : nom du task run s'il est connu, sinon nom du logger.</summary>
    public static string Source(LogEntry log, IReadOnlyDictionary<Guid, string> taskNames) =>
        log.TaskRunId is { } id && taskNames.TryGetValue(id, out var name) ? name : log.Name ?? "";
}
