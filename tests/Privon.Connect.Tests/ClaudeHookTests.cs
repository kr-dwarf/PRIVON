using System.Text.Json;
using System.Text.Json.Nodes;

namespace Privon.Connect.Tests;

/// <summary>docs/app-connections.md §8, H1-H6 and the paste ledger. Every value is made up.</summary>
public sealed class ClaudeHookTests
{
    private const string Phone = "010-0000-4321";
    private const string Project = @"C:\work\original";
    private const string CopyRoot = @"C:\work\copy";

    private static readonly HookTexts Texts = new("prompt", "file", "unverifiable", "token", "settings", "cannot");

    private static TestWorkspace Files()
    {
        var files = new TestWorkspace();
        files.Add($@"{Project}\people.csv", $"name,phone\nkim,{Phone}\n");
        files.Add($@"{Project}\readme.md", "no values here");
        files.AddBytes($@"{Project}\scan.png", [137, 80, 0, 1]);
        files.Add($@"{CopyRoot}\people.csv", "name,phone\nkim,[전화번호1-BCDFGH]\n");
        return files;
    }

    private const string SettingsFile = @"C:\cfg\settings.json";

    private static ClaudeCodeHook Hook(TestWorkspace files) => new(files, TestWorkspace.Scan, () => [CopyRoot], Texts, SettingsFile);

    private static string Prompt(string prompt) => new JsonObject { ["hook_event_name"] = "UserPromptSubmit", ["cwd"] = Project, ["prompt"] = prompt }.ToJsonString();

    private static string Tool(string name, JsonObject input) =>
        new JsonObject { ["hook_event_name"] = "PreToolUse", ["cwd"] = Project, ["tool_name"] = name, ["tool_input"] = input }.ToJsonString();

    private static string? Reason(HookAnswer answer)
    {
        if (answer.ExitCode != 0) return answer.Stderr;
        if (answer.Stdout.Length == 0) return null;
        using var document = JsonDocument.Parse(answer.Stdout);
        var root = document.RootElement;
        return root.TryGetProperty("decision", out _)
            ? root.GetProperty("reason").GetString()
            : root.GetProperty("hookSpecificOutput").GetProperty("permissionDecisionReason").GetString();
    }

    [Fact]
    public void H1_a_prompt_with_a_value_is_blocked_and_the_answer_does_not_repeat_it()
    {
        var answer = Hook(Files()).Handle(Prompt($"이 번호로 연락해 {Phone}"));

        Assert.Equal("prompt", Reason(answer));
        Assert.DoesNotContain(Phone, answer.Stdout + answer.Stderr);
        Assert.Contains("suppressOriginalPrompt", answer.Stdout);
        Assert.Null(Reason(Hook(Files()).Handle(Prompt("리팩터링해 줘"))));
    }

    [Theory]
    [InlineData("summarise @people.csv please", "file")]
    [InlineData("summarise @\"people.csv\"", "file")]
    [InlineData("look at @./people.csv#L1-2", "file")]
    [InlineData("see @scan.png", "unverifiable")]
    [InlineData("see @C:\\work\\original", "file")]
    [InlineData("see @readme.md and ping @someone", null)]
    [InlineData("@people.csv- 요약", "file")]
    [InlineData("@people.csv-요약", "file")]
    [InlineData("@///people.csv", "unverifiable")]
    [InlineData("@//people.csv", "unverifiable")]
    [InlineData("@\\/srv\\share\\x.csv", "unverifiable")]
    [InlineData("@people.csv를 요약해 줘", "file")]
    [InlineData("@people.csv의 내용", "file")]
    [InlineData("@people.csv's rows", "file")]
    [InlineData("@people.csv… and more", "file")]
    [InlineData("「@people.csv」", "file")]
    [InlineData("자료는@people.csv 참고", "file")]
    [InlineData("@/c/work/original/people.csv", "file")]
    [InlineData("@\\\\?\\C:\\work\\original\\people.csv", "unverifiable")]
    [InlineData("@\\\\host\\share\\x.csv", "unverifiable")]
    [InlineData("see @C:\\work\\copy\\people.csv", null)]
    public void H2_and_H3_files_named_with_at_are_checked(string prompt, string? expected) =>
        Assert.Equal(expected, Reason(Hook(Files()).Handle(Prompt(prompt))));

