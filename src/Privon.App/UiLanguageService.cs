using Privon.Storage;

namespace Privon.App;

/// <summary>0.5.0 -- the stored screen language. No code, or a code this version does not know, reads as English.</summary>
internal sealed class UiLanguageService
{
    private readonly PrivonLocalStore _store;

    public UiLanguageService(PrivonLocalStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public UiLanguage Load() => _store.LoadSettings().UiLanguage == "ko" ? UiLanguage.Korean : UiLanguage.English;

    public void Set(UiLanguage language)
    {
        var settings = _store.LoadSettings();
        _store.SaveSettings(settings with { UiLanguage = language == UiLanguage.Korean ? "ko" : null });
        Ui.Language = language;
    }
}

/// <summary>A settings surface that offers the screen language.</summary>
internal interface ILanguageSettingsSurface
{
    event EventHandler<UiLanguage>? UiLanguageChangeRequested;
}
