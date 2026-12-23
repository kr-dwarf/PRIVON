using System.Text.Json;
using Privon.App;
using Privon.Detection;
using Privon.Storage;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.9 -- the stored replacement display language and the paths that write tokens with it. Temp stores and synthetic values only.
public class ReplacementLanguageSettingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PrivonReplacementLanguageTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private PrivonLocalStore Store() => PrivonLocalStore.OpenOrCreate(_root);

    private static readonly ForegroundTargetSnapshot Target = new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");

    [Fact]
    public void FreshStore_IsTheDefaultLanguage() => Assert.Equal(ReplacementLanguage.ContractDefault, new ReplacementLanguageService(Store()).Load());

    [Theory]
    [InlineData(ReplacementLanguage.English)]
    [InlineData(ReplacementLanguage.Japanese)]
    [InlineData(ReplacementLanguage.ContractDefault)]
    public void TheChoiceSurvivesANewStoreInstance(ReplacementLanguage language)
    {
        new ReplacementLanguageService(Store()).Set(language);

        Assert.Equal(language, new ReplacementLanguageService(Store()).Load());
    }

    [Fact]
    public void ChangingTheLanguage_KeepsCategoriesAndProtection_AndChangingACategoryKeepsTheLanguage()
    {
        var store = Store();
        new ProtectionCategorySettingsService(store).SetPhoneEnabled(false);
        new ReplacementLanguageService(store).Set(ReplacementLanguage.English);
        new ProtectionCategorySettingsService(store).SetEmailEnabled(false);

        var settings = store.LoadSettings();
        Assert.True(settings.ProtectionEnabled);
        Assert.False(settings.Categories!.PhoneEnabled);
        Assert.False(settings.Categories.EmailEnabled);
        Assert.Equal(ReplacementLanguage.English, new ReplacementLanguageService(store).Load());
    }

    [Fact]
    public void AnUnknownCode_ReadsAsTheDefault()
    {
        var store = Store();
        store.SaveSettings(store.LoadSettings() with { ReplacementLanguage = "xx" });

        Assert.Equal(ReplacementLanguage.ContractDefault, new ReplacementLanguageService(store).Load());
    }

    [Fact]
    public void ARecordWrittenBefore049_HasNoLanguage()
    {
        var old = JsonSerializer.Deserialize<PrivonSettings>("""{"ProtectionEnabled":true,"PausedUntilUtc":null}""")!;

        Assert.Null(old.ReplacementLanguage);
    }

    [Theory]
    [InlineData(ReplacementLanguage.ContractDefault, "[전화번호1]")]
    [InlineData(ReplacementLanguage.English, "[PHONE1]")]
    [InlineData(ReplacementLanguage.Japanese, "[電話番号1]")]
    public void TheWritePlanUsesTheStoredLanguage(ReplacementLanguage language, string token)
    {
        var store = Store();
        var service = new ReplacementLanguageService(store);
        service.Set(language);
        var processor = new ClipboardPrivacyProcessor(new TrustExceptionProvider(store), replacementLanguageProvider: service);

        var outcome = processor.ProcessWithAutoProtect(Target, new ClipboardTextSnapshot(1, true, "연락처 010-0000-0000 끝"));

        Assert.Equal($"연락처 {token} 끝", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void TheAutoProtectPlan_UsesTheStoredLanguageForEveryToken()
    {
        var store = Store();
        var service = new ReplacementLanguageService(store);
        service.Set(ReplacementLanguage.English);
        var processor = new ClipboardPrivacyProcessor(new TrustExceptionProvider(store), replacementLanguageProvider: service);

        var outcome = processor.ProcessWithAutoProtect(Target, new ClipboardTextSnapshot(1, true, "주민번호 901231-1234567 전화 010-0000-0000"));

        Assert.Contains("[RRN1]", outcome.WritePlan!.ReplacementText);
        Assert.Contains("[PHONE1]", outcome.WritePlan.ReplacementText);
    }

    [Fact]
    public void TheSettingsWindowChoice_IsStoredAndRendered()
    {
        var store = Store();
        var service = new ReplacementLanguageService(store);
        var surfaces = new List<FakeSettingsSurface>();
        using var coordinator = new SettingsCoordinator(
            new ProtectionCategorySettingsService(store),
            new UserExceptionService(store),
            DetectionPipeline.CreateDefault(),
            () => false,
            () => { var surface = new FakeSettingsSurface(); surfaces.Add(surface); return surface; },
            new NativeMessagingHostRegistrationCoordinator(new FakeNativeMessagingHostRegistrationEnvironment()),
            replacementLanguage: service);

        coordinator.ShowRequested();
        Assert.Equal(ReplacementLanguage.ContractDefault, surfaces[0].LastRenderedState!.ReplacementLanguage);

        surfaces[0].RaiseReplacementLanguage(ReplacementLanguage.Japanese);

        Assert.Equal(ReplacementLanguage.Japanese, service.Load());
        Assert.Equal(ReplacementLanguage.Japanese, surfaces[0].LastRenderedState!.ReplacementLanguage);
    }
}
