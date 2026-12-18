using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Backend.ApiTests.Infrastructure;

/// <summary>
/// Serwer testowy nie ustawia adresu IP klienta, więc wszystkie żądania trafiałyby do jednej
/// puli limitu "auth" (10 żądań/min). Ten filtr nadaje każdemu żądaniu losowy adres IP,
/// a test limitu może wymusić stały adres nagłówkiem <see cref="HeaderName"/>.
/// </summary>
public sealed class TestClientIpStartupFilter : IStartupFilter
{
    public const string HeaderName = "X-Test-Client-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = context.Request.Headers.TryGetValue(HeaderName, out var ip)
                ? IPAddress.Parse(ip.ToString())
                : IPAddress.Parse($"10.{Random.Shared.Next(256)}.{Random.Shared.Next(256)}.{Random.Shared.Next(1, 255)}");

            await nextMiddleware();
        });

        next(app);
    };
}
