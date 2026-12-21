using System.Diagnostics;
using System.Reflection;
using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC IDENTITIES ONLY (PRIVON 0.4.8). How the facts the packaged Claude rule needs are gathered: which processes get their signature inspected, that a guarded read or
// write re-captures the same facts the authorization used, and that the signed product name comes from the very file that was verified. A Release build of Privon.Windows
// grants this project no internal access (on purpose), so the internal members are reached by reflection; the behaviour that needs a fake source or verifier is tested in
// Privon.Windows.IntegrationTests (DesktopTargetSignatureRecheckTests). The only real object used here is this test process's own executable.
public sealed class DesktopTargetSignaturePathTests
{
    private const string CodexFamily = "OpenAI.Codex_2p2nqsd0c76g0";
    private const string ClaudeFamily = "Claude_pzs8sxrjxfjjc";
    private const string Anthropic = "Anthropic, PBC";

    private static readonly Assembly Windows = typeof(ForegroundTargetSnapshot).Assembly;

    private static T? Call<T>(string type, string method, params object?[] arguments)
    {
        var found = Windows.GetType("Privon.Windows." + type, throwOnError: true)!
            .GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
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

    // ---- the signed product name is read from the verified file ----

    [Fact]
    public void TheSignedProductName_IsReadFromTheFileThatIsHeldOpen()
    {
        string path = Environment.ProcessPath!;
        string expected = FileVersionInfo.GetVersionInfo(path).ProductName!;
        Assert.False(string.IsNullOrEmpty(expected));
        using var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.Equal(expected, Call<string>("Win32ForegroundTargetSource", "ReadSignedProductName", held.SafeFileHandle.DangerousGetHandle(), path));
    }

    // "This file has no product name" is a fact and may be kept with the evidence; "the name could not be read" is not, and is read again next time.
    [Fact]
    public void AFileWithoutAProductName_YieldsAnEmptyName_NotAnUnreadOne()
    {
        string path = Path.Combine(Path.GetTempPath(), "privon-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, [1, 2, 3]);
        try
        {
            using var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            Assert.Equal("", Call<string>("Win32ForegroundTargetSource", "ReadSignedProductName", held.SafeFileHandle.DangerousGetHandle(), path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EvidenceWhoseProductNameCouldNotBeRead_IsNotKept() =>
        Assert.Contains("if (signedProductName is not null)\n                        transferred = TryRetainEvidence(",
            SourceText("Privon.Windows", "Win32ForegroundTargetSource.cs").Replace("\r\n", "\n"), StringComparison.Ordinal);

    [Fact]
    public void AHandleOfAnotherFile_YieldsNoProductName()
    {
        using var held = File.Open(typeof(DesktopTargetSignaturePathTests).Assembly.Location, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.Null(Call<string>("Win32ForegroundTargetSource", "ReadSignedProductName", held.SafeFileHandle.DangerousGetHandle(), Environment.ProcessPath!));
    }
}
