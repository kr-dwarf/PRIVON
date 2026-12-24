using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Connect;

/// <summary>What the hook program prints and exits with. Exit 2 blocks; exit 0 with no output lets the call go on.</summary>
public sealed record HookAnswer(int ExitCode, string Stdout, string Stderr)
{
    public static readonly HookAnswer Pass = new(0, "", "");

    public static HookAnswer Blocked(string reason) => new(2, "", reason);
}

public sealed record HookTexts(
    string SensitivePrompt, string SensitiveFile, string UnverifiableFile, string TokenOutsideCopy, string SettingsChange, string CannotCheck);

/// <summary>The Claude Code hook rules (docs/app-connections.md §4). Only the events and tools named there are decided; anything that cannot be
/// checked is refused. No reason ever carries a value.</summary>
public sealed class ClaudeCodeHook(IWorkspaceFiles files, SensitiveScanner scan, Func<IReadOnlyList<string>> copyRoots, HookTexts texts)
{
    public const int MaxGrepFiles = 500;
    public const long MaxGrepBytes = 20L * 1024 * 1024;

    private static readonly Regex Mention = new(@"(?<![\w.])@(?:""(?<q>[^""\r\n]+)""|(?<p>[^\s""<>|]+))", RegexOptions.Compiled);
    private static readonly Regex CommandWord = new(@"""(?<q>[^""\r\n]*)""|'(?<s>[^'\r\n]*)'|(?<p>[^\s""';|&<>()]+)", RegexOptions.Compiled);
    private static readonly Regex AnyToken = new(@"\[[^\[\]\r\n]{1,24}?\d{1,5}-[BCDFGHJKLMNPQRSTVWXZ]{6}\]", RegexOptions.Compiled);
    private static readonly Regex SettingsPath = new(@"\.claude[\\/]+[^\s""']*settings[^\s""']*\.json", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private enum FileState { Missing, Clean, Sensitive, Unverifiable }

    public HookAnswer Handle(string input)
    {
        try
        {
            using var document = JsonDocument.Parse(input);
            var root = document.RootElement;
            var cwd = Text(root, "cwd");
            return Text(root, "hook_event_name") switch
            {
                "UserPromptSubmit" => Prompt(Text(root, "prompt"), cwd),
                "PreToolUse" => Tool(Text(root, "tool_name"), root.GetProperty("tool_input"), cwd),
                _ => HookAnswer.Blocked(texts.CannotCheck),   // only the two events PRIVON registers are expected here
            };
        }
        catch (Exception)
        {
            return HookAnswer.Blocked(texts.CannotCheck);
        }
    }

    private HookAnswer Prompt(string prompt, string cwd)
    {
        if (prompt.Length == 0) return HookAnswer.Pass;
        if (scan(prompt).Count > 0) return BlockPrompt(texts.SensitivePrompt);

        // "@path" adds the file while the prompt is built, with no tool call to stop it.
        foreach (Match match in Mention.Matches(prompt))
        {
            var written = (match.Groups["q"].Success ? match.Groups["q"].Value : match.Groups["p"].Value).TrimEnd('.', ',', ':', ';', ')', ']', '?', '!');
            var hash = written.IndexOf('#');
            if (hash > 0) written = written[..hash];
            if (Resolve(written, cwd) is not { } path) continue;
            var state = files.DirectoryExists(path) ? CheckTree(path) : Check(path);
            if (state == FileState.Sensitive) return BlockPrompt(texts.SensitiveFile);
            if (state == FileState.Unverifiable) return BlockPrompt(texts.UnverifiableFile);
        }

        return HookAnswer.Pass;
    }

    private static HookAnswer BlockPrompt(string reason) => new(0, new JsonObject
    {
        ["decision"] = "block",
        ["reason"] = reason,
        ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "UserPromptSubmit", ["suppressOriginalPrompt"] = true },
    }.ToJsonString(), "");

    private static HookAnswer Deny(string reason) => new(0, new JsonObject
    {
        ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PreToolUse", ["permissionDecision"] = "deny", ["permissionDecisionReason"] = reason },
    }.ToJsonString(), "");

    private HookAnswer Tool(string tool, JsonElement args, string cwd) => tool switch
    {
        "Read" => Read(Text(args, "file_path"), cwd),
        "Grep" => Grep(args, cwd),
        "Write" => Write(Text(args, "file_path"), [Text(args, "content")], cwd),
        "Edit" => Write(Text(args, "file_path"), [Text(args, "new_string")], cwd),
        "MultiEdit" => Write(Text(args, "file_path"), [.. args.GetProperty("edits").EnumerateArray().Select(e => Text(e, "new_string"))], cwd),
        "NotebookEdit" => Write(Text(args, "notebook_path") is { Length: > 0 } notebook ? notebook : Text(args, "file_path"), [Text(args, "new_source")], cwd),
        "Bash" or "PowerShell" => Command(Text(args, "command"), cwd),
        _ => HookAnswer.Pass,
    };

    private HookAnswer Read(string written, string cwd)
    {
        if (Resolve(written, cwd) is not { } path) return Deny(texts.CannotCheck);
        return Check(path) switch
        {
            FileState.Sensitive => Deny(texts.SensitiveFile),
            FileState.Unverifiable => Deny(texts.UnverifiableFile),
            _ => HookAnswer.Pass,
        };
    }

    private HookAnswer Grep(JsonElement args, string cwd)
    {
        var mode = Text(args, "output_mode");
        if (mode is "files_with_matches" or "count" or "") return HookAnswer.Pass;   // file names and counts only
        var written = Text(args, "path");
        if (Resolve(written.Length == 0 ? cwd : written, cwd) is not { } path) return Deny(texts.CannotCheck);
        var state = files.DirectoryExists(path) ? CheckTree(path) : Check(path);
        return state switch
        {
            FileState.Sensitive => Deny(texts.SensitiveFile),
            FileState.Unverifiable => Deny(texts.UnverifiableFile),
            _ => HookAnswer.Pass,
        };
    }

    private HookAnswer Write(string written, IReadOnlyList<string> contents, string cwd)
    {
        if (Resolve(written, cwd) is not { } path) return Deny(texts.CannotCheck);
        if (SettingsPath.IsMatch(path)) return Deny(texts.SettingsChange);
        if (contents.Any(AnyToken.IsMatch) && !copyRoots().Any(root => PathRules.IsSameOrInside(path, root))) return Deny(texts.TokenOutsideCopy);
        return HookAnswer.Pass;
    }

    // Best effort only: a command can read a file it does not name. Nothing here is offered as a guarantee.
    private HookAnswer Command(string command, string cwd)
    {
        if (SettingsPath.IsMatch(command)) return Deny(texts.SettingsChange);
        foreach (Match match in CommandWord.Matches(command))
        {
            var word = match.Groups["q"].Success ? match.Groups["q"].Value : match.Groups["s"].Success ? match.Groups["s"].Value : match.Groups["p"].Value;
            if (word.Length == 0 || word[0] == '-' || Resolve(word, cwd) is not { } path || !files.FileExists(path)) continue;
            var state = Check(path);
            if (state == FileState.Sensitive) return Deny(texts.SensitiveFile);
        }

        return HookAnswer.Pass;
    }

    private static string? Resolve(string written, string cwd)
    {
        if (written.Length == 0 || written.IndexOfAny(['\0', '*', '?', '\r', '\n']) >= 0) return null;
        try
        {
            if (written.StartsWith("~/", StringComparison.Ordinal) || written.StartsWith("~\\", StringComparison.Ordinal))
                written = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), written[2..]);
            if (Path.IsPathFullyQualified(written)) return PathRules.Full(written);
            return cwd.Length > 0 && Path.IsPathFullyQualified(cwd) ? PathRules.Full(Path.Combine(cwd, written)) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private FileState Check(string path)
    {
        if (!files.FileExists(path)) return files.DirectoryExists(path) ? FileState.Unverifiable : FileState.Missing;
        if (files.FileLength(path) > TextFiles.MaxBytes) return FileState.Unverifiable;
        var bytes = files.ReadAllBytes(path);
        if (!TextFiles.TryDecode(bytes, out var text, out _)) return FileState.Unverifiable;
        return scan(text).Count > 0 ? FileState.Sensitive : FileState.Clean;
    }

    private FileState CheckTree(string directory)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        int count = 0;
        long total = 0;
        bool unverifiable = false;
        while (pending.Count > 0)
        {
            foreach (var entry in files.List(pending.Pop()))
            {
                if (entry.IsLink) { unverifiable = true; continue; }
                if (entry.IsDirectory)
                {
                    if (!entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) pending.Push(entry.FullPath);
                    continue;
                }

                total += entry.Length;
                if (++count > MaxGrepFiles || total > MaxGrepBytes) return FileState.Unverifiable;
                var state = Check(entry.FullPath);
                if (state == FileState.Sensitive) return FileState.Sensitive;
                unverifiable |= state == FileState.Unverifiable;
            }
        }

        return unverifiable ? FileState.Unverifiable : FileState.Clean;
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
