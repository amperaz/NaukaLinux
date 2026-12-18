using Backend.Service;

namespace Backend.UnitTests;

/// <summary>Pamięć aktywnych pulpitów - jeden kontener na użytkownika, zajętość slotów.</summary>
public class DesktopSessionStoreTests
{
    internal static DesktopSession Session(
        int userId,
        int slot,
        string? containerId = null,
        DateTime? expiresAt = null,
        string? accessToken = null) => new()
    {
        ContainerId = containerId ?? $"kontener-{userId}-{slot}",
        ContainerName = $"lab-uczen-{slot}",
        UserId = userId,
        Slot = slot,
        Port = 3100 + slot,
        ConnectionUrl = $"/desktop/{3100 + slot}/",
        AccessToken = accessToken ?? $"token-dostepu-{userId}",
        ExpiresAt = expiresAt ?? DateTime.UtcNow.AddMinutes(60)
    };

    [Fact]
    public void Session_BeforeExpiresAt_IsNotExpired()
    {
        Assert.False(Session(1, 1, expiresAt: DateTime.UtcNow.AddMinutes(1)).IsExpired);
    }

    [Fact]
    public void Session_AfterExpiresAt_IsExpired()
    {
        Assert.True(Session(1, 1, expiresAt: DateTime.UtcNow.AddSeconds(-1)).IsExpired);
    }

    [Fact]
    public void FindByPort_ReturnsSessionUsingThatPort()
    {
        var store = new DesktopSessionStore();
        store.Add(Session(userId: 1, slot: 1));
        store.Add(Session(userId: 2, slot: 2));

        Assert.Equal(2, store.FindByPort(3102)?.UserId);
        Assert.Null(store.FindByPort(3105));
    }

    [Fact]
    public void Add_ThenTryGetByUser_ReturnsSession()
    {
        var store = new DesktopSessionStore();
        var session = Session(userId: 7, slot: 1);

        store.Add(session);

        Assert.True(store.TryGetByUser(7, out var found));
        Assert.Same(session, found);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void TryGetByUser_UnknownUser_ReturnsFalse()
    {
        var store = new DesktopSessionStore();

        Assert.False(store.TryGetByUser(42, out _));
    }

    [Fact]
    public void OneUser_CanHaveAtMostOneSession()
    {
        var store = new DesktopSessionStore();

        store.Add(Session(userId: 7, slot: 1, containerId: "stary"));
        store.Add(Session(userId: 7, slot: 2, containerId: "nowy"));

        Assert.Equal(1, store.Count);
        Assert.True(store.TryGetByUser(7, out var session));
        Assert.Equal("nowy", session.ContainerId);
    }

    [Fact]
    public void IsSlotTaken_ReflectsActiveSessions()
    {
        var store = new DesktopSessionStore();
        store.Add(Session(userId: 1, slot: 1));
        store.Add(Session(userId: 2, slot: 3));

        Assert.True(store.IsSlotTaken(1));
        Assert.False(store.IsSlotTaken(2));
        Assert.True(store.IsSlotTaken(3));
    }

    [Fact]
    public void TryRemoveByUser_FreesTheSlot()
    {
        var store = new DesktopSessionStore();
        store.Add(Session(userId: 1, slot: 1));

        Assert.True(store.TryRemoveByUser(1, out var removed));
        Assert.Equal(1, removed.Slot);
        Assert.False(store.IsSlotTaken(1));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void TryRemove_DoesNotRemoveNewerSessionOfSameUser()
    {
        // Sprzątacz trzyma referencję do starej sesji, a użytkownik w międzyczasie uruchomił nowy pulpit.
        var store = new DesktopSessionStore();
        var oldSession = Session(userId: 5, slot: 1, containerId: "stary");
        var newSession = Session(userId: 5, slot: 2, containerId: "nowy");
        store.Add(oldSession);
        store.Add(newSession);

        Assert.False(store.TryRemove(oldSession));
        Assert.True(store.TryGetByUser(5, out var current));
        Assert.Same(newSession, current);
    }

    [Fact]
    public void TryRemove_RemovesSameSession()
    {
        var store = new DesktopSessionStore();
        var session = Session(userId: 5, slot: 1);
        store.Add(session);

        Assert.True(store.TryRemove(session));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task ConcurrentAdds_ForDifferentUsers_AreAllStored()
    {
        var store = new DesktopSessionStore();

        await Task.WhenAll(Enumerable.Range(1, 100)
            .Select(userId => Task.Run(() => store.Add(Session(userId, slot: userId)))));

        Assert.Equal(100, store.Count);
    }
}
