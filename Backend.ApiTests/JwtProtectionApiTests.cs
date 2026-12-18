using System.Net;
using System.Net.Http.Headers;
using Backend.ApiTests.Infrastructure;

namespace Backend.ApiTests;

/// <summary>Chronione zasoby odrzucają żądania bez ważnego tokenu JWT i pilnują ról.</summary>
public class JwtProtectionApiTests : IClassFixture<NaukaLinuxApiFactory>
{
    private const string ProtectedUrl = "/api/virtualdesktop/current";

    private readonly NaukaLinuxApiFactory _factory;

    public JwtProtectionApiTests(NaukaLinuxApiFactory factory)
    {
        _factory = factory;
    }

    private HttpClient ClientWithToken(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Theory]
    [InlineData("GET", "/api/virtualdesktop/current")]
    [InlineData("POST", "/api/virtualdesktop/start")]
    [InlineData("POST", "/api/virtualdesktop/stop")]
    [InlineData("GET", "/api/student/course/1")]
    [InlineData("POST", "/api/student/verify-block/1")]
    [InlineData("POST", "/api/student/progress")]
    [InlineData("GET", "/api/courses/1/content")]
    [InlineData("POST", "/api/courses/1/enroll")]
    [InlineData("POST", "/api/courses/save")]
    [InlineData("GET", "/api/admin/users")]
    public async Task ProtectedEndpoint_WithoutToken_Returns401(string method, string url)
    {
        var response = await _factory.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ValidToken_Returns2xx()
    {
        var response = await ClientWithToken(TestJwt.Create(1, "kursant", "User")).GetAsync(ProtectedUrl);

        Assert.True(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task TokenSignedWithDifferentKey_Returns401()
    {
        var token = TestJwt.Create(1, "kursant", "User", key: "zupelnie-inny-klucz-ktorego-serwer-nie-zna-0123456789");

        var response = await ClientWithToken(token).GetAsync(ProtectedUrl);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredToken_Returns401()
    {
        var token = TestJwt.Create(1, "kursant", "User", expires: DateTime.UtcNow.AddHours(-1));

        var response = await ClientWithToken(token).GetAsync(ProtectedUrl);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenFromDifferentIssuer_Returns401()
    {
        var token = TestJwt.Create(1, "kursant", "User", issuer: "ObcaAplikacja");

        var response = await ClientWithToken(token).GetAsync(ProtectedUrl);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenForDifferentAudience_Returns401()
    {
        var token = TestJwt.Create(1, "kursant", "User", audience: "ObcyOdbiorca");

        var response = await ClientWithToken(token).GetAsync(ProtectedUrl);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TamperedToken_Returns401()
    {
        // Podmiana roli w treści tokenu bez znajomości klucza psuje podpis
        var parts = TestJwt.Create(1, "kursant", "User").Split('.');
        var adminPayload = TestJwt.Create(1, "kursant", "Admin").Split('.')[1];
        var tampered = $"{parts[0]}.{adminPayload}.{parts[2]}";

        var response = await ClientWithToken(tampered).GetAsync("/api/admin/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GarbageToken_Returns401()
    {
        var response = await ClientWithToken("to.nie.jest-jwt").GetAsync(ProtectedUrl);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/admin/users")]
    [InlineData("GET", "/api/courses/my-courses")]
    [InlineData("GET", "/api/courses/mentor-results")]
    public async Task UserRole_CannotOpenMentorOrAdminEndpoints_Returns403(string method, string url)
    {
        var user = await _factory.CreateUserAsync("User");

        var response = await _factory.CreateClientFor(user).SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task MentorRole_CanOpenMentorEndpoints_ButNotAdminPanel()
    {
        var mentor = await _factory.CreateUserAsync("Mentor");
        var client = _factory.CreateClientFor(mentor);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/courses/my-courses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task AdminRole_CanOpenAdminPanel()
    {
        var admin = await _factory.CreateUserAsync("Admin");

        var response = await _factory.CreateClientFor(admin).GetAsync("/api/admin/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PublishedCourses_AreAvailableWithoutLogin()
    {
        var response = await _factory.CreateClient().GetAsync("/api/courses/published");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
