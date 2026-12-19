using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.AuProductIntegration;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.6 (AU-WP01): the Australia cores. SYNTHETIC values only. The expected results come from the support contract in docs/au-pack.md (written before the code), not from what
// the code returns. The two check rules (TFN, Medicare) are second-hand; the test restates them independently of the product code (the test counts from the right / uses its own
// weights) only to pick synthetic numbers that pass or fail.
public sealed class AuDetectorTests
{
    private static List<DetectionCandidate> Run(string text) =>
        AuIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text)))).ToList();

    private static List<string> Found(string text, string detectorId) =>
        Run(text).Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start)
            .Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    private static void One(string text, string detectorId, string value, RiskLevel? level = null)
    {
        Assert.Equal([value], Found(text, detectorId));
        if (level is { } expected) Assert.Equal(expected, Run(text).Single(c => c.DetectorId!.Value == detectorId).RiskLevel);
    }

    private static void None(string text, string detectorId) => Assert.Empty(Found(text, detectorId));

    private static void NoAustraliaCandidate(string text) =>
        Assert.DoesNotContain(Run(text), c => c.DetectorId!.Value.StartsWith("au.", StringComparison.Ordinal));

    // Independent restatements (weights written out here, not shared with the product code).
    private static bool TfnOk(string nine)
    {
        int[] w = [1, 4, 3, 7, 5, 8, 6, 9, 10];
        int sum = 0;
        for (int i = 0; i < 9; i++) sum += (nine[i] - '0') * w[i];
        return sum % 11 == 0;
    }

    private static string MedicareWithCheck(string eightDigits, char issue)
    {
        int[] w = [1, 3, 7, 9, 1, 3, 7, 9];
        int sum = 0;
        for (int i = 0; i < 8; i++) sum += (eightDigits[i] - '0') * w[i];
        return eightDigits + (sum % 10) + issue;
    }

    private static string InvalidMedicare(string eightDigits, char issue)
    {
        string good = MedicareWithCheck(eightDigits, issue);
        char bad = (char)('0' + (good[8] - '0' + 1) % 10);
        return good[..8] + bad + issue;
    }

    private const string Tfn = "123 456 782";                      // passes the TFN check (the well-known sample)

    // ---- TFN ----

    [Theory]
    [InlineData("TFN: 123 456 782", "123 456 782")]
    [InlineData("TFN 123 456 782", "123 456 782")]
    [InlineData("tfn: 123-456-782", "123-456-782")]
    [InlineData("Tax file number: 123456782", "123456782")]
    [InlineData("Tax file no 123 456 782", "123 456 782")]
    [InlineData("TFN: 12345678", "12345678")]
    [InlineData("TFN: 123 456 78", "123 456 78")]
    [InlineData("TFN: 123 456 789", "123 456 789")]               // a label needs no check
    public void ALabelledTfn_IsLevel3_WithNoCheck(string text, string value) => One(text, "au.tfn", value, RiskLevel.Level3);

    [Fact]
    public void AnUnlabelledGroupedTfnThatPassesTheCheck_IsAQuestion_AndOneThatFailsIsNot()
    {
        One("ref " + Tfn + " end", "au.tfn", Tfn, RiskLevel.Level1);
        One("ref 123-456-782 end", "au.tfn", "123-456-782", RiskLevel.Level1);
        Assert.False(TfnOk("123456789"));
        None("ref 123 456 789 end", "au.tfn");
        None("ref 000 000 000 end", "au.tfn");
        None("ref 123 456-782 end", "au.tfn");                       // two separator styles
        None("ref 123456782 end", "au.tfn");                         // nine digits together with no label are not read
    }

    [Theory]
    [InlineData("ABN 51 824 753 556")]
    [InlineData("ACN 004 085 616")]
    [InlineData("ACN: 123 456 782")]
    [InlineData("ABN: 123 456 782")]
    [InlineData("BSB 062-001 Account 12345678 BSB")]
    [InlineData("ARBN 123 456 782")]
    public void ABusinessOrBranchIdentifier_IsNotReadAsATfn(string text) => None(text, "au.tfn");

    [Theory]
    [InlineData("TFN: 123 456 782 12 March", "123 456 782")]
    [InlineData("TFN: 123 456 782, thanks", "123 456 782")]
    [InlineData("TFN: 123 456 782 2026-05-30", "123 456 782")]
    [InlineData("TFN: 123 456 782 10:30", "123 456 782")]
    [InlineData("My TFN: 123 456 782.", "123 456 782")]
    public void ATfn_IsExactlyTheValue_AndTheTextNextToItIsNotPartOfIt(string text, string value) => One(text, "au.tfn", value);

    [Fact]
    public void ALabelledTfnIsFollowedToItsRepeats()
    {
        var found = Found("TFN: 123 456 782 and again 123456782", "au.tfn");
        Assert.Equal(["123 456 782", "123456782"], found);
    }

    // ---- Medicare ----

    [Theory]
    [InlineData("Medicare: 2123 45670 1", "2123 45670 1")]
    [InlineData("Medicare card number 2123456701", "2123456701")]
    [InlineData("Medicare no. 2123 45670 1 2", "2123 45670 1 2")]
    [InlineData("medicare: 2123456701/2", "2123456701/2")]
    [InlineData("Medicare card: 9876 54321 0", "9876 54321 0")]    // a label needs no check and no first digit
    public void ALabelledMedicareNumber_IsLevel3(string text, string value) => One(text, "au.medicare", value, RiskLevel.Level3);

    [Fact]
    public void AnUnlabelledGroupedMedicareNumberThatPassesTheCheck_IsAQuestion()
    {
        string good = MedicareWithCheck("21234567", '1');
        string grouped = good[..4] + " " + good[4..9] + " " + good[9..];
        Assert.Equal("2123 45670 1", grouped);
        One("ref " + grouped + " end", "au.medicare", grouped, RiskLevel.Level1);
        string bad = InvalidMedicare("21234567", '1');
        None("ref " + bad[..4] + " " + bad[4..9] + " " + bad[9..] + " end", "au.medicare");
        None("ref 1123 45670 1 end", "au.medicare");                 // a first digit outside 2-6
        None("ref 2123456701 end", "au.medicare");                   // ten digits together with no label are not read
    }

    [Theory]
    [InlineData("Medicare: 2123 45670 1 12 March", "2123 45670 1")]
    [InlineData("Medicare: 2123456701, thanks", "2123456701")]
    [InlineData("Medicare number 2123 45670 1 2 people", "2123 45670 1 2")]
    public void AMedicareNumber_IsExactlyTheValue(string text, string value) => One(text, "au.medicare", value);

    // ---- passport, driver licence ----

    [Theory]
    [InlineData("Passport: N1234567", "N1234567")]
    [InlineData("Australian passport PA1234567", "PA1234567")]
    [InlineData("passport no. n1234567", "n1234567")]
    [InlineData("Passport number: M0993353", "M0993353")]
    public void ALabelledPassport_IsLevel3(string text, string value) => One(text, "au.passport", value, RiskLevel.Level3);

    [Theory]
    [InlineData("N1234567")]
    [InlineData("Passport: 1234567")]
    [InlineData("Passport: ABC1234567")]
    [InlineData("Passport: N12345")]
    public void APassportShapeWithNoLabelOrWithAnotherShape_IsNotRead(string text) => None(text, "au.passport");

    [Theory]
    [InlineData("Passport: N1234567 expires 2030", "N1234567")]
    [InlineData("Passport: N1234567, DOB 1990", "N1234567")]
    public void APassport_IsExactlyTheValue(string text, string value) => One(text, "au.passport", value);

    [Theory]
    [InlineData("Driver licence: 12345678", "12345678")]
    [InlineData("Driver's licence number: AB123456", "AB123456")]
    [InlineData("DL: 123 456 78", "123 456 78")]
    [InlineData("licence no 1234-5678", "1234-5678")]
    [InlineData("Drivers license: 1234567890", "1234567890")]
    public void ALabelledDriverLicence_IsLevel3(string text, string value) => One(text, "au.driver_licence", value, RiskLevel.Level3);

    [Theory]
    [InlineData("12345678")]
    [InlineData("Driver licence: 1234")]
    [InlineData("Driver licence: 12345678901")]
    public void ALicenceShapeWithNoLabelOrAnotherLength_IsNotRead(string text) => None(text, "au.driver_licence");

    // ---- bank account, BSB ----

    [Theory]
    [InlineData("Account number: 12345678", "12345678")]
    [InlineData("a/c 123 456 789", "123 456 789")]
    [InlineData("Savings account 1234567", "1234567")]
    [InlineData("acct: 12345-678", "12345-678")]
    public void ALabelledAccountNumber_IsLevel3(string text, string value) => One(text, "au.bank_account", value, RiskLevel.Level3);

    [Theory]
    [InlineData("BSB 062-001")]
    [InlineData("BSB: 062001")]
    [InlineData("12345678")]
    [InlineData("Account number: 1234")]
    public void ABsbOrAnUnlabelledNumber_IsNotAnAccount(string text) => None(text, "au.bank_account");

    // ---- phone ----

    [Theory]
    [InlineData("Mobile: 0412 345 678", "0412 345 678")]
    [InlineData("Call 0412-345-678 now", "0412-345-678")]
    [InlineData("Tel: (02) 9876 5432", "(02) 9876 5432")]
    [InlineData("Phone 02 9876 5432", "02 9876 5432")]
    [InlineData("call 03 9876 5432 now", "03 9876 5432")]
    [InlineData("call (07) 3876 5432 now", "(07) 3876 5432")]
    [InlineData("call 08 9876 5432 now", "08 9876 5432")]
    [InlineData("+61 412 345 678", "+61 412 345 678")]
    [InlineData("Ring +61 2 9876 5432 today", "+61 2 9876 5432")]
    [InlineData("+61412345678", "+61412345678")]
    [InlineData("Mobile: 0412345678", "0412345678")]
    [InlineData("Tel: 0298765432", "0298765432")]
    public void AnAustralianPhoneNumber_IsLevel2(string text, string value) => One(text, "au.phone", value, RiskLevel.Level2);

    [Theory]
    [InlineData("1800 123 456")]
    [InlineData("13 12 34")]
    [InlineData("1300 123 456")]
    [InlineData("1900 123 456")]
    [InlineData("9876 5432")]
    [InlineData("0412345678")]                                      // ten compact digits with no label and no +61
    [InlineData("Tel: 020 7946 0123")]                              // UK
    [InlineData("Tel: (416) 555-0199")]                             // Canada
    [InlineData("Tel: 212-555-0199")]                               // U.S.
    [InlineData("+44 412 345 678")]
    [InlineData("+1 0412 345 678")]
    [InlineData("Tel: 0612 345 678")]                               // 06 is not an Australian prefix
    [InlineData("Tel: 0112 345 678")]
    public void AnotherNumber_IsNotAnAustralianPhone(string text) => None(text, "au.phone");

    // ---- address, postcode ----

    [Theory]
    [InlineData("45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Unit 2, 17 Jones St, Hobart TAS 7000", "Unit 2, 17 Jones St, Hobart TAS 7000")]
    [InlineData("2/17 Jones St, Perth WA 6000", "2/17 Jones St, Perth WA 6000")]
    [InlineData("Level 7 17 Jones St, North Sydney NSW 2060", "Level 7 17 Jones St, North Sydney NSW 2060")]
    [InlineData("PO Box 87, Darwin NT 0800", "PO Box 87, Darwin NT 0800")]
    [InlineData("GPO Box 1777Q, Melbourne VIC 3001", "GPO Box 1777Q, Melbourne VIC 3001")]
    [InlineData("12 Smith Rd Brisbane QLD 4000", "12 Smith Rd Brisbane QLD 4000")]
    [InlineData("1 Main St, Canberra ACT 2600", "1 Main St, Canberra ACT 2600")]
    [InlineData("5 Elm Ave, Adelaide SA 5000", "5 Elm Ave, Adelaide SA 5000")]
    [InlineData("45 george st, sydney nsw 2000", "45 george st, sydney nsw 2000")]
    [InlineData("45 George St\nSydney NSW 2000", "45 George St\nSydney NSW 2000")]
    public void AnAddressThatEndsInAValidStateAndPostcode_IsLevel2(string text, string value) => One(text, "au.address", value, RiskLevel.Level2);

    [Theory]
    [InlineData("45 George St, Sydney NSW 3000")]                   // 3000 is a Victorian postcode
    [InlineData("45 George St, Sydney NSW 2000x")]
    [InlineData("45 George St, Sydney 2000")]
    [InlineData("45 George St, Sydney New South Wales 2000")]
    [InlineData("45 George St, Sydney NSW 200")]
    [InlineData("45 George St, Sydney NSW 20000")]
    [InlineData("45 George St, Hobart TAS 8000")]
    [InlineData("45 George St, Darwin NT 0200")]                    // 0200 is an ACT postcode
    [InlineData("Sydney NSW 2000 and Sydney")]
    public void WithoutAValidStateAndPostcodePair_ThereIsNoAddress(string text) => Assert.DoesNotContain(Found(text, "au.address"), v => v.Contains("George"));

    [Theory]
    [InlineData("Postcode: 2000", "2000")]
    [InlineData("post code 0800", "0800")]
    [InlineData("NSW 2000", "NSW 2000")]
    [InlineData("see QLD 4000 now", "QLD 4000")]
    public void AValidPostcodeAloneIsAQuestion(string text, string value) => One(text, "au.address", value, RiskLevel.Level1);

    [Theory]
    [InlineData("Postcode: 0123")]                                   // outside every range
    [InlineData("NSW 3000")]
    [InlineData("nsw 2000")]
    [InlineData("Sydney 2000")]
    [InlineData("order 2000")]
    public void ANumberThatIsNotAValidPostcode_IsNotAQuestion(string text) => None(text, "au.address");

    // ---- names ----

    [Theory]
    [InlineData("Full name: Jane Citizen", "Jane Citizen", RiskLevel.Level2)]
    [InlineData("Surname: O'Brien-Smith", "O'Brien-Smith", RiskLevel.Level2)]
    [InlineData("Customer name: Jane Citizen", "Jane Citizen", RiskLevel.Level2)]
    [InlineData("Name: Jane Citizen", "Jane Citizen", RiskLevel.Level1)]
    [InlineData("Dr Jane Citizen", "Jane Citizen", RiskLevel.Level1)]
    [InlineData("Mr. John Smith", "John Smith", RiskLevel.Level1)]
    [InlineData("Full name: Mohd. Rafi", "Mohd. Rafi", RiskLevel.Level2)]
    public void AName_IsReadBehindALabelOrAnHonorific(string text, string value, RiskLevel level) => One(text, "au.name", value, level);

    [Theory]
    [InlineData("Full name: Jane Citizen. Thanks", "Jane Citizen")]
    [InlineData("Full name: Jane Citizen. Please call", "Jane Citizen")]
    [InlineData("Full name: Jane Citizen.", "Jane Citizen")]
    [InlineData("Full name: Jane Citizen, thanks", "Jane Citizen")]
    [InlineData("Full name: Jane J. Citizen", "Jane J. Citizen")]
    [InlineData("Full name: J.R. Smith", "J.R. Smith")]
    [InlineData("Full name: Jane Citizen Jr. thanks", "Jane Citizen Jr.")]
    [InlineData("Full name: Jane Citizen\nTFN: 123 456 782", "Jane Citizen")]
    public void AName_EndsBeforeTheSentenceThatFollowsIt(string text, string value) => One(text, "au.name", value);

    [Theory]
    [InlineData("Jane Citizen")]
    [InlineData("jane citizen")]
    [InlineData("Full name: jane citizen")]
    [InlineData("Nom complet : Jean Dupont")]
    public void WithoutALabelOrWithALowerCaseName_NothingIsRead(string text) => None(text, "au.name");

    // ---- neutral text and other scripts ----

    [Theory]
    [InlineData("Order 123456789 shipped on 2026-12-18 at 14:30 for $1,234.56")]
    [InlineData("Invoice 416 total 125000")]
    [InlineData("Shop 4 - total 125000")]
    [InlineData("Meeting at 10:30 on 12 March 2026 in room 5")]
    [InlineData("The year 2000 and the postcode of nobody")]
    [InlineData("연락처 010-1234-5678 이메일 user@example.test")]
    [InlineData("電話 03-1234-5678 マイナンバー 123456789018")]
    [InlineData("TFN: １２３ ４５６ ７８２")]                       // full-width digits are not read
    public void NeutralTextAndOtherScripts_ProduceNoAustraliaCandidate(string text) => NoAustraliaCandidate(text);

    // ---- hostile input ----

    [Theory]
    [InlineData("TFN: 123 456 782, ")]
    [InlineData("45 George St, Sydney NSW 2000 ")]
    [InlineData("Medicare: 2123 45670 1 ")]
    [InlineData("Full name: Jane Citizen\n")]
    [InlineData("1 2 3 4 5 6 7 8 9 ")]
    [InlineData("12 may street ")]
    [InlineData("A.B.C.D. ")]
    [InlineData("0412 345 678 ")]
    public void HostileLongInput_StaysLinear(string unit)
    {
        string text = string.Concat(Enumerable.Repeat(unit, 400_000 / unit.Length));
        var watch = Stopwatch.StartNew();
        _ = Run(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed.ToString());
    }

    [Fact]
    public void ADetectorNeverReturnsOverlappingCandidatesOfItsOwn()
    {
        const string text = "TFN: 123 456 782 Medicare: 2123 45670 1 Passport: N1234567 Tel: 0412 345 678 45 George St, Sydney NSW 2000 Full name: Jane Citizen Account number: 12345678";
        foreach (var group in Run(text).GroupBy(c => c.DetectorId!.Value))
        {
            var ordered = group.OrderBy(c => c.Span.Start).ToList();
            for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.Start + ordered[i - 1].Span.Length <= ordered[i].Span.Start, group.Key);
        }
    }
}
