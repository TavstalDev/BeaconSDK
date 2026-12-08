using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Mxc.Sdk.V1;
using Tavstal.BeaconSDK.Enums;
using Tavstal.BeaconSDK.Helpers.IO;
using Tavstal.BeaconSDK.Helpers.Platform;
using Tavstal.BeaconSDK.Instances;
using Tavstal.BeaconSDK.Models;
using Tavstal.BeaconSDK.Models.Instance;
using Tavstal.BeaconSDK.Models.Java;
using Tavstal.BeaconSDK.Models.Logging;
using Tavstal.BeaconSDK.Services.Abstractions;
using Tavstal.BeaconSDK.Services.Abstractions.Logging;
using Tavstal.BeaconSDK.Services.Abstractions.Runtime;
// ReSharper disable ClassNeverInstantiated.Global

namespace Tavstal.BeaconSDK.Services.Implementations.Runtime;

/// <inheritdoc/>
public class SandboxService : ISandboxService
{
    private readonly IBeaconLogger _logger;
    private readonly IJavaService _javaService;
    private readonly IServiceProvider _serviceProvider;
    private readonly ConcurrentDictionary<string, MxcProcess> _runningProcesses = [];

    /// <summary>
    ///     Initializes a new instance of the <see cref="SandboxService" /> class.
    /// </summary>
    /// <param name="logger">Logger used to record process output and lifecycle messages.</param>
    /// <param name="javaService">Java service used to discover the Java installations exposed to the sandbox.</param>
    /// <param name="serviceProvider">
    ///     Service provider used to resolve the Java virtual machine logger for dedicated log files.
    /// </param>
    public SandboxService(IBeaconLogger<SandboxService> logger, IJavaService javaService, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _javaService = javaService;
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc/>
    public async Task<BeaconProcess?> RunAsync(MinecraftInstance instance, string command, List<string> args, string gameArguments, string? customLogPath,
        List<string>? sensitiveDataToReplace, bool useWrapper, CancellationToken cts = default)
    {
        try
        {
            var finalCommand = command + " " + string.Join(" ", args.Select(ArgumentBuilder.QuoteArg));
            Debug.WriteLine($"Command: {finalCommand}");
            Debug.WriteLine($"Game Args: {gameArguments}");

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

                    var replaceSd = sensitiveDataToReplace != null;
                    if (!string.IsNullOrEmpty(customLogPath))
                    {
                        var jvmLogger = _serviceProvider.GetRequiredService<IBeaconLogger<JavaVirtualMachine>>();
                        jvmLogger.CustomLogFilePath = customLogPath;
                        jvmLogger.LogLevel = _logger.LogLevel;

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
                            if (replaceSd)
                                foreach (var s in sensitiveDataToReplace!)
                                    x = x.Replace(s, "*****");
                            _logger.LogDebug(x);
                        });
                        var stderr = PumpAsync(new StreamReader(process.StandardError!), x =>
                        {
                            if (replaceSd)
                                foreach (var s in sensitiveDataToReplace!)
                                    x = x.Replace(s, "*****");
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

    /// <inheritdoc/>
    public async Task StopAsync(string instanceId, CancellationToken cancellationToken = default)
    {
        if (!_runningProcesses.TryGetValue(instanceId, out var p))
        {
            _logger.LogWarning($"Attempted to stop instance {instanceId} which is not currently running.");
            return;
        }

        if (p.TryGetExitCode(out _))
        {
            _logger.LogInformation($"Instance {instanceId} process has already exited.");
            _runningProcesses.TryRemove(instanceId, out _);
            return;
        }

        p.Kill();
        await p.WaitForExitWithOutputAsync(cancellationToken);
        _logger.LogDebug($"Instance {instanceId} stopped.");
        _runningProcesses.TryRemove(instanceId, out _);
    }

    /// <inheritdoc/>
    public bool IsRunning(string instanceId)
    {
        if (!_runningProcesses.TryGetValue(instanceId, out var process))
            return false;
        return !process.TryGetExitCode(out _);
    }

    private async Task PumpAsync(TextReader reader, Action<string> log)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            log(line);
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
           ProcessHelper.StartCommand(instance.Config.Game.PostExitCommand);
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
}
