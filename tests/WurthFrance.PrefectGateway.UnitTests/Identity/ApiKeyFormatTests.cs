using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.UnitTests.Identity;

public class ApiKeyFormatTests
{
    [Fact]
    public void Generated_keys_are_prefixed_unique_and_recognized()
    {
        var a = ApiKeyFormat.Generate();
        var b = ApiKeyFormat.Generate();

        Assert.StartsWith("pgw_", a);
        Assert.NotEqual(a, b);
        Assert.True(ApiKeyFormat.LooksLikeApiKey(a));
        Assert.DoesNotContain('+', a);
        Assert.DoesNotContain('/', a);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pgw_short")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.payload.signature")]
    public void Other_tokens_are_not_api_keys(string? token)
    {
        Assert.False(ApiKeyFormat.LooksLikeApiKey(token));
    }

    [Fact]
    public void Hash_is_stable_lowercase_sha256()
    {
        var hash = ApiKeyFormat.Hash("pgw_example");

        Assert.Equal(64, hash.Length);
        Assert.Equal(hash.ToLowerInvariant(), hash);
        Assert.Equal(hash, ApiKeyFormat.Hash("pgw_example"));
        Assert.NotEqual(hash, ApiKeyFormat.Hash("pgw_example2"));
    }
}
