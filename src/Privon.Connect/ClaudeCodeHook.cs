using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Privon.Connect;

/// <summary>What the hook program prints and exits with. Exit 2 blocks; exit 0 with no output lets the call go on.</summary>
public sealed record HookAnswer(int ExitCode, string Stdout, string Stderr)
{
    public static readonly HookAnswer Pass = new(0, "", "");

    public static HookAnswer Blocked(string reason) => new(2, "", reason);
}

public sealed record HookTexts(
    string SensitivePrompt, string SensitiveFile, string UnverifiableFile, string TokenOutsideCopy, string SettingsChange, string CannotCheck);

/// <summary>The Claude Code hook rules (docs/app-connections.md §4). Only the events and tools named there are decided. An input that is not shaped
/// as documented, and anything that cannot be checked, is refused. No reason ever carries a value. Network and device paths are refused without being
/// opened: a hook runs before the user approves anything.</summary>
public sealed class ClaudeCodeHook(IWorkspaceFiles files, SensitiveScanner scan, Func<IReadOnlyList<string>> copyRoots, HookTexts texts, string? settingsFile = null)
{
    public const int MaxGrepFiles = 500;
    public const long MaxGrepBytes = 20L * 1024 * 1024;

    // only an ASCII letter, digit, dot or underscore before "@" makes it part of an address; Korean text before it does not
    private static readonly Regex Mention = new(@"(?<![A-Za-z0-9._])@(?:""(?<q>[^""\r\n]+)""|(?<p>[^\s""<>|]+))", RegexOptions.Compiled);
    private static readonly Regex CommandWord = new(@"""(?<q>[^""\r\n]*)""|'(?<s>[^'\r\n]*)'|(?<p>[^\s""';|&<>()]+)", RegexOptions.Compiled);
    private static readonly Regex AnyToken = new(@"\[[^\[\]\r\n]{1,24}?\d{1,9}-[BCDFGHJKLMNPQRSTVWXZ]{6}\]", RegexOptions.Compiled);
    private static readonly Regex TwoSeparators = new(@"^[\\/]{2}", RegexOptions.Compiled);
    // a server name has no space or angle bracket, so a search for "/// <summary>" or "//.*TODO" is not taken for one
    private static readonly Regex ShareOrDevice = new(@"^[\\/]{2,}[^\\/ <>*|""]+[\\/]", RegexOptions.Compiled);
    private const int MaxMentionLength = 512;
    // Windows takes these names, alone, for a device in any folder: a command that sends its output to one names no file
    private static readonly Regex DeviceName = new(@"^(?:NUL|CON|PRN|AUX|COM[0-9]|LPT[0-9]):?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private const int MaxLinks = 8;
    private static readonly Regex GitBashDrive = new(@"^/(?:cygdrive/|mnt/)?(?<drive>[A-Za-z])(?=/|$)", RegexOptions.Compiled);
    private const char EscapedSpace = '\u0001';

    private enum FileState { Missing, Clean, Sensitive, Unverifiable }

    private enum PathKind { Local, Refused, NotAPath }

    public HookAnswer Handle(string input)
    {
        try
        {
            using var document = JsonDocument.Parse(input);
            var root = document.RootElement;
            var cwd = Optional(root, "cwd");
            return Required(root, "hook_event_name") switch
            {
                "UserPromptSubmit" => Prompt(root, cwd),
                "PreToolUse" => Tool(Required(root, "tool_name"), root.GetProperty("tool_input"), cwd),
                _ => HookAnswer.Blocked(texts.CannotCheck),   // only the two events PRIVON registers are expected here
            };
        }
        catch (Exception)
        {
            return HookAnswer.Blocked(texts.CannotCheck);
        }
    }

    private HookAnswer Prompt(JsonElement root, string cwd)
    {
        var prompt = Required(root, "prompt");
        // pasted images and documents cannot be read here
        if (root.TryGetProperty("attachments", out var attachments) && attachments.ValueKind != JsonValueKind.Null
            && (attachments.ValueKind != JsonValueKind.Array || attachments.GetArrayLength() > 0))
            return BlockPrompt(texts.UnverifiableFile);
        if (prompt.Length == 0) return HookAnswer.Pass;
        if (scan(prompt).Count > 0) return BlockPrompt(texts.SensitivePrompt);

        // "@path" adds the file while the prompt is built, with no tool call to stop it.
        foreach (Match match in Mention.Matches(prompt))
        {
            var candidates = match.Groups["q"].Success ? [match.Groups["q"].Value] : Beginnings(match.Groups["p"].Value);
            foreach (var written in candidates)
            {
                // Claude Code may read "@///people.csv" as a file at the drive root: a mention that starts with two separators is not attachable
                // by anything PRIVON can check. (The looser rule below is only for search text in commands.)
                if (TwoSeparators.IsMatch(written)) return BlockPrompt(texts.UnverifiableFile);
                var (kind, path) = Resolve(written, cwd);
                if (kind == PathKind.Refused) return BlockPrompt(texts.UnverifiableFile);
                if (kind == PathKind.NotAPath) continue;
                var state = files.DirectoryExists(path) ? CheckTree(path) : Check(path);
                if (state == FileState.Sensitive) return BlockPrompt(texts.SensitiveFile);
                if (state == FileState.Unverifiable) return BlockPrompt(texts.UnverifiableFile);
            }
        }

        return HookAnswer.Pass;
    }

    // Where an unquoted mention ends is not ours to know ("@list.csv를", "@a.csv's"), so every beginning that stops before a character no plain
    // name continues with is looked for, and so is the whole of it.
    private static IEnumerable<string> Beginnings(string written)
    {
        // a path is far shorter than this, and the path is at the start: a long run of text after "@" stays cheap
        if (written.Length > MaxMentionLength) written = written[..MaxMentionLength];
        yield return written;
        for (int length = written.Length - 1; length > 0; length--)
        {
            char next = written[length];
            // a cut before a separator would name a parent folder, which the mention does not attach
            if (char.IsAsciiLetterOrDigit(next) || next is '/' or '\\') continue;
            var beginning = written[..length];
            if (beginning is "." or ".." or "~" || beginning[^1] is '/' or '\\' or ':') continue;
            yield return beginning;
        }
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
        "Read" => Read(Required(args, "file_path"), cwd),
        "Grep" => Grep(args, cwd),
        "Write" => Write(Required(args, "file_path"), [Required(args, "content")], cwd, changesExisting: false),
        "Edit" => Write(Required(args, "file_path"), [Required(args, "new_string")], cwd, changesExisting: true),
        "MultiEdit" => Write(Required(args, "file_path"), [.. args.GetProperty("edits").EnumerateArray().Select(e => Required(e, "new_string"))], cwd, changesExisting: true),
        "NotebookEdit" => Write(
            Optional(args, "notebook_path") is { Length: > 0 } notebook ? notebook : Required(args, "file_path"), [Optional(args, "new_source")], cwd, changesExisting: true),
        "Bash" or "PowerShell" => Command(Required(args, "command"), cwd),
        _ => HookAnswer.Pass,
    };

    private HookAnswer Read(string written, string cwd)
    {
        var (kind, path) = Resolve(written, cwd);
        if (kind != PathKind.Local) return Deny(texts.CannotCheck);
        return Check(path) switch
        {
            FileState.Sensitive => Deny(texts.SensitiveFile),
            FileState.Unverifiable => Deny(texts.UnverifiableFile),
            _ => HookAnswer.Pass,
        };
    }

    private HookAnswer Grep(JsonElement args, string cwd)
    {
        var mode = Optional(args, "output_mode");
        var written = Optional(args, "path");
        var (kind, path) = Resolve(written.Length == 0 ? cwd : written, cwd);
        if (kind == PathKind.Refused) return Deny(texts.CannotCheck);
        if (mode is "files_with_matches" or "count" or "") return HookAnswer.Pass;   // file names and counts only
        if (kind != PathKind.Local) return Deny(texts.CannotCheck);
        var state = files.DirectoryExists(path) ? CheckTree(path) : Check(path);
        return state switch
        {
            FileState.Sensitive => Deny(texts.SensitiveFile),
            FileState.Unverifiable => Deny(texts.UnverifiableFile),
            _ => HookAnswer.Pass,
        };
    }

    private HookAnswer Write(string written, IReadOnlyList<string> contents, string cwd, bool changesExisting)
    {
        var (kind, path) = Resolve(written, cwd);
        if (kind != PathKind.Local) return Deny(texts.CannotCheck);
        if (IsSettingsFile(path)) return Deny(texts.SettingsChange);
        if (contents.Any(AnyToken.IsMatch) && !copyRoots().Any(root => PathRules.IsSameOrInside(path, root))) return Deny(texts.TokenOutsideCopy);

        // writing over or editing a file that holds values would destroy or probe them
        var state = Check(path);
        if (state == FileState.Sensitive) return Deny(texts.SensitiveFile);
        return changesExisting && state == FileState.Unverifiable ? Deny(texts.UnverifiableFile) : HookAnswer.Pass;
    }

    private bool IsSettingsFile(string path)
    {
        if (settingsFile is { Length: > 0 } && path.Equals(PathRules.Full(settingsFile), StringComparison.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileName(path).TrimEnd('.', ' ');
        if (!name.StartsWith("settings", StringComparison.OrdinalIgnoreCase) || !name.Contains(".json", StringComparison.OrdinalIgnoreCase)) return false;
        return IsUnderClaudeFolder(path);
    }

    private bool IsUnderClaudeFolder(string path) =>
        path.Split(['\\', '/']).Any(part => part.TrimEnd('.', ' ').Equals(".claude", StringComparison.OrdinalIgnoreCase))
        || (settingsFile is { Length: > 0 } && Path.GetDirectoryName(PathRules.Full(settingsFile)) is { } folder && PathRules.IsSameOrInside(path, folder));

    // a Claude settings folder chosen elsewhere (CLAUDE_CONFIG_DIR) is named by its path, not by ".claude"
    private bool IsInSettingsFolder(string path) =>
        settingsFile is { Length: > 0 } && Path.GetDirectoryName(PathRules.Full(settingsFile)) is { } folder && Path.GetDirectoryName(folder) is not null
        && PathRules.IsSameOrInside(path, folder);

    private bool MentionsSettings(string command, string cwd)
    {
        var slashed = command.Replace('\\', '/');
        if (slashed.Contains(".claude", StringComparison.OrdinalIgnoreCase) || slashed.Contains("CLAUDE_CONFIG_DIR", StringComparison.OrdinalIgnoreCase)) return true;
        if (settingsFile is { Length: > 0 } && Path.GetDirectoryName(settingsFile) is { } folder
            && slashed.Contains(folder.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) return true;
        var (kind, path) = Resolve(cwd, cwd);
        return kind == PathKind.Local && IsUnderClaudeFolder(path) && slashed.Contains("settings", StringComparison.OrdinalIgnoreCase);
    }

    // Best effort only: a command can read a file it does not name. Nothing here is offered as a guarantee.
    private HookAnswer Command(string command, string cwd)
    {
        if (MentionsSettings(command, cwd)) return Deny(texts.SettingsChange);
        foreach (Match match in CommandWord.Matches(command.Replace("\\ ", EscapedSpace.ToString(), StringComparison.Ordinal)))
        {
            var word = match.Groups["q"].Success ? match.Groups["q"].Value : match.Groups["s"].Success ? match.Groups["s"].Value : match.Groups["p"].Value;
            word = word.Replace(EscapedSpace, ' ').TrimStart('@', '<', '>');
            var after = word.IndexOf('=');
            foreach (var candidate in after < 0 ? [word] : new[] { word, word[(after + 1)..].TrimStart('@') })
            {
                if (candidate.Length == 0 || candidate[0] == '-') continue;
                var (kind, path) = Resolve(candidate, cwd);
                if (kind == PathKind.Refused) return Deny(texts.CannotCheck);
                if (kind == PathKind.Local && IsInSettingsFolder(path)) return Deny(texts.SettingsChange);
                if (kind == PathKind.Local && files.State(path) == PathState.File && Check(path) == FileState.Sensitive) return Deny(texts.SensitiveFile);
            }
        }

        return HookAnswer.Pass;
    }

    // The ways a path is written in a prompt or a shell, brought to one local full path. Nothing is opened here.
    private (PathKind Kind, string Path) Resolve(string written, string cwd)
    {
        var (kind, path) = Written(written, cwd);
        // a link in the project can point at a share, and opening it would reach the network before the user has approved anything
        return kind == PathKind.Local && LeadsToShare(path, 0) ? (PathKind.Refused, "") : (kind, path);
    }

    private bool LeadsToShare(string path, int followed)
    {
        var parts = new Stack<string>();
        for (var current = path; Path.GetDirectoryName(current) is { } above; current = above) parts.Push(current);

        // from the drive outward: asking anything behind a link would already follow it, so each link is judged before what is past it
        foreach (var part in parts)
        {
            if (files.LinkTarget(part) is not { } target) continue;
            if (followed >= MaxLinks) return true;
            bool device = target.StartsWith(@"\\?\", StringComparison.Ordinal) || target.StartsWith(@"\??\", StringComparison.Ordinal);
            var local = device ? target[4..] : target;
            if (local.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase)) continue;   // a volume of this computer
            // written the long way, only a drive is followed; Windows may also report such a target without its prefix
            if (device ? !(local.Length > 1 && local[1] == ':') : TwoSeparators.IsMatch(local)) return true;
            if (new[] { @"UNC\", @"GLOBALROOT\", @"Global\" }.Any(name => local.StartsWith(name, StringComparison.OrdinalIgnoreCase))) return true;
            var rest = Path.GetRelativePath(part, path);
            var next = Path.Combine(Path.GetDirectoryName(part)!, local, rest == "." ? "" : rest);
            return LeadsToShare(PathRules.Full(next), followed + 1);
        }

        return false;
    }

    private static (PathKind Kind, string Path) Written(string written, string cwd)
    {
        if (written.Length == 0 || written.IndexOfAny(['\0', '\r', '\n']) >= 0 || DeviceName.IsMatch(written)) return (PathKind.NotAPath, "");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var name in new[] { "~", "$HOME", "${HOME}", "%USERPROFILE%", "$env:USERPROFILE" })
        {
            if (written.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (written.Length == name.Length || written[name.Length] is '/' or '\\'))
            {
                written = profile + written[name.Length..];
                break;
            }
        }

        if (written.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) written = written["file://".Length..].TrimStart('/');
        // two separators start a network or device path, in any mix of slashes; a server name alone cannot name a file
        if (TwoSeparators.IsMatch(written)) return (ShareOrDevice.IsMatch(written) ? PathKind.Refused : PathKind.NotAPath, "");
        if (GitBashDrive.Match(written) is { Success: true } drive)
            written = drive.Groups["drive"].Value.ToUpperInvariant() + ":\\" + written[drive.Length..].TrimStart('/');
        if (written.IndexOfAny(['*', '?']) >= 0) return (PathKind.NotAPath, "");
        try
        {
            // a relative path against a network folder, or against none, cannot be checked: that is a refusal, not "no such file"
            if (!Path.IsPathFullyQualified(written) && (cwd.Length == 0 || TwoSeparators.IsMatch(cwd) || !Path.IsPathFullyQualified(cwd)))
                return (PathKind.Refused, "");
            var full = PathRules.Full(Path.IsPathFullyQualified(written) ? written : Path.Combine(cwd, written));
            return TwoSeparators.IsMatch(full) ? (PathKind.Refused, "") : (PathKind.Local, full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return (PathKind.NotAPath, "");
        }
    }

    private FileState Check(string path)
    {
        var there = files.State(path);   // throws when it cannot be told, which blocks
        if (there != PathState.File) return there == PathState.Directory ? FileState.Unverifiable : FileState.Missing;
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
                // a real file with a device's name may hold anything, and a search tool can read it; PRIVON's ordinary path cannot
                if (entry.IsLink || PathRules.ReachesDevice(entry.FullPath)) { unverifiable = true; continue; }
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

    // A field the rules depend on must be there and be a string: a changed input format must block, not switch the check off.
    private static string Required(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new FormatException(name);

    private static string Optional(JsonElement element, string name) =>
        !element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? ""
        : value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new FormatException(name);
}
