using System.Globalization;
using System.Text.RegularExpressions;

namespace WurthFrance.PrefectGateway.Ui.Services;

public enum RunPeriodKind { All, Past, Next, Today, Around, Range }

/// <summary>Unité d'une durée relative : lettre dans l'URL, durée, libellés.</summary>
public sealed record PeriodUnit(char Key, TimeSpan Length, string Name, bool Feminine, string Short, string[] Aliases)
{
    public string Plural => Name + "s";

    public static readonly IReadOnlyList<PeriodUnit> All =
    [
        new('m', TimeSpan.FromMinutes(1), "minute", true, "min", ["minutes"]),
        new('h', TimeSpan.FromHours(1), "heure", true, "h", ["heures", "hours"]),
        new('d', TimeSpan.FromDays(1), "jour", false, "j", ["jours", "days"]),
        new('w', TimeSpan.FromDays(7), "semaine", true, "sem.", ["semaines", "weeks"]),
    ];

    public static PeriodUnit Of(char key) => All.First(u => u.Key == key);
}

/// <summary>
/// Période du filtre des exécutions, sur le modèle de l'interface Prefect : durée passée ou à venir, aujourd'hui,
/// autour d'un moment, plage de dates, toutes les dates. S'écrit dans l'URL (<see cref="Key"/>, relu par <see cref="Parse"/>).
/// </summary>
/// <param name="Count">Durée passée ou à venir, ou marge autour d'un moment, en <paramref name="Unit"/>.</param>
/// <param name="Start">Début de la plage, ou moment central.</param>
/// <param name="End">Fin de la plage (exclue : une journée entière finit à minuit le lendemain).</param>
public sealed partial record RunPeriod(RunPeriodKind Kind, int Count = 0, char Unit = 'd', DateTimeOffset Start = default, DateTimeOffset End = default)
{
    public const int MaxCount = 9999;
    private const string InstantFormat = "yyyyMMdd'T'HHmmss'Z'";
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static readonly RunPeriod All = new(RunPeriodKind.All);
    public static readonly RunPeriod Today = new(RunPeriodKind.Today);
    public static readonly RunPeriod LastDay = Past(24, 'h');
    public static readonly RunPeriod LastWeek = Past(7, 'd');

    /// <summary>Durées passées proposées en raccourci.</summary>
    public static readonly IReadOnlyList<RunPeriod> Shortcuts = [Past(1, 'h'), LastDay, LastWeek, Past(30, 'd')];

    public static RunPeriod Past(int count, char unit) => new(RunPeriodKind.Past, count, unit);
    public static RunPeriod Next(int count, char unit) => new(RunPeriodKind.Next, count, unit);
    public static RunPeriod Around(DateTimeOffset moment, int count, char unit) => new(RunPeriodKind.Around, count, unit, ToSeconds(moment));
    public static RunPeriod Range(DateTimeOffset start, DateTimeOffset end) => new(RunPeriodKind.Range, Start: ToSeconds(start), End: ToSeconds(end));

    private TimeSpan Length => PeriodUnit.Of(Unit).Length * Count;

    // ---------- URL ----------

    /// <summary>Forme écrite dans l'URL : 24h, next-3d, today, all, around-(moment)-15m, (début)-(fin).</summary>
    public string Key => Kind switch
    {
        RunPeriodKind.All => "all",
        RunPeriodKind.Today => "today",
        RunPeriodKind.Past => $"{Count}{Unit}",
        RunPeriodKind.Next => $"next-{Count}{Unit}",
        RunPeriodKind.Around => $"around-{ToText(Start)}-{Count}{Unit}",
        _ => $"{ToText(Start)}-{ToText(End)}",
    };

    /// <summary>Période écrite dans l'URL, null si elle est absente ou illisible.</summary>
    public static RunPeriod? Parse(string? key)
    {
        if (key is "all")
            return All;
        if (key is "today")
            return Today;
        if (KeyPattern().Match(key ?? "") is not { Success: true } match)
            return null;

        if (match.Groups["start"].Success)
            return ToInstant(match.Groups["start"].Value) is { } start && ToInstant(match.Groups["end"].Value) is { } end && start < end
                ? Range(start, end)
                : null;

        var count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
        var unit = match.Groups["unit"].Value[0];
        if (count == 0)
            return null;
        if (match.Groups["moment"].Success)
            return ToInstant(match.Groups["moment"].Value) is { } moment ? Around(moment, count, unit) : null;
        return match.Groups["next"].Success ? Next(count, unit) : Past(count, unit);
    }

