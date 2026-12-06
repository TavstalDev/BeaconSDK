using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tavstal.BeaconSDK.Enums;
using Tavstal.BeaconSDK.Helpers.Platform;
using Tavstal.BeaconSDK.Models.MojangApi.Meta.Library;
using CoreJsonContext = Tavstal.BeaconSDK.Models.Json.CoreJsonContext;

namespace Tavstal.BeaconSDK.Models.MojangApi.Meta;

/// <summary>
///     Represents metadata for game and JVM arguments used in Minecraft.
/// </summary>
public class ArgumentMeta
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ArgumentMeta" /> class.
    /// </summary>
    public ArgumentMeta() { }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ArgumentMeta" /> class with specified game and JVM arguments.
    /// </summary>
    /// <param name="game">The list of game arguments.</param>
    /// <param name="jvm">The list of JVM arguments.</param>
    public ArgumentMeta(List<object> game, List<object> jvm)
    {
        Game = game;
        Jvm = jvm;
    }

    /// <summary>
    ///     Gets or sets the list of game arguments.
    /// </summary>
    [JsonPropertyName("game")]
    public List<object>? Game { get; set; }

    /// <summary>
    ///     Gets or sets the list of JVM arguments.
    /// </summary>
    [JsonPropertyName("jvm")]
    public List<object>? Jvm { get; set; }

    /// <summary>
    ///     Retrieves the game arguments as a list of strings.
    /// </summary>
    /// <returns>A list of game arguments.</returns>
    public List<string> GetGameArgs()
    {
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (Game == null)
            return [];

        List<string> local = [];
        foreach (var item in Game)
        {
            if (item is string s)
                local.Add(s);
            else if (item is List<string> sl)
                local.AddRange(sl);
            else
            {
                var raw = item.ToString();
                if (raw == null)
                    continue;
                local.Add(raw);
            }
        }

        List<string> result = [];

        for (var i = 0; i < local.Count; i += 2)
            result.Add(local[i] + " " + local[i + 1]);
        return result;
    }

    /// <summary>
    ///     Retrieves the game arguments as a single concatenated string.
    /// </summary>
    /// <returns>A string containing the game arguments.</returns>
    public string GetGameArgString()
    {
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (Game == null)
            return string.Empty;

        List<string> local = [];
        foreach (var item in Game)
            if (item is string s)
            {
                local.Add(s);
            }
            else if (item is JsonElement element)
            {
                if (element.ValueKind != JsonValueKind.String)
                    continue;
                var value = element.GetString();
                if (string.IsNullOrEmpty(value))
                    continue;
                local.Add(value);
            }

        var result = string.Empty;
        for (var i = 0; i < local.Count; i += 2)
            result += $"{local[i]} {local[i + 1]} ";
        return result;
    }

    /// <summary>
    ///     Retrieves the JVM arguments as a list of strings.
    /// </summary>
    /// <returns>A list of JVM arguments.</returns>
    public List<string> GetJvmArgs()
    {
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (Jvm == null)
            return [];

        List<string> local = [];
        foreach (var item in Jvm)
            if (item is string s)
            {
                local.Add(s);
            }
            else if (item is List<string> sl)
                local.AddRange(sl);
            else
            {
                var raw = item.ToString();
                if (raw == null)
                    continue;

                var ruleResult = GetRuleResult(raw);
                if (ruleResult == null)
                    continue;

                local.AddRange(ruleResult);
            }

        return local;
    }

    /// <summary>
    ///     Retrieves the JVM arguments as a single concatenated string.
    /// </summary>
    /// <returns>A string containing the JVM arguments.</returns>
    public string GetJvmArgString()
    {
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (Jvm == null)
            return string.Empty;

        var local = string.Empty;
        foreach (var item in Jvm)
            if (item is string s)
            {
                local += $"{s} ";
            }
            else
            {
                var raw = item.ToString();
                if (raw == null)
                    continue;

                var ruleResult = GetRuleResult(raw);
                if (ruleResult == null)
                    continue;

                local += string.Join(" ", ruleResult);
            }

        return local;
    }

    /// <summary>
    ///     Evaluates a set of rules from a JSON string and determines whether the rules allow or deny access.
    /// </summary>
    /// <param name="json">The JSON string containing the rules and value to evaluate.</param>
    /// <returns>
    ///     The value from the JSON if the rules allow access; otherwise, <c>null</c>.
    /// </returns>
    public List<string>? GetRuleResult(string json)
    {
        if (string.IsNullOrEmpty(json))
            return null;

        if (!((json.StartsWith('{') && json.EndsWith('}')) || (json.StartsWith('[') && json.EndsWith(']'))))
            return [json];

        try
        {
            var node = JsonNode.Parse(json);
            if (node == null)
                return null;

            var jobj = node.AsObject();
            if (!jobj.TryGetPropertyValue("value", out var valueResult))
                return null;

            List<string>? value = null;
            if (valueResult is JsonArray valueArray)
            {
                var parts = valueArray
                    .Select(v => v?.GetValue<string>())
                    .Where(v => v != null)
                    .ToList();

                if (parts.Count > 0)
                {
                    value = [];
                    foreach (var part in parts)
                    {
                        if (part == null)
                            continue;
                        value.Add(part);
                    }
                }
            }
            else if (valueResult is not null)
            {
                value = [ valueResult.GetValue<string>() ];
            }

            if (value == null || value.Count == 0)
                return null;

            if (!jobj.TryGetPropertyValue("rules", out var rulesResult) || rulesResult == null)
                return null;

            var rawRules = rulesResult.ToJsonString();
            if (string.IsNullOrEmpty(rawRules))
                return null;

            List<Rule>? rules = JsonSerializer.Deserialize(rawRules, CoreJsonContext.Default.ListRule);
            if (rules == null || rules.Count == 0)
                return null;

            var localResult = false;
            var operatingSystem = OsHelper.GetOperatingSystem();
            foreach (var rule in rules)
            {
                if (string.IsNullOrEmpty(rule.Os?.Name))
                {
                    localResult = rule.Action == "allow";
                    continue;
                }

                if (rule.Os.Name == "x86" && !OsHelper.Is64BitOperatingSystem())
                {
                    localResult = rule.Action == "allow";
                    continue;
                }

                if (rule.Os.Name == "windows" && operatingSystem == EOperatingSystem.WINDOWS)
                {
                    localResult = rule.Action == "allow";
                    continue;
                }

                if (rule.Os.Name == "linux" && operatingSystem == EOperatingSystem.LINUX)
                {
                    localResult = rule.Action == "allow";
                    continue;
                }

                if (rule.Os.Name.StartsWith("osx") && operatingSystem == EOperatingSystem.MACOS)
                    localResult = rule.Action == "allow";
            }

            return localResult ? value : null;
        }
        catch (Exception)
        {
            /* ignored */
            return null;
        }
    }
}
