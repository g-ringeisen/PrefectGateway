using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WurthFrance.PrefectGateway.Ui.Services;

public enum FieldKind { String, Date, DateTime, Integer, Number, Boolean, Enum, StringList, Json }

/// <summary>Un champ du formulaire de lancement, avec sa saisie en cours.</summary>
public sealed class ParameterField
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public FieldKind Kind { get; init; }
    public bool Required { get; init; }

    /// <summary>Le paramètre accepte null (Optional[...] en Python).</summary>
    public bool Nullable { get; init; }

    /// <summary>readOnly dans le schéma : affiché, jamais envoyé (la valeur du déploiement s'applique).</summary>
    public bool ReadOnly { get; init; }

    /// <summary>Valeurs possibles d'une énumération (chaînes ou nombres JSON).</summary>
    public IReadOnlyList<JsonNode> Options { get; init; } = [];

    /// <summary>Saisie : texte pour tous les champs sauf la case à cocher.</summary>
    public string Text { get; set; } = "";

    public bool Checked { get; set; }

    public string? Error { get; set; }

    public static string OptionText(JsonNode option) =>
        option is JsonValue value && value.TryGetValue<string>(out var text) ? text : option.ToJsonString();
}

/// <summary>
/// Traduction du schéma des paramètres d'un déploiement Prefect (parameter_openapi_schema, JSON Schema
/// produit par prefect.utilities.callables.parameter_schema) en champs de formulaire, et des valeurs
/// saisies en paramètres à envoyer à create_flow_run.
///
/// Cas gérés en champ dédié : chaîne, date, date-heure, entier, nombre, booléen, énumération (directe ou
/// par $ref), liste de chaînes ; facultatif = anyOf [T, null]. Tout le reste (objets, modèles pydantic,
/// dictionnaires, unions) passe par un champ JSON. Prefect revalide les paramètres côté serveur.
/// </summary>
public static partial class ParameterSchema
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, NewLine = "\n" };

    /// <summary>
    /// Champs du formulaire, dans l'ordre des paramètres de la fonction, pré-remplis avec les valeurs du
    /// déploiement, sinon les valeurs par défaut du schéma. Les dates-heures sont affichées dans <paramref name="zone"/>.
    /// </summary>
    public static List<ParameterField> CreateFields(JsonObject? schema, JsonObject? deploymentParameters, TimeZoneInfo zone)
    {
        if (schema?["properties"] is not JsonObject properties)
            return [];
        var required = (schema["required"] as JsonArray)?.Select(n => n?.ToString()).ToHashSet() ?? [];

        var fields = new List<(ParameterField Field, double Position)>();
        var index = 0;
        foreach (var (name, node) in properties)
        {
            index++;
            if (node is not JsonObject raw)
                continue;

            var property = ResolveRef(raw, schema);
            var nullable = false;

            if (property["anyOf"] is JsonArray anyOf)
            {
                var variants = anyOf.OfType<JsonObject>().Select(v => ResolveRef(v, schema)).ToList();
                var nonNull = variants.Where(v => v["type"]?.ToString() != "null").ToList();
                nullable = nonNull.Count < variants.Count;
                var rest = Without(property, "anyOf");
                property = nonNull.Count == 1 ? Merge(nonNull[0], rest) : Without(rest, "type");
            }

            var (kind, options) = KindOf(property);
            var field = new ParameterField
            {
                Name = name,
                Title = property["title"]?.ToString() is { Length: > 0 } title ? title : name,
                Description = property["description"]?.ToString(),
                Kind = kind,
                Options = options,
                Required = required.Contains(name),
                Nullable = nullable,
                ReadOnly = property["readOnly"]?.GetValueKind() == JsonValueKind.True,
            };
            SetInitialValue(field, DefaultValue(name, raw, deploymentParameters), zone);

            var position = property["position"] is JsonValue p && p.TryGetValue<double>(out var pos) ? pos : 1000 + index;
            fields.Add((field, position));
        }

        return fields.OrderBy(f => f.Position).Select(f => f.Field).ToList();
    }

    /// <summary>
    /// Saisie → paramètres. Renvoie null si une saisie est invalide (le message est mis dans
    /// <see cref="ParameterField.Error"/>). Un champ facultatif laissé vide vaut null s'il l'accepte,
    /// sinon il est omis (Prefect applique alors la valeur par défaut du déploiement ou du flux).
    /// </summary>
    public static JsonObject? ToParameters(IEnumerable<ParameterField> fields, TimeZoneInfo zone)
    {
        var parameters = new JsonObject();
        var valid = true;

        foreach (var field in fields)
        {
            field.Error = null;
            if (field.ReadOnly)
                continue;
            if (field.Kind == FieldKind.Boolean)
            {
                parameters[field.Name] = field.Checked;
                continue;
            }

            var text = field.Text.Trim();
            if (text.Length == 0)
            {
                if (field.Required)
                    field.Error = "Ce paramètre est obligatoire.";
                else if (field.Nullable)
                    parameters[field.Name] = null;
                valid &= field.Error is null;
                continue;
            }

            switch (field.Kind)
            {
                case FieldKind.Integer:
                    if (IntegerPattern().IsMatch(text) && long.TryParse(text, CultureInfo.InvariantCulture, out var integer))
                        parameters[field.Name] = integer;
                    else
                        field.Error = "Saisissez un nombre entier.";
                    break;

                case FieldKind.Number:
                    var normalized = text.Replace(',', '.');
                    if (NumberPattern().IsMatch(normalized))
                        parameters[field.Name] = double.Parse(normalized, CultureInfo.InvariantCulture);
                    else
                        field.Error = "Saisissez un nombre.";
                    break;

                case FieldKind.Enum:
                    var option = field.Options.FirstOrDefault(o => ParameterField.OptionText(o) == text);
                    if (option is null)
                        field.Error = "Choisissez une valeur de la liste.";
                    else
                        parameters[field.Name] = option.DeepClone();
                    break;

                case FieldKind.DateTime:
                    if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                        parameters[field.Name] = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                    else
                        field.Error = "Saisissez une date et une heure.";
                    break;

                case FieldKind.StringList:
                    parameters[field.Name] = new JsonArray(text.Split('\n')
                        .Select(line => line.Trim())
                        .Where(line => line.Length > 0)
                        .Select(line => (JsonNode)JsonValue.Create(line))
                        .ToArray());
                    break;

                case FieldKind.Json:
                    try
                    {
                        parameters[field.Name] = JsonNode.Parse(text);
                    }
                    catch (JsonException)
                    {
                        field.Error = "Saisissez une valeur JSON valide.";
                    }
                    break;

                default:
                    // Chaîne libre : telle quelle (non rognée) ; date : rognée.
                    parameters[field.Name] = field.Kind == FieldKind.String ? field.Text : text;
                    break;
            }

            valid &= field.Error is null;
        }

        return valid ? parameters : null;
    }

    // ---------- Lecture du schéma ----------

    private static JsonObject ResolveRef(JsonObject schema, JsonObject root, int depth = 0)
    {
        if (depth > 10)
            return schema;

        if (schema["$ref"]?.ToString() is { } reference)
        {
            var match = RefPattern().Match(reference);
            if (match.Success && root[match.Groups[1].Value]?[Uri.UnescapeDataString(match.Groups[2].Value)] is JsonObject target)
                return ResolveRef(Merge(target, Without(schema, "$ref")), root, depth + 1);
            return schema;
        }

        // allOf: [{ $ref }] : forme produite par pydantic pour une référence accompagnée d'une description.
        if (schema["allOf"] is JsonArray { Count: 1 } allOf && allOf[0] is JsonObject single)
            return ResolveRef(Merge(ResolveRef(single, root, depth + 1), Without(schema, "allOf")), root, depth + 1);

        return schema;
    }

    private static (FieldKind Kind, IReadOnlyList<JsonNode> Options) KindOf(JsonObject schema)
    {
        if (schema["enum"] is JsonArray values
            && values.All(v => v?.GetValueKind() is JsonValueKind.String or JsonValueKind.Number))
        {
            return (FieldKind.Enum, values.Select(v => v!.DeepClone()).ToList());
        }

        var kind = schema["type"]?.ToString() switch
        {
            "string" => schema["format"]?.ToString() switch
            {
                "date" => FieldKind.Date,
                "date-time" => FieldKind.DateTime,
                _ => FieldKind.String,
            },
            "integer" => FieldKind.Integer,
            "number" => FieldKind.Number,
            "boolean" => FieldKind.Boolean,
            "array" when schema["items"] is JsonObject items
                         && items["type"]?.ToString() == "string" && items["format"] is null => FieldKind.StringList,
            _ => FieldKind.Json,
        };
        return (kind, []);
    }

    /// <summary>Valeur par défaut d'un paramètre : celle du déploiement, sinon celle du schéma.</summary>
    private static JsonNode? DefaultValue(string name, JsonObject property, JsonObject? deploymentParameters)
    {
        if (deploymentParameters is not null && deploymentParameters.TryGetPropertyValue(name, out var value))
            return value;
        return property["default"];
    }

    private static void SetInitialValue(ParameterField field, JsonNode? value, TimeZoneInfo zone)
    {
        if (field.Kind == FieldKind.Boolean)
        {
            field.Checked = value?.GetValueKind() == JsonValueKind.True;
            return;
        }
        if (value is null)
            return;

        field.Text = field.Kind switch
        {
            FieldKind.DateTime => value.GetValueKind() == JsonValueKind.String
                                  && DateTimeOffset.TryParse(value.ToString(), CultureInfo.InvariantCulture, out var date)
                ? TimeZoneInfo.ConvertTime(date, zone).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture)
                : "",
            FieldKind.StringList => value is JsonArray items
                ? string.Join('\n', items.Select(i => i is null ? "null" : ParameterField.OptionText(i)))
                : "",
            FieldKind.Json => value.ToJsonString(Indented),
            _ => ParameterField.OptionText(value),
        };
    }

    // ---------- Outils JSON ----------

    private static JsonObject Merge(JsonObject first, JsonObject second)
    {
        var merged = (JsonObject)first.DeepClone();
        foreach (var (key, value) in second)
            merged[key] = value?.DeepClone();
        return merged;
    }

    private static JsonObject Without(JsonObject source, string key)
    {
        var copy = (JsonObject)source.DeepClone();
        copy.Remove(key);
        return copy;
    }

    [GeneratedRegex(@"^#/(definitions|\$defs)/(.+)$")]
    private static partial Regex RefPattern();

    [GeneratedRegex(@"^-?\d+$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^-?\d+(\.\d+)?([eE][-+]?\d+)?$")]
    private static partial Regex NumberPattern();
}
