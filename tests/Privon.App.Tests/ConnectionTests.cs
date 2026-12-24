using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Privon.Browser;
using Privon.Connect;
using Privon.Core;
using Privon.Detection;
using Privon.Storage;
using Privon.Windows;

namespace Privon.App.Tests;

/// <summary>0.5.1 app connections (docs/app-connections.md). Every value is made up. No composition is started here: a temporary folder, DPAPI and a
/// private named pipe only.</summary>
public sealed class ConnectionTests
{
    private const string Phone = "010-0000-4321";
    private const string Secret = "password=Zq7vN2rTk9wLm4Xs";

    private static ClipboardPrivacyProcessor Processor(ProtectionCategorySettings? settings = null, PasteLedger? ledger = null) =>
        new(new FakeTrustExceptionProvider(), settings is null ? null : new FakeProtectionCategorySettingsProvider(settings)) { PasteLedger = ledger };

    private static string Temp() => Directory.CreateTempSubdirectory("privon-connect-").FullName;

    [Fact]
    public void A_connection_protects_what_the_policy_protects_or_would_ask_about()
    {
        var found = Processor().FindSensitive($"전화 {Phone}\n{Secret}");

        Assert.Contains(found, d => d.Candidate.Candidate.PiiType == PiiType.Phone);
        Assert.Contains(found, d => d.Candidate.Candidate.RiskLevel == RiskLevel.Level3);
        Assert.Empty(Processor(ProtectionCategorySettings.AllOn with { PhoneEnabled = false }).FindSensitive($"전화 {Phone}"));
        Assert.Empty(Processor().FindSensitive("nothing here"));
    }

