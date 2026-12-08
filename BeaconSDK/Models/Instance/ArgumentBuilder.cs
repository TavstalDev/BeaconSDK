using Tavstal.BeaconSDK.Enums;
using Tavstal.BeaconSDK.Helpers.IO;
using Tavstal.BeaconSDK.Helpers.Platform;
using Tavstal.BeaconSDK.Models.Instance.Config;
using Tavstal.BeaconSDK.Models.MojangApi.Meta;

namespace Tavstal.BeaconSDK.Models.Instance;

/// <summary>
///     Builds JVM and game argument strings for launching Minecraft instances.
/// </summary>
public class ArgumentBuilder
{
    private readonly List<string> _classPath = [];
    private readonly string _classPathSeparator = OsHelper.GetOperatingSystem() == EOperatingSystem.WINDOWS ? ";" : ":";
    private readonly List<LaunchArg> _gameArguments = [];
    private readonly List<LaunchArg> _jvmArguments = [];
    private readonly List<LaunchArg> _jvmArgumentsBeforeClassPath = [];
    private readonly Dictionary<string, string> _placeholders = new();


    /// <summary>
    ///     Initializes a new ArgumentBuilder using version metadata and launcher/game/client/path details.
    ///     This constructor prepares default placeholders, memory settings and populates JVM and game arguments
    ///     based on the provided VersionMeta and GameDetails.
    /// </summary>
    /// <param name="version">Minecraft version identifier (used for version-specific adjustments).</param>
    /// <param name="versionName">Readable version name.</param>
    /// <param name="nativesDir">Directory containing native libraries.</param>
    /// <param name="gameDir">The instance game directory.</param>
    /// <param name="assetIndexId">Asset index id used by the version.</param>
    /// <param name="versionMeta">Version metadata providing JVM/game argument templates.</param>
    /// <param name="launcherDetails">Information about the launcher (name, version).</param>
    /// <param name="gameDetails">Per-instance game settings (min/max memory, additional jvm args, server to join).</param>
    /// <param name="clientDetails">Authenticated client details (tokens, uuid, display name).</param>
    /// <param name="pathDetails">Resolved path details (assets dir, libraries dir).</param>
    /// <param name="resolution">Optional resolution to set width/height game args.</param>
    public ArgumentBuilder(string version, string versionName, string nativesDir, string gameDir, string assetIndexId,
        VersionMeta versionMeta, LauncherDetails launcherDetails,
        GameDetails gameDetails, ClientDetails clientDetails, PathDetails pathDetails, Resolution? resolution)
    {
        var gameAssetsDir = Path.Combine(pathDetails.AssetsDir, "virtual", "legacy");
        var userType = clientDetails.IsOffline ? "offline" : "msa";
        var token = string.IsNullOrEmpty(clientDetails.AccessToken) ? "none" : clientDetails.AccessToken;

        var replacements = new Dictionary<string, string>
        {
            { "${launcher_name}", launcherDetails.LauncherName },
            { "${launcher_version}", launcherDetails.LauncherVersion },
            { "${version_name}", versionName },
            { "${version_type}", "release" },
            { "${arch}", Environment.Is64BitOperatingSystem ? "64" : "32" },
            { "${natives_directory}", nativesDir },
            { "${game_directory}", gameDir },
            { "${game_assets}", gameAssetsDir },
            { "${assets_root}", pathDetails.AssetsDir },
            { "${library_directory}", pathDetails.LibrariesDir },
            { "${assets_index_name}", assetIndexId },
            { "${auth_uuid}", clientDetails.Uuid },
            { "${auth_player_name}", clientDetails.DisplayName },
            { "${auth_access_token}", token },
            { "${auth_session}", token },
            { "${clientid}", clientDetails.ClientId },
            { "${auth_xuid}", clientDetails.Xuid },
            { "${user_type}", userType },
            { "${user_properties}", "{}" },
            { "${classpath_separator}", _classPathSeparator }
        };

        foreach (var replacement in replacements)
            _placeholders.TryAdd(replacement.Key, replacement.Value);

        uint minMemory = 512;
        if (gameDetails.MinMemory > minMemory)
            minMemory = gameDetails.MinMemory;
        uint maxMemory = 2048;
        if (gameDetails.MaxMemory > maxMemory && gameDetails.MaxMemory > minMemory)
            maxMemory = gameDetails.MaxMemory;

        _jvmArgumentsBeforeClassPath.Add(new LaunchArg($"-Xms{minMemory}M", 100));
        _jvmArgumentsBeforeClassPath.Add(new LaunchArg($"-Xmx{maxMemory}M", 100));
        _jvmArgumentsBeforeClassPath.Add(new LaunchArg($"-Dminecraft.applet.TargetDirectory={gameDir}", 99));

        if (version.StartsWith("1.16") && clientDetails.IsOffline)
        {
            _jvmArgumentsBeforeClassPath.Add(new LaunchArg("-Dminecraft.api.auth.host=https://nope.invalid ", 99));
            _jvmArgumentsBeforeClassPath.Add(new LaunchArg("-Dminecraft.api.account.host=https://nope.invalid", 99));
            _jvmArgumentsBeforeClassPath.Add(new LaunchArg("-Dminecraft.api.session.host=https://nope.invalid", 99));
            _jvmArgumentsBeforeClassPath.Add(new LaunchArg("-Dminecraft.api.services.host=https://nope.invalid", 99));
        }

        if (!string.IsNullOrEmpty(gameDetails.JvmArgs))
        {
            if (gameDetails.JvmArgs.Contains(" "))
            {
                string[] customArgs = gameDetails.JvmArgs.Split(" ");
                foreach (var arg in customArgs)
                    _jvmArgumentsBeforeClassPath.Add(new LaunchArg(arg, 98));
            }
            else
                _jvmArgumentsBeforeClassPath.Add(new LaunchArg(gameDetails.JvmArgs, 98));
        }

        var metaArgs = versionMeta.GetJvmArguments();
        foreach (var arg in metaArgs)
            _jvmArgumentsBeforeClassPath.Add(new LaunchArg(arg, 97));

        foreach (var arg in versionMeta.GetGameArguments())
            _gameArguments.Add(new LaunchArg(arg, 100));

        if (resolution is { X: > 0 })
            _gameArguments.Add(new LaunchArg($"--width {resolution.X}", 99));
        if (resolution is { Y: > 0 })
            _gameArguments.Add(new LaunchArg($"--height {resolution.Y}", 99));

        if (!string.IsNullOrEmpty(gameDetails.ServerAddressToJoin))
            _gameArguments.Add(new LaunchArg($"--quickPlayMultiplayer {gameDetails.ServerAddressToJoin}", 98));
    }

