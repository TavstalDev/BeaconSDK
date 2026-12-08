using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Tavstal.BeaconSDK.Enums;
using Tavstal.BeaconSDK.Models.Logging;
using Tavstal.BeaconSDK.Services.Abstractions.Logging;
using Tavstal.BeaconSDK.Services.Implementations.Logging;

// ReSharper disable UnusedMember.Global

namespace Tavstal.BeaconSDK.Helpers.Platform;

/// <summary>
///     Provides helper methods for operating system-related functionality.
/// </summary>
public static class OsHelper
{
    private const int Windows11MajorVersion = 10;
    private const int Windows11MinimumBuild = 22000;
    private static readonly IBeaconLogger Logger = new BeaconLogger(nameof(OsHelper), LogLevel.Error);

    /// <summary>
    ///     Determines the operating system type.
    /// </summary>
    /// <returns>
    ///     An <see cref="EOperatingSystem" /> value representing the current operating system.
    /// </returns>
    public static EOperatingSystem GetOperatingSystem()
    {
        var platform = Environment.OSVersion.Platform;
        return platform switch
        {
            PlatformID.Win32NT or PlatformID.Win32Windows or PlatformID.Win32S or PlatformID.WinCE => EOperatingSystem
                .WINDOWS,
            PlatformID.MacOSX => EOperatingSystem.MACOS,
            PlatformID.Unix => EOperatingSystem.LINUX,
            _ => EOperatingSystem.UNKNOWN
        };
    }

    /// <summary>
    ///     Determines if the operating system is Windows 11.
    /// </summary>
    /// <returns>
    ///     A boolean value indicating whether the operating system is Windows 11.
    /// </returns>
    public static bool IsWindows11()
    {
        if (GetOperatingSystem() != EOperatingSystem.WINDOWS)
            return false;

        var osVersion = Environment.OSVersion.Version;
        return osVersion.Major > Windows11MajorVersion || osVersion is
            { Major: Windows11MajorVersion, Build: >= Windows11MinimumBuild };
    }

    /// <summary>
    ///     Determines if the operating system is ARM-based.
    /// </summary>
    /// <returns>
    ///     A boolean value indicating whether the operating system architecture is ARM
    /// </returns>
    public static bool IsArmBased()
    {
        var osArchitecture = RuntimeInformation.OSArchitecture;
        return osArchitecture == Architecture.Arm || osArchitecture == Architecture.Arm64;
    }

    /// <summary>
    ///     Checks if the operating system is 64-bit.
    /// </summary>
    /// <returns>
    ///     A boolean value indicating whether the operating system is 64-bit.
    /// </returns>
    public static bool Is64BitOperatingSystem()
    {
        return Environment.Is64BitOperatingSystem;
    }

    /// <summary>
    ///     Retrieves the home directory path for the current user.
    /// </summary>
    /// <param name="os">
    ///     Optional parameter specifying the operating system. If null, the current operating system is detected.
    /// </param>
    /// <returns>
    ///     A string representing the path to the user's home directory.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="os" /> is not a supported operating system.
    /// </exception>
    public static string GetHomeDirectory(EOperatingSystem? os = null)
    {
        os ??= GetOperatingSystem();

        return os switch
        {
            EOperatingSystem.WINDOWS => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            EOperatingSystem.LINUX or EOperatingSystem.MACOS or EOperatingSystem.UNKNOWN => Environment
                .GetEnvironmentVariable("HOME") ?? string.Empty,
            _ => throw new ArgumentOutOfRangeException(nameof(os))
        };
    }

