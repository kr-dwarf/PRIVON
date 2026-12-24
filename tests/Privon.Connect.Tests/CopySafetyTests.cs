using System.Text;
using Privon.Detection;

namespace Privon.Connect.Tests;

/// <summary>PRE06-02: cleaning up after a failed copy or export touches only what that run wrote, and a folder is judged by where it really is.</summary>
public sealed class CopySafetyTests
{
    private const string Source = @"C:\work\original";
    private const string Copy = @"C:\work\copy";
    private const string Export = @"C:\work\out";
    private const string Phone = "010-0000-4321";
    private const string Foreign = "written by another program";

    private static CopyResult Create(TestWorkspace files, string source = Source, string destination = Copy, IReadOnlyList<string>? known = null) =>
        ProtectedCopy.Create(files, source, destination, TestWorkspace.Scan, ReplacementLanguage.ContractDefault, "BCDFGH", "id-1", known);

    private static TestWorkspace Sample()
    {
        var files = new TestWorkspace();
        files.Add($@"{Source}\a.txt", $"연락처 {Phone} 입니다\r\n");
        files.Add($@"{Source}\sub\b.md", $"전화: {Phone}\n");
        return files;
    }

    // another program puts a file there between the check and the create
    private static void Race(TestWorkspace files, string at) => files.BeforeWrite = path =>
    {
        if (!path.Equals(at, StringComparison.OrdinalIgnoreCase)) return;
        files.BeforeWrite = null;
        files.Add(at, Foreign);
    };

    [Fact]
    public void A_file_another_program_created_first_is_not_removed_by_the_copy()
    {
        var files = Sample();
        Race(files, $@"{Copy}\sub\b.md");

        var result = Create(files);

        Assert.Equal(CopyFailure.WriteFailed, result.Failure);
        Assert.Equal(Foreign, files.Text($@"{Copy}\sub\b.md"));
        Assert.False(files.FileExists($@"{Copy}\a.txt"));
    }

    [Fact]
    public void A_file_another_program_created_first_is_not_removed_by_the_export()
    {
        var files = Sample();
        var manifest = Create(files).Manifest!;
        Race(files, $@"{Export}\sub\b.md");

        var result = ProtectedExport.Run(files, manifest, Export, new ExportOptions(), []);

        Assert.Equal(ExportFailure.WriteFailed, result.Failure);
        Assert.Equal(Foreign, files.Text($@"{Export}\sub\b.md"));
        Assert.False(files.FileExists($@"{Export}\a.txt"));
    }

    [Fact]
    public void A_written_file_that_was_replaced_is_left_and_reported()
    {
        var files = Sample();
        files.BeforeWrite = path =>
        {
            if (!path.EndsWith("b.md", StringComparison.Ordinal)) return;
            files.AddBytes($@"{Copy}\a.txt", Encoding.UTF8.GetBytes(Foreign));   // replaced after PRIVON wrote it
            files.FailOnWrite = path;
        };

        var result = Create(files);

        Assert.Equal((CopyFailure.WriteFailed, 1), (result.Failure, result.NotRemoved));
        Assert.Equal(Foreign, files.Text($@"{Copy}\a.txt"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_link_that_appears_on_the_way_stops_the_run(bool export)
    {
        var files = Sample();
        var manifest = export ? Create(files).Manifest! : null;
        var root = export ? Export : Copy;
        files.BeforeWrite = path =>
        {
            if (path.EndsWith("a.txt", StringComparison.Ordinal)) files.Links.Add($@"{root}\sub");
        };
        files.CreateDirectory($@"{root}\sub");
        // the folder is empty when the run starts, so the run is accepted
        files.ForgetDirectory($@"{root}\sub");

        var failed = export
            ? ProtectedExport.Run(files, manifest!, Export, new ExportOptions(), []).Failure == ExportFailure.WriteFailed
            : Create(files).Failure == CopyFailure.WriteFailed;

        Assert.True(failed);
        Assert.False(files.FileExists($@"{root}\sub\b.md"));
        Assert.False(files.FileExists($@"{root}\a.txt"));
    }

    [Theory]
    [InlineData(@"Z:\copy", @"\\server\share")]   // a mapped network drive
    [InlineData(@"X:\copy", @"C:\work\original")] // a substituted drive that is the original
    public void A_destination_is_judged_by_where_it_really_is(string destination, string real)
    {
        var files = Sample();
        files.CreateDirectory(destination[..3]);
        files.RealLocations[destination[..2] + @"\"] = real;

        Assert.Equal(CopyFailure.FolderNotAllowed, Create(files, destination: destination).Failure);

        var manifest = Create(files).Manifest!;
        Assert.Equal(ExportFailure.FolderNotAllowed, ProtectedExport.Run(files, manifest, destination, new ExportOptions(), []).Failure);
    }

    [Fact]
    public void A_source_on_a_mapped_network_drive_is_refused()
    {
        var files = Sample();
        files.Add(@"Z:\project\a.txt", "x");
        files.RealLocations[@"Z:\"] = @"\\server\share";

        Assert.Equal(CopyFailure.FolderNotAllowed, Create(files, source: @"Z:\project").Failure);
    }

    [Fact]
    public void An_export_has_the_same_total_limit_as_a_copy()
    {
        var files = Sample();
        var manifest = Create(files).Manifest!;
        files.ReportedLengths[$@"{Copy}\a.txt"] = 150L * 1024 * 1024;
        files.ReportedLengths[$@"{Copy}\sub\b.md"] = 150L * 1024 * 1024;

        var result = ProtectedExport.Run(files, manifest, Export, new ExportOptions(), []);

        Assert.Equal(ExportFailure.TooManyFiles, result.Failure);
        Assert.DoesNotContain(files.Files, f => f.StartsWith(Export + @"\", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_part_that_could_not_be_removed_is_reported()
    {
        var files = Sample();
        files.PartialOnWrite = $@"{Copy}\sub\b.md";
        var copy = Create(files);
        Assert.Equal((CopyFailure.WriteFailed, 1), (copy.Failure, copy.NotRemoved));

        files = Sample();
        var manifest = Create(files).Manifest!;
        files.PartialOnWrite = $@"{Export}\a.txt";
        var export = ProtectedExport.Run(files, manifest, Export, new ExportOptions(), []);
        Assert.Equal((ExportFailure.WriteFailed, 1), (export.Failure, export.NotRemoved));
    }
}

/// <summary>PRE06-05: numbers past five digits, a clock set back and settings put back the way they were.</summary>
public sealed class SessionBoundaryConnectTests
{
    [Fact]
    public void A_copy_token_keeps_its_form_past_five_digits() =>
        Assert.Matches(ProtectedCopy.TokenPattern("BCDFGH"), "[전화번호100000-BCDFGH]");

    [Fact]
    public void An_allowance_does_not_come_back_when_the_settings_do()
    {
        var settings = "one";
        var ledger = new PasteLedger(() => DateTimeOffset.UnixEpoch, () => settings);
        ledger.Allow("x");

        settings = "two";
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));
        settings = "one";
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));
    }

    [Fact]
    public void A_clock_set_back_does_not_lengthen_an_allowance()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var ledger = new PasteLedger(() => now);
        ledger.Allow("x");

        now -= TimeSpan.FromHours(1);
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));
        now += TimeSpan.FromHours(1);
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));
    }
}

