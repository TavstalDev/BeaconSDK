using System.Text.Json.Serialization;

namespace Tavstal.BeaconSDK.Models.MojangApi.Meta;

/// <summary>
///     Represents metadata for a specific version of Minecraft, including arguments, assets, libraries, and other details.
/// </summary>
public class VersionMeta
{
    /// <summary>
    ///     Gets or sets the new format of game arguments.
    /// </summary>
    [JsonPropertyName("arguments")]
    public ArgumentMeta? ArgumentsNew { get; set; }

    /// <summary>
    ///     Gets or sets the legacy format of game arguments as a single string.
    /// </summary>
    [JsonPropertyName("minecraftArguments")]
    public string? ArgumentsLegacy { get; set; }

    /// <summary>
    ///     Gets or sets the metadata for the asset index.
    /// </summary>
    [JsonPropertyName("assetIndex")]
    public AssetMeta Index { get; set; } = new();

    /// <summary>
    ///     Gets or sets the name of the assets version.
    /// </summary>
    [JsonPropertyName("assets")]
    public string Assets { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the compliance level of the version.
    /// </summary>
    [JsonPropertyName("complianceLevel")]
    public int ComplianceLevel { get; set; }

    /// <summary>
    ///     Gets or sets the metadata for downloads associated with this version.
    /// </summary>
    [JsonPropertyName("downloads")]
    public DownloadsMeta? Downloads { get; set; }

    /// <summary>
    ///     Gets or sets the unique identifier for this version.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the metadata for the required Java version.
    /// </summary>
    [JsonPropertyName("javaVersion")]
    public JavaVersionMeta? JavaVersionMeta { get; set; }

    /// <summary>
    ///     Gets or sets the list of libraries required for this version.
    /// </summary>
    [JsonPropertyName("libraries")]
    public List<LibraryMeta> Libraries { get; set; } = [];

    /// <summary>
    ///     Gets or sets the metadata for logging configuration.
    /// </summary>
    [JsonPropertyName("logging")]
    public LoggingMeta? LoggingMeta { get; set; }

    /// <summary>
    ///     Gets or sets the main class to be executed for this version.
    /// </summary>
    [JsonPropertyName("mainClass")]
    public string MainClass { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the type of this version (e.g., release, snapshot).
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>
    ///     Retrieves the game arguments as a single string.
    /// </summary>
    /// <returns>A string containing the game arguments.</returns>
    /// <exception cref="Exception">Thrown if no arguments are available.</exception>
    public List<string> GetGameArguments()
    {
        if (ArgumentsNew != null)
            return ArgumentsNew.GetGameArgs();

        if (ArgumentsLegacy != null)
        {
            List<string> args = [];
            string[] elems = ArgumentsLegacy.Split(" ");
            string? parameter = null;
            foreach (string elem in elems)
            {
                if (parameter != null)
                {
                    args.Add($"{parameter} {elem}");
                    parameter = null;
                    continue;
                }

                if (elem.StartsWith("--"))
                {
                    parameter = elem;
                    continue;
                }

                args.Add(elem);
            }
            return args;
        }
        throw new InvalidOperationException("Failed to get the game arguments");
    }

    /// <summary>
    ///     Retrieves the JVM arguments as a list of strings.
    /// </summary>
    /// <returns>A list of strings containing the JVM arguments.</returns>
    /// <exception cref="Exception">Thrown if no arguments are available.</exception>
    public List<string> GetJvmArguments()
    {
        if (ArgumentsNew != null)
            return ArgumentsNew.GetJvmArgs();
        if (ArgumentsLegacy != null)
            return
            [
                "-Djava.library.path=${natives_directory}",
                "-Dminecraft.launcher.brand=${launcher_name}",
                "-Dminecraft.launcher.version=${launcher_version}"
            ];
        throw new InvalidOperationException("Failed to get the game arguments");
    }
}
