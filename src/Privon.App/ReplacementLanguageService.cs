using Privon.Detection;
using Privon.Storage;

namespace Privon.App;

/// <summary>
/// PRIVON 0.4.9 -- the stored replacement display language. It is stored as a short code in the settings record. No code, or a code this version does not know,
/// reads as the default (Korean, the only behaviour before 0.4.9), so an older or damaged record never changes what is protected.
/// </summary>
internal sealed class ReplacementLanguageService : IReplacementLanguageProvider
{
    private readonly PrivonLocalStore _store;

    public ReplacementLanguageService(PrivonLocalStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public ReplacementLanguage Load() => FromCode(_store.LoadSettings().ReplacementLanguage);

    public void Set(ReplacementLanguage language)
    {
        var code = ToCode(language);
        var settings = _store.LoadSettings();
        _store.SaveSettings(settings with { ReplacementLanguage = code });
    }

    private static ReplacementLanguage FromCode(string? code) => code switch
    {
        "en" => ReplacementLanguage.English,
        "ja" => ReplacementLanguage.Japanese,
        _ => ReplacementLanguage.ContractDefault,
    };

    private static string? ToCode(ReplacementLanguage language) => language switch
    {
        ReplacementLanguage.ContractDefault => null,
        ReplacementLanguage.English => "en",
        ReplacementLanguage.Japanese => "ja",
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported replacement language."),
    };
}
