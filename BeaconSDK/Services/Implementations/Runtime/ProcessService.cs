using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Tavstal.BeaconSDK.Helpers.Platform;
using Tavstal.BeaconSDK.Instances;
using Tavstal.BeaconSDK.Models;
using Tavstal.BeaconSDK.Models.Java;
using Tavstal.BeaconSDK.Models.Logging;
using Tavstal.BeaconSDK.Services.Abstractions.Logging;
using Tavstal.BeaconSDK.Services.Abstractions.Runtime;
// ReSharper disable ClassNeverInstantiated.Global

namespace Tavstal.BeaconSDK.Services.Implementations.Runtime;

/// <inheritdoc/>
public class ProcessService : IProcessService
{
    private readonly IBeaconLogger _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly ConcurrentDictionary<string, Process> _runningProcesses = [];

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProcessService" /> class.
    /// </summary>
    /// <param name="logger">Logger used to record process output and lifecycle messages.</param>
    /// <param name="serviceProvider">
    ///     Service provider used to resolve the Java virtual machine logger for dedicated log files.
    /// </param>
    public ProcessService(IBeaconLogger<SandboxService> logger, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc/>
    public async Task<BeaconProcess?> RunAsync(MinecraftInstance instance, string command, List<string> args,
        string gameArguments, string? customLogPath,
        List<string>? sensitiveDataToReplace, bool useWrapper, CancellationToken cts = default)
    {
        Debug.WriteLine($"Command: {command}");
        Debug.WriteLine($"JVM Args: {string.Join(" ", args)}");
        Debug.WriteLine($"Game Args: {gameArguments}");

        var psi = new ProcessStartInfo
        {
            FileName = command,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var key in args)
            psi.ArgumentList.Add(key);

        // Add environment variables if provided
        foreach (var kvp in instance.Config.Game.EnvironmentVariables)
            psi.EnvironmentVariables[kvp.Key] = kvp.Value;

        var process = Process.Start(psi);
        if (process == null)
            return null;

        process.EnableRaisingEvents = true;
        process.Exited += (sender, _) =>
        {
            HandleExit(instance, process.ExitCode);
            if (sender is Process p)
                p.Dispose();
        };

        var replaceSd = sensitiveDataToReplace != null;
        if (!string.IsNullOrEmpty(customLogPath))
        {
            var jvmLogger = _serviceProvider.GetRequiredService<IBeaconLogger<JavaVirtualMachine>>();
            jvmLogger.CustomLogFilePath = customLogPath;
            jvmLogger.LogLevel = _logger.LogLevel;
            process.OutputDataReceived += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.Data))
                    return;
                var line = e.Data;
                if (replaceSd)
                    foreach (var s in sensitiveDataToReplace!)
                        line = line.Replace(s, "*****");

                jvmLogger.LogInformation(line);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.Data))
                    return;
                var line = e.Data;
                if (replaceSd)
                    foreach (var s in sensitiveDataToReplace!)
                        line = line.Replace(s, "*****");
                jvmLogger.LogError(line);
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        else
        {
            process.OutputDataReceived += (_, e) =>
            {
                string? x = e.Data;
                if (string.IsNullOrEmpty(x))
                    return;
                if (replaceSd)
                    foreach (var s in sensitiveDataToReplace!)
                        x = x.Replace(s, "*****");
                _logger.LogDebug(x);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                string? x = e.Data;
                if (string.IsNullOrEmpty(x))
                    return;
                if (replaceSd)
                    foreach (var s in sensitiveDataToReplace!)
                        x = x.Replace(s, "*****");
                _logger.LogError(x);
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        if (useWrapper)
        {
            var writer = process.StandardInput;
            var gameArgs = gameArguments.Split(' ');
            await writer.WriteLineAsync(gameArgs[0]); // Write the main class
            await writer.WriteLineAsync(
                Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(gameArgs.Skip(1)
                        .Aggregate((a, b) => a + " " + b)))); // Write the rest of the arguments as a single line
            await writer.FlushAsync(cts);
            writer.Close();
        }

        _runningProcesses.TryAdd(instance.Id, process);
        return new BeaconProcess(process);
    }

    /// <inheritdoc/>
    public async Task StopAsync(string instanceId, CancellationToken cancellationToken = default)
    {
        if (!_runningProcesses.TryGetValue(instanceId, out var p))
        {
            _logger.LogWarning($"Attempted to stop instance {instanceId} which is not currently running.");
            return;
        }

        if (p.HasExited)
        {
            _logger.LogInformation($"Instance {instanceId} process has already exited.");
            _runningProcesses.TryRemove(instanceId, out _);
            return;
        }

        if (!p.CloseMainWindow())
            p.Kill(true);
        await p.WaitForExitAsync(cancellationToken);
        _logger.LogDebug($"Instance {instanceId} stopped.");
        _runningProcesses.TryRemove(instanceId, out _);
        p.Close();
    }

    /// <inheritdoc/>
    public bool IsRunning(string instanceId)
    {
        if (!_runningProcesses.TryGetValue(instanceId, out var process))
            return false;
        return !process.HasExited;
    }

    private void HandleExit(MinecraftInstance instance, int exitCode)
    {
        _runningProcesses.TryRemove(instance.Id, out _);
        switch (exitCode)
        {
            case 0:
                _logger.LogInformation($"[JVM] {exitCode} - Clean exit");
                break;
            case 1:
                _logger.LogError(
                    $"[JVM] {exitCode} - JVM error (bad arguments, missing class, crash)");
                break;
            case -1:
                _logger.LogWarning($"[JVM] {exitCode} - Forced exit / OutOfMemoryError");
                break;
            case 130:
                _logger.LogWarning(
                    $"[JVM] {exitCode} - Terminated by user (SIGINT/Ctrl+C)");
                break;
            case 137:
                _logger.LogError(
                    $"[JVM] {exitCode} - Killed by OS (OOM killer or SIGKILL)");
                break;
            case 139:
                _logger.LogError($"[JVM] {exitCode} - Segmentation fault (native crash)");
                break;
            default:
                if (exitCode > 0)
                    _logger.LogError($"[JVM] {exitCode} - Abnormal exit");
                else
                    _logger.LogWarning($"[JVM] {exitCode} - Unknown exit");
                break;
        }

        if (!string.IsNullOrEmpty(instance.Config.Game.PostExitCommand))
            ProcessHelper.StartCommand(instance.Config.Game.PostExitCommand);
    }
}
