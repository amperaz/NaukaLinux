using System.Net;
using System.Text;
using Backend.Service;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;

namespace Backend.UnitTests;

/// <summary>
/// Weryfikacja CAPTCHA po stronie serwera. Sama usługa Cloudflare nie jest testowana -
/// jej odpowiedzi są symulowane atrapą HttpMessageHandler, sprawdzamy reakcję naszego kodu.
/// </summary>
public class TurnstileServiceTests
{
    private static TurnstileService CreateService(
        Mock<HttpMessageHandler> handler,
        string? secretKey = "sekret-testowy",
        string environment = "Production")
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Turnstile:SecretKey"] = secretKey })
            .Build();

        var hostEnvironment = new Mock<IHostEnvironment>();
        hostEnvironment.Setup(env => env.EnvironmentName).Returns(environment);

        return new TurnstileService(
            new HttpClient(handler.Object),
            configuration,
            hostEnvironment.Object,
            NullLogger<TurnstileService>.Instance);
    }

    private static Mock<HttpMessageHandler> CloudflareResponds(HttpStatusCode status, string json)
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        return handler;
    }

    private static void VerifyCloudflareCalled(Mock<HttpMessageHandler> handler, Times times) =>
        handler.Protected().Verify(
            "SendAsync",
            times,
            ItExpr.Is<HttpRequestMessage>(request =>
                request.Method == HttpMethod.Post &&
                request.RequestUri!.Host == "challenges.cloudflare.com"),
            ItExpr.IsAny<CancellationToken>());

    [Fact]
    public async Task TokenConfirmedByCloudflare_IsAccepted()
    {
        var handler = CloudflareResponds(HttpStatusCode.OK, """{ "success": true }""");

        var result = await CreateService(handler).VerifyAsync("poprawny-token", "203.0.113.5");

        Assert.True(result);
        VerifyCloudflareCalled(handler, Times.Once());
    }

    [Fact]
    public async Task TokenRejectedByCloudflare_IsRejected()
    {
        var handler = CloudflareResponds(HttpStatusCode.OK,
            """{ "success": false, "error-codes": ["invalid-input-response"] }""");

        Assert.False(await CreateService(handler).VerifyAsync("podrobiony-token", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingToken_IsRejectedWithoutCallingCloudflare(string? token)
    {
        var handler = CloudflareResponds(HttpStatusCode.OK, """{ "success": true }""");

        Assert.False(await CreateService(handler).VerifyAsync(token, null));
        VerifyCloudflareCalled(handler, Times.Never());
    }

    [Fact]
    public async Task TooLongToken_IsRejectedWithoutCallingCloudflare()
    {
        var handler = CloudflareResponds(HttpStatusCode.OK, """{ "success": true }""");

        Assert.False(await CreateService(handler).VerifyAsync(new string('a', 2049), null));
        VerifyCloudflareCalled(handler, Times.Never());
    }

    [Fact]
    public async Task CloudflareServerError_IsTreatedAsFailure()
    {
        var handler = CloudflareResponds(HttpStatusCode.InternalServerError, "{}");

        Assert.False(await CreateService(handler).VerifyAsync("token", null));
    }

    [Fact]
    public async Task CloudflareUnreachable_FailsClosed()
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Brak połączenia"));

        Assert.False(await CreateService(handler).VerifyAsync("token", null));
    }

    [Fact]
    public async Task NoSecretKey_InDevelopment_SkipsVerification()
    {
        var handler = CloudflareResponds(HttpStatusCode.OK, """{ "success": false }""");

        Assert.True(await CreateService(handler, secretKey: null, environment: "Development").VerifyAsync(null, null));
        VerifyCloudflareCalled(handler, Times.Never());
    }

    [Fact]
    public async Task NoSecretKey_OutsideDevelopment_RejectsEverything()
    {
        var handler = CloudflareResponds(HttpStatusCode.OK, """{ "success": true }""");

        Assert.False(await CreateService(handler, secretKey: null, environment: "Production").VerifyAsync("token", null));
    }
}
