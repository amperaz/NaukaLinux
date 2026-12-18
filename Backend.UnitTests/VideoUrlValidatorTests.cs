using Backend.Validation;

namespace Backend.UnitTests;

/// <summary>Walidacja i normalizacja linków do filmów (tylko YouTube).</summary>
public class VideoUrlValidatorTests
{
    private const string Embed = "https://www.youtube.com/embed/dQw4w9WgXcQ";

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ&t=42s")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?si=abc")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("  https://www.youtube.com/watch?v=dQw4w9WgXcQ  ")]
    public void SupportedYoutubeLinks_AreNormalizedToEmbedUrl(string url)
    {
        var isValid = VideoUrlValidator.TryNormalize(url, out var embedUrl);

        Assert.True(isValid);
        Assert.Equal(Embed, embedUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyLink_IsAllowedAndGivesNoUrl(string? url)
    {
        var isValid = VideoUrlValidator.TryNormalize(url, out var embedUrl);

        Assert.True(isValid);
        Assert.Null(embedUrl);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://vimeo.com/123456789")]
    [InlineData("https://youtube.com.evil.example/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://evil.example/www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("ftp://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=zakrotkie")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ\"><script>")]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://www.youtube.com/channel/UC123")]
    [InlineData("to nie jest link")]
    public void ForeignOrMalformedLinks_AreRejected(string url)
    {
        var isValid = VideoUrlValidator.TryNormalize(url, out var embedUrl);

        Assert.False(isValid);
        Assert.Null(embedUrl);
    }
}
