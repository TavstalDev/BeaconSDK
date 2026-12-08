using System.Diagnostics;
using Microsoft.Mxc.Sdk.V1;
using Tavstal.BeaconSDK.Enums;
using Tavstal.BeaconSDK.Helpers.Domain;
using Tavstal.BeaconSDK.Helpers.IO;
using Tavstal.BeaconSDK.Helpers.Platform;
using Tavstal.BeaconSDK.Instances;
using Tavstal.BeaconSDK.Models;
using Tavstal.BeaconSDK.Models.Logging;
using Tavstal.BeaconSDK.Services.Abstractions.Instance;
using Tavstal.BeaconSDK.Services.Abstractions.Logging;
using Tavstal.BeaconSDK.Services.Abstractions.Runtime;

// ReSharper disable ClassNeverInstantiated.Global

namespace Tavstal.BeaconSDK.Services.Implementations.Instance;

/// <inheritdoc />
public class InstanceLaunchService : IInstanceLaunchService
{
    private readonly IBeaconLogger _logger;
    private readonly IProcessService _processService;
    private readonly ISandboxService _sandboxService;

    /// <summary>
    ///     Initializes a new instance of the <see cref="InstanceLaunchService" /> class.
    /// </summary>
    /// <param name="logger">Logger used to record launch progress and diagnostics.</param>
    /// <param name="processService">Service used to launch instances as regular operating-system processes.</param>
    /// <param name="sandboxService">Service used to launch instances inside the platform sandbox.</param>
    public InstanceLaunchService(IBeaconLogger<InstanceLaunchService> logger, IProcessService processService,
        ISandboxService sandboxService)
    {
        _logger = logger;
        _processService = processService;
        _sandboxService = sandboxService;
    }

    /// <inheritdoc />
    public async Task<BeaconProcess?> LaunchAsync(MinecraftInstance instance,
        IProgressReporter? progress = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = instance.ArgumentBuilder!.Build();
        var gameArguments = arguments.gameArgs;
        var jvmArguments = arguments.jvmArgs;
        var stopper = new Stopwatch();

        // Execute pre-launch command if specified
        if (!string.IsNullOrEmpty(instance.Config.Game.PreLaunchCommand))
        {
            try
            {
                var preLaunchProc = ProcessHelper.StartCommand(instance.Config.Game.PreLaunchCommand);
                _logger.LogDebug("Executing pre-launch command...");
                stopper.Start();
                await preLaunchProc.WaitForExitAsync(cancellationToken);
                stopper.Stop();
                _logger.LogInformation($"Pre-launch command executed in {stopper.ElapsedMilliseconds}ms.");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                stopper.Stop();
                // ignored
            }
        }

        // Below 1.7 there is no dedicated logs directory
        // so this fixes this issue
        string? customLogPath = null;
        if (!GameHelper.IsNewer(instance.Config.Game.MinecraftVersion, "1.7"))
        {
            var logsDir = Path.Combine(instance.VersionData.GameDir, "logs");
            Directory.CreateDirectory(logsDir);
            customLogPath = Path.Combine(logsDir, "latest.log");
        }

        List<string>? sensitiveDataToReplace = instance.Config.Client is { IsOffline: false, AccessToken: not null }
            ? [instance.Config.Client.AccessToken]
            : null;

        var finalJavaPath = string.IsNullOrEmpty(instance.Config.Game.JavaPath)
            ? "java"
            : instance.Config.Game.JavaPath;
        string args;
        var useWrapper = false;
        switch (instance.Config.Game.Kind)
        {
            case EMinecraftKind.NEOFORGE:
            case EMinecraftKind.FORGE:
            {
                args = jvmArguments + " " + gameArguments;
                break;
            }
            case EMinecraftKind.VANILLA:
            case EMinecraftKind.FABRIC:
            case EMinecraftKind.QUILT:
            default:
            {
                args = jvmArguments;
                useWrapper = true;
                break;
            }
        }

        string finalCommand;
        List<string> finalArgs = [];
        if (instance.Config.Game.WrapperCommands is { Count: > 0 })
        {
            finalCommand = instance.Config.Game.WrapperCommands[0];
            var commandInjected = false;
            foreach (var cmd in instance.Config.Game.WrapperCommands.Skip(1))
            {
                if (cmd.Contains("%command%"))
                {
                    finalCommand += " " + cmd.Replace("%command%", finalJavaPath);
                    commandInjected = true;
                    continue;
                }
                finalCommand += " " + cmd;
            }

            if (!commandInjected)
                finalCommand += " " + finalJavaPath;

            var split = ProcessHelper.SplitArguments(finalCommand);
            finalCommand = split[0];
            finalArgs.AddRange(split.Skip(1));
        }
        else
            finalCommand = finalJavaPath;
        finalArgs.AddRange(ProcessHelper.SplitArguments(args));

        // Handle existing logs file
        var shouldHandleLogs = !string.IsNullOrEmpty(customLogPath);
        if (shouldHandleLogs)
        {
            var logsDir = Path.GetDirectoryName(customLogPath)!;
            if (File.Exists(customLogPath))
            {
                var lastWritten = File.GetLastWriteTime(customLogPath);
                var newPath = Path.Combine(logsDir, $"{lastWritten:yyyy-MM-dd_HH-mm-ss}.log");
                var archivePath = newPath + ".gz";
                File.Move(customLogPath, newPath, true);
                FileSystemHelper.CompressFile(newPath, archivePath);
            }
        }

        var isSandboxUnsupported = !MxcPlatform.GetPlatformSupport().IsSupported;
        if (isSandboxUnsupported)
            _logger.LogWarning($"SANDBOX is not supported: {MxcPlatform.GetPlatformSupport().Reason}");

        if (!instance.Config.Game.EnableSandbox || isSandboxUnsupported)
            return await _processService.RunAsync(instance,
                finalCommand, finalArgs, gameArguments, customLogPath,
                sensitiveDataToReplace, useWrapper, cancellationToken);

        return await _sandboxService.RunAsync(instance,
            finalCommand, finalArgs, gameArguments, customLogPath,
            sensitiveDataToReplace, useWrapper, cancellationToken);
    }

    /// <inheritdoc />
    public async Task StopAsync(string instanceId, CancellationToken cancellationToken = default)
    {
        await Task.WhenAll(
            _processService.StopAsync(instanceId, cancellationToken),
            _sandboxService.StopAsync(instanceId, cancellationToken)
             );
    }

    /// <inheritdoc />
    public bool IsRunning(string instanceId)
    {
        return _processService.IsRunning(instanceId) || _sandboxService.IsRunning(instanceId);
    }
}
