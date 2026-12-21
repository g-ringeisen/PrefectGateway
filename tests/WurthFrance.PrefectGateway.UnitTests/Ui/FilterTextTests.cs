using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class FilterTextTests
{
    [Theory]
    [InlineData("", "", 0)]
    [InlineData("sftp", "sftp", 0)]
    [InlineData("Artefacts 1|Artefacts 2", "Artefacts 1", 1)]
    [InlineData("sap|sftp|finance|stock", "sap, sftp, finance", 1)]
    [InlineData("un nom bien plus long que le champ|b", "un nom bien plus long que le champ", 1)]
    public void Selection_is_summarized_with_a_remainder(string names, string shown, int more) =>
        Assert.Equal((shown, more), FilterText.Summarize(names.Split('|', StringSplitOptions.RemoveEmptyEntries), 20));

    [Theory]
    [InlineData("", true)]
    [InlineData("RECEP stock", true)]
    [InlineData("export", false)]
    public void Search_ignores_case_and_accents(string input, bool expected) =>
        Assert.Equal(expected, FilterText.Matches(input, "Réception", null, "stock_in"));
}
