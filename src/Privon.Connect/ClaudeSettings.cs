using System.Text.Json;
using System.Text.Json.Nodes;

namespace Privon.Connect;

/// <summary>What the user settings file says, which is all PRIVON can see: not whether Claude Code runs the hooks. NeedsRepair: PRIVON's hooks
/// are there but point to another copy or were changed. HooksDisabled: the file switches every hook off. FileMentionsKept: the hooks are as
/// written, and the user's own value leaves "@" files to the prompt check alone.</summary>
public enum ClaudeConnection { NotConnected, Connected, NeedsRepair, HooksDisabled, Unreadable, FileMentionsKept }

/// <summary>Adds and removes PRIVON's two hooks in a Claude Code user settings file, leaving everything else as it was. A file that is not plain
/// JSON is never rewritten.</summary>
public static class ClaudeSettings
{
    public const string HookArgument = "--hook";
    public const string HookKind = "claude-code";
    public const string ToolMatcher = "Read|Write|Edit|MultiEdit|NotebookEdit|Grep|Bash|PowerShell";
    public const int TimeoutSeconds = 30;

    /// <summary>With it, Claude Code 2.1.299 and later reads "@" files through its tools, where the hook sees them.</summary>
    public const string FileMentionsSetting = "CLAUDE_CODE_DISABLE_FILE_MENTIONS";

    /// <summary>Says that PRIVON added <see cref="FileMentionsSetting"/>, so disconnecting removes only what connecting added.</summary>
    public const string AddedMarker = "PRIVON_ADDED_FILE_MENTIONS_SETTING";

    private static readonly string[] Events = ["PreToolUse", "UserPromptSubmit"];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ClaudeConnection Inspect(string? json, string executablePath)
    {
        if (!TryParse(json, out var root)) return ClaudeConnection.Unreadable;
        var commands = Events.Select(name => Ours(root, name).Select(h => (string?)h["command"]).ToList()).ToList();
        // said whether or not PRIVON's hooks are there: connecting such a file would check nothing
        if (root["disableAllHooks"] is JsonValue disabled && disabled.GetValueKind() == JsonValueKind.True) return ClaudeConnection.HooksDisabled;
        if (commands.All(c => c.Count == 0)) return ClaudeConnection.NotConnected;

        // "connected" only when both hooks are exactly as PRIVON writes them
        foreach (var name in Events)
        {
            if (root["hooks"]![name] is not JsonArray groups) return ClaudeConnection.NeedsRepair;
            var mine = groups.OfType<JsonObject>()
                .SelectMany(g => g["hooks"] is JsonArray handlers ? handlers.Where(IsOurs).Select(h => (Group: g, Handler: (JsonObject)h!)) : [])
                .ToList();
            if (mine.Count != 1) return ClaudeConnection.NeedsRepair;
            var expected = Handler(executablePath);
            expected["command"] = (string?)mine[0].Handler["command"];
            if (!string.Equals((string?)mine[0].Handler["command"], executablePath, StringComparison.OrdinalIgnoreCase)
                || !JsonNode.DeepEquals(mine[0].Handler, expected)) return ClaudeConnection.NeedsRepair;
            var matcher = mine[0].Group["matcher"] is JsonValue m && m.TryGetValue<string>(out var text) ? text : null;
            if (matcher != (name == "PreToolUse" ? ToolMatcher : null)) return ClaudeConnection.NeedsRepair;
        }

        if (root["env"] is not JsonObject env || env[FileMentionsSetting] is not { } mentions) return ClaudeConnection.NeedsRepair;
        return mentions is JsonValue value && value.TryGetValue<string>(out var set) && set == "1" ? ClaudeConnection.Connected : ClaudeConnection.FileMentionsKept;
    }

    private static JsonObject Handler(string executablePath) => new()
    {
        ["type"] = "command",
        ["command"] = executablePath,
        ["args"] = new JsonArray(HookArgument, HookKind),
        ["timeout"] = TimeoutSeconds,
        ["onFailure"] = "block",
    };

    /// <summary>The new file text, or null when the current text cannot be rewritten safely.</summary>
    public static string? Connect(string? json, string executablePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(executablePath);
        if (!TryParse(json, out var root)) return null;
        if (root["disableAllHooks"] is JsonValue disabled && disabled.GetValueKind() == JsonValueKind.True) return null;
        Remove(root);
        if (root["hooks"] is null) root["hooks"] = new JsonObject();
        if (root["hooks"] is not JsonObject hooks) return null;
        foreach (var name in Events)
        {
            if (hooks[name] is null) hooks[name] = new JsonArray();
            if (hooks[name] is not JsonArray groups) return null;
            var group = new JsonObject { ["hooks"] = new JsonArray(Handler(executablePath)) };
            if (name == "PreToolUse") group["matcher"] = ToolMatcher;
            groups.Add(group);
        }

        if (root["env"] is null) root["env"] = new JsonObject();
        if (root["env"] is not JsonObject env) return null;
        if (env[FileMentionsSetting] is null)
        {
            env[FileMentionsSetting] = "1";
            env[AddedMarker] = "1";
        }

        return root.ToJsonString(Indented);
    }

    public static string? Disconnect(string? json)
    {
        if (!TryParse(json, out var root)) return null;
        Remove(root);
        if (root["env"] is JsonObject env && env.Remove(AddedMarker))
        {
            if (env[FileMentionsSetting] is JsonValue value && value.TryGetValue<string>(out var set) && set == "1") env.Remove(FileMentionsSetting);
            if (env.Count == 0) root.Remove("env");
        }

        return root.ToJsonString(Indented);
    }

    private static bool TryParse(string? json, out JsonObject root)
    {
        root = [];
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            // a duplicated key would be silently dropped by a rewrite, so such a file is refused
            if (JsonNode.Parse(json, nodeOptions: null, new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonObject parsed) return false;
            root = parsed;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsOurs(JsonNode? handler) =>
        handler is JsonObject o
        && o["command"] is JsonValue command && command.TryGetValue<string>(out var path) && path.EndsWith("PRIVON.exe", StringComparison.OrdinalIgnoreCase)
        && o["args"] is JsonArray { Count: 2 } args && args[0]?.GetValueKind() == JsonValueKind.String && args[0]!.GetValue<string>() == HookArgument
        && args[1]?.GetValueKind() == JsonValueKind.String && args[1]!.GetValue<string>() == HookKind;

    private static IEnumerable<JsonObject> Ours(JsonObject root, string name) =>
        root["hooks"] is JsonObject hooks && hooks[name] is JsonArray groups
            ? groups.OfType<JsonObject>().SelectMany(g => g["hooks"] is JsonArray handlers ? handlers.Where(IsOurs).Cast<JsonObject>() : [])
            : [];

    private static void Remove(JsonObject root)
    {
        if (root["hooks"] is not JsonObject hooks) return;
        foreach (var name in Events)
        {
            if (hooks[name] is not JsonArray groups) continue;
            for (int g = groups.Count - 1; g >= 0; g--)
            {
                if (groups[g] is not JsonObject group || group["hooks"] is not JsonArray handlers) continue;
                bool had = false;
                for (int h = handlers.Count - 1; h >= 0; h--)
                {
                    if (!IsOurs(handlers[h])) continue;
                    handlers.RemoveAt(h);
                    had = true;
                }

                if (had && handlers.Count == 0) groups.RemoveAt(g);
            }

            if (groups.Count == 0) hooks.Remove(name);
        }

        if (hooks.Count == 0) root.Remove("hooks");
    }
}
