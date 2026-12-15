using Privon.App;
using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.3, BR-WP01). The real PrivonAppComposition graph with the Brazil owner layered over the United Kingdom, Japan and U.S. owners. It constructs
// the real clipboard / foreground monitors, so it belongs to the native-test class list (isolated QA account only; see .github/windows-native-test-classes.txt).
public sealed class BrCompositionTests : IDisposable
{
    private const string BrText = "CPF: 111.444.777-35\nCelular: (11) 91234-5678";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "BrComposition", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private PrivonAppComposition Compose(bool withBr, out UsGatedOptInOwner us, out JpGatedOptInOwner jp)
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        us = UsGatedOptInOwner.CreateProduction(store);
        jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = withBr ? BrGatedOptInOwner.CreateProduction(store, us, jp, uk) : null;
        var composition = new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br);
        _disposables.Add(composition);
        return composition;
    }

    [Fact]
    public void TheShippedCompositionServesTheBrazilOwnersPipeline_AndOffersTheControl()
    {
        var composition = Compose(withBr: true, out var us, out var jp);

        Assert.NotNull(composition.DetectionPipelineSource);
        Assert.Same(jp.CurrentPipeline(), composition.DetectionPipelineSource!());     // not activated: exactly what the lower layers serve
        Assert.Same(us.CurrentPipeline(), composition.DetectionPipelineSource!());

        composition.Start();
        Assert.True(composition.CountryChoices!.BrOffered);
        composition.CountryChoices.SetBr(true);

        var found = composition.DetectionPipelineSource!().Detect(BrText).Candidates.Count(c => c.DetectorId.Value.StartsWith("br.", StringComparison.Ordinal));
        Assert.True(found >= 2);                                                        // the very next scan runs the Brazil pack
    }

    [Fact]
    public void ACompositionWithoutTheBrazilOwner_OffersNoBrazilControl()
    {
        var composition = Compose(withBr: false, out _, out _);

        composition.Start();
        Assert.False(composition.CountryChoices!.BrOffered);
        Assert.True(composition.CountryChoices.UkOffered);
    }

    [Fact]
    public void ABrazilOwnerWithoutTheLowerOwners_IsRefused()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        _disposables.Add(br);
        _disposables.Add(uk);
        _disposables.Add(jp);
        _disposables.Add(us);

        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, brGatedOwner: br));
        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, brGatedOwner: br));
    }
}
