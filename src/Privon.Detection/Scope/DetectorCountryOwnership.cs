namespace Privon.Detection.Scope;

/// <summary>
/// The approved detector-id -> country-pack ownership table. A literal switch over exact ids: no prefix inference, no
/// reflection, no registry or rank lookup. The U.S. members are exactly the thirteen frozen D2.2 identities that
/// <see cref="UsSupportedScope"/> also lists. Any other id, including every Global (<c>global.*</c>) and legacy Korean
/// (<c>kr.*</c>) id, has NO owner here and therefore always runs.
/// </summary>
internal static class DetectorCountryOwnership
{
    public static bool TryGetOwner(DetectorId id, out CountryPack owner)
    {
        owner = default;
        if (!id.HasValue) return false;

        switch (id.Value)
        {
            case "us.ssn":
            case "us.itin":
            case "us.atin":
            case "us.mbi":
            case "us.passport":
            case "us.a_number":
            case "us.i94":
            case "us.sevis":
            case "us.driver_state_id":
            case "us.phone":
            case "us.address":
            case "us.name":
            case "us.bank_account":
                owner = CountryPack.UnitedStates;
                return true;
            // PRIVON 0.4.1: the eight Japan identities (exact literals, same discipline as above).
            case "jp.my_number":
            case "jp.passport":
            case "jp.driver_license":
            case "jp.residence_card":
            case "jp.bank_account":
            case "jp.phone":
            case "jp.address":
            case "jp.name":
                owner = CountryPack.Japan;
                return true;
            // PRIVON 0.4.2: the ten United Kingdom identities (exact literals, same discipline as above).
            case "uk.nino":
            case "uk.nhs_number":
            case "uk.chi_number":
            case "uk.utr":
            case "uk.passport":
            case "uk.driving_licence":
            case "uk.bank_account":
            case "uk.phone":
            case "uk.address":
            case "uk.name":
                owner = CountryPack.UnitedKingdom;
                return true;
            // PRIVON 0.4.3: the twelve Brazil identities (exact literals, same discipline as above).
            case "br.cpf":
            case "br.cnpj":
            case "br.cns":
            case "br.pis":
            case "br.cnh":
            case "br.rg":
            case "br.passport":
            case "br.pix":
            case "br.bank_account":
            case "br.phone":
            case "br.address":
            case "br.name":
                owner = CountryPack.Brazil;
                return true;
            // PRIVON 0.4.4: the thirteen India identities (exact literals, same discipline as above).
            case "in.aadhaar":
            case "in.vid":
            case "in.pan":
            case "in.tan":
            case "in.gstin":
            case "in.epic":
            case "in.passport":
            case "in.dl":
            case "in.upi":
            case "in.bank_account":
            case "in.phone":
            case "in.address":
            case "in.name":
                owner = CountryPack.India;
                return true;
            // PRIVON 0.4.5: the eight Canada identities (exact literals, same discipline as above).
            case "ca.sin":
            case "ca.passport":
            case "ca.health_card":
            case "ca.driver_licence":
            case "ca.bank_account":
            case "ca.phone":
            case "ca.address":
            case "ca.name":
                owner = CountryPack.Canada;
                return true;
            // PRIVON 0.4.6: the eight Australia identities (exact literals, same discipline as above).
            case "au.tfn":
            case "au.passport":
            case "au.medicare":
            case "au.driver_licence":
            case "au.bank_account":
            case "au.phone":
            case "au.address":
            case "au.name":
                owner = CountryPack.Australia;
                return true;
            default:
                return false;
        }
    }
}
