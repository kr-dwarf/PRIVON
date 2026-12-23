using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC IDENTITIES ONLY (PRIVON 0.4.8). One test per row of docs/desktop-target-identity.md: which installation forms of the official ChatGPT and Claude desktop apps the gate
// authorizes, and that everything that only looks like one of them stays unauthorized. The facts are the ones Privon.Windows reports; no process is started and nothing is read
// from the machine.
public sealed class DesktopTargetIdentityMatrixTests
{
    private const string CodexFamily = "OpenAI.Codex_2p2nqsd0c76g0";
    private const string ChatGptClassicFamily = "OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0";
    private const string ClaudeFamily = "Claude_pzs8sxrjxfjjc";
    private const string Anthropic = "Anthropic, PBC";
    private const string DesktopProduct = "Claude"; // the signed product name of the official desktop executable; the command line signs "Claude Code"

    private static ForegroundTargetSnapshot Packaged(
        string processName, string? family, PackageIdentityResolution identity = PackageIdentityResolution.Resolved,
        ExecutableSignatureResolution signature = ExecutableSignatureResolution.NotInspected, string? organization = null, string? product = null) =>
        new(IsResolved: true, ProcessId: 4242, ProcessName: processName, PackageIdentity: identity, PackageFamilyName: family,
            ExecutableSignature: signature, SignerOrganization: organization, SignedProductName: product);

    // What Privon.Windows reports for the official MSIX desktop executable once its signature has been inspected.
    private static ForegroundTargetSnapshot MsixClaude(
        string processName = "claude", string? family = ClaudeFamily, ExecutableSignatureResolution signature = ExecutableSignatureResolution.Trusted,
        string? organization = Anthropic, string? product = DesktopProduct) =>
        Packaged(processName, family, PackageIdentityResolution.Resolved, signature, organization, product);

    private static ForegroundTargetSnapshot Unpackaged(string processName, ExecutableSignatureResolution signature, string? organization, string? product = DesktopProduct) =>
        new(IsResolved: true, ProcessId: 4242, ProcessName: processName, PackageIdentity: PackageIdentityResolution.NoPackage,
            ExecutableSignature: signature, SignerOrganization: organization, SignedProductName: product);

    private static void AssertUnsupportedClaude(ForegroundTargetSnapshot snapshot)
    {
        Assert.Null(TargetGate.Match(snapshot));
        Assert.Equal(TargetGateRejection.ClaudeRequirementsNotMet, TargetGateDiagnosis.Describe(snapshot));
    }

    // ---- supported forms ----

    [Theory]
    [InlineData("claude")]
    [InlineData("Claude")] // the MSIX entry point is app\Claude.exe
    public void ClaudeFromTheMsixPackage_IsClaude(string processName)
    {
        var snapshot = MsixClaude(processName);

        Assert.Equal(SupportedTarget.Claude, TargetGate.Match(snapshot));
        Assert.Equal(TargetGateRejection.None, TargetGateDiagnosis.Describe(snapshot));
    }

    [Fact]
    public void ClaudeUnpackaged_SignedByAnthropic_IsStillClaude() =>
        Assert.Equal(SupportedTarget.Claude, TargetGate.Match(Unpackaged("claude", ExecutableSignatureResolution.Trusted, Anthropic)));

