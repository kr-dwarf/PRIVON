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

    // What the connect screen says about Claude Code versions and attachments is what has been seen, in both languages, and promises nothing more.
    [Fact]
    public void The_connect_question_names_the_versions_tried_and_guarantees_no_attachment_check()
    {
        var before = Ui.Language;
        try
        {
            Ui.Language = UiLanguage.English;
            string english = ConnectionText.ConnectQuestion(@"C:\synthetic\settings.json");
            Ui.Language = UiLanguage.Korean;
            string korean = ConnectionText.ConnectQuestion(@"C:\synthetic\settings.json");

            Assert.Contains("2.1.352 and 2.1.358 blocked them in the same test, but checking of attachments is not guaranteed: do not rely on it.", english);
            Assert.Contains("Needs Claude Code 2.1.352 or later. Versions other than 2.1.352 and 2.1.358 have not been tried and are not guaranteed.", english);
            Assert.Contains("NotebookEdit was seen only up to 2.1.299, which is no longer supported.", english);
            Assert.Contains("MultiEdit and pasting a picture into the interactive screen have not been tried.", english);
            Assert.DoesNotContain("pasted attachments", english);
            Assert.Contains("2.1.352와 2.1.358은 같은 시험에서 차단했지만 첨부 검사는 보장하지 않으니 의존하지 마세요.", korean);
            Assert.Contains("Claude Code 2.1.352 이상이 필요합니다. 2.1.352와 2.1.358 밖의 버전은 시험하지 않았으며 보장하지 않습니다.", korean);
            Assert.Contains("NotebookEdit은 이제 지원하지 않는 2.1.299까지에서만 확인했습니다.", korean);
            Assert.Contains("MultiEdit과 대화 화면에 그림을 직접 붙여 넣는 경우는 시험하지 않았습니다.", korean);
        }
        finally
        {
            Ui.Language = before;
        }
    }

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

            var mark = files.WriteNewFile(path, mine);
            Assert.Throws<IOException>(() => files.WriteNewFile(path, other));
            Assert.Equal(mine, File.ReadAllBytes(path));
            Assert.False(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(other), mark)));   // something else is there
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                Assert.False(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));   // held by another: left
            Assert.True(File.Exists(path));
            Assert.True(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));
            Assert.False(File.Exists(path));
            Assert.True(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));     // already gone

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
        var mark = files.WriteNewFile(path, mine);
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
            Assert.False(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));   // it is there: saying "removed" would be untrue

            var drive = Enumerable.Range('D', 23).Select(c => (char)c + @":\").First(root => !Directory.Exists(root));
            Assert.False(files.DeleteWrittenFile(new WrittenFile(drive + @"gone\a.txt", TextFiles.Sha256(mine), mark)));   // a drive taken out mid-run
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
            var mark = files.WriteNewFile(path, mine);

            // what a scanner or an indexer does: it reads, and lets the file be removed under it
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                Assert.True(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));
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
            var mark = files.WriteNewFile(path, mine);
            Assert.Equal(mine, File.ReadAllBytes(path));
            Assert.True(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));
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
            var mark = files.WriteNewFile(path, mine);
            var theirs = Path.Combine(folder, "theirs.txt");
            File.WriteAllBytes(theirs, mine);   // exists beside ours, so it cannot get our file's identity
            File.Move(theirs, path, overwrite: true);

            Assert.False(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));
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

    [Fact]
    public void On_disk_a_file_whose_ownership_cannot_be_told_is_not_removed()
    {
        var folder = Temp();
        try
        {
            var path = Path.Combine(folder, "a.txt");
            byte[] mine = [1, 2, 3];
            var files = new DiskWorkspaceFiles();
            var mark = files.WriteNewFile(path, mine);
            Assert.NotNull(mark);   // the runner's drive is NTFS

            // without the mark, or with another file's, the same content is not proof
            Assert.False(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), null)));
            Assert.False(files.DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), files.WriteNewFile(path + ".other", mine))));
            Assert.True(File.Exists(path));
            Assert.True(new DiskWorkspaceFiles().DeleteWrittenFile(new WrittenFile(path, TextFiles.Sha256(mine), mark)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("renames a new file over it")]
    [InlineData("deletes it and writes a new one")]
    [InlineData("writes into it")]
    public void What_another_program_writes_while_the_settings_are_replaced_is_never_lost(string how)
    {
        var folder = Temp();
        try
        {
            var path = Path.Combine(folder, "settings.json");
            const string Before = "{\"a\":1}", Ours = "{\"b\":2}", Theirs = "{\"theirs\":3}";
            File.WriteAllText(path, Before);
            bool deleted = false, written = false;
            var settings = new ClaudeSettingsFile(path)
            {
                BeforeSwap = () =>
                {
                    try
                    {
                        if (how.StartsWith("renames", StringComparison.Ordinal))
                        {
                            File.WriteAllText(path + ".theirs", Theirs);
                            File.Move(path + ".theirs", path, overwrite: true);
                        }
                        else
                        {
                            if (how.StartsWith("deletes", StringComparison.Ordinal))
                            {
                                File.Delete(path);
                                deleted = true;
                            }

                            File.WriteAllText(path, Theirs);
                        }

                        written = true;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                },
            };

            try { settings.Write(Ours, Before); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            // Windows either turned the other program away, or what it wrote is what is there
            if (written) Assert.Equal(Theirs, File.ReadAllText(path));
            else if (!deleted) Assert.Equal(Ours, File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(folder, "*.privon-tmp"));
            Assert.Empty(Directory.GetFiles(folder, "*.privon-old"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static readonly SecurityIdentifier Everyone = new(WellKnownSidType.WorldSid, null);

    private static bool Grants(string path) => new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
        .Cast<FileSystemAccessRule>().Any(rule => rule.IdentityReference.Equals(Everyone));

    // a folder everyone may read, holding a settings file only this user may
    private static string PrivateSettingsInAnOpenFolder(string folder)
    {
        var open = new DirectoryInfo(folder).GetAccessControl();
        open.AddAccessRule(new FileSystemAccessRule(
            Everyone, FileSystemRights.Read, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(folder).SetAccessControl(open);
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, "{}");
        var own = new FileSecurity();
        own.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        own.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(own);
        Assert.False(Grants(path));
        return path;
    }

    [Fact]
    public void Neither_the_passing_file_nor_the_earlier_text_is_readable_by_more_than_the_settings_file_was()
    {
        var folder = Temp();
        try
        {
            var path = PrivateSettingsInAnOpenFolder(folder);
            bool? passing = null;
            var settings = new ClaudeSettingsFile(path) { BeforeSwap = () => passing = Grants(Assert.Single(Directory.GetFiles(folder, "*.privon-tmp"))) };

            settings.Write("{\"b\":2}", "{}");

            Assert.False(passing);
            Assert.False(Grants(path));
            Assert.False(Grants(path + ClaudeSettingsFile.BackupSuffix));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_earlier_text_kept_on_another_drive_is_no_more_readable_either()
    {
        var folder = Temp();
        // a settings file kept on a second drive and linked from the settings folder; the hosted runner has such a drive and may make links
        var other = Path.GetPathRoot(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE"));
        if (string.IsNullOrEmpty(other) || string.Equals(other, Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase))
        {
            Assert.Null(Environment.GetEnvironmentVariable("CI"));   // in CI this must really run
            Directory.Delete(folder, recursive: true);
            return;
        }

        var elsewhere = Directory.CreateDirectory(Path.Combine(other, "privon-test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var kept = PrivateSettingsInAnOpenFolder(elsewhere);
            var open = new DirectoryInfo(folder).GetAccessControl();
            open.AddAccessRule(new FileSystemAccessRule(
                Everyone, FileSystemRights.Read, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(folder).SetAccessControl(open);
            var path = Path.Combine(folder, "settings.json");
            File.CreateSymbolicLink(path, kept);

            new ClaudeSettingsFile(path).Write("{\"b\":2}", "{}");

            Assert.Equal("{\"b\":2}", File.ReadAllText(kept));
            Assert.Equal("{}", File.ReadAllText(path + ClaudeSettingsFile.BackupSuffix));
            Assert.False(Grants(path + ClaudeSettingsFile.BackupSuffix));
            Assert.False(Grants(kept));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    // PRE06 review F-1: a change that is reported as refused must not have happened.
    [Fact]
    public void A_file_another_program_wrote_and_still_reads_is_left_where_it_is()
    {
        var folder = Temp();
        FileStream? reader = null;
        try
        {
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, "{\"a\":1}");
            var settings = new ClaudeSettingsFile(path)
            {
                BeforeSwap = () =>
                {
                    File.Delete(path);
                    File.WriteAllText(path, "{\"theirs\":3}");
                    reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                },
            };

            Assert.ThrowsAny<Exception>(() => settings.Write("{\"b\":2}", "{\"a\":1}"));

            Assert.Equal("{\"theirs\":3}", File.ReadAllText(path));
        }
        finally
        {
            reader?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_backup_that_cannot_be_replaced_refuses_the_change_before_anything_changes()
    {
        var folder = Temp();
        FileStream? backup = null, reader = null;
        try
        {
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, "{\"a\":1}");
            File.WriteAllText(path + ClaudeSettingsFile.BackupSuffix, "{}");
            backup = new FileStream(path + ClaudeSettingsFile.BackupSuffix, FileMode.Open, FileAccess.Read, FileShare.Read);
            // and, should the new file get in all the same, something reads it at once (a scanner), so it cannot be taken back
            var settings = new ClaudeSettingsFile(path) { AfterSwap = () => reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) };

            Assert.ThrowsAny<Exception>(() => settings.Write("{\"b\":2}", "{\"a\":1}"));

            Assert.Equal("{\"a\":1}", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(folder, "*.privon-tmp"));
            Assert.Empty(Directory.GetFiles(folder, "*.privon-old"));
        }
        finally
        {
            backup?.Dispose();
            reader?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(250)]     // let go of in a moment: it is put back
    [InlineData(60_000)]  // held on to: the change stands and is said to have happened
    public async Task What_was_swapped_out_by_mistake_is_put_back_or_its_place_is_told(int heldForMilliseconds)
    {
        var folder = Temp();
        FileStream? reader = null;
        Task? release = null;
        try
        {
            var path = Path.Combine(folder, "settings.json");
            const string Before = "{\"a\":1}", Ours = "{\"b\":2}", Theirs = "{\"theirs\":3}";
            File.WriteAllText(path, Before);
            var settings = new ClaudeSettingsFile(path)
            {
                // after the last look: another program puts its own file there and goes on reading it
                AtSwap = () =>
                {
                    File.Delete(path);
                    File.WriteAllText(path, Theirs);
                    reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                },
                AfterSwap = () => release = Task.Delay(heldForMilliseconds).ContinueWith(_ => reader!.Dispose()),
            };

            var thrown = Record.Exception(() => settings.Write(Ours, Before));

            if (heldForMilliseconds < 1000)
            {
                Assert.IsType<IOException>(thrown);
                await release!;
                Assert.Equal(Theirs, File.ReadAllText(path));
            }
            else
            {
                var setAside = Assert.IsType<SettingsSetAsideException>(thrown);
                Assert.Equal(Ours, File.ReadAllText(path));
                reader!.Dispose();
                Assert.Equal(Theirs, File.ReadAllText(setAside.KeptAt));
            }

            Assert.Equal(Before, File.ReadAllText(path + ClaudeSettingsFile.BackupSuffix));
            Assert.Empty(Directory.GetFiles(folder, "*.privon-tmp"));
        }
        finally
        {
            reader?.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }
}
