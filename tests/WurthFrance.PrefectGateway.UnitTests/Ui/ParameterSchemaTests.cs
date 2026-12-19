using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Infrastructure.Uploads;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class ParameterSchemaTests
{
    /// <summary>
    /// Schéma produit par Prefect 3.9 (parameter_schema) pour :
    /// def etl(day: date, region: Region = "nord", limit: int = 1000, ratio: float = 0.5, full: bool = False,
    ///         mode: Literal["fast", "safe"] = "safe", label: str | None = None, tables: list[str] = ["a", "b"],
    ///         when: datetime | None = None, options: Options = Options(), raw: dict = {})
    /// </summary>
    private static readonly JsonObject Schema = JsonNode.Parse("""
        {
          "title": "Parameters", "type": "object",
          "properties": {
            "day": { "description": "jour à traiter", "format": "date", "position": 0, "title": "day", "type": "string" },
            "region": { "$ref": "#/definitions/Region", "default": "nord", "position": 1, "title": "region" },
            "limit": { "default": 1000, "description": "nombre maximal de lignes", "position": 2, "title": "limit", "type": "integer" },
            "ratio": { "default": 0.5, "position": 3, "title": "ratio", "type": "number" },
            "full": { "default": false, "position": 4, "title": "full", "type": "boolean" },
            "mode": { "default": "safe", "enum": ["fast", "safe"], "position": 5, "title": "mode", "type": "string" },
            "label": { "anyOf": [{ "type": "string" }, { "type": "null" }], "default": null, "position": 6, "title": "label" },
            "tables": { "default": ["a", "b"], "items": { "type": "string" }, "position": 7, "title": "tables", "type": "array" },
            "when": { "anyOf": [{ "format": "date-time", "type": "string" }, { "type": "null" }], "default": null, "position": 8, "title": "when" },
            "options": { "$ref": "#/definitions/Options", "default": { "dry_run": false, "batch": 100 }, "position": 9, "title": "options" },
            "raw": { "additionalProperties": true, "default": {}, "position": 10, "title": "raw", "type": "object" }
          },
          "required": ["day"],
          "definitions": {
            "Options": {
              "properties": {
                "dry_run": { "default": false, "title": "Dry Run", "type": "boolean" },
                "batch": { "default": 100, "title": "Batch", "type": "integer" }
              },
              "title": "Options", "type": "object"
            },
            "Region": { "enum": ["nord", "sud"], "title": "Region", "type": "string" }
          }
        }
        """)!.AsObject();

    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    private static List<ParameterField> Fields(JsonObject? deploymentParameters = null) =>
        ParameterSchema.CreateFields(Schema, deploymentParameters, Paris);

    private static ParameterField Field(List<ParameterField> fields, string name) => fields.Single(f => f.Name == name);

    [Fact]
    public void Fields_follow_the_function_parameter_order()
    {
        Assert.Equal(
            ["day", "region", "limit", "ratio", "full", "mode", "label", "tables", "when", "options", "raw"],
            Fields().Select(f => f.Name));
    }

    [Fact]
    public void Each_parameter_gets_the_right_kind_of_field()
    {
        Assert.Equal(
            [FieldKind.Date, FieldKind.Enum, FieldKind.Integer, FieldKind.Number, FieldKind.Boolean, FieldKind.Enum,
             FieldKind.String, FieldKind.StringList, FieldKind.DateTime, FieldKind.Json, FieldKind.Json],
            Fields().Select(f => f.Kind));
    }

    [Fact]
    public void Referenced_enums_are_resolved_and_optional_parameters_detected()
    {
        var fields = Fields();

        Assert.Equal(["nord", "sud"], Field(fields, "region").Options.Select(ParameterField.OptionText));
        var day = Field(fields, "day");
        Assert.True(day.Required);
        Assert.False(day.Nullable);
        Assert.Equal("jour à traiter", day.Description);
        var label = Field(fields, "label");
        Assert.False(label.Required);
        Assert.True(label.Nullable);
    }

    [Fact]
    public void Read_only_parameters_are_never_sent()
    {
        var schema = JsonNode.Parse("""{ "type": "object", "properties": { "source": { "type": "object", "readOnly": true }, "n": { "type": "integer" } } }""")!.AsObject();
        var fields = ParameterSchema.CreateFields(schema, null, Paris);
        fields[0].Text = "{";
        fields[1].Text = "2";

        Assert.True(fields[0].ReadOnly);
        Assert.Equal("""{"n":2}""", ParameterSchema.ToParameters(fields, Paris)!.ToJsonString());
    }

    [Fact]
    public void Missing_or_empty_schema_gives_no_field()
    {
        Assert.Empty(ParameterSchema.CreateFields(null, null, Paris));
        Assert.Empty(ParameterSchema.CreateFields(JsonNode.Parse("""{ "type": "object", "properties": {} }""")!.AsObject(), null, Paris));
    }

    [Fact]
    public void Initial_values_come_from_the_deployment_then_the_schema_defaults()
    {
        var fields = Fields(new JsonObject { ["limit"] = 50 });

        Assert.Equal("", Field(fields, "day").Text);
        Assert.Equal("nord", Field(fields, "region").Text);
        Assert.Equal("50", Field(fields, "limit").Text);
        Assert.False(Field(fields, "full").Checked);
        Assert.Equal("", Field(fields, "label").Text);
        Assert.Equal("a\nb", Field(fields, "tables").Text);
        Assert.Equal("{\n  \"dry_run\": false,\n  \"batch\": 100\n}", Field(fields, "options").Text);
    }

    [Fact]
    public void Input_is_converted_to_typed_parameters()
    {
        var fields = Fields();
        Field(fields, "day").Text = "2026-12-18";
        Field(fields, "ratio").Text = "0,75";
        Field(fields, "tables").Text = "x\n\n y ";
        Field(fields, "raw").Text = """{"k": [1]}""";

        var parameters = ParameterSchema.ToParameters(fields, Paris);

        Assert.All(fields, f => Assert.Null(f.Error));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""
            {
              "day": "2026-12-18", "region": "nord", "limit": 1000, "ratio": 0.75, "full": false, "mode": "safe",
              "label": null, "tables": ["x", "y"], "when": null, "options": { "dry_run": false, "batch": 100 },
              "raw": { "k": [1] }
            }
            """), parameters), parameters?.ToJsonString());
    }

    [Fact]
    public void Invalid_input_is_reported_on_each_field()
    {
        var fields = Fields();
        Field(fields, "limit").Text = "12.5";
        Field(fields, "ratio").Text = "abc";
        Field(fields, "raw").Text = "{";
        Field(fields, "region").Text = "est";

        Assert.Null(ParameterSchema.ToParameters(fields, Paris));
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["day"] = "Ce paramètre est obligatoire.",
                ["region"] = "Choisissez une valeur de la liste.",
                ["limit"] = "Saisissez un nombre entier.",
                ["ratio"] = "Saisissez un nombre.",
                ["raw"] = "Saisissez une valeur JSON valide.",
            },
            fields.Where(f => f.Error is not null).ToDictionary(f => f.Name, f => f.Error!));
    }

    [Fact]
    public void Empty_optional_parameter_that_rejects_null_is_omitted()
    {
        var fields = Fields();
        Field(fields, "day").Text = "2026-01-01";
        Field(fields, "limit").Text = "";

        Assert.False(ParameterSchema.ToParameters(fields, Paris)!.ContainsKey("limit"));
    }

    [Fact]
    public void Local_date_time_is_sent_in_utc()
    {
        var fields = Fields();
        Field(fields, "day").Text = "2026-01-01";
        Field(fields, "when").Text = "2026-03-01T08:30";

        // 1er mars : Paris est en UTC+1.
        Assert.Equal("2026-03-01T07:30:00.000Z", ParameterSchema.ToParameters(fields, Paris)!["when"]!.GetValue<string>());
    }

    [Fact]
    public void Utc_date_time_default_is_shown_in_the_browser_time_zone()
    {
        var fields = Fields(new JsonObject { ["when"] = "2026-07-01T06:00:00Z" });

        // 1er juillet : Paris est en UTC+2.
        Assert.Equal("2026-07-01T08:00", Field(fields, "when").Text);
    }

    /// <summary>
    /// Schéma produit par Prefect 3.9 pour :
    /// def importer(fichier: Annotated[Path, Field(json_schema_extra={"x-upload": {"accept": [".csv", "XLSX"], "maxSizeMb": 50}})],
    ///              annexe: Annotated[AnyUrl | None, Field(json_schema_extra={"x-upload": {}})] = None,
    ///              chemin: Path = Path("/tmp"))
    /// </summary>
    private static readonly JsonObject UploadSchema = JsonNode.Parse("""
        {
          "title": "Parameters", "type": "object",
          "properties": {
            "fichier": { "format": "path", "position": 0, "title": "fichier", "type": "string",
                         "x-upload": { "accept": [".csv", "XLSX"], "maxSizeMb": 50 } },
            "annexe": { "anyOf": [{ "format": "uri", "minLength": 1, "type": "string", "x-upload": {} }, { "type": "null" }],
                        "default": null, "position": 1, "title": "annexe" },
            "chemin": { "default": "/tmp", "format": "path", "position": 2, "title": "chemin", "type": "string" }
          },
          "required": ["fichier"],
          "definitions": {}
        }
        """)!.AsObject();

    [Fact]
    public void Parameters_marked_x_upload_become_file_fields()
    {
        var fields = ParameterSchema.CreateFields(UploadSchema, null, Paris);

        var fichier = Field(fields, "fichier");
        Assert.Equal(FieldKind.Upload, fichier.Kind);
        Assert.Equal(UploadTarget.Path, fichier.UploadTarget);
        Assert.Equal([".csv", ".xlsx"], fichier.Accept);
        Assert.Equal(50, fichier.MaxSizeMb);
        Assert.True(fichier.Accepts("Export.XLSX"));
        Assert.False(fichier.Accepts("export.exe"));

        var annexe = Field(fields, "annexe");
        Assert.Equal(FieldKind.Upload, annexe.Kind);
        Assert.Equal(UploadTarget.Url, annexe.UploadTarget);
        Assert.True(annexe.Nullable);
        Assert.True(annexe.Accepts("anything.bin"));

        // Un Path sans marqueur reste un champ texte.
        Assert.Equal(FieldKind.String, Field(fields, "chemin").Kind);
    }

    [Fact]
    public void Uploaded_file_is_sent_as_its_resolved_value_and_previous_value_is_kept_otherwise()
    {
        var fields = ParameterSchema.CreateFields(UploadSchema, new JsonObject { ["fichier"] = "/mnt/old/data.csv" }, Paris);
        Assert.Equal("/mnt/old/data.csv", Field(fields, "fichier").Text);
        Assert.Equal("/mnt/old/data.csv", ParameterSchema.ToParameters(fields, Paris)!["fichier"]!.GetValue<string>());

        var fichier = Field(fields, "fichier");
        fichier.Upload = new UploadedFileInfo(Guid.NewGuid(), "data.csv", 10);
        fichier.UploadValue = "/mnt/new/data.csv";
        var parameters = ParameterSchema.ToParameters(fields, Paris)!;

        Assert.Equal("/mnt/new/data.csv", parameters["fichier"]!.GetValue<string>());
        Assert.Null(parameters["annexe"]);
    }

    [Fact]
    public void Required_file_field_without_file_is_an_error()
    {
        var fields = ParameterSchema.CreateFields(UploadSchema, null, Paris);

        Assert.Null(ParameterSchema.ToParameters(fields, Paris));
        Assert.Equal("Choisissez un fichier.", Field(fields, "fichier").Error);
    }
}
