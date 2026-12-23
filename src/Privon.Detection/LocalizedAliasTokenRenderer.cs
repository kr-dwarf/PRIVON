using System.Globalization;

namespace Privon.Detection;

/// <summary>
/// PRIVON 0.4.9 -- the replacement DISPLAY language (A.9 §22.5: presentation only). The default language writes the canonical contract token unchanged. The other
/// languages replace only the labels that are Korean words; a country identifier's abbreviation (SSN, CPF, MY-NUMBER, ...) is the same in every language.
/// Identity, numbering, ordering and resolver behaviour never read the output of this type.
/// </summary>
public sealed class LocalizedAliasTokenRenderer : IAliasTokenRenderer
{
    public static readonly LocalizedAliasTokenRenderer Instance = new();

    private static readonly ContractDefaultAliasTokenRenderer ContractDefault = new();

    private static readonly Lazy<string[]> TokenPrefixes = new(() =>
        Enum.GetValues<PiiType>()
            .Select(AliasFamilyTable.FamilyOf)
            .SelectMany(family => Enum.GetValues<ReplacementLanguage>().Select(language => Instance.Render(new AliasIdentity(family, 1), language)[..^2]))
            .Distinct(StringComparer.Ordinal)
            .ToArray());

    // A longer number is not an occurrence PRIVON writes in practice, and it can be a real identifier in brackets: such a value stays a secret.
    private const int MaxOccurrenceDigits = 3;

    /// <summary>
    /// True only when the WHOLE of <paramref name="value"/> is a token PRIVON writes in some display language: a label prefix followed by a positive occurrence
    /// without leading zeros and "]". Text that merely contains or resembles a token is not one.
    /// </summary>
    internal static bool IsReplacementToken(string value)
    {
        if (value.Length < 3 || value[^1] != ']') return false;
        foreach (var prefix in TokenPrefixes.Value)
        {
            if (!value.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var number = value.AsSpan(prefix.Length, value.Length - prefix.Length - 1);
            if (number.Length is > 0 and <= MaxOccurrenceDigits && number[0] != '0' && !number.ContainsAnyExceptInRange('0', '9')) return true;
        }
        return false;
    }

    public string Render(AliasIdentity identity, ReplacementLanguage language)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (language == ReplacementLanguage.ContractDefault) return ContractDefault.Render(identity, language);
        if (!Enum.IsDefined(language)) throw new ArgumentOutOfRangeException(nameof(language), language, "Unsupported replacement language.");

        var (english, japanese) = identity.Family.Value switch
        {
            "Phone" => ("PHONE", "電話番号"),
            "Email" => ("EMAIL", "メール"),
            "ResidentRegistrationNumber" => ("RRN", "住民登録番号"),
            "CardNumber" => ("CARD", "カード番号"),
            "BankAccountNumber" => ("ACCOUNT", "口座番号"),
            "BankAccount" => ("BANK-ACCOUNT", "銀行口座"),
            "Secret" => ("SECRET", "秘密情報"),
            "IpAddress" => ("IP-ADDRESS", "IPアドレス"),
            "MacAddress" => ("MAC-ADDRESS", "MACアドレス"),
            "GpsCoordinate" => ("GPS", "GPS座標"),
            "Name" => ("NAME", "氏名"),
            "Address" => ("ADDRESS", "住所"),
            "UsPassport" => ("US-PASSPORT", "旅券番号"),
            "UsDriverStateId" => ("US-LICENSE", "運転免許番号"),
            _ => (null, null),
        };

        var label = language == ReplacementLanguage.English ? english : japanese;
        return label is null
            ? identity.CanonicalContractToken
            : "[" + label + identity.Occurrence.ToString(CultureInfo.InvariantCulture) + "]";
    }
}
