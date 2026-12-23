using Privon.Core;
using Privon.Detection;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.9 -- text that PRIVON already replaced must not be detected again in any display language, by any detector of any country pack (all packs'
// assemblies are reachable from this project). Every value here is a placeholder; no real or real-shaped data is used.
public class ReplacementLanguageIdempotenceTests
{
    private static readonly string[] Contexts =
    [
        "{0}", "Name: {0}", "Full name: {0}", "이름: {0}", "성명: {0}", "氏名: {0}", "お名前：{0}", "Nome: {0}", "Nom : {0}",
        "Address: {0}", "주소: {0}", "住所: {0}", "Endereço: {0}", "Adresse : {0}", "Home address {0}",
        "Phone: {0}", "Mobile {0}", "전화: {0}", "電話番号: {0}", "Telefone: {0}", "Email: {0}", "メール: {0}",
        "password: {0}", "password={0}", "비밀번호: {0}", "api_key={0}", "token: {0}", "secret = \"{0}\"", "Authorization: Bearer {0}",
        "SSN: {0}", "ITIN {0}", "EIN: {0}", "Passport number: {0}", "Driver licence: {0}", "driver's license {0}", "여권번호: {0}", "운전면허: {0}",
        "Account number: {0}", "BSB {0}", "계좌번호: {0}", "口座番号: {0}", "Card number: {0}", "카드번호: {0}", "IBAN {0}",
        "TFN: {0}", "Medicare number: {0}", "My Number: {0}", "マイナンバー: {0}", "CPF: {0}", "CNPJ: {0}", "RG: {0}", "PAN: {0}", "Aadhaar: {0}",
        "SIN: {0}", "Health card: {0}", "NI number: {0}", "NHS number: {0}", "IP address: {0}", "MAC: {0}", "GPS: {0}",
        "Contact {0} at {0} before Friday.",
    ];

    private static List<IDetector> AllDetectors()
    {
        System.Reflection.Assembly[] assemblies =
        [
            typeof(DetectionPipeline).Assembly,
            typeof(AuNameCandidateDetector).Assembly,
            typeof(Privon.BrProductIntegration.BrOptInGate).Assembly,
            typeof(Privon.CaProductIntegration.CaOptInGate).Assembly,
            typeof(Privon.InProductIntegration.InOptInGate).Assembly,
            typeof(Privon.JpProductIntegration.JpOptInGate).Assembly,
            typeof(Privon.UkProductIntegration.UkOptInGate).Assembly,
            typeof(Privon.UsProductIntegration.UsOptInPipeline).Assembly,
        ];

        return assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => typeof(IDetector).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false }
                && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (IDetector)Activator.CreateInstance(type)!)
            .ToList();
    }

    public static TheoryData<ReplacementLanguage> Languages()
    {
        var data = new TheoryData<ReplacementLanguage>();
        foreach (var language in Enum.GetValues<ReplacementLanguage>()) data.Add(language);
        return data;
    }

    [Fact]
    public void TheDetectorListReachesEveryPack() => Assert.True(AllDetectors().Count >= 60, $"only {AllDetectors().Count} detectors");

    [Theory]
    [MemberData(nameof(Languages))]
    public void AReplacementTokenIsNeverDetectedAgain(ReplacementLanguage language)
    {
        var detectors = AllDetectors();
        var found = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in Enum.GetValues<PiiType>())
        {
            var token = new AliasMap(language).GetOrAdd(new CanonicalValue(type, "synthetic-value")).Value;
            foreach (var context in Contexts)
            {
                var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, context, token);
                var view = new DetectionPipeline(detectors).Detect(text);
                foreach (var candidate in view.Candidates)
                    found.Add($"{candidate.PiiType} | {context} | {token}");
            }
        }

        Assert.True(found.Count == 0, $"({found.Count} in total)\n" + string.Join("\n", found));
    }

    // 0.5.0: a session's tokens (with letters) are covered before detection, so no detector of any pack reads them -- in any context, type or language.
    [Theory]
    [MemberData(nameof(Languages))]
    public void ASessionTokenIsNeverDetectedAgain(ReplacementLanguage language)
    {
        var detectors = AllDetectors();
        var vault = new Privon.Detection.Restoration.SessionVault();
        var found = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in Enum.GetValues<PiiType>())
        {
            var token = vault.CreateAliasMap(language).GetOrAdd(new CanonicalValue(type, "synthetic-value")).Value;
            foreach (var context in Contexts)
            {
                var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, context, token);
                foreach (var candidate in vault.Detect(text, new DetectionPipeline(detectors).Detect).Candidates)
                    found.Add($"{candidate.PiiType} | {context} | {token}");
            }
        }

        Assert.True(found.Count == 0, $"({found.Count} in total)\n" + string.Join("\n", found));
    }
}
