using System.Diagnostics;
using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

// SYNTHETIC IDENTITIES ONLY (PRIVON 0.4.8). The packaged target that needs signature evidence, end to end over a fake source and a fake verifier: the re-check of a guarded
// read or write asks for the same evidence again and compares every fact, and a reused verification reports the same signed product name. No foreground window, no AI
// application and no real package is used; this project runs in the isolated QA account only.
public sealed class DesktopTargetSignatureRecheckTests
{
    private const string Family = "Claude_pzs8sxrjxfjjc";
    private const string Organization = "Anthropic, PBC";

    // A packaged foreground process that reports signature evidence only for the families it was told to inspect, as the real source does.
    private sealed class PackagedSource(string product) : IForegroundTargetSource, IPackagedSignatureInspection
    {
        public List<string> Told { get; } = [];

        public void InspectSignatureFor(string packageFamilyName) => Told.Add(packageFamilyName);

        public nint GetForegroundWindow() => 1;

        public bool TryGetWindowThreadProcessId(nint hwnd, out uint processId)
        {
            processId = 4242;
            return true;
        }

        public bool TryResolveConfirmedForegroundIdentity(
            uint expectedProcessId, out string? processName, out PackageIdentityResolution packageIdentity, out string? packageFamilyName,
            out ExecutableSignatureResolution executableSignature, out string? signerOrganization, out string? signedProductName)
        {
            bool inspected = Told.Contains(Family);
            processName = "claude";
            packageIdentity = PackageIdentityResolution.Resolved;
            packageFamilyName = Family;
            executableSignature = inspected ? ExecutableSignatureResolution.Trusted : ExecutableSignatureResolution.NotInspected;
            signerOrganization = inspected ? Organization : null;
            signedProductName = inspected ? product : null;
            return true;
        }
    }

    private static ForegroundTargetSnapshot Authorized() =>
        new(IsResolved: true, ProcessId: 4242, ProcessName: "claude", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: Family,
            ExecutableSignature: ExecutableSignatureResolution.Trusted, SignerOrganization: Organization, SignedProductName: "Claude");

    [Fact]
    public void ARecheckOfAnAuthorizedPackagedTarget_InspectsItAgain_AndMatches()
    {
        var source = new PackagedSource("Claude");

        Assert.True(ForegroundIdentityCapture.TryRecapture(source, Authorized(), out var current));

        Assert.Contains(Family, source.Told);
        Assert.True(ForegroundIdentityCapture.Matches(current, Authorized()));
    }

    [Fact]
    public void ARecheckThatFindsAnotherSignedProduct_DoesNotMatch()
    {
        var source = new PackagedSource("Claude Code");

        Assert.True(ForegroundIdentityCapture.TryRecapture(source, Authorized(), out var current));

        Assert.False(ForegroundIdentityCapture.Matches(current, Authorized()));
    }

    private sealed class Verdict(ExecutableSignatureResolution result, string? organization) : IExecutableSignatureVerifier
    {
        public int Calls { get; private set; }

        public ExecutableSignatureResolution Verify(nint fileHandle, string imagePath, out string? signerOrganization)
        {
            Calls++;
            signerOrganization = organization;
            return result;
        }
    }

    [Fact]
    public void AReusedVerification_ReportsTheSameSignedProductName()
    {
        string path = Environment.ProcessPath!;
        string expected = FileVersionInfo.GetVersionInfo(path).ProductName!;
        var verifier = new Verdict(ExecutableSignatureResolution.Trusted, Organization);
        using var source = new Win32ForegroundTargetSource(verifier);
        using var process = Process.GetCurrentProcess();

        source.ResolveExecutableSignature(process.Handle, path, out _, out string? first);
        source.ResolveExecutableSignature(process.Handle, path, out _, out string? second);

        Assert.Equal(expected, first);
        Assert.Equal(expected, second);
        Assert.Equal(1, verifier.Calls);
    }

    [Theory]
    [InlineData(ExecutableSignatureResolution.Untrusted)]
    [InlineData(ExecutableSignatureResolution.Unresolved)]
    public void AnExecutableThatIsNotTrusted_ReportsNoProductName(ExecutableSignatureResolution result)
    {
        using var source = new Win32ForegroundTargetSource(new Verdict(result, null));
        using var process = Process.GetCurrentProcess();

        source.ResolveExecutableSignature(process.Handle, Environment.ProcessPath!, out string? organization, out string? product);

        Assert.Null(organization);
        Assert.Null(product);
    }
}