    /// <summary>
    ///     Gets the classpath entries added to this builder, in the order they were added.
    /// </summary>
    public List<string> ClassPath => _classPath;

    /// <summary>
    ///     Gets or sets a value indicating whether the classpath should be written to a file and
    ///     referenced with the <c>@argfile</c> syntax instead of being inlined. Useful for very long classpaths.
    /// </summary>
    public bool UseClasspathFile { get; set; }

    /// <summary>
    ///     Gets or sets the path of the classpath file written by <see cref="Build" />.
    ///     When <see langword="null" /> and <see cref="UseClasspathFile" /> is enabled, a temporary file is used.
    /// </summary>
    public string? ClasspathFilePath { get; set; }

    /// <summary>
    ///     Adds a classpath entry to the builder.
    ///     Duplicate entries are ignored.
    /// </summary>
    /// <param name="classPath">A single classpath entry to include.</param>
    public void AddClass(string classPath)
    {
        if (_classPath.Contains(classPath))
            return;
        _classPath.Add(classPath);
    }

    /// <summary>
    ///     Adds a JVM argument that will be placed after the pre-classpath JVM args.
    ///     Duplicate argument values (by Arg) are ignored.
    /// </summary>
    /// <param name="arg">LaunchArg containing the argument string and priority for ordering.</param>
    public void AddJvmArgument(LaunchArg arg)
    {
        _jvmArguments.Add(arg);
    }

    /// <summary>
    ///     Adds a JVM argument that should appear before the classpath (e.g., memory flags).
    ///     Duplicate argument values (by Arg) are ignored.
    /// </summary>
    /// <param name="arg">LaunchArg containing the argument string and priority for ordering.</param>
    public void AddJvmArgumentBeforeClassPath(LaunchArg arg)
    {
        _jvmArgumentsBeforeClassPath.Add(arg);
    }

    /// <summary>
    ///     Adds a game argument (argument passed to the Minecraft process).
    ///     Duplicate arguments (by Arg) are ignored.
    /// </summary>
    /// <param name="arg">LaunchArg containing the argument string and priority for ordering.</param>
    public void AddGameArgument(LaunchArg arg)
    {
        if (_gameArguments.Any(x => x.Arg == arg.Arg))
            return;
        _gameArguments.Add(arg);
    }

    /// <summary>
    ///     Adds or updates a placeholder token that will be replaced in the final argument strings.
    ///     Use tokens like "${auth_access_token}" or "${classpath}".
    /// </summary>
    /// <param name="key">Placeholder key (e.g. "${auth_access_token}").</param>
    /// <param name="value">Replacement value for the placeholder.</param>
    public void AddPlaceholder(string key, string value)
    {
        _placeholders[key] = value;
    }

