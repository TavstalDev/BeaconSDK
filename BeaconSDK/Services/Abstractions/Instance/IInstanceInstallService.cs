using System.Diagnostics;
using Tavstal.BeaconSDK.Instances;
using Tavstal.BeaconSDK.Models;

namespace Tavstal.BeaconSDK.Services.Abstractions.Instance;

/// <summary>
///     Provides installation lifecycle operations for Minecraft instances.
/// </summary>
public interface IInstanceInstallService
{
    /// <summary>
    ///     Installs all required runtime files and dependencies for the specified instance.
    /// </summary>
    /// <param name="instance">The Minecraft instance to install.</param>
    /// <param name="progress">Optional progress reporter for installation status updates.</param>
    /// <param name="stopwatch">Optional stopwatch for installation monitoring.</param>
    /// <param name="cancellationToken">Cancellation token observed during installation.</param>
    /// <returns>
    ///     A task that resolves to <see langword="true" /> if installation completed successfully; otherwise,
    ///     <see langword="false" />.
    /// </returns>
    Task<bool> InstallAsync(
        MinecraftInstance instance,
        IProgressReporter? progress = null,
        Stopwatch? stopwatch = null,
        CancellationToken cancellationToken = default);
}