/// <summary>PRE06 review: a settings file that is briefly unreadable, and a link written the long way to a share.</summary>
public sealed class ReviewFindingTests
{
    [Fact]
    public void One_unreadable_moment_refuses_once_and_forgets_nothing()
    {
        var locked = false;
        var ledger = new PasteLedger(() => DateTimeOffset.UnixEpoch, () => locked ? throw new IOException("saving") : "one");
        ledger.Allow("x");

        locked = true;
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf("x")));
        locked = false;
        Assert.True(ledger.IsAllowed(PasteLedger.HashOf("x")));
    }

    [Theory]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\host\share")]
    [InlineData(@"\??\GLOBALROOT\Device\LanmanRedirector\host\share")]
    [InlineData(@"GLOBALROOT\Device\Mup\host\share")]
    [InlineData(@"UNC\host\share")]
    [InlineData(@"Global\UNC\host\share")]
    public void A_link_to_a_device_path_is_refused_without_being_opened(string target)
    {
        const string link = @"C:\work\original\shared";
        var files = new TestWorkspace();
        files.Add(link + @"\notes.txt", "behind the link");
        files.Links.Add(link);
        files.LinkTargets[link] = target;
        var texts = new HookTexts("prompt", "file", "unverifiable", "token", "settings", "cannot");

        var answer = new ClaudeCodeHook(files, TestWorkspace.Scan, () => [], texts).Handle(new System.Text.Json.Nodes.JsonObject
        {
            ["hook_event_name"] = "PreToolUse", ["cwd"] = @"C:\work\original", ["tool_name"] = "Read",
            ["tool_input"] = new System.Text.Json.Nodes.JsonObject { ["file_path"] = "shared/notes.txt" },
        }.ToJsonString());

        Assert.NotEqual("", answer.Stdout + answer.Stderr);
        Assert.Empty(files.Opened);
    }
}

/// <summary>PRE06 re-review: nothing behind a link is asked about before the link is judged, and a file that has a device's name.</summary>
public sealed class LinkOrderAndDeviceNameTests
{
    private const string Project = @"C:\work\original";

    private static HookAnswer Run(TestWorkspace files, string tool, System.Text.Json.Nodes.JsonObject input) =>
        new ClaudeCodeHook(files, TestWorkspace.Scan, () => [], new HookTexts("prompt", "file", "unverifiable", "token", "settings", "cannot"))
            .Handle(new System.Text.Json.Nodes.JsonObject
            {
                ["hook_event_name"] = "PreToolUse", ["cwd"] = Project, ["tool_name"] = tool, ["tool_input"] = input,
            }.ToJsonString());