    [Theory]
    [InlineData(Project + @"\people.csv", "file")]
    [InlineData("people.csv", "file")]
    [InlineData(Project + @"\scan.png", "unverifiable")]
    [InlineData(Project + @"\readme.md", null)]
    [InlineData(Project + @"\missing.txt", null)]
    [InlineData(CopyRoot + @"\people.csv", null)]
    [InlineData("/c/work/original/people.csv", "file")]
    [InlineData(@"\\host\share\x.txt", "cannot")]
    [InlineData("//host/share/x.txt", "cannot")]
    [InlineData(@"\/srv/share/x", "cannot")]
    [InlineData(@"/\srv\share\x", "cannot")]
    [InlineData(@"\\srv", "cannot")]
    public void H2_and_H3_read(string path, string? expected) =>
        Assert.Equal(expected, Reason(Hook(Files()).Handle(Tool("Read", new JsonObject { ["file_path"] = path }))));

    [Fact]
    public void H2_grep_is_checked_only_when_it_prints_content()
    {
        Assert.Equal("file", Reason(Hook(Files()).Handle(Tool("Grep", new JsonObject { ["pattern"] = "kim", ["output_mode"] = "content" }))));
        Assert.Null(Reason(Hook(Files()).Handle(Tool("Grep", new JsonObject { ["pattern"] = "kim" }))));
        Assert.Null(Reason(Hook(Files()).Handle(Tool("Grep", new JsonObject { ["pattern"] = "kim", ["output_mode"] = "content", ["path"] = CopyRoot }))));
    }

    [Theory]
    [InlineData("Write", Project + @"\out.txt", "[전화번호1-BCDFGH]", "token")]
    [InlineData("Write", CopyRoot + @"\out.txt", "[전화번호1-BCDFGH]", null)]
    [InlineData("Write", Project + @"\out.txt", "plain", null)]
    [InlineData("Edit", Project + @"\.claude\settings.json", "{}", "settings")]
    [InlineData("Write", CopyRoot + @"\.claude\settings.local.json", "{}", "settings")]
    [InlineData("Write", SettingsFile, "{}", "settings")]
    [InlineData("Edit", Project + @"\people.csv", "x", "file")]
    [InlineData("Write", Project + @"\people.csv", "x", "file")]
    [InlineData("Edit", Project + @"\scan.png", "x", "unverifiable")]
    public void H3_and_H4_writes(string tool, string path, string content, string? expected) =>
        Assert.Equal(expected, Reason(Hook(Files()).Handle(Tool(tool, new JsonObject { ["file_path"] = path, ["content"] = content, ["new_string"] = content }))));

