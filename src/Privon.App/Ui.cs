namespace Privon.App;

/// <summary>0.5.0 (docs/restoration.md §11) -- the language of on-screen text. English is the default; the choice changes wording only.</summary>
internal enum UiLanguage
{
    English,
    Korean,
}

internal static class Ui
{
    private static volatile int _language;

    public static UiLanguage Language
    {
        get => (UiLanguage)_language;
        set => _language = (int)value;
    }

    public static string T(string english, string korean) => Language == UiLanguage.Korean ? korean : english;
}