    /// <summary>
    ///     Retrieves the desktop directory path for the current user.
    /// </summary>
    /// <param name="os">
    ///     Optional parameter specifying the operating system. If null, the current operating system is detected.
    /// </param>
    /// <returns>
    ///     A string representing the path to the user's desktop directory.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="os" /> is not a supported operating system.
    /// </exception>
    public static string GetDesktopDirectory(EOperatingSystem? os = null)
    {
        os ??= GetOperatingSystem();

        switch (os)
        {
            case EOperatingSystem.WINDOWS:
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            }
            case EOperatingSystem.MACOS:
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            case EOperatingSystem.LINUX:
            case EOperatingSystem.UNKNOWN:
            {
                var xdgDesktop = Environment.GetEnvironmentVariable("XDG_DESKTOP_DIR");
                if (!string.IsNullOrEmpty(xdgDesktop))
                    return xdgDesktop;

                var userHomeDir = GetHomeDirectory();
                var desktopDir = Path.Combine(userHomeDir, "Desktop"); // Fallback to "Desktop" in home directory
                if (Directory.Exists(desktopDir))
                    return desktopDir;

                var userDirsFilePath = Path.Combine(userHomeDir, ".config", "user-dirs.dirs");
                if (!File.Exists(userDirsFilePath))
                    return desktopDir;

                var fileContent = File.ReadAllLines(userDirsFilePath);
                foreach (var line in fileContent)
                {
                    if (!line.StartsWith("XDG_DESKTOP_DIR="))
                        continue;

                    desktopDir = line.Split('=')[1].Trim('"');
                    break;
                }

                return desktopDir;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(os));
        }
    }

    /// <summary>
    ///     Retrieves the programs directory path for the current user.
    /// </summary>
    /// <param name="os">
    ///     Optional parameter specifying the operating system. If null, the current operating system is detected.
    /// </param>
    /// <returns>
    ///     A string representing the path to the user's programs directory.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <paramref name="os" /> is not a supported operating system.
    /// </exception>
    public static string GetProgramsDirectory(EOperatingSystem? os = null)
    {
        os ??= GetOperatingSystem();

        switch (os)
        {
            case EOperatingSystem.WINDOWS:
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            }
            case EOperatingSystem.MACOS:
            {
                // MacOS: Standard directory for applications.
                return "/Applications";
            }
            case EOperatingSystem.LINUX:
            case EOperatingSystem.UNKNOWN:
            {
                // Linux: Standard directory for user-specific applications.
                // ~/.local/share/applications
                var userHomeDir = GetHomeDirectory(os);
                return Path.Combine(userHomeDir, ".local", "share", "applications");
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(os));
        }
    }

    /// <summary>
    ///     Opens the specified URL in the default web browser based on the operating system.
    /// </summary>
    /// <param name="url">The URL to be opened.</param>
    public static bool OpenUrl(string url)
    {
        try
        {
            ProcessStartInfo startInfo;
            switch (GetOperatingSystem())
            {
                case EOperatingSystem.WINDOWS:
                {
                    startInfo = new ProcessStartInfo(url) { UseShellExecute = true };
                    break;
                }
                case EOperatingSystem.MACOS:
                {
                    startInfo = new ProcessStartInfo("open", url) { UseShellExecute = false };
                    break;
                }
                case EOperatingSystem.LINUX:
                {
                    startInfo = new ProcessStartInfo("xdg-open", url)
                    {
                        UseShellExecute = false // xdg-open is the executable
                    };
                    break;
                }
                case EOperatingSystem.UNKNOWN:
                default:
                {
                    Logger.LogWarning("Unsupported operating system for opening URLs.");
                    return false;
                }
            }

            // Start the process
            ProcessHelper.Start(startInfo);
            return true;
        }
        catch (Exception ex)
        {
            Logger.LogCritical(ex, "Failed to open the website after installation:");
            return false;
        }
    }

    /// <summary>
    ///     Retrieves the file extension for native platform libraries on the current operating system.
    /// </summary>
    /// <returns>
    ///     A string representing the platform-specific library extension:
    ///     <c>dll</c> for Windows, <c>so</c> for Linux, and <c>dylib</c> for macOS.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when the operating system is unknown or unsupported.
    /// </exception>
    public static string GetPlatformLibraryExtension()
    {
        return GetOperatingSystem() switch
        {
            EOperatingSystem.WINDOWS => "dll",
            EOperatingSystem.LINUX => "so",
            EOperatingSystem.MACOS => "dylib",
            _ => throw new InvalidOperationException()
        };
    }

    /// <summary>
    ///     Determines whether an executable with the specified name can be found in one of the directories
    ///     listed in the <c>PATH</c> environment variable.
    /// </summary>
    /// <param name="exe">The executable file name to look for, for example <c>slirp4netns</c>.</param>
    /// <returns><see langword="true" /> if the executable exists in a <c>PATH</c> directory; otherwise, <see langword="false" />.</returns>
    public static bool OnPath(string exe)
    {
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, exe)));
    }
}