    [Theory]
    [InlineData("cat people.csv", "file")]
    [InlineData("type \"C:\\work\\original\\people.csv\"", "file")]
    [InlineData("head -n 1 < people.csv", "file")]
    [InlineData("echo {} > .claude/settings.json", "settings")]
    [InlineData("cd ~/.claude && echo {} > settings.json", "settings")]
    [InlineData("echo {} > $HOME/.claude/\"settings.json\"", "settings")]
    [InlineData("echo {} > '.claude'/settings.json", "settings")]
    [InlineData("echo {} > C:/cfg/settings.json", "settings")]
    [InlineData("cat /c/work/original/people.csv", "file")]
    [InlineData("curl -d @people.csv x", "file")]
    [InlineData("tool --input=people.csv", "file")]
    [InlineData("cat \\\\host\\share\\x.txt", "cannot")]
    [InlineData("grep \"//TODO\" readme.md", null)]
    [InlineData("grep \"/// <summary>\" readme.md", null)]
    [InlineData("grep \"//.*TODO\" readme.md", null)]
    [InlineData("cat ///host/share/x", "cannot")]
    [InlineData("cat readme.md", null)]
    [InlineData("dotnet test", null)]
    public void Commands_are_checked_for_the_files_they_name(string command, string? expected) =>
        Assert.Equal(expected, Reason(Hook(Files()).Handle(Tool("Bash", new JsonObject { ["command"] = command }))));

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"Read\"}")]
    [InlineData("{\"hook_event_name\":\"PostToolUse\"}")]
    [InlineData("{\"hook_event_name\":\"UserPromptSubmit\"}")]
    [InlineData("{\"hook_event_name\":\"UserPromptSubmit\",\"prompt\":[\"x\"]}")]
    [InlineData("{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"Bash\",\"tool_input\":{}}")]
    [InlineData("{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"Grep\",\"tool_input\":{\"output_mode\":1}}")]
    public void H5_what_cannot_be_read_blocks_with_exit_code_2(string input) => Assert.Equal(2, Hook(Files()).Handle(input).ExitCode);

    [Fact]
    public void H5_a_failing_scan_blocks()
    {
        var hook = new ClaudeCodeHook(Files(), _ => throw new InvalidOperationException("broken"), () => [], Texts);

        Assert.Equal(2, hook.Handle(Prompt("hello")).ExitCode);
        Assert.Equal(2, hook.Handle(Tool("Read", new JsonObject { ["file_path"] = "readme.md" })).ExitCode);
    }

    [Fact]
    public void A_prompt_with_an_attachment_cannot_be_checked()
    {
        var input = new JsonObject { ["hook_event_name"] = "UserPromptSubmit", ["cwd"] = Project, ["prompt"] = "see", ["attachments"] = new JsonArray("image") };

        Assert.Equal("unverifiable", Reason(Hook(Files()).Handle(input.ToJsonString())));
    }

    [Theory]
    [InlineData(@"\\srv\share")]
    [InlineData("")]
    public void A_relative_path_in_a_folder_that_cannot_be_checked_is_refused(string cwd)
    {
        var prompt = new JsonObject { ["hook_event_name"] = "UserPromptSubmit", ["cwd"] = cwd, ["prompt"] = "@people.csv 요약" };

        Assert.Equal("unverifiable", Reason(Hook(Files()).Handle(prompt.ToJsonString())));
    }

    [Theory]
    [InlineData("echo {} > /c/cfg/settings.json")]
    [InlineData("cd /c/cfg && echo {} > settings.json")]
    public void A_settings_folder_chosen_elsewhere_is_protected_in_commands(string command) =>
        Assert.Equal("settings", Reason(Hook(Files()).Handle(Tool("Bash", new JsonObject { ["command"] = command }))));

    [Fact]
    public void Disconnecting_keeps_a_file_mention_setting_the_user_made_and_a_disabled_file_is_not_connected()
    {
        const string mine = """{"env":{"CLAUDE_CODE_DISABLE_FILE_MENTIONS":"1"}}""";

        var after = ClaudeSettings.Disconnect(ClaudeSettings.Connect(mine, Exe))!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(mine), JsonNode.Parse(after)));
        Assert.Equal(ClaudeConnection.HooksDisabled, ClaudeSettings.Inspect("""{"disableAllHooks":true}""", Exe));
        Assert.Null(ClaudeSettings.Connect("""{"disableAllHooks":true}""", Exe));
    }

    private const string Exe = @"C:\Apps\PRIVON\PRIVON.exe";

    [Fact]
    public void H6_connecting_and_disconnecting_leaves_everything_else()
    {
        const string before = """{"env":{"A":"1"},"hooks":{"PreToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"other.exe"}]}]}}""";

        var connected = ClaudeSettings.Connect(before, Exe)!;

        Assert.Equal(ClaudeConnection.Connected, ClaudeSettings.Inspect(connected, Exe));
        Assert.Equal(ClaudeConnection.NeedsRepair, ClaudeSettings.Inspect(connected, @"C:\Old\PRIVON.exe"));
        Assert.Contains("\"onFailure\": \"block\"", connected);
        Assert.Contains("\"CLAUDE_CODE_DISABLE_FILE_MENTIONS\": \"1\"", connected);
        Assert.Equal(ClaudeConnection.NeedsRepair, ClaudeSettings.Inspect(connected.Replace("\"block\"", "\"continue\""), Exe));
        Assert.Equal(ClaudeConnection.NeedsRepair, ClaudeSettings.Inspect(connected.Replace("Read|Write", "Write"), Exe));
        Assert.Equal(ClaudeConnection.HooksDisabled, ClaudeSettings.Inspect("{\"disableAllHooks\":true," + connected.TrimStart()[1..], Exe));
        Assert.Equal(connected, ClaudeSettings.Connect(connected, Exe));
        var after = ClaudeSettings.Disconnect(connected)!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(after)));
        Assert.Equal(ClaudeConnection.NotConnected, ClaudeSettings.Inspect(after, Exe));
    }

    [Theory]
    [InlineData("{ // comment\n}")]
    [InlineData("[1]")]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("{\"hooks\":5}")]
    public void H6_a_file_that_cannot_be_rewritten_safely_is_left_alone(string json) => Assert.Null(ClaudeSettings.Connect(json, Exe));

    [Fact]
    public void P1_and_P2_only_a_checked_text_is_allowed_and_only_for_a_while()
    {
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var ledger = new PasteLedger(() => now);
        ledger.Allow("첫 줄\r\n둘째 줄");

        Assert.True(ledger.IsAllowed(PasteLedger.HashOf("첫 줄\n둘째 줄")));
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("다른 글")));
        ledger.Forbid("첫 줄\n둘째 줄");
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("첫 줄\n둘째 줄")));

        ledger.Allow("x");
        now += PasteLedger.Lifetime + TimeSpan.FromSeconds(1);
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));

        for (int i = 0; i < PasteLedger.Capacity + 1; i++) ledger.Allow($"t{i}");
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("t0")));
        Assert.True(ledger.IsAllowed(PasteLedger.HashOf($"t{PasteLedger.Capacity}")));
    }

    [Fact]
    public void A_change_of_settings_voids_every_earlier_allowance_at_once()
    {
        var settings = "one";
        var ledger = new PasteLedger(() => DateTimeOffset.UnixEpoch, () => settings);
        ledger.Allow("x");
        var taken = ledger.Policy();
        Assert.True(ledger.IsAllowed(PasteLedger.HashOf("x")));

        settings = "two";
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));
        ledger.Allow("y", taken);   // checked under the old settings, recorded after the change
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("y")));

        var unreadable = new PasteLedger(() => DateTimeOffset.UnixEpoch, () => throw new IOException("locked"));
        unreadable.Allow("x");
        Assert.False(unreadable.IsAllowed(PasteLedger.HashOf("x")));
    }

    [Fact]
    public async Task The_relay_gives_no_answer_for_a_frame_that_is_cut_or_too_long()
    {
        var stream = new MemoryStream();
        await HookRelay.WriteAsync(stream, HookRelay.Serialize(HookAnswer.Blocked("why")), default);
        stream.Position = 0;
        Assert.Equal(HookAnswer.Blocked("why"), HookRelay.Deserialize(await HookRelay.ReadAsync(stream, default)));

        await Assert.ThrowsAsync<EndOfStreamException>(() => HookRelay.ReadAsync(new MemoryStream([9, 0, 0, 0, 1]), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => HookRelay.ReadAsync(new MemoryStream([255, 255, 255, 127]), default));
        Assert.Null(HookRelay.Deserialize("{\"ExitCode\":1,\"Stdout\":\"\",\"Stderr\":\"\"}"));
    }
}
