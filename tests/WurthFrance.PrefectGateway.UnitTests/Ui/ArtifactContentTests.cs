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
}
