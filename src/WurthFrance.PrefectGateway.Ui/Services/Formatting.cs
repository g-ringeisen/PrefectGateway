using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CronExpressionDescriptor;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Formats d'affichage (charte : textes et dates).</summary>
public static class Formatting
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Date relative sous 24 h (« il y a 12 minutes »), sinon 18/12/2026 03:12, dans le fuseau du navigateur.</summary>
    public static string FormatRunDate(DateTimeOffset? value, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (value is not { } date)
            return "";

        var elapsed = now - date;
        if (elapsed.Duration() < TimeSpan.FromHours(24))
        {
            var seconds = Math.Abs(elapsed.TotalSeconds);
            var distance = seconds < 60 ? Count(seconds, "seconde")
                : seconds < 3600 ? Count(seconds / 60, "minute")
                : Count(seconds / 3600, "heure");
            return elapsed >= TimeSpan.Zero ? $"il y a {distance}" : $"dans {distance}";
        }

        return TimeZoneInfo.ConvertTime(date, zone).ToString("dd/MM/yyyy HH:mm", French);
    }

    /// <summary>Date complète, pour l'infobulle.</summary>
    public static string FormatFullDate(DateTimeOffset? value, TimeZoneInfo zone) =>
        value is { } date ? TimeZoneInfo.ConvertTime(date, zone).ToString("dd/MM/yyyy HH:mm:ss", French) : "";

    /// <summary>Durée d'un run : « 45 s », « 3 min 05 s », « 2 h 07 min ».</summary>
    public static string FormatDuration(double? totalSeconds)
    {
        if (totalSeconds is not { } value || value < 0)
            return "";
        var duration = TimeSpan.FromSeconds(Math.Round(value));
        if (duration.TotalMinutes < 1)
            return $"{duration.Seconds} s";
        if (duration.TotalHours < 1)
            return $"{duration.Minutes} min {duration.Seconds:00} s";
        return $"{(int)duration.TotalHours} h {duration.Minutes:00} min";
    }

    /// <summary>Durée d'une tâche, souvent très courte : « 27 ms », « 1,2 s », puis comme <see cref="FormatDuration"/>.</summary>
    public static string FormatTaskDuration(double seconds) => seconds switch
    {
        < 0.001 => "< 1 ms",
        < 0.9995 => $"{Math.Round(seconds * 1000)} ms",
        < 9.95 => $"{seconds.ToString("0.0", French)} s",
        _ => FormatDuration(seconds),
    };

    private static string Count(double value, string unit)
    {
        var n = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return n > 1 ? $"{n} {unit}s" : $"{n} {unit}";
    }

    /// <summary>Résumé lisible des planifications actives d'un déploiement.</summary>
    public static string DescribeSchedules(IEnumerable<DeploymentSchedule>? schedules)
    {
        var active = (schedules ?? []).Where(s => s.Active != false).ToList();
        if (active.Count == 0)
            return "Manuel";
        var first = DescribeSchedule(active[0].Schedule);
        return active.Count > 1 ? $"{first} (+{active.Count - 1})" : first;
    }

    private static string DescribeSchedule(JsonObject? schedule)
    {
        if (schedule?["cron"] is JsonValue cronValue && cronValue.TryGetValue<string>(out var cron))
        {
            try
            {
                return ExpressionDescriptor.GetDescription(cron, new Options { Locale = "fr", Use24HourTimeFormat = true });
            }
            catch (Exception)
            {
                return cron; // expression que la bibliothèque ne sait pas décrire
            }
        }
        if (schedule?["interval"] is JsonValue interval && interval.GetValueKind() == JsonValueKind.Number)
            return $"Toutes les {FormatInterval(interval.GetValue<double>())}";
        if (schedule?["rrule"] is not null)
            return "Règle de récurrence";
        return "Planifié";
    }

    private static string FormatInterval(double totalSeconds)
    {
        var seconds = (long)totalSeconds;
        if (seconds % 86400 == 0)
            return seconds == 86400 ? "24 h" : $"{seconds / 86400} jours";
        if (seconds % 3600 == 0)
            return $"{seconds / 3600} h";
        if (seconds % 60 == 0)
            return $"{seconds / 60} min";
        return $"{seconds} s";
    }
}
