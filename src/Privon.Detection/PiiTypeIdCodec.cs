namespace Privon.Detection;

/// <summary>
/// Phase 2R.3 -- explicit, hand-maintained mapping between <see cref="PiiType"/> and a stable
/// persisted-identifier string. This is the ONLY place that translates a PiiType to/from a
/// string meant to be written to durable storage -- deliberately never
/// <c>enum.ToString()</c>/<c>Enum.Parse</c>/<c>Enum.TryParse</c>/reflection/ordinal, any of
/// which would silently corrupt persisted data the moment someone renames or reorders a
/// PiiType enum member. Every mapping entry below is written out by hand, once per direction,
/// specifically so a completeness/roundtrip regression test can catch a future PiiType value
/// added here without an accompanying stable-ID entry.
///
/// <see cref="Privon.Storage"/>'s <c>ExceptionEntry</c>/<c>TrustedPublicInfoEntry</c> (Phase
/// 2R.2) persist this identifier purely as an opaque string and never reference this codec or
/// PiiType at all -- Storage and Detection remain sibling projects (both depend only on
/// Privon.Core), and this codec does not create a new cross-project dependency in either
/// direction. The upper integration layer that eventually composes Storage + Detection is
/// responsible for calling into this codec to bridge a persisted <c>PiiTypeId</c> string to a
/// real <see cref="PiiType"/> (see the Phase 2R.3 report's ownership decision).
///
/// Matching is always exact, ordinal, case-sensitive, and un-trimmed -- "phone", "PHONE",
/// " Phone ", or any unrecognized string is never guessed into a known PiiType. An unknown
/// persisted identifier must never be silently treated as if it matched a different PII type;
/// see <see cref="TryFromStableId"/>.
/// </summary>
public static class PiiTypeIdCodec
{
    /// <summary>
    /// Converts a PiiType to its stable persisted identifier. Throws for any value not
    /// explicitly listed here (including an undefined/out-of-range enum value) -- a persisted
    /// identifier is never invented on the fly for an unmapped type.
    /// </summary>
    public static string ToStableId(PiiType type) => type switch
    {
        PiiType.Phone => "Phone",
        PiiType.Email => "Email",
        PiiType.ResidentRegistrationNumber => "ResidentRegistrationNumber",
        PiiType.CardNumber => "CardNumber",
        PiiType.BankAccountNumber => "BankAccountNumber",
        PiiType.Secret => "Secret",
        PiiType.IpAddress => "IpAddress",
        PiiType.MacAddress => "MacAddress",
        PiiType.GpsCoordinate => "GpsCoordinate",
        // ---- appended by D3B0 (§4.2). The nine above are byte-frozen and untouched. ----
        PiiType.Name => "Name",
        PiiType.Address => "Address",
        PiiType.UsSsn => "UsSsn",
        PiiType.UsItin => "UsItin",
        PiiType.UsAtin => "UsAtin",
        PiiType.UsMbi => "UsMbi",
        PiiType.UsPassport => "UsPassport",
        PiiType.UsANumber => "UsANumber",
        PiiType.UsI94 => "UsI94",
        PiiType.UsSevis => "UsSevis",
        PiiType.UsDriverStateId => "UsDriverStateId",
        PiiType.BankAccount => "BankAccount",
        // ---- appended by PRIVON 0.4.1 (Japan pack). ----
        PiiType.JpMyNumber => "JpMyNumber",
        PiiType.JpPassport => "JpPassport",
        PiiType.JpDriverLicense => "JpDriverLicense",
        PiiType.JpResidenceCard => "JpResidenceCard",
        // ---- appended by PRIVON 0.4.2 (United Kingdom pack). ----
        PiiType.UkNationalInsurance => "UkNationalInsurance",
        PiiType.UkHealthNumber => "UkHealthNumber",
        PiiType.UkUtr => "UkUtr",
        PiiType.UkPassport => "UkPassport",
        PiiType.UkDrivingLicence => "UkDrivingLicence",
        // ---- appended by PRIVON 0.4.3 (Brazil pack). ----
        PiiType.BrCpf => "BrCpf",
        PiiType.BrCnpj => "BrCnpj",
        PiiType.BrHealthNumber => "BrHealthNumber",
        PiiType.BrSocialNumber => "BrSocialNumber",
        PiiType.BrDrivingLicence => "BrDrivingLicence",
        PiiType.BrIdentityCard => "BrIdentityCard",
        PiiType.BrPassport => "BrPassport",
        PiiType.BrPixKey => "BrPixKey",
        // ---- appended by PRIVON 0.4.4 (India pack). ----
        PiiType.InAadhaar => "InAadhaar",
        PiiType.InVirtualId => "InVirtualId",
        PiiType.InPan => "InPan",
        PiiType.InTan => "InTan",
        PiiType.InGstin => "InGstin",
        PiiType.InVoterId => "InVoterId",
        PiiType.InPassport => "InPassport",
        PiiType.InDrivingLicence => "InDrivingLicence",
        PiiType.InUpiId => "InUpiId",
        // ---- appended by PRIVON 0.4.5 (Canada pack). ----
        PiiType.CaSocialInsurance => "CaSocialInsurance",
        PiiType.CaPassport => "CaPassport",
        PiiType.CaHealthCard => "CaHealthCard",
        PiiType.CaDrivingLicence => "CaDrivingLicence",
        // ---- appended by PRIVON 0.4.6 (Australia pack). ----
        PiiType.AuTaxFileNumber => "AuTaxFileNumber",
        PiiType.AuMedicare => "AuMedicare",
        PiiType.AuPassport => "AuPassport",
        PiiType.AuDrivingLicence => "AuDrivingLicence",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "No stable persisted ID is defined for this PiiType."),
    };

    /// <summary>
    /// Attempts to resolve a persisted identifier back to a PiiType. Returns false -- never
    /// throws, never guesses -- for null, empty, whitespace-only, wrong-case, padded, or any
    /// other string that isn't an exact match for one of the identifiers this codec defines.
    /// </summary>
    public static bool TryFromStableId(string? id, out PiiType type)
    {
        switch (id)
        {
            case "Phone": type = PiiType.Phone; return true;
            case "Email": type = PiiType.Email; return true;
            case "ResidentRegistrationNumber": type = PiiType.ResidentRegistrationNumber; return true;
            case "CardNumber": type = PiiType.CardNumber; return true;
            case "BankAccountNumber": type = PiiType.BankAccountNumber; return true;
            case "Secret": type = PiiType.Secret; return true;
            case "IpAddress": type = PiiType.IpAddress; return true;
            case "MacAddress": type = PiiType.MacAddress; return true;
            case "GpsCoordinate": type = PiiType.GpsCoordinate; return true;
            // ---- appended by D3B0 (§4.2). The nine above are byte-frozen and untouched. ----
            case "Name": type = PiiType.Name; return true;
            case "Address": type = PiiType.Address; return true;
            case "UsSsn": type = PiiType.UsSsn; return true;
            case "UsItin": type = PiiType.UsItin; return true;
            case "UsAtin": type = PiiType.UsAtin; return true;
            case "UsMbi": type = PiiType.UsMbi; return true;
            case "UsPassport": type = PiiType.UsPassport; return true;
            case "UsANumber": type = PiiType.UsANumber; return true;
            case "UsI94": type = PiiType.UsI94; return true;
            case "UsSevis": type = PiiType.UsSevis; return true;
            case "UsDriverStateId": type = PiiType.UsDriverStateId; return true;
            case "BankAccount": type = PiiType.BankAccount; return true;
            // ---- appended by PRIVON 0.4.1 (Japan pack). ----
            case "JpMyNumber": type = PiiType.JpMyNumber; return true;
            case "JpPassport": type = PiiType.JpPassport; return true;
            case "JpDriverLicense": type = PiiType.JpDriverLicense; return true;
            case "JpResidenceCard": type = PiiType.JpResidenceCard; return true;
            // ---- appended by PRIVON 0.4.2 (United Kingdom pack). ----
            case "UkNationalInsurance": type = PiiType.UkNationalInsurance; return true;
            case "UkHealthNumber": type = PiiType.UkHealthNumber; return true;
            case "UkUtr": type = PiiType.UkUtr; return true;
            case "UkPassport": type = PiiType.UkPassport; return true;
            case "UkDrivingLicence": type = PiiType.UkDrivingLicence; return true;
            // ---- appended by PRIVON 0.4.3 (Brazil pack). ----
            case "BrCpf": type = PiiType.BrCpf; return true;
            case "BrCnpj": type = PiiType.BrCnpj; return true;
            case "BrHealthNumber": type = PiiType.BrHealthNumber; return true;
            case "BrSocialNumber": type = PiiType.BrSocialNumber; return true;
            case "BrDrivingLicence": type = PiiType.BrDrivingLicence; return true;
            case "BrIdentityCard": type = PiiType.BrIdentityCard; return true;
            case "BrPassport": type = PiiType.BrPassport; return true;
            case "BrPixKey": type = PiiType.BrPixKey; return true;
            // ---- appended by PRIVON 0.4.4 (India pack). ----
            case "InAadhaar": type = PiiType.InAadhaar; return true;
            case "InVirtualId": type = PiiType.InVirtualId; return true;
            case "InPan": type = PiiType.InPan; return true;
            case "InTan": type = PiiType.InTan; return true;
            case "InGstin": type = PiiType.InGstin; return true;
            case "InVoterId": type = PiiType.InVoterId; return true;
            case "InPassport": type = PiiType.InPassport; return true;
            case "InDrivingLicence": type = PiiType.InDrivingLicence; return true;
            case "InUpiId": type = PiiType.InUpiId; return true;
            // ---- appended by PRIVON 0.4.5 (Canada pack). ----
            case "CaSocialInsurance": type = PiiType.CaSocialInsurance; return true;
            case "CaPassport": type = PiiType.CaPassport; return true;
            case "CaHealthCard": type = PiiType.CaHealthCard; return true;
            case "CaDrivingLicence": type = PiiType.CaDrivingLicence; return true;
            // ---- appended by PRIVON 0.4.6 (Australia pack). ----
            case "AuTaxFileNumber": type = PiiType.AuTaxFileNumber; return true;
            case "AuMedicare": type = PiiType.AuMedicare; return true;
            case "AuPassport": type = PiiType.AuPassport; return true;
            case "AuDrivingLicence": type = PiiType.AuDrivingLicence; return true;
            default: type = default; return false;
        }
    }
}
