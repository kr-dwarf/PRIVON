using System.Text;
using Privon.Connect;
using Privon.Detection;

// "connect <settings.json>": writes the settings exactly as PRIVON's Connect does, pointing at this program.
if (args is ["connect", var settingsPath])
{
    var existing = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
    Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
    File.WriteAllText(settingsPath, ClaudeSettings.Connect(existing, Environment.ProcessPath!)!);
    return 0;
}

if (args is not ["--hook", "claude-code"]) return 2;

var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8).ReadToEnd();
var log = Environment.GetEnvironmentVariable("PRIVON_CONFORMANCE_LOG");
void Note(string line)
{
    if (log is not null) File.AppendAllText(log, line + Environment.NewLine);
}

// failure modes, to see what Claude Code does when the hook itself fails
var mode = Environment.GetEnvironmentVariable("PRIVON_CONFORMANCE_MODE");
bool isPrompt = input.Contains("\"UserPromptSubmit\"");
// "-tool" modes fail on tool calls only, so the call gets past the prompt and the failure is seen at PreToolUse
if (mode is "crash-tool" or "hang-tool") mode = isPrompt ? null : mode[..^"-tool".Length];
// the prompt check switched off: what is left is the tool hooks and Claude Code's own setting for "@" files
if (mode == "prompt-off" && isPrompt)
{
    Note("prompt check off");
    return 0;
}

if (mode == "crash")
{
    Note("crash");
    return 1;
}

if (mode == "hang")
{
    Note("hang");
    Thread.Sleep(TimeSpan.FromSeconds(120));
    return 0;
}

var pipeline = DetectionPipeline.CreateDefault();
SensitiveScanner scan = text =>
    [.. CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate(pipeline.Detect(text), [], [])).Where(d => d.Disposition != CandidateDisposition.Bypass)];
var texts = new HookTexts("blocked: prompt", "blocked: file", "blocked: unverifiable", "blocked: token", "blocked: settings", "blocked: cannot check");
var config = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
var answer = new ClaudeCodeHook(new Disk(), scan, () => [], texts, config is null ? null : Path.Combine(config, "settings.json")).Handle(input);
Note($"exit={answer.ExitCode} decided={(answer.Stdout.Length + answer.Stderr.Length > 0 ? "block" : "pass")} input={(input.Contains("\"UserPromptSubmit\"") ? "prompt" : "tool")}");
if (answer.Stdout.Length > 0) Console.OpenStandardOutput().Write(Encoding.UTF8.GetBytes(answer.Stdout));
if (answer.Stderr.Length > 0) Console.OpenStandardError().Write(Encoding.UTF8.GetBytes(answer.Stderr));
return answer.ExitCode;

internal sealed class Disk : IWorkspaceFiles
{
    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsLink(string path) => (Directory.Exists(path) ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path)).LinkTarget is not null;

    // as the product tells it: only "not found" and an impossible name are "nothing there"; anything else throws and blocks
    public PathState State(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.Directory) != 0 ? PathState.Directory : PathState.File; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or ArgumentException or NotSupportedException or PathTooLongException) { return PathState.Missing; }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 123 or 161 or 267) { return PathState.Missing; }
    }

    public string? LinkTarget(string path) => (Directory.Exists(path) ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path)).LinkTarget;

    public long FileLength(string path) => new FileInfo(path).Length;

    public IReadOnlyList<WorkspaceEntry> List(string directory) =>
        [.. new DirectoryInfo(directory).EnumerateFileSystemInfos().Select(e =>
            new WorkspaceEntry(e.Name, e.FullName, e is DirectoryInfo, e.LinkTarget is not null, e is FileInfo file ? file.Length : 0))];

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void CreateDirectory(string path) => throw new NotSupportedException();

    public void WriteNewFile(string path, byte[] content) => throw new NotSupportedException();

    public string PhysicalPath(string path) => throw new NotSupportedException();

    public bool DeleteWrittenFile(string path, string sha256) => throw new NotSupportedException();
}
