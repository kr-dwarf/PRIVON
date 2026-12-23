using Privon.Detection;

namespace Privon.App;

internal interface IReplacementLanguageProvider
{
    ReplacementLanguage Load();
}
