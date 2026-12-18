using Privon.Storage;

namespace Privon.Storage.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.5). Adding the "Canada" country id must not change how the shared per-country files behave for the countries that already exist.
public sealed class CaSharedStoreCompatibilityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CaSharedStore", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static readonly string[] All = ["UnitedStates", "Japan", "UnitedKingdom", "Brazil", "India", "Canada"];

    [Fact]
    public void SixCountriesShareTheTwoFiles_AndSavingOneKeepsTheOthers()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        foreach (var country in All)
        {
            store.SaveCountryChoice(country, enabled: true, CountryChoiceOrigin.SettingsUserAction);
            store.SaveCountryActivation(country, CountryChoiceOrigin.SettingsUserAction);
        }

        store.SaveCountryChoice("Canada", enabled: false, CountryChoiceOrigin.SettingsUserAction);

        var reopened = PrivonLocalStore.OpenOrCreate(_root);
        Assert.Equal(CountryChoiceState.Off, reopened.LoadCountryChoice("Canada").State);
        foreach (var country in All)
        {
            Assert.Equal(CountryChoiceState.On, reopened.LoadCountryActivation(country).State);
            if (country != "Canada") Assert.Equal(CountryChoiceState.On, reopened.LoadCountryChoice(country).State);
        }
    }

    [Fact]
    public void AnUpgradeFindsNoCanadaRecord_NeitherOffNorOn()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        store.SaveCountryChoice("India", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation("India", CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice("Canada").State);
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryActivation("Canada").State);
    }
}
