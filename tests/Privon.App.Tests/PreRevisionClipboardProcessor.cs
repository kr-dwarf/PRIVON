using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// 041-JP-TRIGGER-23 (O-3). The clipboard coordinator now asks IClipboardPrivacyProcessor.ProcessWithAutoProtect, which protects a text with a Level 3 candidate at once. Tests whose SUBJECT is the
// decision machinery (the resolver, the status after a decision, BypassOnce and its second confirmation, the prompt) need a PENDING decision for a Level 3 item; that state still exists (the
// fallback after a failed write, and every Level 1 decision), but it is no longer what a plain Level 3 copy produces. They get it from this adapter, which exposes ONLY Process (the
// unchanged pre-revision behavior: the interface default of ProcessWithAutoProtect delegates to it). Nothing in the product uses this type.
internal sealed class PreRevisionClipboardProcessor(IClipboardPrivacyProcessor inner) : IClipboardPrivacyProcessor
{
    public ClipboardPrivacyProcessingOutcome Process(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot) => inner.Process(expectedTarget, snapshot);
}
