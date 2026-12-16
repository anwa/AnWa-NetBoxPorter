using AnWa.NetBoxPorter.Core.Security;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ApiTokenTests
{
    [Fact]
    public void LegacyTokenUsesTokenKeyword()
    {
        ApiToken token = ApiToken.Parse(TestTokens.Legacy);

        Assert.Equal(TokenScheme.Legacy, token.Scheme);
        Assert.Equal("Token", token.ToAuthorizationHeader().Scheme);
        Assert.Equal(TestTokens.Legacy, token.ToAuthorizationHeader().Parameter);
    }

    [Fact]
    public void V2TokenUsesBearerKeyword()
    {
        ApiToken token = ApiToken.Parse(TestTokens.V2);

        Assert.Equal(TokenScheme.V2, token.Scheme);
        Assert.Equal("Bearer", token.ToAuthorizationHeader().Scheme);
        Assert.Equal(TestTokens.V2, token.ToAuthorizationHeader().Parameter);
    }

    [Fact]
    public void SurroundingWhitespaceIsRemoved()
    {
        ApiToken token = ApiToken.Parse($"  {TestTokens.V2}\r\n");

        Assert.Equal(TestTokens.V2, token.ToAuthorizationHeader().Parameter);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tooshort")]
    [InlineData("0123456789abcdef0123456789abcdef0123456")] // 39 characters
    [InlineData("0123456789abcdef 123456789abcdef01234567")] // space inside
    [InlineData("nbt_AbCdEf123456")] // key without secret
    [InlineData("nbt_short.0123456789ABCDEFghijklmnopqrstuvwxyz")] // key not 12 characters
    [InlineData("nbt_AbCdEf123456.secret-with-dash-0123456789")]
    public void InvalidTokensAreRejected(string? value)
    {
        Assert.Throws<FormatException>(() => ApiToken.Parse(value));
    }

    [Fact]
    public void ErrorMessagesNeverContainTheToken()
    {
        const string almostValid = "nbt_AbCdEf123456.secret-with-dash-0123456789";

        FormatException ex = Assert.Throws<FormatException>(() => ApiToken.Parse(almostValid));

        Assert.DoesNotContain("secret-with-dash", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TestTokens.Legacy)]
    [InlineData(TestTokens.V2)]
    public void ToStringHidesTheToken(string value)
    {
        string text = ApiToken.Parse(value).ToString();

        Assert.DoesNotContain(value, text, StringComparison.Ordinal);
        Assert.Contains("hidden", text, StringComparison.Ordinal);
    }
}
