using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Markdig;
using Microsoft.AspNetCore.Components;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Markdown (descriptions, artefacts) converti en HTML, sans HTML brut ni script.</summary>
public static class MarkdownRenderer
{
    // DisableHtml : une balise écrite dans le markdown est affichée comme du texte, jamais interprétée.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseAutoLinks()
        .DisableHtml()
        .Build();

    public static MarkupString ToHtml(string? markdown) => new(Markdown.ToHtml(markdown ?? "", Pipeline));
}

/// <summary>
/// Lecture du contenu des artefacts Prefect selon leur type.
/// Prefect stocke : un nombre (progress), « [texte](url) » ou une URL (link), du markdown, ou un tableau JSON (table).
/// </summary>
public static partial class ArtifactContent
{
    /// <summary>Pourcentage d'un artefact "progress", borné entre 0 et 100.</summary>
    public static double? Progress(Artifact artifact)
    {
        if (artifact.Data is not JsonValue value)
            return null;
        double? number = value.GetValueKind() switch
        {
            JsonValueKind.Number => double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture),
            JsonValueKind.String when double.TryParse(value.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
        return number is { } p ? Math.Clamp(p, 0, 100) : null;
    }

    /// <summary>Texte et URL d'un artefact "link". Seuls les liens http(s) sont acceptés.</summary>
    public static (string Text, string Url)? Link(Artifact artifact)
    {
        var data = Text(artifact)?.Trim();
        if (string.IsNullOrEmpty(data))
            return null;

        var match = MarkdownLink().Match(data);
        var (text, url) = match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : (data, data);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        return (string.IsNullOrWhiteSpace(text) ? url : text, uri.AbsoluteUri);
    }

    /// <summary>Colonnes et lignes d'un artefact "table" (liste d'objets ou objet de colonnes).</summary>
    public static (List<string> Columns, List<List<string>> Rows)? Table(Artifact artifact)
    {
        JsonNode? node;
        try
        {
            node = artifact.Data is JsonValue v && v.GetValueKind() == JsonValueKind.String
                ? JsonNode.Parse(v.GetValue<string>())
                : artifact.Data;
        }
        catch (JsonException)
        {
            return null;
        }

        switch (node)
        {
            // [{"a": 1, "b": 2}, ...]
            case JsonArray rows when rows.All(r => r is JsonObject):
            {
                var columns = rows.Cast<JsonObject>().SelectMany(r => r.Select(p => p.Key)).Distinct().ToList();
                return (columns, rows.Cast<JsonObject>().Select(r => columns.Select(c => Cell(r[c])).ToList()).ToList());
            }
            // {"a": [1, 2], "b": [3, 4]}
            case JsonObject table when table.All(p => p.Value is JsonArray):
            {
                var columns = table.Select(p => p.Key).ToList();
                var count = table.Max(p => ((JsonArray)p.Value!).Count);
                var rows = Enumerable.Range(0, count)
                    .Select(i => columns.Select(c => Cell(((JsonArray)table[c]!).ElementAtOrDefault(i))).ToList())
                    .ToList();
                return (columns, rows);
            }
            // [[1, 2], [3, 4]] : lignes sans en-têtes
            case JsonArray rows when rows.All(r => r is JsonArray):
            {
                var width = rows.Max(r => ((JsonArray)r!).Count);
                var columns = Enumerable.Range(1, width).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
                return (columns, rows.Select(r => Enumerable.Range(0, width).Select(i => Cell(((JsonArray)r!).ElementAtOrDefault(i))).ToList()).ToList());
            }
            default:
                return null;
        }
    }

    /// <summary>Contenu texte de l'artefact (markdown…), ou son JSON s'il n'est pas du texte.</summary>
    public static string? Text(Artifact artifact) => artifact.Data switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        var other => other.ToJsonString(),
    };

    /// <summary>
    /// Artefact à montrer à l'utilisateur. Les enregistrements de résultats de Prefect (type vide ou "result",
    /// chemins de stockage internes) ne sont pas des artefacts métier : ils sont masqués.
    /// </summary>
    public static bool IsDisplayable(Artifact artifact) => artifact.Type is { Length: > 0 } and not "result";

    /// <summary>
    /// Genre d'artefact affiché : son type Prefect, sauf pour les liens. Prefect enregistre un lien
    /// (create_link_artifact) comme du markdown « [texte](url) » : un markdown réduit à un seul lien est un "link".
    /// </summary>
    public static string? Kind(Artifact artifact) =>
        artifact.Type == "markdown" && Link(artifact) is not null ? "link" : artifact.Type;

    /// <summary>Icône du genre d'artefact (voir Icon.razor).</summary>
    public static string Icon(Artifact artifact) => Kind(artifact) switch
    {
        "progress" => "gauge",
        "link" => "link",
        "table" => "table",
        "image" => "image",
        _ => "file-text",
    };

    /// <summary>Titre affiché : description, sinon clé, sinon type.</summary>
    public static string Title(Artifact artifact) =>
        FirstLine(artifact.Description) ?? artifact.Key ?? artifact.Type ?? "Artefact";

    private static string? FirstLine(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim().Split('\n')[0].Trim().TrimStart('#', ' ');

    private static string Cell(JsonNode? value) => value switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        var other => other.ToJsonString(),
    };

    // Un seul lien, rien autour : « [texte](url) » (texte sans crochets, url sans espace ni parenthèse).
    [GeneratedRegex(@"^\[([^\[\]]*)\]\(([^\s()]+)\)$")]
    private static partial Regex MarkdownLink();
}