    [GeneratedRegex(@"^(?:(?:(?<next>next-)|around-(?<moment>\d{8}T\d{6}Z)-)?(?<count>\d{1,4})(?<unit>[mhdw])|(?<start>\d{8}T\d{6}Z)-(?<end>\d{8}T\d{6}Z))$")]
    private static partial Regex KeyPattern();

    private static string ToText(DateTimeOffset value) => value.UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset? ToInstant(string text) =>
        DateTimeOffset.TryParseExact(text, InstantFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
        && IsSupported(value.UtcDateTime) ? value : null;

    private static DateTimeOffset ToSeconds(DateTimeOffset value) =>
        new(value.UtcTicks - value.UtcTicks % TimeSpan.TicksPerSecond, TimeSpan.Zero);

    // ---------- Dates ----------

    /// <summary>Années acceptées à la saisie et dans l'URL : écarte les fautes de frappe (an 0026).</summary>
    public static bool IsSupported(DateTime value) => value.Year is >= 2000 and < 2100;

    /// <summary>Bornes de la période, null = sans borne. « Aujourd'hui » : la journée entière dans le fuseau de l'utilisateur.</summary>
    public (DateTimeOffset? After, DateTimeOffset? Before) Window(DateTimeOffset now, TimeZoneInfo zone)
    {
        switch (Kind)
        {
            case RunPeriodKind.Past:
                return (now - Length, now);
            case RunPeriodKind.Next:
                return (now, now + Length);
            case RunPeriodKind.Today:
                var today = TimeZoneInfo.ConvertTime(now, zone).Date;
                return (FromLocal(today, zone), FromLocal(today.AddDays(1), zone));
            case RunPeriodKind.Around:
                return (Start - Length, Start + Length);
            case RunPeriodKind.Range:
                return (Start, End);
            default:
                return (null, null);
        }
    }

    /// <summary>
    /// Période voisine de même durée (flèches précédent / suivant), sous forme de plage ; null pour « Toutes les dates ».
    /// Une plage de journées entières se décale en jours, pour rester calée sur minuit au changement d'heure.
    /// </summary>
    public RunPeriod? Shift(int direction, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Window(now, zone) is not ({ } after, { } before))
            return null;
        RunPeriod shifted;
        if (WholeDays(after, before, zone) is var (first, last))
        {
            var days = last.DayNumber - first.DayNumber + 1;
            shifted = Days(first.AddDays(direction * days), last.AddDays(direction * days), zone);
        }
        else
        {
            shifted = Range(after + direction * (before - after), before + direction * (before - after));
        }
        return IsSupported(shifted.Start.UtcDateTime) && IsSupported(shifted.End.UtcDateTime) ? shifted : this;
    }

    /// <summary>Plage de journées entières, dernier jour compris.</summary>
    public static RunPeriod Days(DateOnly first, DateOnly last, TimeZoneInfo zone) =>
        Range(FromLocal(first.ToDateTime(TimeOnly.MinValue), zone), FromLocal(last.AddDays(1).ToDateTime(TimeOnly.MinValue), zone));

    /// <summary>Premier et dernier jours d'une plage calée sur minuit, null sinon.</summary>
    public static (DateOnly First, DateOnly Last)? WholeDays(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        var (from, to) = (TimeZoneInfo.ConvertTime(start, zone).DateTime, TimeZoneInfo.ConvertTime(end, zone).DateTime);
        return from.TimeOfDay == TimeSpan.Zero && to.TimeOfDay == TimeSpan.Zero && from < to
            ? (DateOnly.FromDateTime(from), DateOnly.FromDateTime(to).AddDays(-1))
            : null;
    }

