using System.Security.Claims;
using Backend.Controllers;
using Backend.Service;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Backend.UnitTests;

/// <summary>
/// Cykl życia kontenerów Xubuntu: limit sesji, limity zasobów, limit czasu (60 min),
/// start/stop/heartbeat oraz autoryzacja dostępu do pulpitu przez nginx.
/// Docker jest zastąpiony atrapą (Moq) - testujemy decyzje kontrolera, nie silnik Docker.
/// </summary>
public class VirtualDesktopControllerTests
{
    private const int UserId = 7;
    private const int SessionMinutes = 60;

    private readonly DesktopSessionStore _store = new();
    private readonly Mock<IDockerCli> _docker = new();
    private List<string>? _runArguments;

    public VirtualDesktopControllerTests()
    {
        _docker
            .Setup(docker => docker.RemoveContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((0, "", ""));

        _docker
            .Setup(docker => docker.RunAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<string>, CancellationToken>((arguments, _) => _runArguments = arguments.ToList())
            .ReturnsAsync((0, "abc123kontener", ""));
    }

    private VirtualDesktopController CreateController(int userId = UserId, int maxContainers = 5)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Desktop:MaxContainers"] = maxContainers.ToString(),
                ["Desktop:MaxSessionMinutes"] = SessionMinutes.ToString(),
                ["Desktop:Image"] = "xubuntu-kurs"
            })
            .Build();

