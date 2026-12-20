using Privon.App;
using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.AuProductIntegration;
using Privon.Detection;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.6, AU-WP01). The real PrivonAppComposition graph with the Australia owner layered over the Canada, India, Brazil, United Kingdom, Japan and U.S. owners. It
// constructs the real clipboard / foreground monitors, so it belongs to the native-test class list (isolated QA account only; see .github/windows-native-test-classes.txt).
public sealed class AuCompositionTests : IDisposable
{
    private const string AuText = "TFN: 123 456 782\nTel: 0412 345 678";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "InComposition", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private PrivonAppComposition Compose(bool withAu, out UsGatedOptInOwner us)
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        var india = InGatedOptInOwner.CreateProduction(store, us, jp, uk, br);
        var canada = CaGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india);
        _disposables.Add(canada);
        var australia = withAu ? AuGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india, canada) : null;
        var composition = new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br, inGatedOwner: india, caGatedOwner: canada, auGatedOwner: australia);
        _disposables.Add(composition);
        return composition;
    }

    [Fact]
    public void TheShippedCompositionServesTheAustraliaOwnersPipeline_AndOffersTheControl()
    {
        var composition = Compose(withAu: true, out var us);

        Assert.NotNull(composition.DetectionPipelineSource);
        Assert.Same(us.CurrentPipeline(), composition.DetectionPipelineSource!());     // not activated: exactly what the lower layers serve

        composition.Start();
        Assert.True(composition.CountryChoices!.AuOffered);
        composition.CountryChoices.SetAu(true);

        var found = composition.DetectionPipelineSource!().Detect(AuText).Candidates.Count(c => c.DetectorId.Value.StartsWith("au.", StringComparison.Ordinal));
        Assert.True(found >= 2);                                                        // the very next scan runs the Australia pack
    }

    [Fact]
    public void ACompositionWithoutTheAustraliaOwner_OffersNoAustraliaControl()
    {
        var composition = Compose(withAu: false, out _);

        composition.Start();
        Assert.False(composition.CountryChoices!.AuOffered);
        Assert.True(composition.CountryChoices.InOffered);
    }

    [Fact]
    public void AAustraliaOwnerWithoutTheLowerOwners_IsRefused()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        var india = InGatedOptInOwner.CreateProduction(store, us, jp, uk, br);
        var canada = CaGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india);
        var australia = AuGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india, canada);
        _disposables.Add(canada);
        _disposables.Add(australia);
        _disposables.Add(india);
        _disposables.Add(br);
        _disposables.Add(uk);
        _disposables.Add(jp);
        _disposables.Add(us);

        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br, auGatedOwner: australia));
        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, auGatedOwner: australia));
        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br, inGatedOwner: india, auGatedOwner: australia));   // no Canada owner below it
    }
}
