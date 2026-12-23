using System.Diagnostics;
using System.Reflection;
using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC IDENTITIES ONLY (PRIVON 0.4.8). How the facts the packaged Claude rule needs are gathered: which processes get their signature inspected, that a guarded read or
// write re-captures the same facts the authorization used, and that the signed product name comes from the very file that was verified. A Release build of Privon.Windows
// grants this project no internal access (on purpose), so the internal members are reached by reflection; the behaviour that needs a fake source or verifier is tested in
// Privon.Windows.IntegrationTests (DesktopTargetSignatureRecheckTests). The only real objects used here are this test process's own
// executable and small temporary files of synthetic bytes.
public sealed class DesktopTargetSignaturePathTests
{
    private const string CodexFamily = "OpenAI.Codex_2p2nqsd0c76g0";
    private const string ClaudeFamily = "Claude_pzs8sxrjxfjjc";
    private const string Anthropic = "Anthropic, PBC";

    private static readonly Assembly Windows = typeof(ForegroundTargetSnapshot).Assembly;

    private static T? Call<T>(string type, string method, params object?[] arguments)
    {
        var found = Windows.GetType("Privon.Windows." + type, throwOnError: true)!
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .SingleOrDefault(m => m.Name == method && m.GetParameters().Length == arguments.Length);
        Assert.True(found is not null, $"{type}.{method} does not exist");
        return (T?)found!.Invoke(null, arguments);
    }

    private static ForegroundTargetSnapshot Authorized(string family = ClaudeFamily) =>
        new(IsResolved: true, ProcessId: 4242, ProcessName: "claude", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: family,
            ExecutableSignature: ExecutableSignatureResolution.Trusted, SignerOrganization: Anthropic, SignedProductName: "Claude");