    [Theory]
    [InlineData("Read", "shared/sub/notes.txt")]
    [InlineData("Write", "shared/new.txt")]
    [InlineData("Grep", "shared")]
    public void Nothing_behind_a_link_to_a_share_is_asked_about(string tool, string path)
    {
        const string link = Project + @"\shared";
        var files = new TestWorkspace { Watched = link };
        files.Add(link + @"\sub\notes.txt", "behind the link");
        files.Links.Add(link);
        files.LinkTargets[link] = @"\\host\share";

        var answer = Run(files, tool, new System.Text.Json.Nodes.JsonObject
        {
            ["file_path"] = path, ["path"] = path, ["output_mode"] = "content", ["content"] = "x",
        });

        Assert.NotEqual("", answer.Stdout + answer.Stderr);
        Assert.Empty(files.PastWatched);
    }

    [Fact]
    public void A_folder_holding_a_file_with_a_device_name_is_not_called_clean()
    {
        var files = new TestWorkspace();
        files.Add(Project + @"\sub\nul", "nothing to find here");

        var answer = Run(files, "Grep", new System.Text.Json.Nodes.JsonObject { ["path"] = "sub", ["output_mode"] = "content" });

        Assert.Contains("unverifiable", answer.Stdout);
    }

    [Theory]
    [InlineData("aux")]
    [InlineData("con")]
    public void A_name_is_left_out_only_where_Windows_reads_it_as_a_device(string name)
    {
        var files = new TestWorkspace();
        files.Add(Project + @"\" + name + @"\a.txt", "plain");

        var result = ProtectedCopy.Create(files, Project, @"C:\work\copy", TestWorkspace.Scan, Privon.Detection.ReplacementLanguage.ContractDefault, "BCDFGH", "id-1");

        // Windows versions differ: what an ordinary path reaches is what decides
        var device = Path.GetFullPath(Project + @"\" + name).StartsWith(@"\\.\", StringComparison.Ordinal);
        Assert.Equal(device ? 0 : 1, result.FilesCopied);
    }

    [Fact]
    public void A_relative_link_into_a_folder_called_Device_is_an_ordinary_link()
    {
        var files = new TestWorkspace();
        files.Add(Project + @"\latest\a.txt", "nothing here");
        files.Links.Add(Project + @"\latest");
        files.LinkTargets[Project + @"\latest"] = @"Device\v2";
        files.Add(Project + @"\Device\v2\a.txt", "nothing here");

        var answer = Run(files, "Read", new System.Text.Json.Nodes.JsonObject { ["file_path"] = "latest/a.txt" });

        Assert.Equal("", answer.Stdout + answer.Stderr);
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("NUL")]
    public void A_file_with_a_device_name_is_left_out_of_a_copy_instead_of_failing_it(string name)
    {
        var files = new TestWorkspace();
        files.Add(Project + @"\a.txt", "plain");
        files.Add(Project + @"\" + name, "plain");

        var result = ProtectedCopy.Create(files, Project, @"C:\work\copy", TestWorkspace.Scan, Privon.Detection.ReplacementLanguage.ContractDefault, "BCDFGH", "id-1");

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.FilesCopied);
        Assert.Equal(1, result.Skipped.Values.Sum());
    }
}

/// <summary>PRE06-02: ownership that cannot be told is no ownership, whatever the content says.</summary>
public sealed class OwnershipTests
{
    private const string Source = @"C:\work\original";
    private const string Copy = @"C:\work\copy";

    private static TestWorkspace Sample()
    {
        var files = new TestWorkspace();
        files.Add(Source + @"\a.txt", "first");
        files.Add(Source + @"\b.txt", "second");
        return files;
    }

    private static CopyResult Create(TestWorkspace files) =>
        ProtectedCopy.Create(files, Source, Copy, TestWorkspace.Scan, Privon.Detection.ReplacementLanguage.ContractDefault, "BCDFGH", "id-1");

    [Fact]
    public void Where_files_cannot_be_told_apart_nothing_written_is_removed_and_it_is_said()
    {
        var files = Sample();
        files.GivesNoMarks = true;
        files.FailOnWrite = Copy + @"\b.txt";

        var result = Create(files);

        Assert.Equal((CopyFailure.WriteFailed, 1), (result.Failure, result.NotRemoved));
        Assert.True(files.FileExists(Copy + @"\a.txt"));
    }

    [Fact]
    public void Another_file_with_the_same_content_is_left()
    {
        var files = Sample();
        files.BeforeWrite = path =>
        {
            if (!path.EndsWith("b.txt", StringComparison.Ordinal)) return;
            files.Add(Copy + @"\a.txt", "first");   // replaced by another program's file that says the same
            files.FailOnWrite = path;
        };

        var result = Create(files);

        Assert.Equal((CopyFailure.WriteFailed, 1), (result.Failure, result.NotRemoved));
        Assert.True(files.FileExists(Copy + @"\a.txt"));
    }
}