    /// <summary>
    ///     Builds and returns the final JVM and game argument strings.
    ///     It computes the classpath string (or writes a classpath file), replaces placeholders,
    ///     and orders arguments according to configured priorities.
    /// </summary>
    /// <returns>
    ///     A tuple where Item1 is the JVM argument string and Item2 is the game argument string.
    /// </returns>
    public (string jvmArgs, string gameArgs) Build()
    {
        string classpath = string.Join(_classPathSeparator, _classPath);
        if (OsHelper.GetOperatingSystem() == EOperatingSystem.WINDOWS)
            classpath = classpath.Replace("/", @"\");

        if (UseClasspathFile)
        {
            if (string.IsNullOrEmpty(ClasspathFilePath))
                ClasspathFilePath = Path.Combine(FileSystemHelper.TempDir,  "cp_" + Guid.NewGuid());
            File.WriteAllText(ClasspathFilePath, classpath);
            _placeholders.Add("${classpath}", $"@{ClasspathFilePath}");
        }
        else
            _placeholders.Add("${classpath}", classpath);

        var jvmArgs = BuildJvmArguments();
        for (int i = 0; i < jvmArgs.Count; i++)
        {
            var arg = jvmArgs[i];
            foreach (var placeholder in _placeholders)
                arg = arg.Replace(placeholder.Key, placeholder.Value);

            arg = arg.Trim();
            if (arg.Contains(" "))
            {
                if (arg.Contains("="))
                {
                    string[] split = arg.Split("=", 2);
                    string key = split[0];
                    string value = split[1];
                    arg = $"{key}={QuoteArg(value)}";
                }
                else if (arg.StartsWith("--"))
                {
                    string[] split = arg.Split(" ", 2);
                    string key = split[0];
                    string value = split[1];
                    arg = $"{key} {QuoteArg(value)}";
                }
            }
            jvmArgs[i] = arg;
        }

        var gameArgs = BuildGameArguments();
        for (int i = 0; i < gameArgs.Count; i++)
        {
            var arg = gameArgs[i];
            foreach (var placeholder in _placeholders)
                arg = arg.Replace(placeholder.Key, placeholder.Value);

            arg = arg.Trim();
            if (arg.Contains(" "))
            {
                if (arg.Contains("="))
                {
                    string[] split = arg.Split("=", 2);
                    string key = split[0];
                    string value = split[1];
                    arg = $"{key}={QuoteArg(value)}";
                }
                else if (arg.StartsWith("--"))
                {
                    string[] split = arg.Split(" ", 2);
                    string key = split[0];
                    string value = split[1];
                    if (Path.Exists(value))
                        arg = $"{key} {QuoteArg(value)}";
                }
            }
            gameArgs[i] = arg;
        }
        return (string.Join(" ", jvmArgs), string.Join(" ", gameArgs));
    }

    /// <summary>
    ///     Constructs the ordered list of JVM arguments (pre-classpath then post-classpath).
    ///     Ensures a classpath argument is present as a fallback if none is specified.
    /// </summary>
    /// <returns>List of JVM argument strings in the correct order.</returns>
    private List<string> BuildJvmArguments()
    {
        var jvmArgs = new List<string>();

        var argsToAdd = _jvmArgumentsBeforeClassPath.OrderByDescending(x => x.Priority).Select(a => a.Arg);
        foreach (var arg in argsToAdd)
            jvmArgs.Add(arg);

        argsToAdd = _jvmArguments.OrderByDescending(x => x.Priority).Select(a => a.Arg).ToList();

        // Classpath fallback
        if (!argsToAdd.Any(x => x.Contains("-cp")) && !jvmArgs.Any(x => x.Contains("-cp")))
            jvmArgs.Add("-cp ${classpath}");

        foreach (var arg in argsToAdd)
            jvmArgs.Add(arg);

        return jvmArgs;
    }

    /// <summary>
    ///     Constructs the ordered and deduplicated list of game argument strings.
    ///     Arguments are ordered by their priority and duplicates are removed.
    /// </summary>
    /// <returns>List of game argument strings.</returns>
    private List<string> BuildGameArguments()
    {
        var gameArgs = new List<string>();
        var gameArguments = _gameArguments.OrderByDescending(x => x.Priority).Select(a => a.Arg);
        foreach (var arg in gameArguments)
        {
            if (gameArgs.Contains(arg))
                continue;

            gameArgs.Add(arg);
        }

        return gameArgs;
    }

    /// <summary>
    ///     Ensures a path or value is wrapped in double quotes if necessary.
    ///     If the supplied string is null or empty the method returns an empty quoted string "\"\"".
    /// </summary>
    /// <param name="arg">The path or argument value to quote if needed.</param>
    /// <returns>A quoted string value safe for use in command-line arguments.</returns>
    public static string QuoteArg(string arg)
    {
        if (string.IsNullOrEmpty(arg))
            return "\"\"";

        if (arg.IndexOfAny([' ', '\t', '"', '\\', '$', '`']) >= 0)
            return "\"" + arg.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        return arg.StartsWith('"') && arg.EndsWith('"') ? arg : $"\"{arg}\"";
    }
}
