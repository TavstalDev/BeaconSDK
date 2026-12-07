using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Mxc.Sdk.V1;
using Tavstal.BeaconSDK.Enums;
using Tavstal.BeaconSDK.Helpers.Domain;
using Tavstal.BeaconSDK.Helpers.IO;
using Tavstal.BeaconSDK.Helpers.Platform;
using Tavstal.BeaconSDK.Instances;
using Tavstal.BeaconSDK.Models;
using Tavstal.BeaconSDK.Models.Java;
using Tavstal.BeaconSDK.Models.Logging;
using Tavstal.BeaconSDK.Services.Abstractions;
// ReSharper disable ClassNeverInstantiated.Global

namespace Tavstal.BeaconSDK.Services.Implementations;

/// <inheritdoc />
public class InstanceLaunchService : IInstanceLaunchService
{
    private readonly IBeaconLogger _logger;
    private readonly ConcurrentDictionary<string, object> _runningProcesses = [];
    private readonly IServiceProvider _serviceProvider;
    private readonly IJavaService _javaService;

    /// <summary>
    ///     Initializes a new instance of the <see cref="InstanceLaunchService" /> class.
    /// </summary>
    /// <param name="logger">The logger used to record launch lifecycle events, process output, and error diagnostics.</param>
    /// <param name="serviceProvider">The service provider used to resolve dependencies for process management and logging.</param>
    /// <param name="javaService">The Java service used to locate installed JVMs so the sandbox can grant access to them.</param>
    public InstanceLaunchService(IBeaconLogger<InstanceLaunchService> logger, IServiceProvider serviceProvider,
        IJavaService javaService)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _javaService = javaService;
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
                var preLaunchProc = StartCommand(instance.Config.Game.PreLaunchCommand);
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

            if (OsHelper.GetOperatingSystem() == EOperatingSystem.WINDOWS)
                finalCommand = finalCommand.Replace(@"\", @"\\");
            var split = ProcessHelper.SplitArguments(finalCommand);
            finalCommand = split[0];
            finalArgs.AddRange(split.Skip(1));
        }
        else
            finalCommand = finalJavaPath;
        if (OsHelper.GetOperatingSystem() == EOperatingSystem.WINDOWS)
            args = args.Replace(@"\", @"\\");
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

        var useSandbox = false;
        if (instance.Config.Game.EnableSandbox)
        {
            useSandbox = MxcPlatform.GetPlatformSupport().IsSupported;
            if (!useSandbox)
            {
                _logger.LogWarning($"SANDBOX is not supported: {MxcPlatform.GetPlatformSupport().Reason}");
            }
        }

        return useSandbox ?
            await RunSandboxAsync(instance, finalCommand, finalArgs, gameArguments, customLogPath, sensitiveDataToReplace,
                useWrapper, cancellationToken)
            :
            await RunProcessAsync(instance, finalCommand, finalArgs, gameArguments, customLogPath, sensitiveDataToReplace,
                useWrapper, cancellationToken);
    }

    /// <inheritdoc />
    public async Task StopAsync(string instanceId, CancellationToken cancellationToken = default)
    {
        if (!_runningProcesses.TryGetValue(instanceId, out var process))
        {
            _logger.LogWarning($"Attempted to stop instance {instanceId} which is not currently running.");
            return;
        }

        switch (process)
        {
            // ReSharper disable once MergeIntoPattern
            case Process p when p.HasExited:
            {
                _logger.LogInformation($"Instance {instanceId} process has already exited.");
                _runningProcesses.TryRemove(instanceId, out _);
                return;
            }
            case Process p:
            {
                if (!p.CloseMainWindow())
                    p.Kill(true);
                await p.WaitForExitAsync(cancellationToken);
                _logger.LogDebug($"Instance {instanceId} stopped.");
                _runningProcesses.TryRemove(instanceId, out _);
                p.Close();
                return;
            }
            case MxcProcess mp when mp.TryGetExitCode(out var exitCode):
            {
                _logger.LogInformation($"Instance {instanceId} process has already exited with {exitCode} code.");
                _runningProcesses.TryRemove(instanceId, out _);
                return;
            }
            case MxcProcess mp:
            {
                mp.Kill();
                await mp.WaitForExitWithOutputAsync(cancellationToken);
                _logger.LogDebug($"Instance {instanceId} stopped.");
                _runningProcesses.TryRemove(instanceId, out _);
                mp.Dispose();
                break;
            }
        }
    }