    // 0.4.8 (Controller): the unpackaged form needs the desktop application's signed product name too, and the command line is excluded in both forms.
    [Fact]
    public void TheClaudeCodeCommandLine_IsUnsupported_InBothForms()
    {
        AssertUnsupportedClaude(Unpackaged("claude", ExecutableSignatureResolution.Trusted, Anthropic, product: "Claude Code"));
        AssertUnsupportedClaude(MsixClaude(product: "Claude Code"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("claude")]
    [InlineData("Claude ")]
    [InlineData("Claude Helper")]
    public void AnUnpackagedExecutableThatIsNotTheDesktopApplication_IsUnsupported(string? product) =>
        AssertUnsupportedClaude(Unpackaged("claude", ExecutableSignatureResolution.Trusted, Anthropic, product));

    [Fact]
    public void ChatGptFromTheCodexPackage_IsStillChatGpt_AndNeedsNoSignature() =>
        Assert.Equal(SupportedTarget.ChatGpt, TargetGate.Match(Packaged("ChatGPT", CodexFamily)));

    // ---- the package family name alone is not enough: the running executable must be Anthropic's desktop application ----

    [Theory]
    [InlineData(ExecutableSignatureResolution.NotInspected)]
    [InlineData(ExecutableSignatureResolution.Untrusted)]
    [InlineData(ExecutableSignatureResolution.Unresolved)]
    public void TheClaudePackage_WithoutATrustedSignature_IsUnsupported(ExecutableSignatureResolution signature) =>
        AssertUnsupportedClaude(MsixClaude(signature: signature));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Google LLC")]
    [InlineData("anthropic, pbc")]
    [InlineData(" Anthropic, PBC")]
    [InlineData("Anthropic PBC")]
    public void TheClaudePackage_SignedByAnyoneElse_IsUnsupported(string? organization) =>
        AssertUnsupportedClaude(MsixClaude(organization: organization));

    [Theory]
    [InlineData("Claude Code")] // the command line, run inside the package context
    [InlineData(null)]
    [InlineData("")]            // the package's helper executables carry no version information
    [InlineData("claude")]
    [InlineData("Claude ")]
    [InlineData("Claude Helper")]
    public void AnAnthropicSignedExecutableThatIsNotTheDesktopApplication_IsUnsupported(string? product) =>
        AssertUnsupportedClaude(MsixClaude(product: product));

    // ---- the package family is compared exactly ----

    [Theory]
    [InlineData("claude_pzs8sxrjxfjjc")]          // case
    [InlineData("Claude_pzs8sxrjxfjj")]           // truncated
    [InlineData("Claude_pzs8sxrjxfjjcx")]         // extended
    [InlineData(" Claude_pzs8sxrjxfjjc")]         // whitespace
    [InlineData("Claude_8wekyb3d8bbwe")]          // same package name, another publisher
    [InlineData("Claude.Desktop_pzs8sxrjxfjjc")]  // same publisher, another package
    [InlineData("")]
    [InlineData(null)]
    [InlineData(CodexFamily)]
    public void TheDesktopExecutableInAnyOtherPackage_IsUnsupported(string? family) =>
        AssertUnsupportedClaude(MsixClaude(family: family));

    [Theory]
    [InlineData(PackageIdentityResolution.Unresolved)]
    [InlineData(PackageIdentityResolution.NoPackage)]
    public void TheClaudeFamilyName_CountsOnlyWithAResolvedPackageIdentity(PackageIdentityResolution identity) =>
        Assert.Null(TargetGate.Match(Packaged("claude", ClaudeFamily, identity)));

    [Theory]
    [InlineData("claude-code")]
    [InlineData("Claude Helper")]
    [InlineData("Antigravity")]
    [InlineData("ChatGPT")]
    [InlineData("chrome")]
    public void TheClaudeFacts_DoNotAuthorizeAnotherProcessName(string processName) =>
        Assert.Null(TargetGate.Match(MsixClaude(processName)));

    [Fact]
    public void AnUnresolvedSnapshot_WithEveryClaudeFact_IsUnsupported() =>
        Assert.Null(TargetGate.Match(MsixClaude() with { IsResolved = false }));

    // ---- official but deliberately unsupported ----

    [Theory]
    [InlineData("ChatGPT Classic")]
    [InlineData("ChatGPT")]
    public void ChatGptClassic_IsUnsupported(string processName) =>
        Assert.Null(TargetGate.Match(Packaged(processName, ChatGptClassicFamily)));

    [Fact]
    public void AntigravitySignedByItsPublisher_IsUnsupported() =>
        Assert.Null(TargetGate.Match(Unpackaged("Antigravity", ExecutableSignatureResolution.Trusted, "Google LLC", product: "Antigravity")));
}
