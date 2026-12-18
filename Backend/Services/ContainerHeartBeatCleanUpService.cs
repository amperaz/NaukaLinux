namespace Backend.Service;

public class ContainerHeartBeatCleanUpService : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    private readonly DesktopSessionStore _sessions;
    private readonly IDockerCli _docker;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ContainerHeartBeatCleanUpService> _logger;

    public ContainerHeartBeatCleanUpService(
        DesktopSessionStore sessions,
        IDockerCli docker,
        IConfiguration configuration,
        ILogger<ContainerHeartBeatCleanUpService> logger)
    {
        _sessions = sessions;
        _docker = docker;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RemoveOrphanedContainersAsync(stoppingToken);

        var timeout = TimeSpan.FromMinutes(_configuration.GetValue("Desktop:IdleTimeoutMinutes", 2));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
                await RemoveStaleSessionsAsync(timeout, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // Wyjątek w BackgroundService zatrzymałby całą aplikację - logujemy i próbujemy dalej.
                _logger.LogError(exception, "Błąd podczas sprzątania pulpitów.");
            }
        }
    }

    /// <summary>
    /// Jeden cykl sprzątania: usuwa pulpity bez heartbeatu dłużej niż <paramref name="idleTimeout"/>
    /// oraz te, którym minął limit czasu sesji. Zwraca liczbę usuniętych pulpitów.
    /// Publiczna, żeby testy nie musiały czekać na pętlę w <see cref="ExecuteAsync"/>.
    /// </summary>
    public async Task<int> RemoveStaleSessionsAsync(TimeSpan idleTimeout, CancellationToken cancellationToken = default)
    {
        var threshold = DateTime.UtcNow - idleTimeout;
        var removed = 0;

        foreach (var session in _sessions.All.Where(session => session.LastHeartbeat < threshold || session.IsExpired))
        {
            if (!_sessions.TryRemove(session)) continue;

            await _docker.RemoveContainerAsync(session.ContainerId, cancellationToken);
            removed++;
            _logger.LogInformation(
                "Usunięto pulpit {ContainerName} użytkownika {UserId} ({Reason})",
                session.ContainerName, session.UserId,
                session.IsExpired ? "minął limit czasu sesji" : "brak heartbeatu");
        }

        return removed;
    }

    private async Task RemoveOrphanedContainersAsync(CancellationToken cancellationToken)
    {
        try
        {
            var (exitCode, output, error) = await _docker.RunAsync(
                ["ps", "-aq", "--filter", "label=naukalinux.desktop=true"], cancellationToken);

            // Kontenery uruchomione starszą wersją backendu nie mają etykiety
            var (legacyExitCode, legacyOutput, _) = await _docker.RunAsync(
                ["ps", "-aq", "--filter", "name=^lab-uczen-"], cancellationToken);

            if (exitCode != 0)
            {
                _logger.LogWarning("Nie udało się pobrać listy kontenerów: {DockerError}", error);
                return;
            }

            var ids = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Concat(legacyExitCode == 0
                    ? legacyOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : Array.Empty<string>())
                .Distinct()
                .ToList();

            if (ids.Count == 0) return;

            await _docker.RunAsync(["rm", "-f", .. ids], cancellationToken);
            _logger.LogInformation("Usunięto {Count} osieroconych pulpitów z poprzedniego uruchomienia.", ids.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Nie udało się posprzątać starych pulpitów (czy docker jest dostępny?).");
        }
    }
}