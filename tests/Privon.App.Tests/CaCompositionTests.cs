using Privon.App;
using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.Detection;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.5, CA-WP01). The real PrivonAppComposition graph with the Canada owner layered over the India, Brazil, United Kingdom, Japan and U.S. owners. It
// constructs the real clipboard / foreground monitors, so it belongs to the native-test class list (isolated QA account only; see .github/windows-native-test-classes.txt).
public sealed class CaCompositionTests : IDisposable
{
    private const string CaText = "SIN: 123 456 782\nTel: +1 416 555 0199";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "InComposition", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private PrivonAppComposition Compose(bool withCa, out UsGatedOptInOwner us)
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        var india = InGatedOptInOwner.CreateProduction(store, us, jp, uk, br);
        var canada = withCa ? CaGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india) : null;
        var composition = new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br, inGatedOwner: india, caGatedOwner: canada);
        _disposables.Add(composition);
        return composition;
    }

    [Fact]
    public void TheShippedCompositionServesTheCanadaOwnersPipeline_AndOffersTheControl()
    {
        var composition = Compose(withCa: true, out var us);

        Assert.NotNull(composition.DetectionPipelineSource);
        Assert.Same(us.CurrentPipeline(), composition.DetectionPipelineSource!());     // not activated: exactly what the lower layers serve

        composition.Start();
        Assert.True(composition.CountryChoices!.CaOffered);
        composition.CountryChoices.SetCa(true);

        var found = composition.DetectionPipelineSource!().Detect(CaText).Candidates.Count(c => c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal));
        Assert.True(found >= 2);                                                        // the very next scan runs the Canada pack
    }

    [Fact]
    public void ACompositionWithoutTheCanadaOwner_OffersNoCanadaControl()
    {
        var composition = Compose(withCa: false, out _);

        composition.Start();
        Assert.False(composition.CountryChoices!.CaOffered);
        Assert.True(composition.CountryChoices.InOffered);
    }

    [Fact]
    public void ACanadaOwnerWithoutTheLowerOwners_IsRefused()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        var india = InGatedOptInOwner.CreateProduction(store, us, jp, uk, br);
        var canada = CaGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india);
        _disposables.Add(canada);
        _disposables.Add(india);
        _disposables.Add(br);
        _disposables.Add(uk);
        _disposables.Add(jp);
        _disposables.Add(us);

        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br, caGatedOwner: canada));
        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, caGatedOwner: canada));
    }
}
