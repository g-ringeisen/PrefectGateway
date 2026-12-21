using System.Globalization;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Textes des filtres et sélecteurs : correspondance avec une saisie, résumé d'une sélection.</summary>
public static class FilterText
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;

    /// <summary>Chacun des mots saisis figure dans l'un des textes, sans tenir compte des majuscules ni des accents.</summary>
    public static bool Matches(string input, params IReadOnlyCollection<string?> texts) =>
        input.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => texts.Any(t => t is not null && Compare.IndexOf(t, word, Loose) >= 0));

    public static bool StartsWith(string text, string input) => Compare.IsPrefix(text, input.Trim(), Loose);

    /// <summary>
    /// Noms affichés dans un champ de largeur fixe, et nombre de ceux qui n'y tiennent pas (« +N »). Le premier est
    /// toujours affiché, coupé au besoin par la CSS.
    /// </summary>
    public static (string Shown, int More) Summarize(IReadOnlyList<string> names, int maxLength)
    {
        if (names.Count == 0)
            return ("", 0);
        var shown = names[0];
        var count = 1;
        while (count < names.Count && shown.Length + 2 + names[count].Length <= maxLength)
            shown += ", " + names[count++];
        return (shown, names.Count - count);
    }
}
