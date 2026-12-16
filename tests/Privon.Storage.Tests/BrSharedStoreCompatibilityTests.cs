using Privon.Storage;

namespace Privon.Storage.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.3). Adding the "Brazil" country id must not change how the shared per-country files behave for the countries that already exist.
public sealed class BrSharedStoreCompatibilityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BrSharedStore", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static readonly string[] All = ["UnitedStates", "Japan", "UnitedKingdom", "Brazil"];

    [Fact]
    public void FourCountriesShareTheTwoFiles_AndSavingOneKeepsTheOthers()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        foreach (var country in All)
        {
            store.SaveCountryChoice(country, enabled: true, CountryChoiceOrigin.SettingsUserAction);
            store.SaveCountryActivation(country, CountryChoiceOrigin.SettingsUserAction);
        }

        store.SaveCountryChoice("Brazil", enabled: false, CountryChoiceOrigin.SettingsUserAction);

        var reopened = PrivonLocalStore.OpenOrCreate(_root);
        Assert.Equal(CountryChoiceState.Off, reopened.LoadCountryChoice("Brazil").State);
        foreach (var country in All)
        {
            Assert.Equal(CountryChoiceState.On, reopened.LoadCountryActivation(country).State);
            if (country != "Brazil") Assert.Equal(CountryChoiceState.On, reopened.LoadCountryChoice(country).State);
        }
    }

    [Fact]
    public void AnUpgradeFindsNoBrazilRecord_NeitherOffNorOn()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        store.SaveCountryChoice("UnitedKingdom", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation("UnitedKingdom", CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice("Brazil").State);
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryActivation("Brazil").State);
    }
}
