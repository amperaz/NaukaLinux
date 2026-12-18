using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Backend.ApiTests.Infrastructure;
using Backend.Service;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Backend.ApiTests;

/// <summary>
/// Tworzenie i usuwanie kontenerów z Xubuntu przez API, limit jednoczesnych sesji (w testach 2),
/// limit czasu sesji (60 min) i autoryzacja dostępu do pulpitu.
/// Polecenia docker trafiają do atrapy - sprawdzamy, co backend każe Dockerowi zrobić.
/// </summary>
public class VirtualDesktopApiTests : IClassFixture<NaukaLinuxApiFactory>
{
    private readonly NaukaLinuxApiFactory _factory;
    private readonly DesktopSessionStore _store;

    public VirtualDesktopApiTests(NaukaLinuxApiFactory factory)
    {
        _factory = factory;

        // xUnit tworzy nową instancję klasy dla każdego testu - zaczynamy każdy test bez pulpitów.
        _store = factory.Services.GetRequiredService<DesktopSessionStore>();
        foreach (var session in _store.All) _store.TryRemove(session);
        factory.Docker.Invocations.Clear();
    }

    private async Task<(HttpClient Client, int UserId)> LoggedInUserAsync()
    {
        var user = await _factory.CreateUserAsync();
        return (_factory.CreateClientFor(user), user.Id);
    }

    private async Task<HttpClient> LoggedInClientAsync() => (await LoggedInUserAsync()).Client;

    private static Task<HttpResponseMessage> StartAsync(HttpClient client) =>
        client.PostAsync("/api/virtualdesktop/start", null);

