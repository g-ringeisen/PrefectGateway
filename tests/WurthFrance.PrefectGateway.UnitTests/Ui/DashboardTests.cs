using WurthFrance.PrefectGateway.Ui.Components;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class DashboardTests
{
    private static readonly FlowOption[] Options =
    [
        Option("Export ventes", "export", "sap"),
        Option("Réception stock", "stock_in", "sftp"),
        Option("Ventes du jour", "sales"),
    ];

    private static FlowOption Option(string name, string flow, params string[] tags) =>
        new(new Deployment(Guid.NewGuid(), name, Guid.NewGuid(), null, [.. tags], false, null, null, null), flow);

    [Theory]
    [InlineData("", "Export ventes|Réception stock|Ventes du jour")]
    [InlineData("ventes", "Ventes du jour|Export ventes")] // le début du nom d'abord
    [InlineData("RECEPTION", "Réception stock")]           // sans accent ni casse
    [InlineData("jour ventes", "Ventes du jour")]          // mots dans le désordre
    [InlineData("sftp", "Réception stock")]                // tag
    [InlineData("sales", "Ventes du jour")]                // flux Prefect
    [InlineData("inconnu", "")]
    public void Quick_launch_finds_flows_by_words(string text, string expected) =>
        Assert.Equal(expected, string.Join('|', FlowSearch.Find(Options, text).Select(o => o.Deployment.Name)));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(138, 10)]  // 10 barres de 12 px et 9 espaces de 2 px
    [InlineData(137, 9)]
    [InlineData(5000, 200)]
    public void Histogram_bars_follow_the_width(int width, int bars) =>
        Assert.Equal(bars, RunHistogram.BarsFor(width));
}
