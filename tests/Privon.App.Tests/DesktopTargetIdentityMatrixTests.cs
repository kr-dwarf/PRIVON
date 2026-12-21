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

    // What Privon.Windows reports for a packaged process: the package identity, and no signature inspection (it is made for unpackaged processes only).
    private static ForegroundTargetSnapshot Packaged(string processName, string? family, PackageIdentityResolution identity = PackageIdentityResolution.Resolved) =>
        new(IsResolved: true, ProcessId: 4242, ProcessName: processName, PackageIdentity: identity, PackageFamilyName: family);

    private static ForegroundTargetSnapshot Unpackaged(string processName, ExecutableSignatureResolution signature, string? organization) =>
        new(IsResolved: true, ProcessId: 4242, ProcessName: processName, PackageIdentity: PackageIdentityResolution.NoPackage,
            ExecutableSignature: signature, SignerOrganization: organization);

    // ---- supported forms ----

    [Theory]
    [InlineData("claude")]
    [InlineData("Claude")] // the MSIX entry point is app\Claude.exe
    public void ClaudeFromTheMsixPackage_IsClaude(string processName)
    {
        var snapshot = Packaged(processName, ClaudeFamily);

        Assert.Equal(SupportedTarget.Claude, TargetGate.Match(snapshot));
        Assert.Equal(TargetGateRejection.None, TargetGateDiagnosis.Describe(snapshot));
    }

    [Fact]
    public void ClaudeUnpackaged_SignedByAnthropic_IsStillClaude() =>
        Assert.Equal(SupportedTarget.Claude, TargetGate.Match(Unpackaged("claude", ExecutableSignatureResolution.Trusted, Anthropic)));

    [Fact]
    public void ChatGptFromTheCodexPackage_IsStillChatGpt() =>
        Assert.Equal(SupportedTarget.ChatGpt, TargetGate.Match(Packaged("ChatGPT", CodexFamily)));

    // ---- the package family is the whole identity of the packaged form: nothing close to it counts ----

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
    public void ClaudeProcessInAnyOtherPackage_IsUnsupported(string? family)
    {
        var snapshot = Packaged("claude", family);

        Assert.Null(TargetGate.Match(snapshot));
        Assert.Equal(TargetGateRejection.ClaudeRequirementsNotMet, TargetGateDiagnosis.Describe(snapshot));
    }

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
    public void TheClaudeFamily_DoesNotAuthorizeAnotherProcessName(string processName) =>
        Assert.Null(TargetGate.Match(Packaged(processName, ClaudeFamily)));

    [Fact]
    public void AnUnresolvedSnapshot_WithTheClaudeFamily_IsUnsupported() =>
        Assert.Null(TargetGate.Match(Packaged("claude", ClaudeFamily) with { IsResolved = false }));

    // ---- official but deliberately unsupported ----

    [Theory]
    [InlineData("ChatGPT Classic")]
    [InlineData("ChatGPT")]
    public void ChatGptClassic_IsUnsupported(string processName) =>
        Assert.Null(TargetGate.Match(Packaged(processName, ChatGptClassicFamily)));

    [Fact]
    public void AntigravitySignedByItsPublisher_IsUnsupported() =>
        Assert.Null(TargetGate.Match(Unpackaged("Antigravity", ExecutableSignatureResolution.Trusted, "Google LLC")));
}