    /// <summary>Heure locale de l'utilisateur → instant. Une heure sautée au passage à l'heure d'été est avancée d'une heure.</summary>
    public static DateTimeOffset FromLocal(DateTime local, TimeZoneInfo zone)
    {
        var value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(value))
            value = value.AddHours(1);
        return new DateTimeOffset(value, zone.GetUtcOffset(value));
    }

    // ---------- Libellés ----------

    /// <summary>Libellé du filtre : « 7 derniers jours », « Aujourd'hui », « 19/12/2026 – 20/12/2026 ».</summary>
    public string Label(TimeZoneInfo zone) => Kind switch
    {
        RunPeriodKind.All => "Toutes les dates",
        RunPeriodKind.Today => "Aujourd'hui",
        RunPeriodKind.Past or RunPeriodKind.Next => Capitalize(RelativeLabel()),
        RunPeriodKind.Around => $"{ToLocal(Start, zone)} ± {ShortLength}",
        _ => WholeDays(Start, End, zone) is var (first, last)
            ? first == last ? ToDate(first) : $"{ToDate(first)} – {ToDate(last)}"
            : SameDay(zone)
                ? $"{ToLocal(Start, zone)} – {ToTime(End, zone)}"
                : $"{ToLocal(Start, zone)} – {ToLocal(End, zone)}",
    };

    /// <summary>La période dans une phrase, après un nombre : « 12 sur les 7 derniers jours ».</summary>
    public string Phrase(TimeZoneInfo zone) => Kind switch
    {
        RunPeriodKind.All => "au total",
        RunPeriodKind.Today => "aujourd'hui",
        RunPeriodKind.Past or RunPeriodKind.Next =>
            $"sur {(Count > 1 ? "les" : PeriodUnit.Of(Unit).Feminine ? "la" : "le")} {RelativeLabel()}",
        RunPeriodKind.Around => $"autour du {Label(zone)}",
        _ => WholeDays(Start, End, zone) is var (first, last)
            ? first == last ? $"le {ToDate(first)}" : $"du {ToDate(first)} au {ToDate(last)}"
            : SameDay(zone)
                ? $"le {ToDate(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Start, zone).DateTime))} de {ToTime(Start, zone)} à {ToTime(End, zone)}"
                : $"du {ToLocal(Start, zone)} au {ToLocal(End, zone)}",
    };

    /// <summary>« 15 min », « 3 h », « 2 j ».</summary>
    public string ShortLength => $"{Count} {PeriodUnit.Of(Unit).Short}";

    private string RelativeLabel()
    {
        var unit = PeriodUnit.Of(Unit);
        var adjective = Kind == RunPeriodKind.Next
            ? unit.Feminine ? "prochaine" : "prochain"
            : unit.Feminine ? "dernière" : "dernier";
        return Count > 1 ? $"{Count} {adjective}s {unit.Plural}" : $"{adjective} {unit.Name}";
    }

    private static string Capitalize(string text) => char.ToUpper(text[0], French) + text[1..];
    private static string ToDate(DateOnly date) => date.ToString("dd/MM/yyyy", French);
    private static string ToTime(DateTimeOffset value, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(value, zone).ToString("HH:mm", French);
    private bool SameDay(TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(Start, zone).Date == TimeZoneInfo.ConvertTime(End, zone).Date;
    private static string ToLocal(DateTimeOffset value, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(value, zone).ToString("dd/MM/yyyy HH:mm", French);

    // ---------- Saisie d'une durée ----------

    /// <summary>
    /// Périodes proposées pour une saisie libre : « 3 » → 3 dernières minutes, heures…, puis les prochaines ;
    /// « 3h », « 3 heures », « -3h » ou « +3h » précisent l'unité et le sens. Vide si la saisie n'est pas une durée.
    /// </summary>
    public static List<RunPeriod> Suggest(string text)
    {
        var match = InputPattern().Match(text.Trim());
        if (!match.Success)
            return [];
        var count = match.Groups["count"].Length > 0 ? int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture) : 1;
        if (count == 0)
            return [];
        var typed = match.Groups["unit"].Value;
        var units = PeriodUnit.All.Where(u => u.Aliases.Any(a => a.StartsWith(typed, StringComparison.OrdinalIgnoreCase))).ToList();
        var sign = match.Groups["sign"].Value;
        return
        [
            .. sign == "+" ? [] : units.Select(u => Past(count, u.Key)),
            .. sign == "-" ? [] : units.Select(u => Next(count, u.Key)),
        ];
    }

    [GeneratedRegex(@"^(?<sign>[+-]?)\s*(?<count>\d{0,4})\s*(?<unit>[a-zA-Z]*)\.?$")]
    private static partial Regex InputPattern();
}
