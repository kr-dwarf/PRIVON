using Privon.Core;
using Privon.Detection;
using Privon.AuProductIntegration;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.6 (AU-WP01): the adjacent-information contract (docs/au-pack.md, "Over-protection and adjacent information"; the contract fixed for the UK pack and applied to Canada
// in 0.4.5). A replaced span is the value and nothing else; an ambiguous input is protected, not cut. SYNTHETIC values only. The cases are the ones that failed in the Canada pack
// (a date or count before an address, a day number or count after a labelled number, a sentence after a name) written for the Australian shapes.
public sealed class AuBoundaryTests
{
    private static List<DetectionCandidate> Run(string text) =>
        AuIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text)))).ToList();

    private static List<string> Found(string text, string detectorId) =>
        Run(text).Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start)
            .Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    private static void Exactly(string text, string detectorId, string value) => Assert.Equal([value], Found(text, detectorId));

    // ---- an address starts at its own street number ----

    [Theory]
    [InlineData("On 12 March, 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("On 12 March we shipped to 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Qty 5 items, 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Ship 2 people, 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Order 66 shipped 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Invoice 4521 sent to 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("At 5 p.m. 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Deliver 3 pages 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("On 12 March street fair at 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Meet 5 may place the order at 45 George St, Sydney NSW 2000", "45 George St, Sydney NSW 2000")]
    [InlineData("Order 12 Main St, Sydney NSW 2000", "12 Main St, Sydney NSW 2000")]
    public void AnAddress_DoesNotSwallowADateCountTimeOrOrderNumberBeforeIt(string text, string address) => Exactly(text, "au.address", address);

    [Theory]
    [InlineData("On 12 March we shipped to Sydney NSW 2000")]
    [InlineData("#12 - 5 items in box, Sydney NSW 2000")]
    public void WithNoStreetNumberOfItsOwn_OnlyTheStateAndPostcodeIsAQuestion(string text)
    {
        Assert.Equal(["NSW 2000"], Found(text, "au.address"));
        Assert.Equal(RiskLevel.Level1, Run(text).Single(c => c.DetectorId!.Value == "au.address").RiskLevel);
    }

    [Theory]
    [InlineData("5 may street, sydney nsw 2000")]
    [InlineData("12 March Road, Hobart TAS 7000")]
    [InlineData("31 May Street, Melbourne VIC 3000")]
    [InlineData("5 Items Lane, Perth WA 6000")]
    [InlineData("Apt 5 - 123 Main St, Sydney NSW 2000")]
    [InlineData("12 may st, unit 5, Sydney NSW 2000")]
    [InlineData("12 may st, Level 3, Sydney NSW 2000")]
    [InlineData("5 may street Floor 3, Sydney NSW 2000")]
    [InlineData("5 may street Hwy 7, Sydney NSW 2000")]
    [InlineData("5 May Street West 100, Sydney NSW 2000")]
    [InlineData("12 may street north 15, Sydney NSW 2000")]
    public void AStreetNamedLikeAMonthOrACount_StaysWhole(string address) => Exactly(address, "au.address", address);

    // ---- a labelled number does not take the day, the count or the hour after it ----

    [Theory]
    [InlineData("TFN: 123 456 782 12 March", "au.tfn", "123 456 782")]
    [InlineData("Medicare: 2123 45670 1 12 March", "au.medicare", "2123 45670 1")]
    [InlineData("Driver licence: 1234 56789 12 March", "au.driver_licence", "1234 56789")]
    [InlineData("Driver licence: 12345-67890 12 people", "au.driver_licence", "12345-67890")]
    [InlineData("Account number: 12345-004-1234567 12 March", "au.bank_account", "12345-004-1234567")]
    [InlineData("Account number: 12345-678 12 hours", "au.bank_account", "12345-678")]
    [InlineData("Account number: 1234 5678 12 p.m.", "au.bank_account", "1234 5678")]
    [InlineData("Passport: N1234567 12 March", "au.passport", "N1234567")]
    [InlineData("Mobile: 0412 345 678 12 March", "au.phone", "0412 345 678")]
    public void ALabelledNumber_StopsBeforeADateCountOrTimeThatFollows(string text, string detectorId, string value) => Exactly(text, detectorId, value);

    // Two digits after a blank-written number may be its last group or a count: ambiguous, protected whole (the UK rule).
    [Theory]
    [InlineData("Account number: 1234 5678 12 hours", "au.bank_account", "1234 5678 12")]
    [InlineData("Driver licence: 12 345 67 days", "au.driver_licence", "12 345 67")]
    [InlineData("Account number: 1234 56 days", "au.bank_account", "1234 56")]
    public void ATrailingTwoDigitGroupBeforeACountWord_IsProtectedWhenAmbiguous(string text, string detectorId, string value) => Exactly(text, detectorId, value);

    // ---- a name ends before the sentence that follows it ----

    [Theory]
    [InlineData("Hello team, Full name: Jane Citizen. Thanks!", "Jane Citizen")]
    [InlineData("Full name: Jane Citizen. Thanks", "Jane Citizen")]
    [InlineData("Full name: Mohd. Rafi. Thanks", "Mohd. Rafi")]
    [InlineData("Full name: Jane E\u0301. Citizen", "Jane E\u0301. Citizen")]
    public void ANameEndsBeforeTheSentenceThatFollowsIt(string text, string name) => Exactly(text, "au.name", name);

    // ---- the text around a value survives the replacement character for character: the processor-level cases are in the App tests ----
    // ---- AU-WP01 independent review (Opus), first failures kept in the record: written before the fix ----

    // Opus important 1: the French day or count that the Canada pack cuts off must be cut off by Australia as well, or the longer Australian candidate wins the shared resolver.
    [Theory]
    [InlineData("Account no: 12345-678 12 pièces", "au.bank_account", "12345-678")]
    [InlineData("Account no: 12345-678 12 mars", "au.bank_account", "12345-678")]
    [InlineData("Account no: 12345-678 3 jours", "au.bank_account", "12345-678")]
    [InlineData("Driver licence: 12-345-678 12 mars", "au.driver_licence", "12-345-678")]
    public void AFrenchDayOrCountAfterALabelledNumber_IsNotPartOfIt(string text, string detectorId, string value) => Exactly(text, detectorId, value);

    // Opus important 2: the blank-separated individual reference number is a digit of the card, not a time, a month day or a clock hour.
    [Theory]
    [InlineData("Medicare: 2123456701 5 p.m.", "2123456701")]
    [InlineData("Medicare: 2123456701 2 a.m.", "2123456701")]
    [InlineData("Medicare: 2123456701 1 March", "2123456701")]
    [InlineData("Medicare: 2123 45670 1 3 mars", "2123 45670 1")]
    [InlineData("Medicare: 2123456701 5 p.m. tomorrow", "2123456701")]
    public void AMedicareIrnAfterABlank_DoesNotTakeATimeOrADay(string text, string value) => Exactly(text, "au.medicare", value);

    // The two readings that stay (an IRN is a card digit; a digit before a count word is kept, the two-digit-count rule), so the fix removes nothing else.
    [Theory]
    [InlineData("Medicare: 2123456701 2", "2123456701 2")]
    [InlineData("Medicare: 2123456701/2", "2123456701/2")]
    [InlineData("Medicare: 2123 45670 1 2", "2123 45670 1 2")]
    public void AMedicareIrn_IsStillReadWhenNothingAdjacentIsATimeOrADay(string text, string value) => Exactly(text, "au.medicare", value);
    // ---- AU-WP01 controller order (before QA): the three shapes recorded as limits are checked against G1-1. A value behind its own label that stays in clear is a protection
    // omission; first failures kept in the record (written before the fix) ----

    [Theory]
    [InlineData("TFN: 12 345 678", "12 345 678")]
    [InlineData("Tax file number 12-345-678", "12-345-678")]
    [InlineData("TFN: 12 345 678 12 March", "12 345 678")]
    public void ALabelledEightDigitTfnInGroupsOfTwoThreeThree_IsProtected(string text, string value) => Exactly(text, "au.tfn", value);

    [Theory]
    [InlineData("Driver licence: AB 12 345", "AB 12 345")]
    [InlineData("DL: AB 12345678", "AB 12345678")]
    [InlineData("Driver licence: AB12 345", "AB12 345")]
    [InlineData("Driver licence: 12345678 and more", "12345678")]
    public void ALabelledLicenceWithABlankAfterItsLetters_IsProtected_AndNeverTakesALowercaseWord(string text, string value) => Exactly(text, "au.driver_licence", value);

    [Theory]
    [InlineData("Full name: Jane van der Berg", "Jane van der Berg")]
    [InlineData("Full name: Jan van den Berg", "Jan van den Berg")]
    [InlineData("Full name: Jane van de Berg", "Jane van de Berg")]
    [InlineData("Full name: Jane von der Heide", "Jane von der Heide")]
    [InlineData("Full name: Jane van der Berg. Thanks!", "Jane van der Berg")]
    [InlineData("Full name: Jane Citizen. Thanks!", "Jane Citizen")]
    public void ALabelledNameWithACompoundParticle_IsProtectedWhole(string text, string value) => Exactly(text, "au.name", value);
}
