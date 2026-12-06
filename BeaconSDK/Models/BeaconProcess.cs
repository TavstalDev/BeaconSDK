using System.Diagnostics;
using Microsoft.Mxc.Sdk.V1;

namespace Tavstal.BeaconSDK.Models;

/// <summary>
///     Represents a running game or helper process and provides a unified way to observe its exit state
///     and request termination, regardless of the underlying process implementation.
/// </summary>
public class BeaconProcess
{
    private readonly Process? _process;
    private readonly MxcProcess? _mxcProcess;
    private readonly Func<bool> _exited;
    private readonly Func<int?> _exitCode;
    private readonly Action _close;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BeaconProcess"/> class that wraps a
    ///     <see cref="System.Diagnostics.Process"/>.
    /// </summary>
    /// <param name="process">The process to monitor and control.</param>
    public BeaconProcess(Process process)
    {
        _process = process;
        _exited = () => process.HasExited;
        _exitCode = () => process.ExitCode;
        _close = () =>
        {
            if (process.HasExited)
                return;

            if (process.CloseMainWindow())
                return;

            process.Kill();
        };
        process.Exited += ProcessOnExited;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="BeaconProcess"/> class that wraps an
    ///     <see cref="MxcProcess"/>.
    /// </summary>
    /// <param name="process">The MXC process to monitor and control.</param>
    public BeaconProcess(MxcProcess process)
    {
        _mxcProcess = process;
        _exited = () => process.TryGetExitCode(out _);
        _exitCode = () => process.TryGetExitCode(out var code) ? code : null;
        _close = process.Kill;
        Task.Run(async () =>
        {
            await Task.Yield();
            await process.WaitAsync();
            OnExited?.Invoke(process.TryGetExitCode(out var exitCode) ? exitCode : 0);
        });
    }

    /// <summary>
    ///     Gets a value indicating whether the underlying process has exited.
    /// </summary>
    public bool HasExited => _exited.Invoke();

    /// <summary>
    ///     Represents the method that handles the <see cref="OnExited"/> event.
    /// </summary>
    /// <param name="code">The process exit code.</param>
    public delegate void ExitedHandler(int code);

    /// <summary>
    ///     Occurs when the underlying process exits.
    /// </summary>
    public event ExitedHandler? OnExited;

    /// <summary>
    ///     Closes or terminates the underlying process.
    /// </summary>
    public void Close()
    {
        _close.Invoke();
    }

    private void ProcessOnExited(object? sender, EventArgs e)
    {
        OnExited?.Invoke(0);
        _process?.Exited -= ProcessOnExited;
    }
}