    private static async Task<string> ContainerIdAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("containerId").GetString()!;
    }

    private void VerifyDockerRunCalled(Times times) =>
        _factory.Docker.Verify(docker => docker.RunAsync(
                It.Is<IEnumerable<string>>(arguments => arguments.First() == "run"),
                It.IsAny<CancellationToken>()),
            times);

    /// <summary>Podmienia sesję użytkownika na taką, której minął limit czasu.</summary>
    private void ExpireSessionOf(int userId)
    {
        Assert.True(_store.TryRemoveByUser(userId, out var session));
        _store.Add(new DesktopSession
        {
            ContainerId = session.ContainerId,
            ContainerName = session.ContainerName,
            UserId = session.UserId,
            Slot = session.Slot,
            Port = session.Port,
            ConnectionUrl = session.ConnectionUrl,
            AccessToken = session.AccessToken,
            StartedAt = DateTime.UtcNow.AddMinutes(-61),
            ExpiresAt = DateTime.UtcNow.AddMinutes(-1)
        });
    }

    // ---------- uruchamianie ----------

    [Fact]
    public async Task Start_WithoutLogin_Returns401_AndStartsNothing()
    {
        var response = await StartAsync(_factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        VerifyDockerRunCalled(Times.Never());
    }

    [Fact]
    public async Task Current_WithoutDesktop_Returns204()
    {
        var response = await (await LoggedInClientAsync()).GetAsync("/api/virtualdesktop/current");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Start_CreatesContainerWithLimits_AndReturnsConnectionData()
    {
        var response = await StartAsync(await LoggedInClientAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3101, body.GetProperty("port").GetInt32());
        Assert.StartsWith("kontener-", body.GetProperty("containerId").GetString());
        Assert.Equal("/desktop/3101/", body.GetProperty("connectionUrl").GetString());

        var expiresAt = body.GetProperty("expiresAt").GetDateTime();
        Assert.InRange(expiresAt, DateTime.UtcNow.AddMinutes(59), DateTime.UtcNow.AddMinutes(61)); // limit 60 min

        _factory.Docker.Verify(docker => docker.RunAsync(
                It.Is<IEnumerable<string>>(arguments =>
                    arguments.Contains("--memory=1g") &&
                    arguments.Contains("--cpus=1") &&
                    arguments.Contains("--pids-limit=2000") &&
                    arguments.Contains("size=5G") &&
                    arguments.Contains("--rm")),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Start_SetsAccessCookie()
    {
        var response = await StartAsync(await LoggedInClientAsync());

        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        var cookie = string.Join(";", cookies).ToLowerInvariant();
        Assert.Contains("nl_desktop=", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("path=/desktop/3101/", cookie);
    }

    [Fact]
    public async Task Current_AfterStart_ReturnsSameDesktop()
    {
        var client = await LoggedInClientAsync();

        var started = await ContainerIdAsync(await StartAsync(client));
        var current = await ContainerIdAsync(await client.GetAsync("/api/virtualdesktop/current"));

        Assert.Equal(started, current);
    }

    [Fact]
    public async Task Start_Twice_ReturnsSameDesktop_AndStartsOneContainer()
    {
        var client = await LoggedInClientAsync();

        var first = await ContainerIdAsync(await StartAsync(client));
        var second = await ContainerIdAsync(await StartAsync(client));

        Assert.Equal(first, second);
        VerifyDockerRunCalled(Times.Once());
    }

    // ---------- limit jednoczesnych sesji ----------

    [Fact]
    public async Task Start_WhenSessionLimitReached_Returns503WithWaitTime()
    {
        for (var i = 0; i < NaukaLinuxApiFactory.MaxContainers; i++)
            Assert.Equal(HttpStatusCode.OK, (await StartAsync(await LoggedInClientAsync())).StatusCode);

        var oneTooMany = await StartAsync(await LoggedInClientAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, oneTooMany.StatusCode);
        var body = await oneTooMany.Content.ReadFromJsonAsync<JsonElement>();
        Assert.InRange(body.GetProperty("minutesToFree").GetInt32(), 59, 60);
        Assert.Contains($"({NaukaLinuxApiFactory.MaxContainers}/{NaukaLinuxApiFactory.MaxContainers})",
            body.GetProperty("message").GetString());
        VerifyDockerRunCalled(Times.Exactly(NaukaLinuxApiFactory.MaxContainers));
    }

    [Fact]
    public async Task Stop_FreesSlotForAnotherUser()
    {
        var clients = new List<HttpClient>();
        for (var i = 0; i < NaukaLinuxApiFactory.MaxContainers; i++)
        {
            var client = await LoggedInClientAsync();
            await StartAsync(client);
            clients.Add(client);
        }

        await clients[0].PostAsync("/api/virtualdesktop/stop", null);
        var newcomer = await StartAsync(await LoggedInClientAsync());

        Assert.Equal(HttpStatusCode.OK, newcomer.StatusCode);
    }

    // ---------- limit czasu sesji (60 min) ----------

    [Fact]
    public async Task ExpiredSession_HeartbeatReturns410_AndCurrentReturns204()
    {
        var (client, userId) = await LoggedInUserAsync();
        await StartAsync(client);

        ExpireSessionOf(userId);

        Assert.Equal(HttpStatusCode.Gone, (await client.PostAsync("/api/virtualdesktop/heartbeat", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/virtualdesktop/current")).StatusCode);
    }

    [Fact]
    public async Task ExpiredSession_StartAgain_RemovesOldContainerAndCreatesNewOne()
    {
        var (client, userId) = await LoggedInUserAsync();
        var oldContainer = await ContainerIdAsync(await StartAsync(client));
        ExpireSessionOf(userId);

        var newContainer = await ContainerIdAsync(await StartAsync(client));

        Assert.NotEqual(oldContainer, newContainer);
        _factory.Docker.Verify(docker => docker.RemoveContainerAsync(oldContainer, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------- zatrzymanie ----------

    [Fact]
    public async Task Stop_RemovesContainer()
    {
        var client = await LoggedInClientAsync();
        var containerId = await ContainerIdAsync(await StartAsync(client));

        var stop = await client.PostAsync("/api/virtualdesktop/stop", null);
        var current = await client.GetAsync("/api/virtualdesktop/current");

        Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, current.StatusCode);
        _factory.Docker.Verify(docker => docker.RemoveContainerAsync(containerId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Stop_WithoutDesktop_Returns200_AndRemovesNothing()
    {
        var response = await (await LoggedInClientAsync()).PostAsync("/api/virtualdesktop/stop", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _factory.Docker.Verify(docker => docker.RemoveContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task User_CannotStopSomeoneElsesDesktop()
    {
        var owner = await LoggedInClientAsync();
        var intruder = await LoggedInClientAsync();
        var containerId = await ContainerIdAsync(await StartAsync(owner));

        await intruder.PostAsync($"/api/virtualdesktop/stop?containerId={containerId}", null);

        Assert.Equal(containerId, await ContainerIdAsync(await owner.GetAsync("/api/virtualdesktop/current")));
        _factory.Docker.Verify(docker => docker.RemoveContainerAsync(containerId, It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------- heartbeat ----------

    [Fact]
    public async Task Heartbeat_WithDesktop_Returns200_WithoutDesktop_Returns404()
    {
        var withDesktop = await LoggedInClientAsync();
        await StartAsync(withDesktop);
        var withoutDesktop = await LoggedInClientAsync();

        Assert.Equal(HttpStatusCode.OK, (await withDesktop.PostAsync("/api/virtualdesktop/heartbeat", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await withoutDesktop.PostAsync("/api/virtualdesktop/heartbeat", null)).StatusCode);
    }

    // ---------- autoryzacja ruchu do pulpitu (pytanie nginx: czy wpuścić do /desktop/{port}/) ----------

    private async Task<HttpStatusCode> AuthorizeAsync(int port, string? cookieValue)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/virtualdesktop/authorize");
        request.Headers.Add("X-Forwarded-Uri", $"/desktop/{port}/websockify");
        if (cookieValue != null) request.Headers.Add("Cookie", $"nl_desktop={cookieValue}");
        return (await client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Authorize_OwnerCookie_Returns200_OtherwiseReturns401()
    {
        var (owner, ownerId) = await LoggedInUserAsync();
        var (other, otherId) = await LoggedInUserAsync();
        await StartAsync(owner);
        await StartAsync(other);
        _store.TryGetByUser(ownerId, out var ownerSession);
        _store.TryGetByUser(otherId, out var otherSession);

        Assert.Equal(HttpStatusCode.OK, await AuthorizeAsync(ownerSession.Port, ownerSession.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await AuthorizeAsync(ownerSession.Port, cookieValue: null));
        Assert.Equal(HttpStatusCode.Unauthorized, await AuthorizeAsync(ownerSession.Port, "zgadywany-token"));
        // własne ciasteczko nie otwiera cudzego pulpitu
        Assert.Equal(HttpStatusCode.Unauthorized, await AuthorizeAsync(otherSession.Port, ownerSession.AccessToken));
    }
}