    private static string SourceText(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PRIVON.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, "src", .. parts]));
    }

    // ---- which processes are inspected ----

    [Theory]
    [InlineData(PackageIdentityResolution.NoPackage, null, true)]
    [InlineData(PackageIdentityResolution.Resolved, ClaudeFamily, true)]
    [InlineData(PackageIdentityResolution.Resolved, CodexFamily, false)]   // ChatGPT is authorized by its package alone and pays no verification
    [InlineData(PackageIdentityResolution.Resolved, "claude_pzs8sxrjxfjjc", false)]
    [InlineData(PackageIdentityResolution.Resolved, null, false)]
    [InlineData(PackageIdentityResolution.Unresolved, ClaudeFamily, false)] // not inspected, so it can never be authorized
    public void SignatureInspection_IsForUnpackagedProcessesAndTheNamedPackagesOnly(PackageIdentityResolution identity, string? family, bool expected) =>
        Assert.Equal(expected, Call<bool>("Win32ForegroundTargetSource", "RequiresSignatureInspection",
            identity, family, new HashSet<string>(StringComparer.Ordinal) { ClaudeFamily }));

    [Fact]
    public void TheProductInspector_InspectsTheClaudePackage_AndNotTheChatGptPackage()
    {
        using var inspector = ForegroundTargetInspector.WithPackagedSignatureInspection(TargetGate.PackageFamiliesRequiringSignature);
        var inspects = typeof(ForegroundTargetInspector).GetMethod("InspectsPackageFamily", BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.True((bool)inspects.Invoke(inspector, [ClaudeFamily])!);
        Assert.False((bool)inspects.Invoke(inspector, [CodexFamily])!);
        Assert.Equal([ClaudeFamily], TargetGate.PackageFamiliesRequiringSignature);
    }

    [Fact]
    public void TheAppCapturesItsTarget_WithThatInspector() =>
        Assert.Contains("ForegroundTargetInspector.WithPackagedSignatureInspection(TargetGate.PackageFamiliesRequiringSignature)",
            SourceText("Privon.App", "ForegroundTargetCapture.cs"), StringComparison.Ordinal);

    // ---- the re-check before a guarded read or write applies the same contract ----

    [Fact]
    public void ARecheck_InspectsThePackageOfATargetAuthorizedWithSignatureEvidence_AndOfNoOther()
    {
        Assert.Equal(ClaudeFamily, Call<string>("ForegroundIdentityCapture", "FamilyToReinspect", Authorized()));
        Assert.Null(Call<string>("ForegroundIdentityCapture", "FamilyToReinspect", new ForegroundTargetSnapshot(
            IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: CodexFamily)));
        Assert.Null(Call<string>("ForegroundIdentityCapture", "FamilyToReinspect",
            Authorized() with { PackageIdentity = PackageIdentityResolution.NoPackage, PackageFamilyName = null }));
    }

    [Theory]
    [InlineData("Privon.Windows", "ClipboardChangeMonitor.cs")]
    [InlineData("Privon.Windows", "ComposerTextReader.cs")]
    public void BothGuardedPaths_RecaptureThroughThatContract(string project, string file)
    {
        string source = SourceText(project, file);

        Assert.Contains("ForegroundIdentityCapture.TryRecapture(_foregroundSource, expected, out var current)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ForegroundIdentityCapture.TryCapture(_foregroundSource", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Claude Code")]
    [InlineData("claude")]
    public void TwoSnapshotsThatDifferOnlyInTheSignedProduct_DoNotMatch(string? product) =>
        Assert.False(Call<bool>("ForegroundIdentityCapture", "Matches", Authorized() with { SignedProductName = product }, Authorized()));

    // ---- the signed product name is read from INSIDE the verified file ----

    private static string? ProductNameOf(byte[] file)
    {
        string path = Path.Combine(Path.GetTempPath(), "privon-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, file);
        try
        {
            using var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Call<string>("Win32ForegroundTargetSource", "ReadSignedProductName", held.SafeFileHandle.DangerousGetHandle());
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Version strings from the resource loader may come from an unsigned .mui file beside the executable; only the bytes of the verified file count.
    [Fact]
    public void TheResourceLoaderIsNotAsked_SoAnExternalMuiFileCannotName()
    {
        string source = SourceText("Privon.Windows", "Win32ForegroundTargetSource.cs");

        Assert.DoesNotContain("FileVersionInfo", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetFileVersionInfo", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Claude")]
    [InlineData("Claude Code")]
    public void TheProductName_IsTheOneInTheFilesVersionResource(string product) =>
        Assert.Equal(product, ProductNameOf(SyntheticPe.WithVersionResource([product])));

    [Fact]
    public void TablesThatAgree_GiveThatName() =>
        Assert.Equal("Claude", ProductNameOf(SyntheticPe.WithVersionResource(["Claude", "Claude"])));

    [Fact]
    public void TablesThatDisagree_GiveNoName() =>
        Assert.Equal("", ProductNameOf(SyntheticPe.WithVersionResource(["Claude", "Claude Code"])));

    [Fact]
    public void AResourceThatReachesIntoTheUnhashedCertificateTable_GivesNoName() =>
        Assert.Equal("", ProductNameOf(SyntheticPe.WithVersionResource(["Claude"], certificateCoversResource: true)));

    // A real executable has a handful of version resources. The walk is bounded, so a file that names one over and over cannot make the check read without end.
    [Fact]
    public void AFewEntries_AreRead() =>
        Assert.Equal("Claude", ProductNameOf(SyntheticPe.WithVersionResource(["Claude"], versionEntries: 40)));

    [Fact]
    public void AWalkThatExceedsItsReadBudget_GivesNoName() =>
        Assert.Equal("", ProductNameOf(SyntheticPe.WithVersionResource(["Claude"], versionEntries: 200)));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(64)]
    [InlineData(300)]
    [InlineData(600)]
    public void ATruncatedOrForeignFile_GivesNoName_AndThrowsNothing(int length) =>
        Assert.Equal("", ProductNameOf(SyntheticPe.WithVersionResource(["Claude"]).Take(length).ToArray()));

    // "This file has no product name" is a fact about its bytes and may be kept with the evidence; "the file could not be read" is not, and is read again next time.
    [Fact]
    public void EvidenceWhoseProductNameCouldNotBeRead_IsNotKept() =>
        Assert.Contains("if (signedProductName is not null)\n                        transferred = TryRetainEvidence(",
            SourceText("Privon.Windows", "Win32ForegroundTargetSource.cs").Replace("\r\n", "\n"), StringComparison.Ordinal);

    [Fact]
    public void ThisProcesssExecutable_ReportsTheSameNameAsItsOwnResources()
    {
        string path = Environment.ProcessPath!;
        using var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.Equal(FileVersionInfo.GetVersionInfo(path).ProductName,
            Call<string>("Win32ForegroundTargetSource", "ReadSignedProductName", held.SafeFileHandle.DangerousGetHandle()));
    }
}
