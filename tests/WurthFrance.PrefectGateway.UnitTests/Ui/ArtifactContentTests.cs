using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class ArtifactContentTests
{
    private static Artifact Make(string type, JsonNode? data, string? description = null, string? key = null) =>
        new(Guid.NewGuid(), key, type, description, data, Guid.NewGuid(), DateTimeOffset.UtcNow);

    [Fact]
    public void Progress_is_read_as_a_bounded_percentage()
    {
        Assert.Equal(42.5, ArtifactContent.Progress(Make("progress", JsonValue.Create(42.5))));
        Assert.Equal(100, ArtifactContent.Progress(Make("progress", JsonValue.Create(130))));
        Assert.Equal(12, ArtifactContent.Progress(Make("progress", JsonValue.Create("12"))));
        Assert.Null(ArtifactContent.Progress(Make("progress", JsonValue.Create("abc"))));
    }

    [Fact]
    public void Links_accept_markdown_or_bare_urls_but_only_http()
    {
        Assert.Equal(("Rapport", "https://example.com/r"), ArtifactContent.Link(Make("link", JsonValue.Create("[Rapport](https://example.com/r)"))));
        Assert.Equal(("https://example.com/", "https://example.com/"), ArtifactContent.Link(Make("link", JsonValue.Create("https://example.com/"))));
        Assert.Null(ArtifactContent.Link(Make("link", JsonValue.Create("[x](javascript:alert(1))"))));
        Assert.Null(ArtifactContent.Link(Make("link", JsonValue.Create("file:///c:/secret"))));
    }

    [Fact]
    public void Tables_are_read_from_rows_or_columns()
    {
        var rows = ArtifactContent.Table(Make("table", JsonValue.Create("""[{"a": 1, "b": "x"}, {"a": 2}]""")))!.Value;
        Assert.Equal(["a", "b"], rows.Columns);
        Assert.Equal([["1", "x"], ["2", ""]], rows.Rows);

        var columns = ArtifactContent.Table(Make("table", JsonValue.Create("""{"a": [1, 2], "b": ["x"]}""")))!.Value;
        Assert.Equal(["a", "b"], columns.Columns);
        Assert.Equal([["1", "x"], ["2", ""]], columns.Rows);

        Assert.Null(ArtifactContent.Table(Make("table", JsonValue.Create("not json"))));
    }

    [Fact]
    public void Title_is_the_first_line_of_the_description_then_the_key()
    {
        Assert.Equal("Résumé", ArtifactContent.Title(Make("markdown", null, "# Résumé\nDétails", "report")));
        Assert.Equal("report", ArtifactContent.Title(Make("markdown", null, null, "report")));
    }

    [Fact]
    public void Markdown_never_renders_raw_html()
    {
        var html = MarkdownRenderer.ToHtml("**gras** <script>alert(1)</script>").Value;
        Assert.Contains("<strong>gras</strong>", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public void Each_deployment_keeps_only_the_artifacts_of_its_latest_run()
    {
        Guid deploymentA = Guid.NewGuid(), deploymentB = Guid.NewGuid();
        Guid oldRunA = Guid.NewGuid(), newRunA = Guid.NewGuid(), runB = Guid.NewGuid(), unknownRun = Guid.NewGuid();
        var t = DateTimeOffset.UtcNow;
        Artifact At(Guid run, int minutes, string key) => new(Guid.NewGuid(), key, "markdown", null, null, run, t.AddMinutes(minutes));

        // Du plus récent au plus ancien, comme Prefect les renvoie (sort CREATED_DESC).
        var newestFirst = new[]
        {
            At(newRunA, 5, "a2"), At(runB, 4, "b1"), At(newRunA, 3, "a1"), At(unknownRun, 2, "x"), At(oldRunA, 1, "old"),
        };
        var deploymentOfRun = new Dictionary<Guid, Guid> { [oldRunA] = deploymentA, [newRunA] = deploymentA, [runB] = deploymentB };

        var result = PrefectApi.LatestRunArtifactsByDeployment(newestFirst, deploymentOfRun);

        Assert.Equal(["a1", "a2"], result[deploymentA].Select(a => a.Key));
        Assert.Equal(["b1"], result[deploymentB].Select(a => a.Key));
        Assert.Equal(2, result.Count);
    }

    [Theory]
    [InlineData("progress", "gauge")]
    [InlineData("link", "link")]
    [InlineData("table", "table")]
    [InlineData("markdown", "file-text")]
    [InlineData("result", "file-text")]
    public void Each_type_has_its_icon(string type, string icon)
    {
        Assert.Equal(icon, ArtifactContent.Icon(Make(type, null)));
    }

    [Fact]
    public void Prefect_result_records_are_not_shown()
    {
        Assert.False(ArtifactContent.IsDisplayable(Make(null!, JsonValue.Create("storage"))));
        Assert.False(ArtifactContent.IsDisplayable(Make("result", null)));
        Assert.True(ArtifactContent.IsDisplayable(Make("progress", JsonValue.Create(50))));
    }

    [Fact]
    public void A_markdown_reduced_to_one_link_is_a_link()
    {
        // create_link_artifact de Prefect enregistre le lien en markdown.
        var link = Make("markdown", JsonValue.Create("[Documentation Prefect](https://docs.prefect.io/)"));
        Assert.Equal("link", ArtifactContent.Kind(link));
        Assert.Equal("link", ArtifactContent.Icon(link));

        Assert.Equal("markdown", ArtifactContent.Kind(Make("markdown", JsonValue.Create("# Titre\n\nVoir [la doc](https://docs.prefect.io/)."))));
        Assert.Equal("markdown", ArtifactContent.Kind(Make("markdown", JsonValue.Create("[a](https://a.fr) et [b](https://b.fr)"))));
    }
}
