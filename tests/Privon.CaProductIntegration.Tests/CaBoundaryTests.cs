using Privon.Core;
using Privon.Detection;
using Privon.CaProductIntegration;

namespace Privon.CaProductIntegration.Tests;

// PRIVON 0.4.5 fix (adjacent-information boundary, docs/release-gate.md "Residual UK telephone forms" and docs/ca-pack.md "Boundary rules"). SYNTHETIC values only.
// The contract applied here is the one fixed for the UK pack: a replaced span is the value and nothing else. A date, a time, a quantity, an order number or an ordinary word
// next to a value is information the product has no way to restore, so it must never be swallowed. A span that fits the documented shape of the value (a labelled digit run,
// a civic number with words and a postal code) is not cut when the input is ambiguous. Expected spans come from that contract, not from what the code returned.
public sealed class CaBoundaryTests
{
    private static List<DetectionCandidate> Run(string text) =>
        CaIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text)))).ToList();

    private static List<string> Found(string text, string detectorId) =>
        Run(text).Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start)
            .Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    private static void Exactly(string text, string detectorId, string value) => Assert.Equal([value], Found(text, detectorId));

    // ---- a day number, a count or a time after a labelled value belongs to the next information, not to the value ----

    [Theory]
    [InlineData("Health card: 1234 567 890 12 March", "1234 567 890")]
    [InlineData("Health card: 1234 567 890 12 mars", "1234 567 890")]
    [InlineData("Health card: 1234 567 890 5 items", "1234 567 890")]
    [InlineData("Health card: 1234 567 890 12 p.m.", "1234 567 890")]
    public void ALabelledHealthNumber_StopsBeforeADateCountOrTimeThatFollows(string text, string value) => Exactly(text, "ca.health_card", value);

    [Theory]
    [InlineData("Account number: 12345-004-1234567 12 March", "12345-004-1234567")]
    [InlineData("Account number: 12345-004-1234567 12 mars", "12345-004-1234567")]
    [InlineData("Account number: 1234 5678 3 people", "1234 5678")]
    public void ALabelledBankAccount_StopsBeforeADateCountOrTimeThatFollows(string text, string value) => Exactly(text, "ca.bank_account", value);

    [Theory]
    [InlineData("Driver's licence: A1234-56789-01234 12 March", "A1234-56789-01234")]
    [InlineData("Driver's licence: A1234-56789-01234 12 mars", "A1234-56789-01234")]
    [InlineData("Driver's licence: 1234 56789 01234 12 people", "1234 56789 01234")]
    [InlineData("Driver's licence: 1234 56789 01234 9 a.m.", "1234 56789 01234")]
    public void ALabelledLicence_IsStillReadWhole_AndStopsBeforeADateCountOrTimeThatFollows(string text, string value) => Exactly(text, "ca.driver_licence", value);

    // the same groups with nothing after them, or with a group that is part of the number, are unchanged
    [Theory]
    [InlineData("Health card: 1234 567 890 12", "ca.health_card", "1234 567 890 12")]
    [InlineData("Health card: 1234 567 890 AB", "ca.health_card", "1234 567 890 AB")]
    [InlineData("Account number: 1234 5678 12", "ca.bank_account", "1234 5678 12")]
    [InlineData("Account number: 1234 5678 12.", "ca.bank_account", "1234 5678 12")]
    [InlineData("Driver's licence: 1234 56789 0123 12", "ca.driver_licence", "1234 56789 0123 12")]
    [InlineData("Health card: 1234-2012-34", "ca.health_card", "1234-2012-34")]
    public void TheGroupsOfTheNumberItselfAreStillRead(string text, string detectorId, string value) => Exactly(text, detectorId, value);

    // ---- the optional version code is a code only when the number ends there; a word that goes on is not part of the number ----

    [Theory]
    [InlineData("Health card number 1234567890 ON file", "1234567890")]
    [InlineData("Health card number 1234567890 ON the card", "1234567890")]
    [InlineData("Health card: 1234 567 890 QC Smith", "1234 567 890 QC")]
    [InlineData("Health card: 1234 567 890 AB 12 March", "1234 567 890 AB")]
    [InlineData("Health card: 1234 567 890 AB 2026-05-30", "1234 567 890 AB")]
    public void AVersionCodeStaysPartOfTheNumberWhenTextFollowsItUnlessItIsAnOrdinaryWord_Earlier(string text, string value) => Exactly(text, "ca.health_card", value);

    [Theory]
    [InlineData("OHIP: 1234 567 890 AB", "1234 567 890 AB")]
    [InlineData("OHIP: 1234 567 890 AB.", "1234 567 890 AB")]
    [InlineData("OHIP: 1234 567 890 AB, DOB 1990", "1234 567 890 AB")]
    [InlineData("OHIP: 1234 567 890 AB\nDOB", "1234 567 890 AB")]
    [InlineData("Health card number 1234567890 ON", "1234567890 ON")]
    public void AVersionCodeAtTheEndOfTheNumberIsStillPartOfIt(string text, string value) => Exactly(text, "ca.health_card", value);

    // ---- an address starts at its own civic number, not at a date, a time, a count or an order number before it ----

    [Theory]
    [InlineData("On 12 March, 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("On 12 March we shipped to 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("12 mars, 1 rue Sainte-Catherine Ouest, Montréal QC H3B 1A1", "1 rue Sainte-Catherine Ouest, Montréal QC H3B 1A1")]
    [InlineData("Le 15 mai, 123 rue Principale, Montréal QC H3B 1A1", "123 rue Principale, Montréal QC H3B 1A1")]
    [InlineData("Qty 5 items, 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("Ship 2 people, 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("Order 66 shipped 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("Invoice 4521 sent to 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("At 5 p.m. 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("Deliver 3 pages 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    public void AnAddress_DoesNotSwallowADateCountTimeOrOrderNumberBeforeIt(string text, string address) => Exactly(text, "ca.address", address);

    [Theory]
    [InlineData("On 12 March we shipped to Toronto ON M5V 2T6")]
    [InlineData("#12 - 5 items in box, Toronto ON M5V 2T6")]
    [InlineData("On 12 March we shipped Toronto ON M5V 2T6")]
    public void WithNoCivicNumberOfItsOwn_OnlyThePostalCodeIsAQuestion(string text)
    {
        Assert.Equal(["M5V 2T6"], Found(text, "ca.address"));
        Assert.Equal(RiskLevel.Level1, Run(text).Single(c => c.DetectorId!.Value == "ca.address").RiskLevel);
    }

    // a street, a box or a route whose name looks like a month or a count is still an address (an ambiguous input is protected, not cut)
    [Theory]
    [InlineData("123 March Road, Ottawa ON K2K 1X1")]
    [InlineData("12 March Road, Ottawa ON K2K 1X1")]
    [InlineData("31 May Street, Toronto ON M5V 2T6")]
    [InlineData("5 Items Lane, Toronto ON M5V 2T6")]
    [InlineData("1 rue Sainte-Catherine Ouest, Montréal QC H3B 1A1")]
    [InlineData("Apt 5 - 123 Main St, Toronto ON M5V 2T6")]
    [InlineData("123 Main St, Unit 5, Toronto ON M5V 2T6")]
    [InlineData("5-123 Main St, Toronto ON M5V 2T6")]
    [InlineData("PO Box 12, Toronto ON M5V 2T6")]
    public void AnAddressThatLooksLikeADateOrCountButIsAStreet_IsStillReadWhole(string address) => Exactly(address, "ca.address", address);

    // ---- a name ends at the end of the name; the sentence that follows is not part of it ----

    [Theory]
    [InlineData("Full name: Marie Tremblay. Thanks", "Marie Tremblay")]
    [InlineData("Full name: Marie Tremblay. Please call", "Marie Tremblay")]
    [InlineData("Nom complet : Jean-François Gagnon. Merci", "Jean-François Gagnon")]
    [InlineData("Full name: Marie Tremblay.", "Marie Tremblay")]
    public void ANameEndsBeforeTheSentenceThatFollowsIt(string text, string name) => Exactly(text, "ca.name", name);

    [Theory]
    [InlineData("Full name: Marie J. Tremblay", "Marie J. Tremblay")]
    [InlineData("Full name: J.R. Smith", "J.R. Smith")]
    [InlineData("Full name: Marie Tremblay Jr. thanks", "Marie Tremblay Jr.")]
    [InlineData("Full name: Dr. Marie Tremblay", "Dr. Marie Tremblay")]
    public void InitialsAndShortAbbreviationsInsideOrAfterANameStayPartOfIt(string text, string name) => Exactly(text, "ca.name", name);

    // ---- review findings (Opus, 36d4488): the refusal must not drop a labelled value, an NFD initial must not cut a name, a capital street word keeps an address ----

    // When refusing the last group would leave too few digits for the value, the input is ambiguous: it is protected whole, not cut and not dropped.
    [Theory]
    [InlineData("Health card: 1234 567 89 days", "ca.health_card", "1234 567 89")]
    [InlineData("Health card: 12 34 56 78 days", "ca.health_card", "12 34 56 78")]
    [InlineData("Account number: 1234 56 days", "ca.bank_account", "1234 56")]
    [InlineData("Account no: 123 45 items", "ca.bank_account", "123 45")]
    [InlineData("Health card: 1234 567 890 12 March", "ca.health_card", "1234 567 890")]
    public void WhenTheCutLeavesTooFewDigits_TheValueIsProtectedWhole_NotDropped(string text, string detectorId, string value) => Exactly(text, detectorId, value);

    [Theory]
    [InlineData("Nom : E\u0301. Tremblay", "E\u0301. Tremblay")]
    [InlineData("Mme E\u0301. Gagnon", "E\u0301. Gagnon")]
    [InlineData("Nom : Marie E\u0301. Tremblay", "Marie E\u0301. Tremblay")]
    [InlineData("Full name: \u00C9. Tremblay", "\u00C9. Tremblay")]
    public void AnInitialWrittenInDecomposedForm_KeepsTheFullStopAndTheSurname(string text, string name) => Exactly(text, "ca.name", name);

    [Theory]
    [InlineData("Order 12 Main St, Toronto ON M5V 2T6", "12 Main St, Toronto ON M5V 2T6")]
    [InlineData("Invoice 5 Rue Principale, Montr\u00E9al QC H3B 1A1", "5 Rue Principale, Montr\u00E9al QC H3B 1A1")]
    public void ANumberAfterAnOrderWordFollowedByACapitalStreetWord_IsStillAnAddress(string text, string address) => Exactly(text, "ca.address", address);

    // ---- QA ca2 follow-up (Controller): a lower-case street named like a month or a count is a street; the tail of a licence and a version code are protected when the input is ambiguous ----

    [Theory]
    [InlineData("5 may street, toronto on m5v 2t6")]
    [InlineData("12 may st, Toronto ON M5V 2T6")]
    [InlineData("5 days road, Toronto ON M5V 2T6")]
    [InlineData("30 avril street, Montr\u00E9al QC H2X 1K4")]
    [InlineData("12 mars rue, Montr\u00E9al QC H3B 1A1")]
    [InlineData("5 march avenue, Ottawa ON K2K 1X1")]
    [InlineData("5 items lane, Toronto ON M5V 2T6")]
    public void ALowerCaseStreetNamedLikeAMonthOrACount_IsStillAnAddress(string address) => Exactly(address, "ca.address", address);

    [Theory]
    [InlineData("On 12 may we shipped to Toronto ON M5V 2T6")]
    [InlineData("On 12 march, shipped Toronto ON M5V 2T6")]
    [InlineData("5 days later Toronto ON M5V 2T6")]
    public void ALowerCaseDateOrCountThatIsNoStreet_StillDoesNotStartAnAddress(string text) => Assert.Equal(["M5V 2T6"], Found(text, "ca.address"));

    // Two digits after a blank-separated number may be its last group or a count ("67 days"): ambiguous, so protected (the UK rule). A group set apart by another separator style
    // ("A1234-56789-01234 12 people"), or one the value cannot hold, is the next information. Dates and times are never part of a value.
    [Theory]
    [InlineData("DL: 12 345 67 days", "ca.driver_licence", "12 345 67")]
    [InlineData("Driver's licence: 12 345 67 people", "ca.driver_licence", "12 345 67")]
    [InlineData("Health card: 1234 567 890 12 people", "ca.health_card", "1234 567 890 12")]
    [InlineData("Account number: 1234 5678 12 hours", "ca.bank_account", "1234 5678 12")]
    [InlineData("Driver's licence: A1234-56789-01234 12 people", "ca.driver_licence", "A1234-56789-01234")]
    [InlineData("Health card: 1234-567-890 12 people", "ca.health_card", "1234-567-890")]
    [InlineData("Account number: 12345-004-1234567 12 hours", "ca.bank_account", "12345-004-1234567")]
    [InlineData("Driver's licence: 1234 56789 01234 12 people", "ca.driver_licence", "1234 56789 01234")]
    [InlineData("DL: 12 345 67 12 March", "ca.driver_licence", "12 345 67")]
    [InlineData("Health card: 1234 567 890 12 p.m.", "ca.health_card", "1234 567 890")]
    public void ATrailingTwoDigitGroupBeforeACountWord_IsProtectedWhenAmbiguous_AndCutWhenClear(string text, string detectorId, string value) => Exactly(text, detectorId, value);

    // A version code of one or two capitals is part of the number unless the letters are an ordinary word that goes on with text (ON file, IN stock, AT the door).
    [Theory]
    [InlineData("OHIP: 1234 567 890 AB is on file", "1234 567 890 AB")]
    [InlineData("OHIP: 1234 567 890 AB Smith", "1234 567 890 AB")]
    [InlineData("Health card: 1234 567 890 QC valid until 2027", "1234 567 890 QC")]
    [InlineData("Health card number 1234567890 ON file", "1234567890")]
    [InlineData("Health card number 1234567890 IN stock", "1234567890")]
    [InlineData("Health card number 1234567890 AT the door", "1234567890")]
    [InlineData("Health card number 1234567890 OR later", "1234567890")]
    [InlineData("Health card number 1234567890 ON", "1234567890 ON")]
    [InlineData("OHIP: 1234 567 890 AB", "1234 567 890 AB")]
    public void AVersionCodeFollowedByMoreText_IsPartOfTheNumberUnlessItIsAnOrdinaryWord(string text, string value) => Exactly(text, "ca.health_card", value);

    // Round 3 review (Opus): a full stop after a known abbreviation of three or four letters is part of the name; "pièces" (accented) is a count word.
    [Theory]
    [InlineData("Nom : Ste. Marie Gagnon", "Ste. Marie Gagnon")]
    [InlineData("Nom : Mme. Marie Gagnon", "Mme. Marie Gagnon")]
    [InlineData("Full name: Geo. Washington", "Geo. Washington")]
    [InlineData("Full name: Mohd. Rafi", "Mohd. Rafi")]
    public void AFullStopAfterAKnownAbbreviationStaysPartOfTheName(string text, string name) => Exactly(text, "ca.name", name);

    [Fact]
    public void AnAccentedCountWord_IsACountWord()
    {
        Exactly("Account no: 12345-678 12 pi\u00E8ces", "ca.bank_account", "12345-678");
        Assert.Equal(["H2X 1K4"], Found("Livr\u00E9 5 pi\u00E8ces \u00E0 Montr\u00E9al QC H2X 1K4", "ca.address"));
        Assert.Equal(["H2X 1K4"], Found("Livre\u0301 5 pie\u0300ces a\u0300 Montre\u0301al QC H2X 1K4", "ca.address"));
    }

    // Controller (2026-12-19): the documented over-inclusion "On 12 March street fair at 123 Main St" is a clear date in front of an address and is fixed. When a month or count word is
    // made a street by a following word (a capital word or a street-type word) that does not close the street phrase, and a later civic number of its own (not a unit) still starts an
    // address before the same postal code, the earlier number is the date or count. A street phrase closed by a comma or a line break stays an address (ambiguous: protected).
    [Theory]
    [InlineData("On 12 March street fair at 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("Meet 5 may place the order at 123 Main St, Toronto ON M5V 2T6", "123 Main St, Toronto ON M5V 2T6")]
    [InlineData("Le 12 mars rue ferm\u00E9e, 15 rue Principale, Montr\u00E9al QC H3B 1A1", "15 rue Principale, Montr\u00E9al QC H3B 1A1")]
    public void AMonthOrCountMadeAStreetByALooseWord_YieldsToALaterAddressStart(string text, string address) => Exactly(text, "ca.address", address);

    [Theory]
    [InlineData("12 may st, unit 5, Toronto ON M5V 2T6")]
    [InlineData("12 may st, Apt 5, Toronto ON M5V 2T6")]
    [InlineData("12 may st, Suite 200, Toronto ON M5V 2T6")]
    [InlineData("5 Items Lane Unit 7 Toronto ON M5V 2T6")]
    [InlineData("5 may street, toronto on m5v 2t6")]
    [InlineData("12 March Road, Ottawa ON K2K 1X1")]
    [InlineData("5 may street, 15 Rue Principale, Montr\u00E9al QC H3B 1A1")]
    public void AStreetNamedLikeAMonthOrACount_StaysWhole_WhenNoOtherAddressStartsAfterIt(string address) => Exactly(address, "ca.address", address);

    // Round 5 review (Opus): a street part must not be cut off by a later number that is a unit, floor, route or box number, or when no sentence-like word stands between them.
    // Ambiguous: protected whole.
    [Theory]
    [InlineData("12 mars rue Saint-Denis local 15, Montr\u00E9al QC H2X 1K4")]
    [InlineData("12 mars rue Saint-Denis 15, Montr\u00E9al QC H2X 1K4")]
    [InlineData("5 may street Floor 3, Toronto ON M5V 2T6")]
    [InlineData("5 may street Hwy 7, Toronto ON M5V 2T6")]
    [InlineData("5 May Street West 100, Toronto ON M5V 2T6")]
    [InlineData("5 may street PO Box 12, Toronto ON M5V 2T6")]
    [InlineData("12 March Thanks 123 Main St, Toronto ON M5V 2T6")]
    [InlineData("5 days road 12 Main St, Toronto ON M5V 2T6")]
    [InlineData("12 may st \u00E9tage 3, Montr\u00E9al QC H2X 1K4")]
    public void AStreetWithALaterUnitFloorRouteBoxOrNumberWithoutASentenceBetween_StaysWhole(string address) => Exactly(address, "ca.address", address);

    // Round 6 review (Opus): lower-case words that belong to a street name (French particles, directions, street-type words) are not sentence words.
    [Theory]
    [InlineData("12 may st de la Gaucheti\u00E8re 15, Montr\u00E9al QC H2X 1K4")]
    [InlineData("12 mars rue des \u00C9rables 15, Montr\u00E9al QC H2X 1K4")]
    [InlineData("12 mars rue du Fort 15, Montr\u00E9al QC H2X 1K4")]
    [InlineData("12 mars chemin du lac 15, Qu\u00E9bec QC G1R 4P5")]
    [InlineData("12 mai rue de la gare 15, L\u00E9vis QC G6V 6T3")]
    [InlineData("5 may street north 15, Toronto ON M5V 2T6")]
    [InlineData("5 may street west road 15, Toronto ON M5V 2T6")]
    public void StreetNameWordsAfterAMonthLikeNumber_AreNotSentenceWords(string address) => Exactly(address, "ca.address", address);
}
