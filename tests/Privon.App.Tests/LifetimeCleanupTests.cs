using System.Security.Cryptography;
using Privon.App;
using Privon.Connect;

namespace Privon.App.Tests;

// 0.6.0 (docs/lifetime.md §7, T-F1, T-F2) -- what start-up removes of PRIVON's own. Everything is made in a private temporary folder; synthetic data only.
public sealed class LifetimeCleanupTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"privon-lifetime-test-{Guid.NewGuid():N}");
    private static readonly DateTime Now = DateTime.UtcNow;

    public LifetimeCleanupTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* best-effort test cleanup */ }
    }

    private string Log(string name, string firstLine, int daysOld)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, firstLine + Environment.NewLine);
        File.SetLastWriteTimeUtc(path, Now - TimeSpan.FromDays(daysOld));
        return path;
    }

    [Fact]
    public void T_F2_OnlyPrivonsOwnLogsOlderThanSevenDaysAreRemoved()
    {
        var old = Log("privon-diagnostic-20261201-090000.log", "app|monoUs=1|stage=AttemptTerminal", daysOld: 8);
        var recent = Log("privon-diagnostic-20261228-090000.log", "windows|monoUs=1|kind=x", daysOld: 6);
        var otherName = Log("privon-diagnostic-notes.log", "app|monoUs=1|stage=x", daysOld: 30);
        var otherContent = Log("privon-diagnostic-20261101-090000.log", "my own notes", daysOld: 30);
        var empty = Path.Combine(_folder, "privon-diagnostic-20261102-090000.log");
        File.WriteAllText(empty, string.Empty);
        File.SetLastWriteTimeUtc(empty, Now - TimeSpan.FromDays(30));

        Assert.Equal(1, DiagnosticLogCleanup.Run(_folder, Now));

        Assert.False(File.Exists(old));
        Assert.All(new[] { recent, otherName, otherContent, empty }, path => Assert.True(File.Exists(path), path));
    }

    private string Record(CopyRecordStore store, string copyRoot, int daysOld)
    {
        var id = Guid.NewGuid().ToString("N");
        store.Save(new CopyManifest(CopyManifest.CurrentVersion, id, Path.Combine(_folder, "source"), copyRoot, "KRTWMB", []));
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "records", id + ".bin"), Now - TimeSpan.FromDays(daysOld));
        return id;
    }

    [Fact]
    public void T_F1_OnlyTheRecordOfAGoneFolderOnAPresentDriveIsRemovedAfterNinetyDays()
    {
        var store = new CopyRecordStore(Path.Combine(_folder, "records"));
        var existing = Path.Combine(_folder, "copy");
        Directory.CreateDirectory(existing);
        var missingDrive = Enumerable.Range('D', 23).Select(letter => $"{(char)letter}:\\").First(root => !Directory.Exists(root));

        var kept = Record(store, existing, daysOld: 200);
        var young = Record(store, Path.Combine(_folder, "gone-young"), daysOld: 89);
        var unplugged = Record(store, Path.Combine(missingDrive, "copy"), daysOld: 200);
        var abandoned = Record(store, Path.Combine(_folder, "gone"), daysOld: 91);

        Assert.Equal(1, store.DeleteAbandoned(Now));

        var left = store.List().Select(line => line.Id).ToHashSet();
        Assert.Equal(new HashSet<string> { kept, young, unplugged }, left);
        Assert.DoesNotContain(abandoned, left);
    }

    [Fact]
    public void DeletingARecordTouchesNoCopyFolderOrFile()
    {
        var store = new CopyRecordStore(Path.Combine(_folder, "records"));
        var copy = Path.Combine(_folder, "copy");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "file.txt"), "synthetic");
        var id = Record(store, copy, daysOld: 1);
        var other = Record(store, copy, daysOld: 1);

        store.Delete([id]);

        Assert.Equal([other], store.List().Select(line => line.Id));
        Assert.True(File.Exists(Path.Combine(copy, "file.txt")));
    }
}