        return new VirtualDesktopController(
            _store,
            _docker.Object,
            configuration,
            NullLogger<VirtualDesktopController>.Instance,
            new Mock<IWebHostEnvironment>().Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "Test"))
                }
            }
        };
    }

    private void VerifyDockerRunNeverCalled() =>
        _docker.Verify(docker => docker.RunAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);

    private static object? Property(object? value, string name) =>
        value?.GetType().GetProperty(name)?.GetValue(value);

    // ---------- uruchamianie ----------

    [Fact]
    public async Task Start_FreeSlot_StartsContainerAndStoresSession()
    {
        var result = await CreateController().StartDesktop(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.True(_store.TryGetByUser(UserId, out var session));
        Assert.Equal("abc123kontener", session.ContainerId);
        Assert.Equal(1, session.Slot);
        Assert.Equal(3101, session.Port);
        Assert.Equal("lab-uczen-1", session.ContainerName);
        Assert.Equal("/desktop/3101/", session.ConnectionUrl);
    }

    [Fact]
    public async Task Start_SessionGetsSixtyMinuteTimeLimit()
    {
        await CreateController().StartDesktop(CancellationToken.None);

        Assert.True(_store.TryGetByUser(UserId, out var session));
        Assert.InRange(session.ExpiresAt - session.StartedAt,
            TimeSpan.FromMinutes(SessionMinutes) - TimeSpan.FromSeconds(1),
            TimeSpan.FromMinutes(SessionMinutes) + TimeSpan.FromSeconds(1));
        Assert.False(session.IsExpired);
    }

    [Fact]
    public async Task Start_ContainerGetsResourceLimits()
    {
        await CreateController().StartDesktop(CancellationToken.None);

        Assert.NotNull(_runArguments);
        var arguments = _runArguments!;
        Assert.Equal("run", arguments[0]);
        Assert.Contains("--rm", arguments);                 // kontener znika po zatrzymaniu
        Assert.Contains("--memory=1g", arguments);          // RAM
        Assert.Contains("--memory-swap=1g", arguments);     // bez dodatkowego swapu
        Assert.Contains("--cpus=1", arguments);             // jeden rdzeń
        Assert.Contains("--pids-limit=2000", arguments);    // ochrona przed fork bombą
        Assert.Contains("size=5G", arguments);              // dysk (--storage-opt size=5G)
        Assert.Equal("size=5G", arguments[arguments.IndexOf("--storage-opt") + 1]);
        Assert.Contains("--cap-drop=SYS_ADMIN", arguments);
        Assert.Contains("127.0.0.1:3101:3000", arguments);  // port tylko na localhost (dostęp przez nginx)
        Assert.Contains("SUBFOLDER=/desktop/3101/", arguments);
        Assert.Equal("xubuntu-kurs", arguments[^1]);        // obraz na końcu
    }

    [Fact]
    public async Task Start_ContainerIsLabelledWithOwner()
    {
        await CreateController(userId: 99).StartDesktop(CancellationToken.None);

        Assert.Contains("naukalinux.user=99", _runArguments!);
        Assert.Contains("naukalinux.desktop=true", _runArguments!);
    }

    [Fact]
    public async Task Start_SetsHttpOnlyAccessCookieForDesktopPath()
    {
        var controller = CreateController();

        await controller.StartDesktop(CancellationToken.None);

        Assert.True(_store.TryGetByUser(UserId, out var session));
        Assert.Matches("^[0-9A-F]{64}$", session.AccessToken);

        var setCookie = controller.HttpContext.Response.Headers.SetCookie.ToString().ToLowerInvariant();
        Assert.Contains($"nl_desktop={session.AccessToken.ToLowerInvariant()}", setCookie);
        Assert.Contains("httponly", setCookie);
        Assert.Contains("secure", setCookie);
        Assert.Contains("path=/desktop/3101/", setCookie);
    }

    [Fact]
    public async Task Start_TwoUsers_GetDifferentAccessTokens()
    {
        await CreateController(userId: 1).StartDesktop(CancellationToken.None);
        await CreateController(userId: 2).StartDesktop(CancellationToken.None);

        _store.TryGetByUser(1, out var first);
        _store.TryGetByUser(2, out var second);
        Assert.NotEqual(first.AccessToken, second.AccessToken);
        Assert.NotEqual(first.Port, second.Port);
    }

    // ---------- limit jednoczesnych sesji ----------

    [Fact]
    public async Task Start_AllSlotsTaken_Returns503AndDoesNotStartContainer()
    {
        _store.Add(DesktopSessionStoreTests.Session(userId: 100, slot: 1));
        _store.Add(DesktopSessionStoreTests.Session(userId: 101, slot: 2));

        var result = await CreateController(maxContainers: 2).StartDesktop(CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
        Assert.Equal(2, _store.Count);
        VerifyDockerRunNeverCalled();
    }

    [Fact]
    public async Task Start_LimitOfFiveMachines_SixthUserGets503()
    {
        for (var userId = 1; userId <= 5; userId++)
            Assert.IsType<OkObjectResult>(await CreateController(userId).StartDesktop(CancellationToken.None));

        var sixth = await CreateController(userId: 6).StartDesktop(CancellationToken.None);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<ObjectResult>(sixth).StatusCode);
        Assert.Equal(5, _store.Count);
    }

    [Fact]
    public async Task Start_AllSlotsTaken_TellsWhenNearestMachineFreesUp()
    {
        _store.Add(DesktopSessionStoreTests.Session(100, slot: 1, expiresAt: DateTime.UtcNow.AddMinutes(40)));
        _store.Add(DesktopSessionStoreTests.Session(101, slot: 2, expiresAt: DateTime.UtcNow.AddMinutes(10)));

        var result = await CreateController(maxContainers: 2).StartDesktop(CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(10, Property(objectResult.Value, "minutesToFree"));
        Assert.Contains("2/2", (string?)Property(objectResult.Value, "message"));
    }

    [Fact]
    public async Task Start_TakesFirstFreeSlot()
    {
        _store.Add(DesktopSessionStoreTests.Session(userId: 100, slot: 1));
        _store.Add(DesktopSessionStoreTests.Session(userId: 101, slot: 3));

        await CreateController(maxContainers: 3).StartDesktop(CancellationToken.None);

        Assert.True(_store.TryGetByUser(UserId, out var session));
        Assert.Equal(2, session.Slot);
        Assert.Equal(3102, session.Port);
    }

    // ---------- istniejąca / wygasła sesja ----------

    [Fact]
    public async Task Start_UserAlreadyHasDesktop_ReturnsExistingWithoutNewContainer()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, containerId: "istniejacy"));

        var result = await CreateController().StartDesktop(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(1, _store.Count);
        Assert.True(_store.TryGetByUser(UserId, out var session));
        Assert.Equal("istniejacy", session.ContainerId);
        VerifyDockerRunNeverCalled();
    }

    [Fact]
    public async Task Start_UserHasExpiredDesktop_RemovesOldContainerAndStartsNewOne()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, containerId: "wygasly",
            expiresAt: DateTime.UtcNow.AddMinutes(-1)));

        var result = await CreateController().StartDesktop(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        _docker.Verify(docker => docker.RemoveContainerAsync("wygasly", It.IsAny<CancellationToken>()), Times.Once);
        Assert.True(_store.TryGetByUser(UserId, out var session));
        Assert.Equal("abc123kontener", session.ContainerId);
        Assert.False(session.IsExpired);
    }

    [Fact]
    public void GetCurrent_ExpiredDesktop_Returns204()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, expiresAt: DateTime.UtcNow.AddSeconds(-1)));

        Assert.IsType<NoContentResult>(CreateController().GetCurrent());
    }

    [Fact]
    public void GetCurrent_NoDesktop_Returns204()
    {
        Assert.IsType<NoContentResult>(CreateController().GetCurrent());
    }

    [Fact]
    public void GetCurrent_ActiveDesktop_Returns200()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1));

        Assert.IsType<OkObjectResult>(CreateController().GetCurrent());
    }

    // ---------- błędy dockera ----------

    [Fact]
    public async Task Start_DockerFails_Returns500AndStoresNoSession()
    {
        _docker
            .Setup(docker => docker.RunAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((125, "", "Unable to find image 'xubuntu-kurs:latest'"));

        var result = await CreateController().StartDesktop(CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status500InternalServerError, objectResult.StatusCode);
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Start_ReleasesLockAfterFailure()
    {
        _docker
            .Setup(docker => docker.RunAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("docker nie odpowiada"));

        await CreateController().StartDesktop(CancellationToken.None);

        Assert.Equal(1, _store.StartLock.CurrentCount); // blokada zwolniona - kolejne żądania nie zawisną
    }

    // ---------- zatrzymanie ----------

    [Fact]
    public async Task Stop_RemovesSessionAndContainer()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, containerId: "do-usuniecia"));

        var result = await CreateController().StopDesktop(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.False(_store.TryGetByUser(UserId, out _));
        Assert.False(_store.IsSlotTaken(1));
        _docker.Verify(docker => docker.RemoveContainerAsync("do-usuniecia", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Stop_DoesNotTouchOtherUsersDesktop()
    {
        _store.Add(DesktopSessionStoreTests.Session(userId: 100, slot: 1, containerId: "cudzy"));

        await CreateController(userId: UserId).StopDesktop(CancellationToken.None);

        Assert.True(_store.TryGetByUser(100, out _));
        _docker.Verify(docker => docker.RemoveContainerAsync("cudzy", It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------- heartbeat ----------

    [Fact]
    public void Heartbeat_UpdatesLastHeartbeat()
    {
        var session = DesktopSessionStoreTests.Session(UserId, slot: 1);
        session.LastHeartbeat = DateTime.UtcNow.AddMinutes(-10);
        _store.Add(session);

        var result = CreateController().Heartbeat();

        Assert.IsType<OkObjectResult>(result);
        Assert.True(session.LastHeartbeat > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public void Heartbeat_ExpiredSession_Returns410()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, expiresAt: DateTime.UtcNow.AddSeconds(-1)));

        var result = CreateController().Heartbeat();

        Assert.Equal(StatusCodes.Status410Gone, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public void Heartbeat_NoDesktop_Returns404()
    {
        Assert.IsType<NotFoundObjectResult>(CreateController().Heartbeat());
    }

    // ---------- autoryzacja ruchu do pulpitu (nginx auth_request) ----------

    private IActionResult Authorize(string forwardedUri, string? cookie)
    {
        var controller = CreateController();
        controller.HttpContext.Request.Headers["X-Forwarded-Uri"] = forwardedUri;
        if (cookie != null) controller.HttpContext.Request.Headers.Cookie = $"nl_desktop={cookie}";
        return controller.AuthorizeDesktop();
    }

    [Fact]
    public void Authorize_CorrectCookieForPort_Returns200()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, accessToken: "TAJNY1"));

        Assert.IsType<OkResult>(Authorize("/desktop/3101/websockify", "TAJNY1"));
    }

    [Fact]
    public void Authorize_WrongCookie_Returns401()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, accessToken: "TAJNY1"));

        Assert.IsType<UnauthorizedResult>(Authorize("/desktop/3101/", "ZGADYWANY"));
    }

    [Fact]
    public void Authorize_NoCookie_Returns401()
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, accessToken: "TAJNY1"));

        Assert.IsType<UnauthorizedResult>(Authorize("/desktop/3101/", cookie: null));
    }

    [Fact]
    public void Authorize_OwnCookieOnSomeoneElsesPort_Returns401()
    {
        _store.Add(DesktopSessionStoreTests.Session(userId: 1, slot: 1, accessToken: "TOKEN-UZYTKOWNIKA-1"));
        _store.Add(DesktopSessionStoreTests.Session(userId: 2, slot: 2, accessToken: "TOKEN-UZYTKOWNIKA-2"));

        Assert.IsType<UnauthorizedResult>(Authorize("/desktop/3102/", "TOKEN-UZYTKOWNIKA-1"));
    }

    [Theory]
    [InlineData("/desktop/3199/")]   // brak pulpitu na tym porcie
    [InlineData("/inne/3101/")]
    [InlineData("/desktop/abc/")]
    [InlineData("")]
    public void Authorize_UnknownOrMalformedPath_Returns401(string forwardedUri)
    {
        _store.Add(DesktopSessionStoreTests.Session(UserId, slot: 1, accessToken: "TAJNY1"));

        Assert.IsType<UnauthorizedResult>(Authorize(forwardedUri, "TAJNY1"));
    }
}
