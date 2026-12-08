using Tavstal.BeaconSDK.Instances;
using Tavstal.BeaconSDK.Models;

namespace Tavstal.BeaconSDK.Services.Abstractions.Runtime;

/// <summary>
///     Provides sandboxed process launch and lifecycle operations for Minecraft instances.
/// </summary>
public interface ISandboxService
{
    /// <summary>
    ///     Launches a Minecraft instance inside the platform sandbox.
    /// </summary>
    /// <param name="instance">The instance being launched.</param>
    /// <param name="command">The executable to start (for example, the Java runtime).</param>
    /// <param name="args">The JVM and launcher arguments passed to the executable.</param>
    /// <param name="gameArguments">
    ///     The game arguments written to standard input when a launch wrapper is used.
    /// </param>
    /// <param name="customLogPath">
    ///     An optional path to a dedicated log file that receives the captured process output.
    /// </param>
    /// <param name="sensitiveDataToReplace">
    ///     Optional values (such as access tokens) that are redacted from the captured output before logging.
    /// </param>
    /// <param name="useWrapper">
    ///     <see langword="true" /> to stream the game arguments to the process through a launch wrapper; otherwise,
    ///     <see langword="false" />.
    /// </param>
    /// <param name="cts">Cancellation token observed while starting the sandboxed process.</param>
    /// <returns>
    ///     A task that resolves to the created <see cref="BeaconProcess" /> when the process starts; otherwise,
    ///     <see langword="null" />.
    /// </returns>
    Task<BeaconProcess?> RunAsync(MinecraftInstance instance,
        string command, List<string> args, string gameArguments,
        string? customLogPath,
        List<string>? sensitiveDataToReplace,
        bool useWrapper,
        CancellationToken cts = default);

    /// <summary>
    ///     Stops a running sandboxed instance process by its instance identifier.
    /// </summary>
    /// <param name="instanceId">The unique identifier of the instance to stop.</param>
    /// <param name="cancellationToken">Cancellation token observed during shutdown.</param>
    /// <returns>A task that completes when the stop operation has finished.</returns>
    Task StopAsync(string instanceId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Determines whether the specified sandboxed instance is currently running.
    /// </summary>
    /// <param name="instanceId">The unique identifier of the instance.</param>
    /// <returns><see langword="true" /> if the instance is currently tracked as running; otherwise, <see langword="false" />.</returns>
    bool IsRunning(string instanceId);
}
