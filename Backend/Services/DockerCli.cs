using System.Diagnostics;

namespace Backend.Service;

/// <summary>
/// Polecenia docker przez interfejs - kontroler i sprzątacz dostają go przez DI,
/// a w testach zastępuje go atrapa (Moq), więc logikę da się sprawdzić bez silnika Docker.
/// </summary>
public interface IDockerCli
{
    Task<(int ExitCode, string Output, string Error)> RunAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken = default);

    Task<(int ExitCode, string Output, string Error)> RemoveContainerAsync(
        string containerId,
        CancellationToken cancellationToken = default);
}

/// <summary>Implementacja produkcyjna - woła statyczne <see cref="DockerCli"/>.</summary>
public sealed class DockerCliService : IDockerCli
{
    public Task<(int ExitCode, string Output, string Error)> RunAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken = default) =>
        DockerCli.RunAsync(arguments, cancellationToken);

    public Task<(int ExitCode, string Output, string Error)> RemoveContainerAsync(
        string containerId,
        CancellationToken cancellationToken = default) =>
        DockerCli.RemoveContainerAsync(containerId, cancellationToken);
}

public static class DockerCli
{
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken = default)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = "docker",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            processInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(processInfo)
            ?? throw new InvalidOperationException("Nie udało się uruchomić procesu docker.");

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return (process.ExitCode, (await outputTask).Trim(), (await errorTask).Trim());
    }

    public static Task<(int ExitCode, string Output, string Error)> RemoveContainerAsync(
        string containerId,
        CancellationToken cancellationToken = default) =>
        RunAsync(["rm", "-f", containerId], cancellationToken);
}