using Privon.App;
using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.4, IN-WP01). The real PrivonAppComposition graph with the India owner layered over the Brazil, United Kingdom, Japan and U.S. owners. It
// constructs the real clipboard / foreground monitors, so it belongs to the native-test class list (isolated QA account only; see .github/windows-native-test-classes.txt).
public sealed class InCompositionTests : IDisposable
{
    private const string InText = "Aadhaar: 2341 2341 2346\nMobile: +91 98765 43210";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "InComposition", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private PrivonAppComposition Compose(bool withIn, out UsGatedOptInOwner us)
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        var india = withIn ? InGatedOptInOwner.CreateProduction(store, us, jp, uk, br) : null;
        var composition = new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, brGatedOwner: br, inGatedOwner: india);
        _disposables.Add(composition);
        return composition;
    }

    [Fact]
    public void TheShippedCompositionServesTheIndiaOwnersPipeline_AndOffersTheControl()
    {
        var composition = Compose(withIn: true, out var us);

        Assert.NotNull(composition.DetectionPipelineSource);
        Assert.Same(us.CurrentPipeline(), composition.DetectionPipelineSource!());     // not activated: exactly what the lower layers serve

        composition.Start();
        Assert.True(composition.CountryChoices!.InOffered);
        composition.CountryChoices.SetIn(true);

        var found = composition.DetectionPipelineSource!().Detect(InText).Candidates.Count(c => c.DetectorId.Value.StartsWith("in.", StringComparison.Ordinal));
        Assert.True(found >= 2);                                                        // the very next scan runs the India pack
    }

    [Fact]
    public void ACompositionWithoutTheIndiaOwner_OffersNoIndiaControl()
    {
        var composition = Compose(withIn: false, out _);

        composition.Start();
        Assert.False(composition.CountryChoices!.InOffered);
        Assert.True(composition.CountryChoices.BrOffered);
    }

    [Fact]
    public void AnIndiaOwnerWithoutTheLowerOwners_IsRefused()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        var india = InGatedOptInOwner.CreateProduction(store, us, jp, uk, br);
        _disposables.Add(india);
        _disposables.Add(br);
        _disposables.Add(uk);
        _disposables.Add(jp);
        _disposables.Add(us);

        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk, inGatedOwner: india));
        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, inGatedOwner: india));
    }
}
