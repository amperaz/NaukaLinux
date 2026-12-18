using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using Backend.ApiTests.Infrastructure;
using Backend.Service;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Backend.ApiTests;

/// <summary>Rejestracja, weryfikacja konta, logowanie (JWT), reset hasła, limit prób logowania.</summary>
public class AuthApiTests : IClassFixture<NaukaLinuxApiFactory>
{
    private const string Password = NaukaLinuxApiFactory.DefaultPassword;

    private readonly NaukaLinuxApiFactory _factory;
    private readonly HttpClient _client;

    public AuthApiTests(NaukaLinuxApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static string UniqueName() => $"kursant_{Guid.NewGuid():N}"[..20];

    private Task<HttpResponseMessage> RegisterAsync(string username, string email, string password = Password, string cfToken = "ok") =>
        _client.PostAsJsonAsync("/api/auth/register", new { email, username, password, cfToken });

    private Task<HttpResponseMessage> LoginAsync(string username, string password, HttpClient? client = null) =>
        (client ?? _client).PostAsJsonAsync("/api/auth/login", new { username, password, cfToken = "ok" });

    private static string TokenFromLink(string link) =>
        HttpUtility.ParseQueryString(new Uri(link).Query)["token"]
        ?? throw new InvalidOperationException("Link nie zawiera tokenu.");

    // ---------- rejestracja ----------

    [Fact]
    public async Task Register_ValidData_Returns200_StoresHashedPassword_AndSendsVerificationEmail()
    {
        var username = UniqueName();
        var email = $"{username}@NaukaLinux.Test";

        var response = await RegisterAsync(username, email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var user = await _factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Username == username));
        Assert.Equal(email.ToLowerInvariant(), user.Email);           // e-mail znormalizowany
        Assert.False(user.IsEmailVerified);                           // konto czeka na potwierdzenie
        Assert.NotEqual(Password, user.PasswordHash);                 // hasło nie jest trzymane jawnie
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash));

        var normalizedEmail = email.ToLowerInvariant();
        _factory.Email.Verify(
            mail => mail.SendEmailVerificationEmailAsync(normalizedEmail, username, It.IsAny<string>()),
            Times.Once);
    }

    [Theory]
    [InlineData("krotkie1A")]          // za krótkie
    [InlineData("bezduzychliter123")]  // brak dużej litery
    [InlineData("BezCyfrJakichkolwiek")] // brak cyfry
    public async Task Register_WeakPassword_Returns400(string weakPassword)
    {
        var username = UniqueName();

        var response = await RegisterAsync(username, $"{username}@naukalinux.test", weakPassword);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Username == username)));
    }

    [Fact]
    public async Task Register_InvalidEmail_Returns400()
    {
        var response = await RegisterAsync(UniqueName(), "to-nie-jest-email");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_TakenUsername_Returns400()
    {
        var username = UniqueName();
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(username, $"{username}@naukalinux.test")).StatusCode);

        var response = await RegisterAsync(username.ToUpperInvariant(), $"inny_{username}@naukalinux.test");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_TakenEmail_Returns400()
    {
        var username = UniqueName();
        var email = $"{username}@naukalinux.test";
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(username, email)).StatusCode);

        var response = await RegisterAsync(UniqueName(), email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_CaptchaFailed_Returns400WithCode()
    {
        var username = UniqueName();

        var response = await RegisterAsync(username, $"{username}@naukalinux.test",
            cfToken: NaukaLinuxApiFactory.RejectedCaptchaToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("captcha_failed", await response.Content.ReadAsStringAsync());
        Assert.False(await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Username == username)));
    }

    // ---------- weryfikacja konta i logowanie ----------

    [Fact]
    public async Task FullFlow_Register_VerifyEmail_Login_ReturnsWorkingJwt()
    {
        var username = UniqueName();
        var email = $"{username}@naukalinux.test";
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(username, email)).StatusCode);

        // 1. Przed potwierdzeniem maila logowanie jest blokowane
        var beforeVerification = await LoginAsync(username, Password);
        Assert.Equal(HttpStatusCode.BadRequest, beforeVerification.StatusCode);
        Assert.Contains("email_not_verified", await beforeVerification.Content.ReadAsStringAsync());

        // 2. Kliknięcie linku z maila
        var token = TokenFromLink(_factory.VerificationLinks[email]);
        var verify = await _client.PostAsJsonAsync("/api/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);

        // 3. Logowanie zwraca token JWT
        var login = await LoginAsync(username, Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        var jwt = body.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(jwt));
        Assert.Equal("User", body.GetProperty("role").GetString());

        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
        Assert.Equal(NaukaLinuxApiFactory.JwtIssuer, parsed.Issuer);
        Assert.Contains(NaukaLinuxApiFactory.JwtAudience, parsed.Audiences);
        Assert.InRange(parsed.ValidTo, DateTime.UtcNow.AddHours(23), DateTime.UtcNow.AddHours(25)); // ważny 1 dzień

        // 4. Token otwiera chroniony endpoint
        var authorized = _factory.CreateClient();
        authorized.DefaultRequestHeaders.Authorization = new("Bearer", jwt);
        var protectedResponse = await authorized.GetAsync("/api/virtualdesktop/current");
        Assert.Equal(HttpStatusCode.NoContent, protectedResponse.StatusCode); // zalogowany, brak pulpitu
    }

    [Fact]
    public async Task VerifyEmail_TokenCanBeUsedOnlyOnce()
    {
        var username = UniqueName();
        var email = $"{username}@naukalinux.test";
        await RegisterAsync(username, email);
        var token = TokenFromLink(_factory.VerificationLinks[email]);

        var first = await _client.PostAsJsonAsync("/api/auth/verify-email", new { token });
        var second = await _client.PostAsJsonAsync("/api/auth/verify-email", new { token });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task VerifyEmail_UnknownToken_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/verify-email", new { token = TokenHelper.Generate() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task VerifyEmail_ExpiredToken_Returns400()
    {
        var user = await _factory.CreateUserAsync(emailVerified: false);
        const string token = "wygasly-token-weryfikacyjny";
        await _factory.WithDbAsync(async db =>
        {
            var dbUser = await db.Users.SingleAsync(u => u.Id == user.Id);
            dbUser.EmailVerificationTokenHash = TokenHelper.Hash(token);
            dbUser.EmailVerificationTokenExpiry = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        });

        var response = await _client.PostAsJsonAsync("/api/auth/verify-email", new { token });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns400()
    {
        var user = await _factory.CreateUserAsync();

        var response = await LoginAsync(user.Username, "ZleHaslo12345");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("token", (await response.Content.ReadAsStringAsync()).ToLowerInvariant());
    }

    [Fact]
    public async Task Login_UnknownUser_GivesSameMessageAsWrongPassword()
    {
        var user = await _factory.CreateUserAsync();

        var wrongPassword = await (await LoginAsync(user.Username, "ZleHaslo12345")).Content.ReadAsStringAsync();
        var unknownUser = await (await LoginAsync("nie_ma_takiego_uzytkownika", "ZleHaslo12345")).Content.ReadAsStringAsync();

        Assert.Equal(wrongPassword, unknownUser); // nie zdradzamy, czy konto istnieje
    }

    [Fact]
    public async Task Login_CaptchaFailed_Returns400()
    {
        var user = await _factory.CreateUserAsync();

        var response = await _client.PostAsJsonAsync("/api/auth/login",
            new { username = user.Username, password = Password, cfToken = NaukaLinuxApiFactory.RejectedCaptchaToken });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("captcha_failed", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_MoreThan10AttemptsPerMinuteFromOneIp_Returns429()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.HeaderName, "203.0.113.77");

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            var response = await LoginAsync("atakujacy", "ZgadywaneHaslo1", client);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var blocked = await LoginAsync("atakujacy", "ZgadywaneHaslo1", client);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    // ---------- reset hasła ----------

    [Fact]
    public async Task ResetPassword_FullFlow_ChangesPassword_AndTokenWorksOnlyOnce()
    {
        var user = await _factory.CreateUserAsync();
        const string newPassword = "NoweHasloKursanta456";

        var forgot = await _client.PostAsJsonAsync("/api/auth/forgot-password", new { email = user.Email });
        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);

        var token = TokenFromLink(_factory.ResetLinks[user.Email]);
        var reset = await _client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(user.Username, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(user.Username, newPassword)).StatusCode);

        var reused = await _client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = "JeszczeInneHaslo789" });
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_TokenIsStoredOnlyAsHash()
    {
        var user = await _factory.CreateUserAsync();
        await _client.PostAsJsonAsync("/api/auth/forgot-password", new { email = user.Email });
        var token = TokenFromLink(_factory.ResetLinks[user.Email]);

        var stored = await _factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Id == user.Id));

        Assert.NotEqual(token, stored.ResetToken);
        Assert.Equal(TokenHelper.Hash(token), stored.ResetToken);
        Assert.InRange(stored.ResetTokenExpiry!.Value, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));
    }

    [Fact]
    public async Task ResetPassword_ExpiredToken_Returns400()
    {
        var user = await _factory.CreateUserAsync();
        const string token = "wygasly-token-resetu";
        await _factory.WithDbAsync(async db =>
        {
            var dbUser = await db.Users.SingleAsync(u => u.Id == user.Id);
            dbUser.ResetToken = TokenHelper.Hash(token);
            dbUser.ResetTokenExpiry = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        });

        var response = await _client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = "NoweHasloKursanta456" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_WeakNewPassword_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/reset-password", new { token = "cokolwiek", newPassword = "slabe" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ForgotPassword_UnknownEmail_Returns200_AndSendsNothing()
    {
        var email = $"{UniqueName()}@naukalinux.test";

        var response = await _client.PostAsJsonAsync("/api/auth/forgot-password", new { email });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // ta sama odpowiedź co dla istniejącego konta
        _factory.Email.Verify(mail => mail.SendForgotPasswordEmailAsync(email, It.IsAny<string>()), Times.Never);
    }
}
