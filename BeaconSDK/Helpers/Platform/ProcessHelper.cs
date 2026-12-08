using System.Diagnostics;
using System.Text;
using Tavstal.BeaconSDK.Enums;

namespace Tavstal.BeaconSDK.Helpers.Platform;

/// <summary>
///     Provides helper methods for starting external processes with optional standard output and error streaming.
/// </summary>
public static class ProcessHelper
{
    /// <summary>
    ///     Starts a process using the provided <see cref="ProcessStartInfo" /> and optionally subscribes to its
    ///     standard output and error streams. The process is disposed automatically when it exits.
    /// </summary>
    /// <param name="startInfo">The <see cref="ProcessStartInfo" /> describing the process to start.</param>
    /// <param name="onDataReceived">
    ///     Optional handler invoked for each line written by the process to standard output. When supplied, standard
    ///     output is read asynchronously.
    /// </param>
    /// <param name="errorDataReceived">
    ///     Optional handler invoked for each line written by the process to standard error. When supplied, standard
    ///     error is read asynchronously.
    /// </param>
    /// <returns>The started <see cref="Process" /> instance.</returns>
    public static Process Start(ProcessStartInfo startInfo,  DataReceivedEventHandler?  onDataReceived = null,  DataReceivedEventHandler? errorDataReceived = null)
    {
        Process process = new Process();
        process.StartInfo = startInfo;
        process.EnableRaisingEvents = true;
        process.Exited += (sender, _) =>
        {
            if (sender is Process p)
                p.Dispose();
        };
        if (onDataReceived != null)
        {
            process.OutputDataReceived += onDataReceived;
            process.BeginOutputReadLine();
        }

        if (errorDataReceived != null)
        {
            process.ErrorDataReceived += errorDataReceived;
            process.BeginErrorReadLine();
        }

        process.Start();
        return process;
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
    public static Process StartCommand(string command, Dictionary<string, string>? environmentVariables = null)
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
                Debug.WriteLine($"Custom command: {e.Data}");
        };
        errorHandler = (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                Debug.WriteLine($"Custom command: {e.Data}");
        };
#endif
        // Start the process and return the Process object
        return Start(psi, outputHandler, errorHandler);
    }

    /// <summary>
    ///     Splits a command-line argument string into individual arguments while respecting quoted strings and escape
    ///     sequences.
    /// </summary>
    /// <param name="args">
    ///     The raw argument string to split, typically containing space-separated values with optional quotes
    ///     and escapes.
    /// </param>
    /// <returns>An enumerable collection of parsed argument strings, with quotes removed and escape sequences resolved.</returns>
    public static List<string> SplitArguments(string args)
    {
        var arguments = new List<string>();
        if (string.IsNullOrWhiteSpace(args))
            return arguments;

        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;   // true even for empty quoted args like ""
        var backslashes = 0;

        foreach (var c in args)
        {
            if (c == '\\')
            {
                backslashes++;
                hasToken = true;
                continue;
            }

            if (c == '"')
            {
                // 2n backslashes + quote  -> n backslashes, quote toggles quoting
                // 2n+1 backslashes + quote -> n backslashes, literal quote
                current.Append('\\', backslashes / 2);
                if (backslashes % 2 == 1)
                    current.Append('"');
                else
                    inQuotes = !inQuotes;

                backslashes = 0;
                hasToken = true;
                continue;
            }

            // Backslashes not followed by a quote are literal
            current.Append('\\', backslashes);
            backslashes = 0;

            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
                continue;
            }

            current.Append(c);
            hasToken = true;
        }

        // Flush trailing backslashes and the last argument
        current.Append('\\', backslashes);
        if (hasToken)
            arguments.Add(current.ToString());

        return arguments;
    }
}
