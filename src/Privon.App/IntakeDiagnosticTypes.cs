using Privon.Windows;

namespace Privon.App;

// 041-JP-TRIGGER-03 (non-release diagnostic). Plain enums and narrow OPTIONAL seams used ONLY by the intake diagnostics of
// ClipboardPrivacyCoordinator. Nothing here carries text, identity strings, titles or paths; nothing here changes what the product protects.

/// <summary>Why an item that entered the coordinator's intake ended BEFORE the privacy pipeline ran (or why a bounded retry stopped).
/// <see cref="None"/> first so <c>default</c> is never mistaken for a real reason.</summary>
internal enum IntakeEndReason
{
    None = 0,

    /// <summary>The captured foreground target was not authorized (neither a supported Windows target nor an authorized Web target).</summary>
    UnauthorizedTarget,

    /// <summary><c>TryBeginEvaluation</c> refused the claim (see <see cref="ClaimFailureKind"/> on the paired claim observation).</summary>
    ClaimRejected,

    /// <summary>An exception escaped the intake (capture / authorization / claim) -- see the paired exception type name.</summary>
    IntakeException,

    /// <summary>A bounded autonomous retry was not attempted because the coordinator was no longer running.</summary>
    RetryStoppedShutdown,

    /// <summary>A bounded autonomous retry stopped because a newer clipboard generation already exists.</summary>
    RetryStoppedGenerationMoved,

    /// <summary>A bounded autonomous retry stopped because the fresh foreground target was no longer authorized.</summary>
    RetryStoppedUnauthorized,

    /// <summary>A bounded autonomous retry stopped because the fresh claim was refused.</summary>
    RetryStoppedClaimRejected,

    // ---- 041-JP-TRIGGER-08: the foreground re-evaluation (appended last) ----

    /// <summary>The coordinator was no longer running when the foreground re-evaluation was about to re-capture.</summary>
    RecoveryStoppedShutdown,

    /// <summary>A newer clipboard generation appeared while the foreground re-evaluation was waiting.</summary>
    RecoveryStoppedGenerationMoved,

    /// <summary>The foreground moved on to a different, unsupported process while the foreground re-evaluation was waiting.</summary>
    RecoveryStoppedTargetSwitched,

    /// <summary>Every bounded re-capture still saw an unsupported or unresolved foreground.</summary>
    RecoveryExhausted,
}

/// <summary>Which condition made <c>TryBeginEvaluation</c> refuse a claim. Derived after the fact from the generation and the evaluation
/// state (read separately, so it is evidence, not a transaction). <see cref="None"/> first.</summary>
internal enum ClaimFailureKind
{
    None = 0,

    /// <summary>The current generation no longer equals the one the claim was for (a newer clipboard notification advanced it).</summary>
    GenerationStale,

    /// <summary>The generation is current and another attempt holds the claim.</summary>
    EvaluationInProgress,

    /// <summary>The generation is current and has already been evaluated (a Terminal outcome was reported for it).</summary>
    EvaluationEvaluated,

    /// <summary>The generation is current but the state could not be classified (no probe, or it changed again before it was read).</summary>
    EvaluationStateUnknown,
}

/// <summary>Why <see cref="TargetGate"/> (the Windows-target policy) would not authorize a snapshot. Computed by <see cref="TargetGateDiagnosis"/>
/// from the same facts and constants the gate itself uses; it never influences the gate. <see cref="None"/> first (also: "the gate accepts").</summary>
internal enum TargetGateRejection
{
    None = 0,
    Unresolved,
    ProcessNameNotSupported,
    PackageIdentityNotResolved,
    PackageFamilyNotSupported,
    ClaudeRequirementsNotMet,
}

/// <summary>OPTIONAL companion of <see cref="IClipboardForegroundTrigger"/>: the id of the foreground signal currently being delivered
/// (0 when unknown). The coordinator reads it synchronously inside its own handler, only when intake diagnostics are on.</summary>
internal interface IForegroundSignalIdSource
{
    long CurrentSignalId { get; }
}

/// <summary>OPTIONAL companion of <see cref="IForegroundTargetCapture"/>: the same single capture, additionally reporting which step failed.
/// Used (instead of <see cref="IForegroundTargetCapture.Capture"/>, never in addition to it) only when intake diagnostics are on.</summary>
internal interface IForegroundTargetCaptureWithStep
{
    ForegroundTargetSnapshot Capture(out ForegroundCaptureFailureStep failureStep);
}

/// <summary>OPTIONAL companion of <see cref="IClipboardEvaluationLifecycle"/>: a read-only view of the current evaluation state, so a refused claim
/// can be classified. Read-only; it never changes the state.</summary>
internal interface IClipboardEvaluationStateProbe
{
    ClipboardEvaluationState EvaluationState { get; }
}
