using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Backend.Data;
using Backend.Models;
using Backend.Service;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Backend.ApiTests.Infrastructure;

/// <summary>
/// Uruchamia prawdziwy backend (Program.cs, kontrolery, JWT, rate limiting, walidacja) w pamięci.
/// Podmieniane są tylko zależności zewnętrzne:
///  - PostgreSQL  -> SQLite w pamięci (czysta baza dla każdej klasy testów),
///  - Resend      -> atrapa IEmailService (linki z maili są przechwytywane),
///  - Cloudflare  -> atrapa ITurnstileService,
///  - Docker      -> atrapa IDockerCli.
/// </summary>
public class NaukaLinuxApiFactory : WebApplicationFactory<Program>
{
    public const string JwtKey = "klucz-testowy-NaukaLinux-do-testow-api-0123456789";
    public const string JwtIssuer = "NaukaLinux.Backend";   // jak w appsettings.json
    public const string JwtAudience = "NaukaLinux.Frontend"; // jak w appsettings.json
    public const string RejectedCaptchaToken = "odrzucony-przez-captcha";
    public const string DefaultPassword = "BezpieczneHaslo123";
    public const int MaxContainers = 2;     // w testach 2 zamiast 5, żeby szybko dojść do limitu
    public const int SessionMinutes = 60;

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public Mock<IEmailService> Email { get; } = new();
    public Mock<ITurnstileService> Turnstile { get; } = new();
    public Mock<IDockerCli> Docker { get; } = new();

    /// <summary>Ostatni link weryfikacyjny wysłany na dany adres (zamiast prawdziwej skrzynki).</summary>
    public ConcurrentDictionary<string, string> VerificationLinks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ostatni link do resetu hasła wysłany na dany adres.</summary>
    public ConcurrentDictionary<string, string> ResetLinks { get; } = new(StringComparer.OrdinalIgnoreCase);

    static NaukaLinuxApiFactory()
    {
        // Program.cs sprawdza te wartości jeszcze przed builder.Build(), dlatego podajemy je
        // jako zmienne środowiskowe - WebApplication.CreateBuilder czyta je od razu przy starcie.
        // (appsettings.json jest w .gitignore, więc w testach nie zakładamy, że istnieje.)
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "Host=nieuzywany-w-testach");
        Environment.SetEnvironmentVariable("Jwt__Key", JwtKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", JwtIssuer);
        Environment.SetEnvironmentVariable("Jwt__Audience", JwtAudience);
        Environment.SetEnvironmentVariable("Turnstile__SecretKey", "klucz-testowy");
        Environment.SetEnvironmentVariable("Resend__ApiKey", "re_klucz_testowy");
        Environment.SetEnvironmentVariable("Desktop__MaxContainers", MaxContainers.ToString());
        Environment.SetEnvironmentVariable("Desktop__MaxSessionMinutes", SessionMinutes.ToString());
    }

    public NaukaLinuxApiFactory()
    {
        _connection.Open();

        Turnstile
            .Setup(turnstile => turnstile.VerifyAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        Turnstile
            .Setup(turnstile => turnstile.VerifyAsync(RejectedCaptchaToken, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Email
            .Setup(email => email.SendEmailVerificationEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string, string>((address, _, link) => VerificationLinks[address] = link)
            .Returns(Task.CompletedTask);
        Email
            .Setup(email => email.SendForgotPasswordEmailAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string>((address, link) => ResetLinks[address] = link)
            .Returns(Task.CompletedTask);

        Docker
            .Setup(docker => docker.RemoveContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((0, "", ""));
        Docker
            .Setup(docker => docker.RunAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (0, $"kontener-{Guid.NewGuid():N}", ""));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureTestServices(services =>
        {
            // PostgreSQL -> SQLite w pamięci
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));

            // Usługi zewnętrzne -> atrapy
            services.RemoveAll<IEmailService>();
            services.AddSingleton(Email.Object);

            services.RemoveAll<ITurnstileService>();
            services.AddSingleton(Turnstile.Object);

            services.RemoveAll<IDockerCli>();
            services.AddSingleton(Docker.Object);

            // Sprzątacz kontenerów działa w tle co 30 s - w testach API go wyłączamy
            // (jego logika jest sprawdzana w testach jednostkowych).
            var cleanup = services.FirstOrDefault(descriptor =>
                descriptor.ServiceType == typeof(IHostedService) &&
                descriptor.ImplementationType == typeof(ContainerHeartBeatCleanUpService));
            if (cleanup != null) services.Remove(cleanup);

            // Każde żądanie dostaje inny adres IP, żeby limit 10 logowań/min nie mieszał między testami.
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();

        return host;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }

    // ---------- pomocnicze ----------

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(db);
    }

    public Task WithDbAsync(Func<AppDbContext, Task> action) =>
        WithDbAsync(async db =>
        {
            await action(db);
            return true;
        });

    /// <summary>Tworzy użytkownika bezpośrednio w bazie (z potwierdzonym mailem, chyba że podano inaczej).</summary>
    public async Task<User> CreateUserAsync(string role = "User", string password = DefaultPassword, bool emailVerified = true)
    {
        var name = $"{role.ToLowerInvariant()}_{Guid.NewGuid():N}"[..24];
        var user = new User
        {
            Username = name,
            Email = $"{name}@naukalinux.test",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, 4), // niski koszt (work factor 4) = szybkie testy
            IsEmailVerified = emailVerified,
            Role = role
        };

        await WithDbAsync(async db =>
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
        });

        return user;
    }

    /// <summary>Klient HTTP z nagłówkiem Authorization: Bearer &lt;JWT&gt; dla podanego użytkownika.</summary>
    public HttpClient CreateClientFor(User user)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwt.Create(user.Id, user.Username, user.Role));
        return client;
    }
}
