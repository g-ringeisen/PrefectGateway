using System.Text;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.UnitTests.Identity;

public class PrefectCreatorTests
{
    /// <summary>Valeurs figées, égales à uuid.uuid5() de Python : si elles changent, les runs existants perdent leur auteur.</summary>
    [Theory]
    [InlineData("gautier", "b01fce85-d67a-532e-b564-c2d48128cdc5")]
    [InlineData(@"WURTH\hélène", "a7b58b80-2fe4-5541-b136-549d152966ee")]
    public void User_id_is_stable(string userId, string expected) =>
        Assert.Equal(Guid.Parse(expected), PrefectCreator.IdFor(userId));

    [Fact]
    public void User_id_ignores_case_like_the_access_rules() =>
        Assert.Equal(PrefectCreator.IdFor(@"WURTH\Alice"), PrefectCreator.IdFor(@"wurth\alice"));

    [Fact]
    public void Headers_are_ascii_and_carry_the_user_id()
    {
        var headers = PrefectCreator.HeadersFor(@"WURTH\hélène");

        Assert.All(headers.Values, v => Assert.True(v.All(char.IsAscii)));
        Assert.Equal(PrefectCreator.IdFor(@"WURTH\hélène").ToString(), headers["Prefect-Automation-ID"]);
        Assert.Equal(@"WURTH\hélène", Encoding.UTF8.GetString(Convert.FromBase64String(headers["Prefect-Automation-Name"])));
    }

    [Fact]
    public void Real_automations_are_not_users()
    {
        Assert.True(PrefectCreator.IsUser(PrefectCreator.IdFor("alice"), "alice"));
        Assert.False(PrefectCreator.IsUser(Guid.NewGuid(), "alice"));
        Assert.False(PrefectCreator.IsUser(PrefectCreator.IdFor("alice"), "bob"));
        Assert.False(PrefectCreator.IsUser(null, "alice"));
        Assert.False(PrefectCreator.IsUser(Guid.NewGuid(), null));
    }
}
