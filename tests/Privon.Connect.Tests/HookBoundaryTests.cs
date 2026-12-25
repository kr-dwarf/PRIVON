using System.Text.Json.Nodes;

namespace Privon.Connect.Tests;

/// <summary>PRE06-04: what the hook cannot be sure of it does not let go on, and "connected" means what the settings say.</summary>
public sealed class HookBoundaryTests
{
    private const string Project = @"C:\work\original";
    private const string Exe = @"C:\apps\PRIVON\PRIVON.exe";

    private static readonly HookTexts Texts = new("prompt", "file", "unverifiable", "token", "settings", "cannot");

    private static TestWorkspace Files()
    {
        var files = new TestWorkspace();
        files.Add($@"{Project}\locked.txt", "010-0000-4321");
        files.Add($@"{Project}\readme.md", "no values here");
        return files;
    }

    private static HookAnswer Run(TestWorkspace files, string tool, JsonObject input) =>
        new ClaudeCodeHook(files, TestWorkspace.Scan, () => [], Texts, @"C:\cfg\settings.json").Handle(
            new JsonObject { ["hook_event_name"] = "PreToolUse", ["cwd"] = Project, ["tool_name"] = tool, ["tool_input"] = input }.ToJsonString());

    private static bool Passed(HookAnswer answer) => answer is { ExitCode: 0, Stdout: "", Stderr: "" };

    [Theory]
    [InlineData("Read")]
    [InlineData("Grep")]
    [InlineData("Write")]
    [InlineData("Edit")]
    [InlineData("Bash")]
    public void A_path_that_cannot_be_told_from_missing_is_not_passed(string tool)
    {
        var files = Files();
        files.Unreadable.Add($@"{Project}\locked.txt");

        var input = tool == "Bash" ? new JsonObject { ["command"] = "cat locked.txt" }
            : new JsonObject { ["file_path"] = "locked.txt", ["path"] = "locked.txt", ["output_mode"] = "content", ["content"] = "x", ["new_string"] = "x" };

        Assert.False(Passed(Run(files, tool, input)));
    }

    [Theory]
    [InlineData(@"C:\work\original\shared", @"\\host\share", @"C:\work\original\shared\notes.txt")]   // a folder on the way
    [InlineData(@"C:\work\original\notes.txt", @"\\?\UNC\host\share\x", @"C:\work\original\notes.txt")]   // the file itself
    public void A_link_that_leads_to_a_share_is_refused_without_being_opened(string link, string target, string file)
    {
        var files = Files();
        files.Add(file, "behind the link");
        files.Links.Add(link);
        files.LinkTargets[link] = target;

        var answer = Run(files, "Read", new JsonObject { ["file_path"] = file });

        Assert.False(Passed(answer));
        Assert.Empty(files.Opened);
    }

    [Theory]
    [InlineData("echo done > nul")]
    [InlineData("Get-Content readme.md > NUL")]
    [InlineData("type con.txt 2> nul")]
    public void A_device_name_that_only_swallows_output_is_not_a_path(string command) =>
        Assert.True(Passed(Run(Files(), "Bash", new JsonObject { ["command"] = command })));

    [Fact]
    public void Hooks_beside_a_switch_the_user_left_open_are_not_called_connected()
    {
        var written = ClaudeSettings.Connect("{\"env\":{\"CLAUDE_CODE_DISABLE_FILE_MENTIONS\":\"0\"}}", Exe)!;

        Assert.Equal("0", (string?)JsonNode.Parse(written)!["env"]!["CLAUDE_CODE_DISABLE_FILE_MENTIONS"]);   // the user's value stays
        Assert.NotEqual(ClaudeConnection.Connected, ClaudeSettings.Inspect(written, Exe));
        Assert.NotEqual(ClaudeConnection.NeedsRepair, ClaudeSettings.Inspect(written, Exe));   // connecting again would not change it
    }
}
