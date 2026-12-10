using Privon.Storage;

namespace Privon.Storage.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.2). Adding the "UnitedKingdom" country id must not change how the shared per-country files behave for the countries that already exist, must
// not need a new file format (FormatVersion stays 1, so an earlier version reads the same files), and must not let one country's entry decide another's state. The store code is
// unchanged by 0.4.2; these tests pin that on the real store (real files, real key, temp directory).
public sealed class UkSharedStoreCompatibilityTests : IDisposable
{
    private const string Us = "UnitedStates";
    private const string Jp = "Japan";
    private const string Uk = "UnitedKingdom";
    private readonly List<string> _roots = [];

    public void Dispose()
    {
        foreach (var r in _roots)
        {
            try { Directory.Delete(r, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "UkSharedStore", Guid.NewGuid().ToString("N"));
        _roots.Add(root);
        return root;
    }

    private static string ChoiceFile(string root) => Path.Combine(root, "country-settings.bin");

    private static string ActivationFile(string root) => Path.Combine(root, "country-activation.bin");

    private static readonly string[] All = [Us, Jp, Uk];

    [Fact]
    public void TheUkIdIsAValidCountryId_AndIsStoredLikeEveryOther()
    {
        var store = PrivonLocalStore.OpenOrCreate(NewRoot());

        store.SaveCountryChoice(Uk, enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation(Uk, CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(Uk).State);
        Assert.Equal(CountryChoiceState.On, store.LoadCountryActivation(Uk).State);
    }

    [Fact]
    public void ThreeCountries_CoexistInBothFiles_AndEachSaveLeavesTheOthersExactlyAsTheyWere()
    {
        string root = NewRoot();
        var store = PrivonLocalStore.OpenOrCreate(root);

        store.SaveCountryChoice(Us, enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation(Us, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryChoice(Jp, enabled: false, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation(Jp, CountryChoiceOrigin.SettingsUserAction);

        store.SaveCountryChoice(Uk, enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation(Uk, CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(Us).State);
        Assert.Equal(CountryChoiceState.Off, store.LoadCountryChoice(Jp).State);
        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(Uk).State);
        foreach (var c in All) Assert.Equal(CountryChoiceState.On, store.LoadCountryActivation(c).State);

        // Re-saving an EARLIER country (what 0.4.1 does) keeps the UK entry; turning the UK off leaves the earlier entries.
        store.SaveCountryChoice(Us, enabled: false, CountryChoiceOrigin.SettingsUserAction);
        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(Uk).State);
        Assert.Equal(CountryChoiceState.Off, store.LoadCountryChoice(Jp).State);
        store.SaveCountryChoice(Uk, enabled: false, CountryChoiceOrigin.SettingsUserAction);
        Assert.Equal(CountryChoiceState.Off, store.LoadCountryChoice(Us).State);
        Assert.Equal(CountryChoiceState.Off, store.LoadCountryChoice(Jp).State);
        Assert.Equal(CountryChoiceState.Off, store.LoadCountryChoice(Uk).State);

        // And the same after a restart.
        var restarted = PrivonLocalStore.OpenOrCreate(root);
        foreach (var c in All) Assert.Equal(CountryChoiceState.Off, restarted.LoadCountryChoice(c).State);
        foreach (var c in All) Assert.Equal(CountryChoiceState.On, restarted.LoadCountryActivation(c).State);
    }

    [Fact]
    public void TheRevisionOnlyGoesUp_WhicheverCountryIsSaved()
    {
        var store = PrivonLocalStore.OpenOrCreate(NewRoot());
        long last = 0;
        foreach (var country in new[] { Us, Uk, Jp, Uk, Us, Jp })
        {
            store.SaveCountryChoice(country, enabled: last % 2 == 0, CountryChoiceOrigin.SettingsUserAction);
            long now = store.LoadCountryChoice(country).Revision;
            Assert.True(now > last, $"{country}: {now} after {last}");
            last = now;
        }
    }

    [Fact]
    public void AnUntouchedUkEntryIsMissing_NeverOff_WhenOnlyEarlierCountriesWereSaved()
    {
        var store = PrivonLocalStore.OpenOrCreate(NewRoot());
        store.SaveCountryChoice(Us, enabled: false, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryChoice(Jp, enabled: false, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation(Us, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryActivation(Jp, CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice(Uk).State);       // an upgrade finds no UK record: not "off", not "on"
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryActivation(Uk).State);
    }

    [Fact]
    public void ADamagedActivationFile_ReadsDamagedForEveryCountry_NeverOnForAny()
    {
        string root = NewRoot();
        var store = PrivonLocalStore.OpenOrCreate(root);
        foreach (var c in All) store.SaveCountryActivation(c, CountryChoiceOrigin.SettingsUserAction);

        File.WriteAllBytes(ActivationFile(root), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20]);

        foreach (var c in All)
        {
            var state = store.LoadCountryActivation(c).State;
            Assert.NotEqual(CountryChoiceState.On, state);
            Assert.NotEqual(CountryChoiceState.Missing, state);
            Assert.NotEqual(CountryChoiceState.Off, state);
        }
    }

    [Fact]
    public void ADamagedChoiceFile_NeverTurnsAnActivationOff_AndNeverReadsAsOff()
    {
        string root = NewRoot();
        var store = PrivonLocalStore.OpenOrCreate(root);
        foreach (var c in All)
        {
            store.SaveCountryChoice(c, enabled: true, CountryChoiceOrigin.SettingsUserAction);
            store.SaveCountryActivation(c, CountryChoiceOrigin.SettingsUserAction);
        }

        File.WriteAllBytes(ChoiceFile(root), [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]);

        foreach (var c in All)
        {
            Assert.Equal(CountryChoiceState.On, store.LoadCountryActivation(c).State);                 // the activation is a separate, intact file
            Assert.NotEqual(CountryChoiceState.Off, store.LoadCountryChoice(c).State);                 // a damaged choice is never read as an OFF
        }
    }

    [Fact]
    public void ASavedOverADamagedFile_ReplacesItAsAWhole_AndTheUkEntryIsOnlyThereIfItWasSavedAfter()
    {
        string root = NewRoot();
        var store = PrivonLocalStore.OpenOrCreate(root);
        store.SaveCountryChoice(Uk, enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryChoice(Us, enabled: true, CountryChoiceOrigin.SettingsUserAction);
        File.WriteAllBytes(ChoiceFile(root), [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]);

        store.SaveCountryChoice(Jp, enabled: true, CountryChoiceOrigin.SettingsUserAction);        // the existing store semantics: the file is replaced as a whole

        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(Jp).State);
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice(Uk).State);               // the earlier UK entry went with the damaged file (documented, not new)
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice(Us).State);
    }

    [Fact]
    public void ACountryIdTheseVersionsDoNotKnow_IsKeptAndNeverReadAsTheUk()
    {
        var store = PrivonLocalStore.OpenOrCreate(NewRoot());
        store.SaveCountryChoice("Atlantis", enabled: false, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryChoice(Uk, enabled: true, CountryChoiceOrigin.SettingsUserAction);
        store.SaveCountryChoice(Us, enabled: true, CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.Off, store.LoadCountryChoice("Atlantis").State);
        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(Uk).State);
        Assert.Equal(CountryChoiceState.Missing, store.LoadCountryChoice("UnitedKingdomX").State);
    }

    [Theory]
    [InlineData("unitedkingdom")]
    [InlineData("UNITEDKINGDOM")]
    public void TheUkIdIsCaseInsensitiveLikeEveryOtherId_SoTwoSpellingsAreOneEntry(string spelling)
    {
        var store = PrivonLocalStore.OpenOrCreate(NewRoot());
        store.SaveCountryChoice(Uk, enabled: true, CountryChoiceOrigin.SettingsUserAction);

        Assert.Equal(CountryChoiceState.On, store.LoadCountryChoice(spelling).State);
    }
}
