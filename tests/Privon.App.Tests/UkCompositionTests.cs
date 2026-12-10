using Privon.App;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.2, 042-UK-WP01). The real PrivonAppComposition graph with the United Kingdom owner layered over the Japan and U.S. owners. It constructs
// the real clipboard / foreground monitors, so it belongs to the native-test class list (isolated QA account only; see .github/windows-native-test-classes.txt).
public sealed class UkCompositionTests : IDisposable
{
    private const string UkText = "National Insurance number: AB123456C\nNHS number: 944 931 0475";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "UkComposition", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private PrivonAppComposition Compose(bool withUk, out UsGatedOptInOwner us, out JpGatedOptInOwner jp)
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        us = UsGatedOptInOwner.CreateProduction(store);
        jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = withUk ? UkGatedOptInOwner.CreateProduction(store, us, jp) : null;
        var composition = new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp, ukGatedOwner: uk);
        _disposables.Add(composition);
        return composition;
    }

    [Fact]
    public void TheShippedCompositionServesTheUkOwnersPipeline_AndOffersTheControl()
    {
        var composition = Compose(withUk: true, out var us, out var jp);

        Assert.NotNull(composition.DetectionPipelineSource);
        Assert.Same(jp.CurrentPipeline(), composition.DetectionPipelineSource!());     // not activated: exactly the Japan (and so the U.S.) owner's pipeline
        Assert.Same(us.CurrentPipeline(), composition.DetectionPipelineSource!());

        composition.Start();
        Assert.True(composition.CountryChoices!.UkOffered);
        composition.CountryChoices.SetUk(true);

        var found = composition.DetectionPipelineSource!().Detect(UkText).Candidates.Count(c => c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));
        Assert.True(found >= 2);                                                        // the very next scan runs the UK pack
    }

    [Fact]
    public void ACompositionWithoutTheUkOwner_OffersNoUkControl()
    {
        var composition = Compose(withUk: false, out _, out _);

        composition.Start();
        Assert.False(composition.CountryChoices!.UkOffered);
        Assert.True(composition.CountryChoices.JapanOffered);
    }

    [Fact]
    public void AUkOwnerWithoutAJapanOrUsOwner_IsRefused()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        _disposables.Add(uk);
        _disposables.Add(jp);
        _disposables.Add(us);

        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, ukGatedOwner: uk));
        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, ukGatedOwner: uk));
    }
}