    /// <inheritdoc />
    public bool IsRunning(string instanceId)
    {
        if (!_runningProcesses.TryGetValue(instanceId, out var process))
            return false;

        return process switch
        {
            Process p => !p.HasExited,
            MxcProcess mp => mp.TryGetExitCode(out _),
            _ => false
        };
    }

    private async Task<BeaconProcess?> RunProcessAsync(MinecraftInstance instance,
        string command, List<string> args, string gameArguments,
        string? customLogPath,
        List<string>? sensitiveDataToReplace,
        bool useWrapper,
        CancellationToken cts = default)
    {
        _logger.LogDebug($"Command: {command}");
        _logger.LogDebug($"JVM Args: {string.Join(" ", args)}");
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

        #if DEBUG
        process.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data))
                return;
            _logger.LogInformation(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Data))
                return;
            _logger.LogError(e.Data);
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        #endif

        if (!string.IsNullOrEmpty(customLogPath))
        {
            var jvmLogger = _serviceProvider.GetRequiredService<IBeaconLogger<JavaVirtualMachine>>();
            jvmLogger.CustomLogFilePath = customLogPath;
            jvmLogger.LogLevel = _logger.LogLevel;
            var replaceSd = sensitiveDataToReplace != null;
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

    private async Task<BeaconProcess?> RunSandboxAsync(MinecraftInstance instance,
        string command, List<string> args, string gameArguments,
        string? customLogPath,
        List<string>? sensitiveDataToReplace,
        bool useWrapper,
        CancellationToken cts = default)
    {
        try
        {
            var finalCommand = command + " " + string.Join(" ", args);
            _logger.LogDebug($"Command: {finalCommand}");

            // Make outside java installations readable
            var javaVersions = await _javaService.LocateJavaInstallationsAsync(cancellationToken: cts);
            List<string> javaDirs = javaVersions
                .Select(x => Path.GetDirectoryName(x.Path) ?? x.Path)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var os = OsHelper.GetOperatingSystem();
            Containment containment = os switch
            {
                EOperatingSystem.WINDOWS => new Containment.ProcessContainer
                {
                    CaptureDenials = new CaptureDenialsPolicy()
                },
                EOperatingSystem.LINUX => new Containment.Bubblewrap(),
                EOperatingSystem.MACOS => new Containment.Seatbelt(),
                _ => throw new IndexOutOfRangeException()
            };

            NetworkPolicy? networkPolicy = os switch
            {
                EOperatingSystem.WINDOWS => new NetworkPolicy
                {
                    Egress = new NetworkEgressPolicy { Default = NetworkAction.Allow },
                    Ingress = new NetworkIngressPolicy { Default = NetworkAction.Allow, HostLoopback = NetworkAction.Allow}
                },
                EOperatingSystem.LINUX when OsHelper.OnPath("slirp4netns") => new NetworkPolicy
                {
                    Egress = new NetworkEgressPolicy { Default = NetworkAction.Allow }
                },
                _ => null
            };


            var request = new ContainerRequest(finalCommand)
            {
                Containment = containment,
                Environment = GetEnvironment(instance.Config.Game.EnvironmentVariables),
                Ui = new UiPolicy
                {
                    Disable = false,
                    AllowInputInjection = true,
                    Clipboard = ClipboardPolicy.All
                },
                Network = networkPolicy,
                Filesystem = new FilesystemPolicy
                {
                    ReadonlyPaths = GetReadonlyPaths(),
                    ReadwritePaths = [
                        FileSystemHelper.TempDir,
                        instance.VersionData.GameDir,
                        instance.Config.Path.AssetsDir,
                        instance.Config.Path.CacheDir,
                        instance.Config.Path.LibrariesDir,
                        instance.Config.Path.JavaDir,
                        instance.Config.Path.VersionsDir
                    ],
                },
                InheritDefaultEnvironment = true,
            };
            request.Filesystem.ReadonlyPaths.AddRange(javaDirs);
            request.Filesystem.ReadwritePaths.AddRange(Directory.GetDirectories(instance.VersionData.GameDir, "*", SearchOption.AllDirectories));
            request.Filesystem.ReadwritePaths.AddRange(Directory.GetDirectories(instance.Config.Path.JavaDir, "*", SearchOption.AllDirectories));

            var process = await MxcContainer.SpawnAsync(request, new SpawnOptions
            {
                Telemetry = new TelemetryConfig { Enabled = false }
            }, cancellationToken: cts);

            if (process.TryGetExitCode(out _))
            {
                _logger.LogError("The sandbox failed to run.");
                return null;
            }

            if (useWrapper && process.StandardInput != null)
            {
                var writer = process.StandardInput;
                var gameArgs = gameArguments.Split(" ", StringSplitOptions.RemoveEmptyEntries);
                await writer.WriteAsync(Encoding.UTF8.GetBytes(gameArgs[0] + "\n"), cts); // Write the main class
                await writer.WriteAsync(
                    Encoding.UTF8.GetBytes(Convert.ToBase64String(
                        Encoding.UTF8.GetBytes(gameArgs.Skip(1)
                            .Aggregate((a, b) => a + " " + b))) + "\n"), cts); // Write the rest of the arguments as a single line
                await writer.FlushAsync(cts);
                writer.Close();
            }

            var beaconProc = new BeaconProcess(process);

#pragma warning disable CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed
            Task.Run(async () =>
#pragma warning restore CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed
            {
                try
                {
                    await Task.Yield();

                    if (!string.IsNullOrEmpty(customLogPath))
                    {
                        var jvmLogger = _serviceProvider.GetRequiredService<IBeaconLogger<JavaVirtualMachine>>();
                        jvmLogger.CustomLogFilePath = customLogPath;
                        jvmLogger.LogLevel = _logger.LogLevel;
                        var replaceSd = sensitiveDataToReplace != null;

                        var stdout = PumpAsync(new StreamReader(process.StandardOutput!), x =>
                        {
                            if (replaceSd)
                                foreach (var s in sensitiveDataToReplace!)
                                    x = x.Replace(s, "*****");
                            jvmLogger.LogInformation(x);
                        });
                        var stderr = PumpAsync(new StreamReader(process.StandardError!), x =>
                        {
                            if (replaceSd)
                                foreach (var s in sensitiveDataToReplace!)
                                    x = x.Replace(s, "*****");
                            jvmLogger.LogError(x);
                        });
                        await Task.WhenAll(stdout, stderr);
                    }
                    else
                    {
                        var stdout = PumpAsync(new StreamReader(process.StandardOutput!), x =>
                        {
                            _logger.LogDebug(x);
                        });
                        var stderr = PumpAsync(new StreamReader(process.StandardError!), x =>
                        {
                            _logger.LogError(x);
                        });
                        await Task.WhenAll(stdout, stderr);
                    }

                    await process.WaitAsync(cts);
                    process.TryGetExitCode(out var code);
                    HandleExit(instance, code);
                    beaconProc.RaiseOnExited(code);
                    process.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Background launch task failed.");
                }
            }, cts);

            _runningProcesses.TryAdd(instance.Id, process);
            return beaconProc;
        }
        catch (MxcException ex)
        {
            _logger.LogError(ex, $"MXC error [{ex.Code}].");
            return null;
        }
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
            StartCommand(instance.Config.Game.PostExitCommand);
    }

    private async Task PumpAsync(TextReader reader, Action<string> log)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            log(line);
        }
    }

    private static List<string> GetReadonlyPaths()
    {
        List<string> result = [];
        switch (OsHelper.GetOperatingSystem())
        {
            case EOperatingSystem.WINDOWS:
            {
                var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrWhiteSpace(windowsDir))
                    result.Add(windowsDir);

                var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrWhiteSpace(programData))
                    result.Add(programData);

                // Java/Minecraft may enumerate drive roots (e.g. File.listRoots()).
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.IsReady)
                        result.Add(drive.RootDirectory.FullName);
                }
                break;
            }
            case EOperatingSystem.LINUX:
            {
                var xauth = Environment.GetEnvironmentVariable("XAUTHORITY")
                            ?? Path.Combine(OsHelper.GetHomeDirectory(), ".Xauthority");
                var xdg = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");

                result.Add(Path.Combine(Path.GetTempPath(), ".X11-unix"));
                result.Add(xauth);
                result.Add("/usr/lib/");
                result.Add("/usr/share/");
                result.Add("/sys/dev/char");
                result.Add("/sys/class/hwmon"); // MangoHUD
                result.Add("/sys/devices/system/cpu"); // MangoHUD, and Java reads CPU info here

                // Add GPU related paths
                result.Add("/sys/class/drm");
                result.Add("/sys/devices/pci0000:00");
                if (Directory.Exists("/dev/dri"))
                    result.AddRange(Directory.GetFileSystemEntries("/dev/dri"));
                result.AddRange(Directory.GetFiles("/dev", "nvidia*"));

                // Add audio related paths
                foreach (var e in Directory.GetFileSystemEntries(xdg!))
                {
                    var n = Path.GetFileName(e);
                    if (n == "pulse" || n.StartsWith("pipewire-"))
                        result.Add(e);
                }
                break;
            }
            case EOperatingSystem.MACOS:
            {
                // TODO
                break;
            }

        }
        return result;
    }

    private static Dictionary<string, string> GetEnvironment(Dictionary<string, string> baseDic)
    {
        var result = new Dictionary<string, string>(baseDic);
        switch (OsHelper.GetOperatingSystem())
        {
            case EOperatingSystem.WINDOWS:
            {
                foreach (var name in new[]
                         {
                             "SystemRoot", "windir", "PATH", "PATHEXT", "ProgramData", "ProgramFiles",
                             "ProgramFiles(x86)", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS", "OS", "JAVA_HOME"
                         })
                    if (Environment.GetEnvironmentVariable(name) is { } v)
                        result[name] = v;

                result["TEMP"] = result["TMP"] = FileSystemHelper.TempDir;
                break;
            }
            case EOperatingSystem.LINUX:
            {
                foreach (var name in new[]
                         {
                             "DISPLAY", "XAUTHORITY", "HOME", "LANG", "PULSE_SERVER", "MANGOHUD",
                             "LD_LIBRARY_PATH", "XDG_RUNTIME_DIR", "PATH"
                         })
                    if (Environment.GetEnvironmentVariable(name) is { } value)
                        result[name] = value;
                break;
            }
            case EOperatingSystem.MACOS:
            {
                if (Environment.GetEnvironmentVariable("LANG") is { } lang)
                    result["LANG"] = lang;
                result["TMPDIR"] = FileSystemHelper.TempDir;
                break;
            }
        }
        return result;
    }

    /// <summary>
    ///     Starts a custom shell command as a child process using an OS-specific shell.
    /// </summary>
    /// <param name="command">
    ///     The command line to execute. This value is passed to the selected shell (`cmd`, `zsh`, or `sh`)
    ///     using that shell's "execute command" argument.
    /// </param>
    /// <param name="environmentVariables">Optional environment variables to inject into the child process before startup.</param>
    /// <returns>
    ///     A <see cref="Process" /> instance for the started command if process creation succeeds; otherwise,
    ///     <see langword="null" />.
    /// </returns>
    private Process StartCommand(string command, Dictionary<string, string>? environmentVariables = null)
    {
        // Configure the process start information
        var psi = new ProcessStartInfo
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true
        };
        // Add environment variables if provided
        if (environmentVariables != null)
            foreach (var kvp in environmentVariables)
                psi.EnvironmentVariables[kvp.Key] = kvp.Value;

        switch (OsHelper.GetOperatingSystem())
        {
            case EOperatingSystem.WINDOWS:
            {
                psi.FileName = "cmd.exe";
                psi.Arguments = $"/C \"{command}\"";
                break;
            }
            case EOperatingSystem.MACOS:
            {
                psi.FileName = "/bin/zsh";
                psi.Arguments = $"-c \"{command}\"";
                break;
            }
            case EOperatingSystem.UNKNOWN:
            case EOperatingSystem.LINUX:
            {
                psi.FileName = "/bin/sh";
                psi.Arguments = $"-c \"{command}\"";
                break;
            }
        }

        // ReSharper disable RedundantAssignment
        DataReceivedEventHandler? outputHandler = null;
        DataReceivedEventHandler? errorHandler = null;
        // ReSharper restore RedundantAssignment
#if DEBUG
        outputHandler = (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logger.LogDebug($"Custom command: {e.Data}");
        };
        errorHandler = (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                _logger.LogDebug($"Custom command: {e.Data}");
        };
#endif
        // Start the process and return the Process object
        return ProcessHelper.Start(psi, outputHandler, errorHandler);
    }
}
