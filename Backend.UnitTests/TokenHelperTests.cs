using Backend.Service;

namespace Backend.UnitTests;

/// <summary>Jednorazowe tokeny do weryfikacji konta i resetu hasła (TokenHelper).</summary>
public class TokenHelperTests
{
    [Fact]
    public void Generate_Returns64HexCharacters()
    {
        var token = TokenHelper.Generate();

        Assert.Equal(64, token.Length); // 32 losowe bajty zapisane szesnastkowo
        Assert.Matches("^[0-9A-F]{64}$", token);
    }

    [Fact]
    public void Generate_ReturnsDifferentTokenEveryTime()
    {
        var tokens = Enumerable.Range(0, 1000).Select(_ => TokenHelper.Generate()).ToHashSet();

        Assert.Equal(1000, tokens.Count);
    }

    [Fact]
    public void Hash_IsSha256OfToken()
    {
        // Wzorcowa wartość SHA-256 dla "abc" (FIPS 180-2)
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", TokenHelper.Hash("abc"));
    }

    [Fact]
    public void Hash_IsDeterministic_AndDiffersFromToken()
    {
        var token = TokenHelper.Generate();

        Assert.Equal(TokenHelper.Hash(token), TokenHelper.Hash(token));
        Assert.NotEqual(token, TokenHelper.Hash(token));
    }

    [Fact]
    public void Hash_DifferentTokens_GiveDifferentHashes()
    {
        Assert.NotEqual(TokenHelper.Hash(TokenHelper.Generate()), TokenHelper.Hash(TokenHelper.Generate()));
    }

    [Theory]
    [InlineData("Jan.Kowalski@Example.COM", "jan.kowalski@example.com")]
    [InlineData("  kursant@naukalinux.pl  ", "kursant@naukalinux.pl")]
    [InlineData("ADMIN@NAUKALINUX.PL", "admin@naukalinux.pl")]
    public void NormalizeEmail_TrimsAndLowercases(string input, string expected)
    {
        Assert.Equal(expected, TokenHelper.NormalizeEmail(input));
    }
}
