using Privon.Windows;

namespace Privon.App;

/// <summary>
/// 041-JP-TRIGGER-03 (non-release diagnostic) -- explains, for a snapshot <see cref="TargetGate"/> did not authorize, WHICH condition
/// it failed. A pure function over the snapshot's mechanical facts and the gate's own constants; it is called only for diagnostics, after
/// the real decision was made, and its answer never feeds back into any authorization.
/// </summary>
internal static class TargetGateDiagnosis
{
    public static TargetGateRejection Describe(ForegroundTargetSnapshot snapshot)
    {
        if (TargetGate.Match(snapshot) is not null)
            return TargetGateRejection.None;

        if (!snapshot.IsResolved)
            return TargetGateRejection.Unresolved;

        if (string.Equals(snapshot.ProcessName, TargetGate.SupportedChatGptProcessName, StringComparison.OrdinalIgnoreCase))
        {
            return snapshot.PackageIdentity != PackageIdentityResolution.Resolved
                ? TargetGateRejection.PackageIdentityNotResolved
                : TargetGateRejection.PackageFamilyNotSupported;
        }

        if (string.Equals(snapshot.ProcessName, TargetGate.SupportedClaudeProcessName, StringComparison.OrdinalIgnoreCase))
            return TargetGateRejection.ClaudeRequirementsNotMet;

        return TargetGateRejection.ProcessNameNotSupported;
    }
}
