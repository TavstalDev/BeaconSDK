using System.Diagnostics;
using System.Text;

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
    ///     Splits a command-line argument string into individual arguments while respecting quoted strings and escape
    ///     sequences.
    /// </summary>
    /// ///
    /// <param name="args">
    ///     The raw argument string to split, typically containing space-separated values with optional quotes
    ///     and escapes.
    /// </param>
    /// <returns>An enumerable collection of parsed argument strings, with quotes removed and escape sequences resolved.</returns>
    public static List<string> SplitArguments(string args)
    {
        var arguments = new List<string>();
        var currentArg = new StringBuilder();
        var inQuotes = false;
        var escapeNext = false;

        foreach (var c in args)
        {
            if (escapeNext)
            {
                currentArg.Append(c);
                escapeNext = false;
                continue;
            }

            switch (c)
            {
                case '\\':
                    escapeNext = true;
                    continue;
                case '"':
                    currentArg.Append(c);
                    inQuotes = !inQuotes;
                    continue;
                case ' ' when !inQuotes:
                {
                    if (currentArg.Length > 0)
                    {
                        arguments.Add(currentArg.ToString());
                        currentArg.Clear();
                    }
                    continue;
                }
                default:
                    currentArg.Append(c);
                    break;
            }
        }

        if (currentArg.Length > 0)
            arguments.Add(currentArg.ToString());

        return arguments;
    }
}