    [Fact]
    public void Only_a_checked_or_written_text_may_be_pasted()
    {
        var ledger = new PasteLedger(() => DateTimeOffset.UnixEpoch);
        var processor = Processor(ledger: ledger);
        var target = new ForegroundTargetSnapshot(true, 1, "ChatGPT", PackageIdentityResolution.Resolved, "OpenAI.Codex_2p2nqsd0c76g0");

        processor.Process(target, new ClipboardTextSnapshot(1, true, "nothing here"));
        var outcome = processor.Process(target, new ClipboardTextSnapshot(2, true, $"전화 {Phone}"));

        Assert.True(ledger.IsAllowed(PasteLedger.HashOf("nothing here")));
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf($"전화 {Phone}")));
        var plan = outcome.WritePlan!;
        Assert.False(ledger.IsAllowed(PasteLedger.HashOf(plan.ReplacementText)));
        plan.Confirmed!();
        Assert.True(ledger.IsAllowed(PasteLedger.HashOf(plan.ReplacementText)));
    }

    [Fact]
    public void Paste_messages_round_trip_and_anything_else_in_them_is_refused()
    {
        var hash = new string('a', 64);
        var check = new WebProtocolMessage(WebProtocolMessageType.PasteCheck, null, null, null, null, null) { Id = "p1", Hash = hash };
        Assert.Equal(WebFrameEncodeStatus.Ok, WebFrameEncoder.Encode(check, out var frame));
        Assert.Equal(WebFrameDecodeStatus.Ok, WebFrameDecoder.Decode(frame!, out var decoded));
        Assert.Equal((WebProtocolMessageType.PasteCheck, "p1", hash), (decoded.Type, decoded.Id, decoded.Hash));

        var verdict = new WebProtocolMessage(WebProtocolMessageType.PasteVerdict, null, null, null, null, null) { Id = "p1", Allowed = false };
        Assert.Equal(WebFrameEncodeStatus.Ok, WebFrameEncoder.Encode(verdict, out frame));
        Assert.Equal(WebFrameDecodeStatus.Ok, WebFrameDecoder.Decode(frame!, out decoded));
        Assert.False(decoded.Allowed);

        foreach (var payload in new[]
        {
            $"{{\"v\":1,\"type\":\"PasteCheck\",\"id\":\"p1\",\"hash\":\"{hash}\",\"text\":\"x\"}}",
            "{\"v\":1,\"type\":\"PasteCheck\",\"id\":\"p1\",\"hash\":\"ABC\"}",
            $"{{\"v\":1,\"type\":\"PasteCheck\",\"id\":\"p 1\",\"hash\":\"{hash}\"}}",
            "{\"v\":1,\"type\":\"PasteCheck\",\"id\":\"p1\"}",
        })
        {
            var body = Encoding.UTF8.GetBytes(payload);
            Assert.NotEqual(WebFrameDecodeStatus.Ok, WebFrameDecoder.Decode([.. BitConverter.GetBytes(body.Length), .. body], out _));
        }

        Assert.NotEqual(WebFrameEncodeStatus.Ok, WebFrameEncoder.Encode(check with { Nonce = "x" }, out _));
        Assert.NotEqual(WebFrameEncodeStatus.Ok, WebFrameEncoder.Encode(new WebProtocolMessage(WebProtocolMessageType.Hello, null, null, null, null, null) { Id = "p1" }, out _));
    }

    private static (int Code, string Out, string Error) RunHook(string input, string? pipe, params string[] args)
    {
        var output = new MemoryStream();
        var error = new MemoryStream();
        int code = HookClient.Run(args.Length == 0 ? ["--hook", "claude-code"] : args, new MemoryStream(Encoding.UTF8.GetBytes(input)), output, error, pipe);
        return (code, Encoding.UTF8.GetString(output.ToArray()), Encoding.UTF8.GetString(error.ToArray()));
    }

    [Fact]
    public void The_hook_program_blocks_when_it_cannot_ask_and_passes_the_answer_on_when_it_can()
    {
        var name = "PRIVON.hook.test." + Guid.NewGuid().ToString("N");

        Assert.Equal(2, RunHook("{}", name).Code);                              // nobody is listening
        Assert.Equal(2, RunHook("{}", null).Code);
        Assert.Equal(2, RunHook("{}", name, "--hook", "other").Code);

        using var server = HookPipeServer.StartOrNull(name, input => input == "{\"a\":1}" ? new HookAnswer(0, "answer", "") : throw new InvalidOperationException())!;
        Assert.Equal((0, "answer", ""), RunHook("{\"a\":1}", name));
        Assert.Equal((0, "answer", ""), RunHook("{\"a\":1}", name));
        Assert.Equal(2, RunHook("boom", name).Code);                            // the server gives no answer
    }

    [Fact]
    public void The_copy_record_is_sealed_and_a_damaged_one_is_not_used()
    {
        var folder = Temp();
        try
        {
            var store = new CopyRecordStore(folder);
            var manifest = new CopyManifest(CopyManifest.CurrentVersion, "one", @"C:\work\original", @"C:\work\copy", "BCDFGH",
                [new ManifestFile("a.txt", new string('0', 64), [new ManifestToken("[전화번호1-BCDFGH]", 0, 13, PiiType.Phone, RiskLevel.Level2)])]);

            store.Save(manifest);

            Assert.Equal(manifest.CopyRoot, Assert.Single(store.LoadAll()).CopyRoot);
            Assert.DoesNotContain("original", Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder, "one.bin"))));
            File.WriteAllBytes(Path.Combine(folder, "one.bin"), [1, 2, 3]);
            Assert.Empty(store.LoadAll());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_copy_made_on_disk_exports_back_and_the_settings_file_keeps_its_earlier_text()
    {
        var folder = Temp();
        try
        {
            var source = Directory.CreateDirectory(Path.Combine(folder, "original")).FullName;
            File.WriteAllText(Path.Combine(source, "a.txt"), $"전화 {Phone}\r\n", Encoding.UTF8);
            var exe = Path.Combine(folder, "PRIVON.exe");
            var settings = Path.Combine(folder, "claude", "settings.json");
            var service = new ConnectionService(
                Processor().FindSensitive, () => ReplacementLanguage.ContractDefault, new DiskWorkspaceFiles(),
                new CopyRecordStore(Path.Combine(folder, "records")), new ClaudeSettingsFile(settings), exe);

            var copy = service.CreateCopy(source, Path.Combine(folder, "copy"));
            var export = service.Export(copy.Manifest!, Path.Combine(folder, "out"), new ExportOptions());

            Assert.True(copy.Succeeded && export.Succeeded);
            Assert.DoesNotContain(Phone, File.ReadAllText(Path.Combine(folder, "copy", "a.txt")));
            Assert.Equal(File.ReadAllBytes(Path.Combine(source, "a.txt")), File.ReadAllBytes(Path.Combine(folder, "out", "a.txt")));

            Assert.True(service.ConnectClaude());
            Assert.Equal(ClaudeConnection.Connected, service.ClaudeState());
            var first = File.ReadAllText(settings);
            Assert.True(service.DisconnectClaude());
            Assert.Equal(first, File.ReadAllText(settings + ClaudeSettingsFile.BackupSuffix));
            Assert.Equal(ClaudeConnection.NotConnected, service.ClaudeState());

            var blocked = service.AnswerHook($"{{\"hook_event_name\":\"UserPromptSubmit\",\"cwd\":\"\",\"prompt\":\"{Phone}\"}}");
            Assert.Contains("\"decision\":\"block\"", blocked.Stdout);
            Assert.DoesNotContain(Phone, blocked.Stdout + blocked.Stderr);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void On_disk_only_what_was_written_is_removed_and_nothing_is_written_through_a_link()
    {
        var folder = Temp();
        try
        {
            var files = new DiskWorkspaceFiles();
            var path = Path.Combine(folder, "a.txt");
            byte[] mine = [1, 2, 3], other = [4, 5];

            files.WriteNewFile(path, mine);
            Assert.Throws<IOException>(() => files.WriteNewFile(path, other));
            Assert.Equal(mine, File.ReadAllBytes(path));
            Assert.False(files.DeleteWrittenFile(path, TextFiles.Sha256(other)));   // something else is there
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                Assert.False(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));   // held by another: left
            Assert.True(File.Exists(path));
            Assert.True(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));
            Assert.False(File.Exists(path));
            Assert.True(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));     // already gone

            // a junction needs no extra right; what is asked for through it is refused and nothing lands behind it
            var target = Directory.CreateDirectory(Path.Combine(folder, "elsewhere")).FullName;
            var link = Path.Combine(folder, "link");
            using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!)
                mklink.WaitForExit();
            Assert.True(Directory.Exists(link));

            Assert.Throws<IOException>(() => files.WriteNewFile(Path.Combine(link, "b.txt"), mine));
            Assert.Empty(Directory.EnumerateFiles(target));
            Assert.Equal(Path.Combine(files.PhysicalPath(target), "new", "c.txt"), files.PhysicalPath(Path.Combine(link, "new", "c.txt")), ignoreCase: true);
            Assert.False(PathRules.IsPlainLocal(files, Path.Combine(link, "new")));
            Assert.True(PathRules.IsPlainLocal(files, Path.Combine(folder, "new")));
            Directory.Delete(link);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_settings_file_is_not_replaced_when_it_changed_and_keeps_its_access_rights()
    {
        var folder = Temp();
        try
        {
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, "{\"a\":1}");
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            var rights = new FileInfo(path).GetAccessControl();
            rights.AddAccessRule(new FileSystemAccessRule(everyone, FileSystemRights.ReadPermissions, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(rights);
            bool HasRule(string at) => new FileInfo(at).GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(everyone));

            var settings = new ClaudeSettingsFile(path);
            Assert.Throws<IOException>(() => settings.Write("{}", "{\"a\":0}"));   // somebody else wrote since it was read
            Assert.Equal("{\"a\":1}", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(folder));

            settings.Write("{\"b\":2}", "{\"a\":1}");
            Assert.Equal("{\"b\":2}", File.ReadAllText(path));
            Assert.Equal("{\"a\":1}", File.ReadAllText(path + ClaudeSettingsFile.BackupSuffix));
            Assert.True(HasRule(path) && HasRule(path + ClaudeSettingsFile.BackupSuffix));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void On_disk_what_is_there_is_told_apart_from_a_name_that_cannot_be()
    {
        var folder = Temp();
        try
        {
            var files = new DiskWorkspaceFiles();
            File.WriteAllText(Path.Combine(folder, "a.txt"), "x");

            Assert.Equal(PathState.File, files.State(Path.Combine(folder, "a.txt")));
            Assert.Equal(PathState.Directory, files.State(folder));
            foreach (var name in new[] { "no.txt", @"no\no.txt", "name:", "a<b", @"a.txt\under" })
                Assert.Equal(PathState.Missing, files.State(Path.Combine(folder, name)));
            Assert.Null(files.LinkTarget(Path.Combine(folder, "a.txt")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void On_disk_a_file_that_cannot_be_looked_at_is_reported_as_left()
    {
        var folder = Temp();
        var files = new DiskWorkspaceFiles();
        byte[] mine = [1, 2, 3];
        var inside = Directory.CreateDirectory(Path.Combine(folder, "locked")).FullName;
        var path = Path.Combine(inside, "a.txt");
        files.WriteNewFile(path, mine);
        var me = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(me, FileSystemRights.ReadData | FileSystemRights.ReadAttributes, AccessControlType.Deny);
        void Change(Action<FileSystemSecurity> change)
        {
            var file = new FileInfo(path).GetAccessControl();
            change(file);
            new FileInfo(path).SetAccessControl((FileSecurity)file);
            var directory = new DirectoryInfo(inside).GetAccessControl();
            change(directory);
            new DirectoryInfo(inside).SetAccessControl((DirectorySecurity)directory);
        }

        try
        {
            Change(rights => rights.AddAccessRule(deny));
            Assert.False(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));   // it is there: saying "removed" would be untrue

            var drive = Enumerable.Range('D', 23).Select(c => (char)c + @":\").First(root => !Directory.Exists(root));
            Assert.False(files.DeleteWrittenFile(drive + @"gone\a.txt", TextFiles.Sha256(mine)));   // a drive taken out mid-run
        }
        finally
        {
            Change(rights => rights.RemoveAccessRule(deny));
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void On_disk_a_reader_that_allows_removal_does_not_keep_the_file()
    {
        var folder = Temp();
        try
        {
            var files = new DiskWorkspaceFiles();
            var path = Path.Combine(folder, "a.txt");
            byte[] mine = [1, 2, 3];
            files.WriteNewFile(path, mine);

            // what a scanner or an indexer does: it reads, and lets the file be removed under it
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                Assert.True(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));
            Assert.False(File.Exists(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void On_disk_a_path_past_260_characters_is_written_and_removed()
    {
        var folder = Temp();
        try
        {
            var files = new DiskWorkspaceFiles();
            var deep = folder;
            while (deep.Length < 300) deep = Path.Combine(deep, new string('d', 40));
            Directory.CreateDirectory(deep);
            var path = Path.Combine(deep, "a.txt");
            byte[] mine = [1, 2, 3];

            // a machine that allows long paths passes without it, so the literal form is checked too
            Assert.Equal(@"\\?\" + path, DiskHandles.Extended(path));
            Assert.Equal(@"\\?\UNC\host\share\a", DiskHandles.Extended(@"\\host\share\a"));
            Assert.True(PathRules.IsPlainLocal(files, deep));
            files.WriteNewFile(path, mine);
            Assert.Equal(mine, File.ReadAllBytes(path));
            Assert.True(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));
            Assert.False(File.Exists(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void On_disk_another_file_with_the_same_content_is_not_the_one_that_was_written()
    {
        var folder = Temp();
        try
        {
            var files = new DiskWorkspaceFiles();
            var path = Path.Combine(folder, "a.txt");
            byte[] mine = [1, 2, 3];
            files.WriteNewFile(path, mine);
            var theirs = Path.Combine(folder, "theirs.txt");
            File.WriteAllBytes(theirs, mine);   // exists beside ours, so it cannot get our file's identity
            File.Move(theirs, path, overwrite: true);

            Assert.False(files.DeleteWrittenFile(path, TextFiles.Sha256(mine)));
            Assert.True(File.Exists(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_settings_file_put_back_to_what_it_was_still_gives_another_stamp()
    {
        var folder = Temp();
        try
        {
            var path = Path.Combine(folder, "settings.bin");
            File.WriteAllBytes(path, [1, 2, 3]);
            var first = PrivonAppComposition.PolicyStamp(folder, 0);
            Assert.Equal(first, PrivonAppComposition.PolicyStamp(folder, 0));
            Assert.NotEqual(first, PrivonAppComposition.PolicyStamp(folder, 1));

            File.WriteAllBytes(path, [1, 2, 3]);
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(1));
            Assert.NotEqual(first, PrivonAppComposition.PolicyStamp(folder, 0));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
