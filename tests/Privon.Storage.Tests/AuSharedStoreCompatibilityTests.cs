using Privon.Storage;

namespace Privon.Storage.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.6). Adding the "Australia" country id must not change how the shared per-country files behave for the countries that already exist.
public sealed class AuSharedStoreCompatibilityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AuSharedStore", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static readonly string[] All = ["UnitedStates", "Japan", "UnitedKingdom", "Brazil", "India", "Australia"];

    [Fact]
    public void SixCountriesShareTheTwoFiles_AndSavingOneKeepsTheOthers()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        foreach (var country in All)
        {
            store.SaveCountryChoice(country, enabled: true, CountryChoiceOrigin.SettingsUserAction);
            store.SaveCountryActivation(country, CountryChoiceOrigin.SettingsUserAction);
        }

        store.SaveCountryChoice("Australia", enabled: false, CountryChoiceOrigin.SettingsUserAction);

        var reopened = PrivonLocalStore.OpenOrCreate(_root);
        Assert.Equal(CountryChoiceState.Off, reopened.LoadCountryChoice("Australia").State);
        foreach (var country in All)
        {
            Assert.Equal(CountryChoiceState.On, reopened.LoadCountryActivation(country).State);
            if (country != "Australia") Assert.Equal(CountryChoiceState.On, reopened.LoadCountryChoice(country).State);
        }
    }

    [Fact]
    public void AnUpgradeFindsNoAustraliaRecord_NeitherOffNorOn()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        store.SaveCountryChoice("India", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation("India", CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice("Australia").State);
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryActivation("Australia").State);
    }
}
