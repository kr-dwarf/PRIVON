using Privon.Core;
using Privon.Detection;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.9 -- text copied from web pages and documents often holds no-break spaces (U+00A0, U+202F, U+2007). They are blanks: whatever is protected when a line
// is written with ordinary spaces must be protected, at the same places, when some or all of its spaces are no-break spaces. All values are synthetic.
public class NoBreakSpaceSweepTests
{
    internal static readonly string[] Lines =
    [
        "SSN: 321-54-9876", "Full name: Jane Smith", "Passport number: 123456789", "Phone: (212) 555-0199", "Address: 123 Main Street, Springfield, IL 62704",
        "Driver license number: D1234567 state CA", "Account number: 123456789012 routing number 021000021", "Medicare number: 1EG4 TE5 MK73",
        "National Insurance number: AB 12 34 56 C", "NHS number: 943 476 5919", "Sort code: 12-34-56 Account number: 12345678", "Phone: 020 7946 0123",
        "Address: 12 Example Road, Testtown AB1 2CD", "Surname: van der Berg", "Full name: Jane van der Berg",
        "SIN: 123 456 782", "Phone: 416-555-0199", "Address: 123 Main St, Toronto ON M5V 2T6", "Health card: 1234 567 897 AB",
        "Aadhaar: 2341 2341 2346", "Full name: Rahul Sharma", "PAN: ABCDE1234F", "Address: Flat 4, MG Road, Pune 411001", "Mobile number: +91 98765 43210",
        "TFN: 123 456 782", "Medicare number: 2123 45670 1", "Address: 12 Example Street, Sydney NSW 2000", "Phone: 0491 570 156", "BSB: 062-000 Account number: 1234 5678",
        "CPF: 529.982.247-25", "Nome: Maria da Silva", "Endereço: Rua Exemplo 10, São Paulo - SP, 01001-000", "Telefone: (11) 91234-5678",
        "My Number: 1234 5678 9018", "住所: 東京都 千代田区 千代田 1-1", "氏名: 山田 太郎", "電話番号: 03-1234-5678",
        "010-1234-5678", "연락처 010 1234 5678", "주민번호 901231-1234567", "카드번호 4111 1111 1111 1111", "password: Zq8!vT2mKp", "api key: sk_test_Zq8vT2mKp9Lx4",
    ];

    private static readonly char[] NoBreakSpaces = ['\u00A0', '\u202F', '\u2007'];

    private static List<IDetector> Detectors(System.Reflection.Assembly assembly) =>
        assembly.GetTypes()
            .Where(type => typeof(IDetector).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false } && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (IDetector)Activator.CreateInstance(type)!)
            .ToList();

    public static TheoryData<string> Packs() => new() { "global", "au", "br", "ca", "in", "jp", "uk", "us" };

    internal static System.Reflection.Assembly Assembly(string pack) => pack switch
    {
        "global" => typeof(DetectionPipeline).Assembly,
        "au" => typeof(AuNameCandidateDetector).Assembly,
        "br" => typeof(Privon.BrProductIntegration.BrOptInGate).Assembly,
        "ca" => typeof(Privon.CaProductIntegration.CaOptInGate).Assembly,
        "in" => typeof(Privon.InProductIntegration.InOptInGate).Assembly,
        "jp" => typeof(Privon.JpProductIntegration.JpOptInGate).Assembly,
        "uk" => typeof(Privon.UkProductIntegration.UkOptInGate).Assembly,
        _ => typeof(Privon.UsProductIntegration.UsOptInPipeline).Assembly,
    };

    private static SortedSet<int> Covered(List<IDetector> detectors, string text)
    {
        var covered = new SortedSet<int>();
        foreach (var detector in detectors)
        {
            foreach (var candidate in new DetectionPipeline([detector]).Detect(text).Candidates)
            {
                for (int i = candidate.Span.Start; i < candidate.Span.Start + candidate.Span.Length; i++)
                {
                    if (!char.IsWhiteSpace(text[i])) covered.Add(i);
                }
            }
        }

        return covered;
    }

    [Theory]
    [MemberData(nameof(Packs))]
    public void NoBreakSpaces_NeverLeaveMoreInTheClear(string pack)
    {
        var detectors = Detectors(Assembly(pack));
        var lost = new List<string>();
        int meaningful = 0;

        foreach (var line in Lines)
        {
            var expected = Covered(detectors, line);
            if (expected.Count == 0) continue;
            meaningful++;

            var spaces = Enumerable.Range(0, line.Length).Where(i => line[i] == ' ').ToList();
            foreach (var blank in NoBreakSpaces)
            {
                // every space at once, and each space alone
                foreach (var chosen in spaces.Select(i => new[] { i }).Append([.. spaces]))
                {
                    var chars = line.ToCharArray();
                    foreach (var i in chosen) chars[i] = blank;
                    var missing = expected.Except(Covered(detectors, new string(chars))).ToList();
                    if (missing.Count > 0) lost.Add($"U+{(int)blank:X4} at [{string.Join(",", chosen)}] in \"{line}\": left \"{string.Concat(missing.Select(i => line[i]))}\"");
                }
            }
        }

        Assert.True(meaningful >= 3, $"only {meaningful} lines are read by {pack}");
        Assert.True(lost.Count == 0, $"({lost.Count})\n" + string.Join("\n", lost));
    }
}
