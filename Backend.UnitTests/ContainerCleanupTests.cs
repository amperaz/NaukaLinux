using Backend.Service;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Backend.UnitTests;

/// <summary>
/// Automatyczne usuwanie pulpitów (ContainerHeartBeatCleanUpService):
/// po 2 min bez heartbeatu oraz po upływie limitu czasu sesji (60 min).
/// </summary>
public class ContainerCleanupTests
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(2);

    private readonly DesktopSessionStore _store = new();
    private readonly Mock<IDockerCli> _docker = new();
    private readonly ContainerHeartBeatCleanUpService _service;

    public ContainerCleanupTests()
    {
        _docker
            .Setup(docker => docker.RemoveContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((0, "", ""));

        _service = new ContainerHeartBeatCleanUpService(
            _store,
            _docker.Object,
            new ConfigurationBuilder().Build(),
            NullLogger<ContainerHeartBeatCleanUpService>.Instance);
    }

    private void AddSession(int userId, int slot, string containerId, TimeSpan sinceLastHeartbeat, TimeSpan? timeLeft = null)
    {
        var session = DesktopSessionStoreTests.Session(userId, slot, containerId,
            expiresAt: DateTime.UtcNow + (timeLeft ?? TimeSpan.FromMinutes(30)));
        session.LastHeartbeat = DateTime.UtcNow - sinceLastHeartbeat;
        _store.Add(session);
    }

    [Fact]
    public async Task SessionWithoutHeartbeat_IsRemovedTogetherWithContainer()
    {
        AddSession(1, 1, "porzucony", sinceLastHeartbeat: TimeSpan.FromMinutes(5));

        var removed = await _service.RemoveStaleSessionsAsync(IdleTimeout);

        Assert.Equal(1, removed);
        Assert.Equal(0, _store.Count);
        _docker.Verify(docker => docker.RemoveContainerAsync("porzucony", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ActiveSessionWithinTimeLimit_IsKept()
    {
        AddSession(1, 1, "aktywny", sinceLastHeartbeat: TimeSpan.FromSeconds(20));

        var removed = await _service.RemoveStaleSessionsAsync(IdleTimeout);

        Assert.Equal(0, removed);
        Assert.True(_store.TryGetByUser(1, out _));
        _docker.Verify(docker => docker.RemoveContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SessionPastTimeLimit_IsRemoved_EvenIfUserIsActive()
    {
        // Kursant cały czas pracuje (świeży heartbeat), ale minęło 60 minut sesji.
        AddSession(1, 1, "po-czasie", sinceLastHeartbeat: TimeSpan.FromSeconds(5), timeLeft: TimeSpan.FromSeconds(-1));

        var removed = await _service.RemoveStaleSessionsAsync(IdleTimeout);

        Assert.Equal(1, removed);
        Assert.False(_store.TryGetByUser(1, out _));
        _docker.Verify(docker => docker.RemoveContainerAsync("po-czasie", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnlyStaleSessionsAreRemoved_AndTheirSlotsAreFreed()
    {
        AddSession(1, 1, "bez-heartbeatu", sinceLastHeartbeat: TimeSpan.FromMinutes(3));
        AddSession(2, 2, "aktywny", sinceLastHeartbeat: TimeSpan.FromSeconds(10));
        AddSession(3, 3, "po-czasie", sinceLastHeartbeat: TimeSpan.FromSeconds(10), timeLeft: TimeSpan.FromMinutes(-5));

        var removed = await _service.RemoveStaleSessionsAsync(IdleTimeout);

        Assert.Equal(2, removed);
        Assert.False(_store.IsSlotTaken(1));
        Assert.True(_store.IsSlotTaken(2));
        Assert.False(_store.IsSlotTaken(3));
    }

    [Fact]
    public async Task NoSessions_NothingHappens()
    {
        Assert.Equal(0, await _service.RemoveStaleSessionsAsync(IdleTimeout));
        _docker.VerifyNoOtherCalls();
    }
}
