using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.CaProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.CaProductIntegration.Tests;

// PRIVON 0.4.5 (CA-WP01): the Canada cores. SYNTHETIC values only. The expected results come from the support contract in docs/ca-pack.md (written before the code), not
// from what the code returns. The failure families found during the earlier packs are tested from the start: numbers mixed with dates, times, amounts and counts;
// neighbours that must survive untouched; a value replaced only in part; labels and separators; conflicts between detectors; long hostile input.
public sealed class CaDetectorTests
{
    private static List<DetectionCandidate> Run(string text) =>
        CaIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text)))).ToList();

    private static List<string> Found(string text, string detectorId) =>
        Run(text).Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start)
            .Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    private static void One(string text, string detectorId, string value, RiskLevel? level = null)
    {
        Assert.Equal([value], Found(text, detectorId));
        if (level is { } expected) Assert.Equal(expected, Run(text).Single(c => c.DetectorId!.Value == detectorId).RiskLevel);
    }

    private static void None(string text, string detectorId) => Assert.Empty(Found(text, detectorId));

    private static void NoCanadaCandidate(string text) =>
        Assert.DoesNotContain(Run(text), c => c.DetectorId!.Value.StartsWith("ca.", StringComparison.Ordinal));

    // An independent restatement of the Luhn check (right to left, every second digit doubled), held by the test and not shared with the product code (which counts from the
    // left), used to pick synthetic numbers.
    private static bool LuhnOk(string digits)
    {
        int sum = 0;
        bool dbl = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (dbl)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }

            sum += d;
            dbl = !dbl;
        }

        return sum % 10 == 0;
    }

    private static string WithCheck(string eight)
    {
        for (int check = 0; check < 10; check++)
        {
            if (LuhnOk(eight + check)) return eight + check;
        }

        throw new InvalidOperationException();
    }

    private static string Grouped(string nine, char sep = ' ') => $"{nine[..3]}{sep}{nine[3..6]}{sep}{nine[6..]}";

    // 9 digits that FAIL the check: the valid number with its last digit moved by one.
    private static string Invalid(string nine) => nine[..8] + (char)('0' + ((nine[8] - '0' + 1) % 10));

    private static readonly string SinA = WithCheck("12345678");
    private static readonly string SinB = WithCheck("45678123");
    private static readonly string SinTemp = WithCheck("91234567");      // starts with 9: a temporary resident's SIN (ESDC)

    [Fact]
    public void The_synthetic_numbers_are_what_the_tests_say_they_are()
    {
        Assert.True(LuhnOk(SinA));
        Assert.True(LuhnOk(SinTemp));
        Assert.StartsWith("9", SinTemp);
        Assert.False(LuhnOk(Invalid(SinA)));
    }

    // ---------------------------------------------------------------------------------------------------------------------------------------------- SIN

    [Theory]
    [InlineData("SIN: {0}")]
    [InlineData("SIN : {0}")]
    [InlineData("S.I.N.: {0}")]
    [InlineData("sin = {0}")]
    [InlineData("Social Insurance Number: {0}")]
    [InlineData("Social Insurance Number {0}")]
    [InlineData("Social insurance no. {0}")]
    [InlineData("NAS : {0}")]
    [InlineData("Numéro d'assurance sociale : {0}")]
    [InlineData("No d’assurance sociale: {0}")]
    public void A_labelled_sin_is_level_3_whether_or_not_its_check_digit_is_right(string template)
    {
        foreach (string nine in new[] { SinA, Invalid(SinA), "000000000", SinTemp })
        {
            foreach (string written in new[] { nine, Grouped(nine), Grouped(nine, '-') })
            {
                One(string.Format(template, written), "ca.sin", written, RiskLevel.Level3);
            }
        }
    }

    [Theory]
    [InlineData("SIN {0}")]            // upper-case SIN / NAS may be followed by a blank alone
    [InlineData("NAS {0}")]
    [InlineData("S.I.N. {0}")]
    [InlineData("My SIN  {0}")]
    public void An_upper_case_short_label_followed_by_a_blank_labels_a_number(string template)
    {
        foreach (string nine in new[] { SinA, Invalid(SinA) })
        {
            foreach (string written in new[] { nine, Grouped(nine), Grouped(nine, '-') })
            {
                One(string.Format(template, written), "ca.sin", written, RiskLevel.Level3);
            }
        }
    }

    [Theory]
    [InlineData("sin {0}")]            // "sin" is an English word and "nas" is not an upper-case label
    [InlineData("Sin {0}")]
    [InlineData("nas {0}")]
    [InlineData("The sin of {0}")]
    [InlineData("SINCE {0}")]
    public void A_lower_case_or_glued_short_label_without_a_separator_does_not_label_a_number(string template)
    {
        string text = string.Format(template, SinA);
        None(text, "ca.sin");
    }

    [Fact]
    public void A_tenth_digit_or_a_following_letter_is_not_a_sin()
    {
        None("SIN: " + SinA + "0", "ca.sin");
        None("SIN: " + SinA + "A", "ca.sin");
        None("SIN: 1" + SinA, "ca.sin");
        None("SIN: " + Grouped(SinA) + "-1234", "ca.sin");
    }

    [Fact]
    public void An_unlabelled_grouped_sin_with_a_valid_check_digit_is_a_question_and_a_wrong_one_is_nothing()
    {
        foreach (char sep in new[] { ' ', '-' })
        {
            One("Ref " + Grouped(SinB, sep) + " end", "ca.sin", Grouped(SinB, sep), RiskLevel.Level1);
            None("Ref " + Grouped(Invalid(SinB), sep) + " end", "ca.sin");
        }

        One("Ref " + Grouped(SinTemp) + " end", "ca.sin", Grouped(SinTemp), RiskLevel.Level1);
    }

    [Fact]
    public void Nine_digits_written_together_or_with_mixed_separators_without_a_label_are_not_read()
    {
        None("Ref " + SinB + " end", "ca.sin");
        None("Ref " + SinB[..3] + " " + SinB[3..6] + "-" + SinB[6..] + " end", "ca.sin");
    }

    [Fact]
    public void The_placeholder_of_nine_zeros_is_never_asked_about_but_a_label_still_protects_it()
    {
        None("Ref 000 000 000 end", "ca.sin");
        None("Ref 000-000-000 end", "ca.sin");
        One("SIN: 000 000 000", "ca.sin", "000 000 000", RiskLevel.Level3);
    }

    [Theory]
    [InlineData("Total $123 456 782 due")]
    [InlineData("Path C:\\files\\123 456 782 x")]
    [InlineData("mail a@123 456 782")]
    [InlineData("Call 1 123 456 7821 now")]
    public void A_grouped_run_that_is_not_a_standalone_number_is_not_a_question(string text)
    {
        // the digits are made Luhn-valid where the template has one; the point is the neighbourhood
        None(text, "ca.sin");
    }

    [Fact]
    public void A_longer_grouped_run_is_not_a_sin()
    {
        string four = Grouped(SinB) + " 123";
        None("Ref " + four + " end", "ca.sin");
        None("Ref 123 " + Grouped(SinB) + " end", "ca.sin");
    }

    [Fact]
    public void A_labelled_sin_is_followed_to_its_repeats_at_level_3()
    {
        string text = "SIN: " + Grouped(SinA) + "\nfile " + SinA + "\nagain " + Grouped(SinA, '-');
        var found = Run(text).Where(c => c.DetectorId!.Value == "ca.sin").OrderBy(c => c.Span.Start).ToList();
        Assert.Equal(3, found.Count);
        Assert.All(found, c => Assert.Equal(RiskLevel.Level3, c.RiskLevel));
        Assert.Equal(SinA, text.Substring(found[1].Span.Start, found[1].Span.Length));
    }

    [Fact]
    public void A_us_ssn_shape_or_an_itin_shape_is_not_a_sin()
    {
        None("SSN 123-45-6789 and ITIN 912-70-1234", "ca.sin");
    }

    [Fact]
    public void French_labels_are_read_whether_the_accents_are_composed_unaccented_or_decomposed()
    {
        string nfd = "nume\u0301ro";                               // "numéro" written with a combining accent
        One($"{nfd} d'assurance sociale : {Grouped(SinA)}", "ca.sin", Grouped(SinA), RiskLevel.Level3);
        One("numero d'assurance sociale : " + Grouped(SinA), "ca.sin", Grouped(SinA), RiskLevel.Level3);
        One($"{nfd} de compte : 1234567", "ca.bank_account", "1234567", RiskLevel.Level3);
        One("Te\u0301le\u0301phone : 416 555 0199", "ca.phone", "416 555 0199", RiskLevel.Level2);
        One("Pre\u0301nom : E\u0301lise", "ca.name", "E\u0301lise", RiskLevel.Level2);
        One("Compte che\u0300ques 1234567", "ca.bank_account", "1234567", RiskLevel.Level3);
        One("12 Rue Principale, Montre\u0301al QC H2X 1Y4", "ca.address", "12 Rue Principale, Montre\u0301al QC H2X 1Y4", RiskLevel.Level2);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------- passport

    [Theory]
    [InlineData("Passport: AB123456", "AB123456")]
    [InlineData("Passport no. GA123456", "GA123456")]
    [InlineData("passport number: A123456BC", "A123456BC")]
    [InlineData("Passport 12345678", "12345678")]
    [InlineData("Passeport : QX654321", "QX654321")]
    [InlineData("Numéro de passeport : ab123456", "ab123456")]
    public void A_labelled_passport_token_is_level_3(string text, string value) => One(text, "ca.passport", value, RiskLevel.Level3);

    [Theory]
    [InlineData("AB123456")]
    [InlineData("Passport: AB12")]
    [InlineData("Passport: valid until 2031")]
    [InlineData("Passport: AB1234567890")]
    [InlineData("Passport: ABCDEF")]
    [InlineData("Travel documents: AB123456")]
    public void A_passport_like_token_without_the_label_or_with_the_wrong_size_is_not_read(string text) => None(text, "ca.passport");

    // --------------------------------------------------------------------------------------------------------------------------------- health card

    [Theory]
    [InlineData("Health card: 1234-567-890-AB", "1234-567-890-AB")]
    [InlineData("OHIP 1234567890", "1234567890")]
    [InlineData("Health card number: 1234 567 890 AB", "1234 567 890 AB")]
    [InlineData("RAMQ: ABCD 1234 5678", "ABCD 1234 5678")]
    [InlineData("PHN: 9123 456 789", "9123 456 789")]
    [InlineData("Personal Health Number 9123456789", "9123456789")]
    [InlineData("AHCIP: 123456789", "123456789")]
    [InlineData("Medicare card number: 123456789012", "123456789012")]
    [InlineData("Carte d'assurance maladie : ABCD 1234 5678", "ABCD 1234 5678")]
    [InlineData("Numéro d'assurance maladie: 12345678", "12345678")]
    [InlineData("MSP: 9123456789", "9123456789")]
    [InlineData("NAM : ABCD12345678", "ABCD12345678")]
    public void A_labelled_health_number_is_level_3(string text, string value) => One(text, "ca.health_card", value, RiskLevel.Level3);

    [Theory]
    [InlineData("1234567890")]
    [InlineData("Health card: 1234567")]              // seven digits
    [InlineData("Health card: 1234567890123")]        // thirteen digits
    [InlineData("MSP 9123456789")]                    // a short label needs a real separator
    [InlineData("Health card expires 2031-05")]
    [InlineData("Health: 1234567890")]
    public void A_health_number_without_the_label_or_with_the_wrong_size_is_not_read(string text) => None(text, "ca.health_card");

    [Theory]
    [InlineData("Driver's licence: A1234-56789-01234 2026/05/30", "ca.driver_licence", "A1234-56789-01234")]
    [InlineData("Driver's licence: A1234-56789-01234 2026-05-30", "ca.driver_licence", "A1234-56789-01234")]
    [InlineData("Driver's licence: A123-456789-01 2026.05.30", "ca.driver_licence", "A123-456789-01")]
    [InlineData("Health card: 1234-567-890 2026/05/30", "ca.health_card", "1234-567-890")]
    [InlineData("Health card: 1234 567 890 2026-05-30", "ca.health_card", "1234 567 890")]
    [InlineData("OHIP 1234567890 2026/05/30", "ca.health_card", "1234567890")]
    [InlineData("Account number: 12345-003-1234567 2026/05/30", "ca.bank_account", "12345-003-1234567")]
    [InlineData("Account number: 1234567 2026/05/30", "ca.bank_account", "1234567")]
    [InlineData("Account number: 1234567 10:30:00", "ca.bank_account", "1234567")]
    [InlineData("SIN: 123 456 782 2026/05/30", "ca.sin", "123 456 782")]
    // a group inside a hyphenated number may look like a year: it is part of the value (the date guard applies after a blank only)
    [InlineData("Health card: 1234-2012-34", "ca.health_card", "1234-2012-34")]
    [InlineData("Health card: 1234-2012-345-AB", "ca.health_card", "1234-2012-345-AB")]
    [InlineData("Driver's licence: A1234-2019-01234", "ca.driver_licence", "A1234-2019-01234")]
    [InlineData("Account number: 12345-2003-1234567", "ca.bank_account", "12345-2003-1234567")]
    [InlineData("Account no: 1234-2012-3456", "ca.bank_account", "1234-2012-3456")]
    [InlineData("Driver's licence: A1234-2019-01234 2026-05-30", "ca.driver_licence", "A1234-2019-01234")]
    public void A_labelled_value_followed_by_a_date_or_a_time_is_read_without_the_date(string text, string detector, string value) => One(text, detector, value, RiskLevel.Level3);

    [Fact]
    public void A_lower_case_word_after_a_health_number_is_not_taken_into_it()
    {
        One("Health card: 1234567890 on file", "ca.health_card", "1234567890");
        One("OHIP 1234567890 and more", "ca.health_card", "1234567890");
    }

    // --------------------------------------------------------------------------------------------------------------------------- driver's licence

    [Theory]
    [InlineData("Driver's licence: A1234-56789-01234", "A1234-56789-01234")]
    [InlineData("Driver’s license number: A123-456789-01", "A123-456789-01")]
    [InlineData("Driving licence no. 1234567", "1234567")]
    [InlineData("Licence number is 12345", "12345")]
    [InlineData("DL: 123456", "123456")]
    [InlineData("DL # 12345678", "12345678")]
    [InlineData("Permis de conduire : T123-456789-01", "T123-456789-01")]
    [InlineData("Driver's licence: A12345678901234", "A12345678901234")]           // compact: the same number written without hyphens
    [InlineData("DL: A1234567890123", "A1234567890123")]
    [InlineData("Permis de conduire : T1234567890123", "T1234567890123")]
    [InlineData("Driver's licence number: 1234567890", "1234567890")]
    [InlineData("Licence number: 2024123100", "2024123100")]
    [InlineData("Licence number: 123456789012345", "123456789012345")]
    [InlineData("Numéro de permis : 1234567", "1234567")]
    public void A_labelled_licence_number_is_level_3(string text, string value) => One(text, "ca.driver_licence", value, RiskLevel.Level3);

    [Theory]
    [InlineData("A1234-56789-01234")]
    [InlineData("Licence number: 1234")]             // four digits
    [InlineData("Licence number: 1234567890123456")] // sixteen digits
    [InlineData("Driver's licence valid 12345678")]  // a word between the label and the number
    [InlineData("DL 123456")]                        // the short label needs a real separator
    [InlineData("Driver's licence expires")]
    public void A_licence_number_without_the_label_or_with_the_wrong_size_is_not_read(string text) => None(text, "ca.driver_licence");

    // -------------------------------------------------------------------------------------------------------------------------------- bank account

    [Theory]
    [InlineData("Account number: 1234567", "1234567")]
    [InlineData("Chequing account 00152-003-1234567", "00152-003-1234567")]
    [InlineData("A/c 123456789012", "123456789012")]
    [InlineData("Savings account: 12-3456-7890", "12-3456-7890")]
    [InlineData("Acct. no 12345", "12345")]
    [InlineData("Numéro de compte : 0012345", "0012345")]
    [InlineData("Compte chèques 1234567", "1234567")]
    [InlineData("account: 98765432101234567890", "98765432101234567890")]
    public void A_labelled_account_number_is_level_3(string text, string value) => One(text, "ca.bank_account", value, RiskLevel.Level3);

    [Theory]
    [InlineData("1234567")]
    [InlineData("Account number: 1234")]
    [InlineData("Account: 2026-12-18")]
    [InlineData("Account number: 123456789012345678901")]
    [InlineData("Routing: 005001722")]
    [InlineData("Transit: 00152 Institution: 003")]
    [InlineData("Account opened in 2026")]
    public void A_number_without_the_label_a_date_or_the_wrong_size_is_not_an_account(string text) => None(text, "ca.bank_account");

    [Fact]
    public void The_transit_and_institution_numbers_beside_an_account_number_stay_in_clear()
    {
        string text = "Transit: 00152 Institution: 003 Account number: 1234567";
        One(text, "ca.bank_account", "1234567");
        NoCanadaCandidate("Transit: 00152 Institution: 003 CACPA 005001722");
    }

    // ----------------------------------------------------------------------------------------------------------------------------------- phone

    [Theory]
    [InlineData("Call +1 416 555 0199 now", "+1 416 555 0199")]
    [InlineData("Call +1-416-555-0199 now", "+1-416-555-0199")]
    [InlineData("Call +1.416.555.0199 now", "+1.416.555.0199")]
    [InlineData("Call 1 (416) 555-0199 now", "1 (416) 555-0199")]
    [InlineData("Call 1-416-555-0199 now", "1-416-555-0199")]
    [InlineData("Call +1 (416) 555-0199 now", "+1 (416) 555-0199")]
    [InlineData("Call +14165550199 now", "+14165550199")]
    [InlineData("Call (416) 555-0199 now", "(416) 555-0199")]
    [InlineData("Call (416)555-0199 now", "(416)555-0199")]
    [InlineData("Call 416-555-0199 now", "416-555-0199")]
    [InlineData("Call 416.555.0199 now", "416.555.0199")]
    [InlineData("Call 416 555 0199 now", "416 555 0199")]
    [InlineData("Call 514-555-0199 now", "514-555-0199")]
    [InlineData("Call 604 555 0199 now", "604 555 0199")]
    [InlineData("Call 902-555-0199.", "902-555-0199")]
    [InlineData("Tél : 438 555 0199", "438 555 0199")]
    [InlineData("Call 416-555-0199 ext. 12", "416-555-0199 ext. 12")]
    [InlineData("Call 416-555-0199 x345", "416-555-0199 x345")]
    [InlineData("Call 416-555-0199 poste 12", "416-555-0199 poste 12")]
    [InlineData("(Cell 905-555-0199)", "905-555-0199")]
    [InlineData("Call 416 555-0199 now", "416 555-0199")]
    [InlineData("Tél. : 514 555-0199", "514 555-0199")]
    [InlineData("Call +1 604 555-0199 now", "+1 604 555-0199")]
    [InlineData("Call 514 555-0199 poste 123", "514 555-0199 poste 123")]
    public void A_number_in_a_canadian_area_code_is_a_level_2_phone(string text, string value) => One(text, "ca.phone", value, RiskLevel.Level2);

    [Theory]
    [InlineData("Tel: 4165550199", "4165550199")]
    [InlineData("Téléphone : 5145550199", "5145550199")]
    [InlineData("Cell 6045550199", "6045550199")]
    [InlineData("Phone: +1 4165550199", "+1 4165550199")]
    [InlineData("Fax: 9055550199", "9055550199")]
    [InlineData("Tel: 14165550199", "14165550199")]
    public void Ten_compact_digits_are_a_phone_only_behind_a_phone_label_or_a_plus_one(string text, string value) => One(text, "ca.phone", value, RiskLevel.Level2);

    [Theory]
    [InlineData("Ref 4165550199 end")]                     // no label
    [InlineData("Call 212-555-0199 now")]                  // a U.S. area code
    [InlineData("Call (415) 555-0199 now")]
    [InlineData("Call 800-555-0199 now")]                  // toll free
    [InlineData("Call 416-155-0199 now")]                  // exchange code starting with 1
    [InlineData("Call 416 555 01999 now")]                 // one digit too many
    [InlineData("Call 416-555-0199-1 now")]
    [InlineData("Ref 14165550199 now")]                    // a one in front without a separator or a plus, no label
    [InlineData("Call 123-416-555-0199 now")]
    [InlineData("Call 2026-12-18 now")]
    [InlineData("Time 10:30 and 12:45:00 now")]
    [InlineData("Total $1,416,555.0199 now")]
    [InlineData("Call 416-555 now")]
    [InlineData("Call 212 555-0199 now")]                  // a U.S. area code, mixed separators
    [InlineData("Call 416 - 555 - 0199 now")]              // spaced hyphens are not a telephone form of this pack
    [InlineData("Call 416-555 0199 now")]                  // hyphen then blank is not read; only blank then hyphen is
    [InlineData("Call +44 416 555 0199 now")]
    public void Other_numbers_are_not_a_canadian_phone(string text) => None(text, "ca.phone");

    [Fact]
    public void The_canonical_form_is_the_same_for_every_writing_of_one_number()
    {
        string expected = "+14165550199";
        foreach (string written in new[] { "+1 416 555 0199", "1 (416) 555-0199", "(416) 555-0199", "416.555.0199", "+14165550199", "4165550199" })
        {
            Assert.Equal(expected, CaPhone.Canonical(written));
        }

        Assert.Equal("+14165550199x12", CaPhone.Canonical("416-555-0199 ext. 12"));
        Assert.Equal("+14165550199x345", CaPhone.Canonical("416-555-0199 x345"));
    }

    [Fact]
    public void The_area_code_list_has_the_58_codes_read_from_cnac_and_no_other()
    {
        Assert.Equal(58, CaPhone.AreaCodes.Count);
        Assert.All(CaPhone.AreaCodes, code =>
        {
            Assert.Equal(3, code.Length);
            Assert.InRange(code[0], '2', '9');
        });
        foreach (string nonGeographic in new[] { "600", "622", "633", "800", "888", "866", "877", "855", "844", "833" }) Assert.DoesNotContain(nonGeographic, CaPhone.AreaCodes);
    }

    [Fact]
    public void No_canadian_area_code_is_a_known_us_area_code_so_the_two_packs_never_read_one_number()
    {
        var us = new UsPhoneCandidateDetector(UsAuthoritySet.Production);
        foreach (string npa in CaPhone.AreaCodes)
        {
            string text = $"Call ({npa}) 555-0199 now";
            Assert.Empty(us.Detect(new DetectionContext(NormalizedView.Build(text))));
            One(text, "ca.phone", $"({npa}) 555-0199");
        }

        foreach (string npa in new[] { "212", "310", "415", "512", "617", "718", "202", "303" })
        {
            string text = $"Call ({npa}) 555-0199 now";
            None(text, "ca.phone");
            Assert.NotEmpty(us.Detect(new DetectionContext(NormalizedView.Build(text))));
        }
    }

    // --------------------------------------------------------------------------------------------------------------------------------- address

    [Theory]
    [InlineData("123 Main St, Toronto, ON M5V 2T6")]
    [InlineData("123 Main St Toronto ON M5V 2T6")]
    [InlineData("5-123 Main St, Toronto, ON M5V 2T6")]
    [InlineData("Apt 5 - 123 Rue Sainte-Catherine Ouest, Montréal (Québec) H3B 1A7")]
    [InlineData("#5 - 123 Main St, Toronto, ON M5V 2T6")]
    [InlineData("#12, 123 Main St, Toronto, ON M5V 2T6")]
    [InlineData("Unit 12, 4500 Boulevard de Maisonneuve, Montréal QC H3Z 1K7")]
    [InlineData("1 Yonge St., Toronto, Ontario M5E 1W7")]
    [InlineData("200 Elm Ave\nCalgary AB T2P 1J9")]
    [InlineData("PO Box 123, Station A, Toronto ON M5W 1E6")]
    [InlineData("P.O. Box 77, Winnipeg MB R3C 2E6")]
    [InlineData("C.P. 456, Québec QC G1R 4P5")]
    [InlineData("RR 2, Ottawa ON K1A 0B1")]
    [InlineData("General Delivery, Whitehorse YT Y1A 1A1")]
    [InlineData("77 Water St, Halifax NS B3J 1P1")]
    [InlineData("12A Duke Rd, Vancouver, BC V6B 1A1")]
    [InlineData("12 Rue Principale, Rimouski, QC G5L 1A1")]
    [InlineData("123 Main St, Toronto, ON m5v 2t6")]
    [InlineData("123 Main St, Toronto, ON M5V2T6")]
    public void An_address_that_ends_in_a_valid_postal_code_is_read_whole_at_level_2(string address)
    {
        string text = "Ship to " + address + " today";
        One(text, "ca.address", address, RiskLevel.Level2);
    }

    [Theory]
    [InlineData("123 Main St, Toronto, ON D5V 2T6")]        // D is not used
    [InlineData("123 Main St, Toronto, ON W5V 2T6")]        // W is not a first letter
    [InlineData("123 Main St, Toronto, ON Z5V 2T6")]
    [InlineData("123 Main St, Toronto, ON M5V 2U6")]        // U is not used
    [InlineData("123 Main St, Toronto, ON M5V 2T")]
    [InlineData("123 Main St, Toronto, ON")]
    [InlineData("123 Main St, Toronto")]
    [InlineData("Toronto, ON without a street number")]
    public void Without_a_valid_postal_code_there_is_no_address(string text)
    {
        None(text, "ca.address");
    }

    [Theory]
    [InlineData("Postal code: M5V 2T6", "M5V 2T6")]
    [InlineData("postal code m5v2t6", "m5v2t6")]
    [InlineData("Code postal : h2x 1y4", "h2x 1y4")]
    [InlineData("Postcode: K1A 0B1", "K1A 0B1")]
    [InlineData("Lives near M5V 2T6 in the city", "M5V 2T6")]
    [InlineData("Toronto, ON M5V 2T6 without a street number", "M5V 2T6")]
    public void A_postal_code_alone_is_a_question(string text, string value) => One(text, "ca.address", value, RiskLevel.Level1);

    [Theory]
    [InlineData("Code M5V2T6 here")]                  // compact without a label
    [InlineData("Code m5v 2t6 here")]                 // lower case without a label
    [InlineData("Code D5V 2T6 here")]
    [InlineData("Code W1A 1A1 here")]
    [InlineData("Postal code: D5V 2T6")]
    [InlineData("Part A1B2C3D4E5")]
    [InlineData("Model XM5V 2T6")]
    [InlineData("file a/M5V 2T6")]
    public void A_postal_code_shaped_token_that_is_not_one_is_not_read(string text) => None(text, "ca.address");

    [Fact]
    public void Dates_times_amounts_and_counts_are_not_an_address_start_without_a_postal_code()
    {
        NoCanadaCandidate("Invoice 2026-12-18, 10:30, $1,234.56, qty 12, order #123456789, ref 4165550199, 202612181030, 3 apples, 5 oranges.");
    }

    [Fact]
    public void An_address_inside_a_sentence_ends_at_the_postal_code_and_the_rest_is_untouched()
    {
        const string address = "123 Main St, Toronto ON M5V 2T6";
        string text = "I live at " + address + ". Call me.";
        One(text, "ca.address", address, RiskLevel.Level2);
    }

    // ------------------------------------------------------------------------------------------------------------------------------------ name

    [Theory]
    [InlineData("Full name: Marie-Ève Tremblay", "Marie-Ève Tremblay")]
    [InlineData("First name: Jean-François", "Jean-François")]
    [InlineData("Last name: Wong", "Wong")]
    [InlineData("Given names: Priya Anne", "Priya Anne")]
    [InlineData("Surname: D'Amour", "D'Amour")]
    [InlineData("Maiden name: Côté", "Côté")]
    [InlineData("Prénom : Élise", "Élise")]
    [InlineData("Nom de famille : Gagnon", "Gagnon")]
    [InlineData("Nom complet : Jean de la Fontaine", "Jean de la Fontaine")]
    [InlineData("Nom et prénom: Tremblay Marc-André", "Tremblay Marc-André")]
    [InlineData("Nom du client : Louise Bélanger", "Louise Bélanger")]
    [InlineData("Customer name: Amanpreet Singh Gill", "Amanpreet Singh Gill")]
    [InlineData("Name of applicant: Chen Wei", "Chen Wei")]
    [InlineData("Customer: Sarah O'Brien", "Sarah O'Brien")]
    [InlineData("Titulaire : Marie Lavoie", "Marie Lavoie")]
    public void A_name_after_a_specific_label_is_level_2(string text, string value) => One(text, "ca.name", value, RiskLevel.Level2);

    [Theory]
    [InlineData("Name: Wong", "Wong")]
    [InlineData("Nom : Tremblay", "Tremblay")]
    [InlineData("Mme Gagnon", "Gagnon")]
    [InlineData("Mlle Côté Roy", "Côté Roy")]
    [InlineData("M. Tremblay", "Tremblay")]
    [InlineData("Dr Singh", "Singh")]
    [InlineData("Dr. Anne Leblanc", "Anne Leblanc")]
    [InlineData("Mr. John Smith", "John Smith")]
    [InlineData("Mx Taylor Morgan", "Taylor Morgan")]
    public void A_bare_name_label_or_an_honorific_is_a_question(string text, string value) => One(text, "ca.name", value, RiskLevel.Level1);

    [Theory]
    [InlineData("full name: marie tremblay")]
    [InlineData("Customer: Tremblay")]                 // a role label needs two words
    [InlineData("Name Tremblay")]                      // a bare label needs a separator
    [InlineData("Full name:")]
    [InlineData("Marie Tremblay lives here")]
    [InlineData("Fullname: Marie Tremblay")]
    [InlineData("The name of the street is Main")]
    [InlineData("M Tremblay")]
    public void A_name_without_a_label_or_in_lower_case_is_not_read(string text) => None(text, "ca.name");

    [Fact]
    public void A_name_ends_before_the_next_field_or_the_next_line()
    {
        One("Full name: Marie Tremblay Phone: 416-555-0199", "ca.name", "Marie Tremblay");
        One("Prénom : Jean\nAdresse : 12 Rue X", "ca.name", "Jean");
        One("Full name: Marie Tremblay\nSIN: " + Grouped(SinA), "ca.name", "Marie Tremblay");
        One("Nom : Marie Tremblay Adresse: 12 rue", "ca.name", "Marie Tremblay");
    }

    [Theory]
    [InlineData("Full name: Marie ABC123456", "Marie")]
    [InlineData("Full name: Marie Tremblay2", "Marie")]
    public void A_name_token_does_not_end_inside_an_identifier(string text, string name) => One(text, "ca.name", name);

    // ------------------------------------------------------------------------------------------------------------------------- other scripts, robustness

    [Theory]
    [InlineData("社会保险号 SIN：١٢٣ ٤٥٦ ٧٨٢")]
    [InlineData("姓名：王小明")]
    [InlineData("ਨਾਮ: ਗੁਰਪ੍ਰੀਤ")]
    [InlineData("SIN: １２３ ４５６ ７８２")]
    public void Text_in_other_scripts_and_other_digits_is_left_alone_without_an_error(string text) => NoCanadaCandidate(text);

    [Fact]
    public void Plain_text_dates_amounts_and_counts_yield_no_canada_candidate()
    {
        NoCanadaCandidate("The meeting is on 2026-12-18 at 10:30. Total $1,234.56 for 12 items; invoice 123456789; temperature -12.5; page 3 of 400; code 4165550199.");
        NoCanadaCandidate("Version 1.2.3, build 20261218, IPv4 192.168.100.200, MAC 00:1A:2B:3C:4D:5E, id 9f8e7d6c.");
    }

    [Fact]
    public void Every_candidate_has_a_span_inside_the_text_the_right_identity_and_a_level()
    {
        string text = "Full name: Marie Tremblay\nSIN: " + Grouped(SinA) + "\nPassport: AB123456\nHealth card: 1234-567-890-AB\nDL: 123456\nAccount: 1234567\nTel: 416-555-0199\n"
            + "123 Main St, Toronto ON M5V 2T6";
        var all = Run(text);
        Assert.Equal(["ca.address", "ca.bank_account", "ca.driver_licence", "ca.health_card", "ca.name", "ca.passport", "ca.phone", "ca.sin"], all.Select(c => c.DetectorId!.Value).Distinct().OrderBy(x => x).ToList());
        foreach (var c in all)
        {
            Assert.InRange(c.Span.Start, 0, text.Length);
            Assert.InRange(c.Span.Start + c.Span.Length, 1, text.Length);
            Assert.NotNull(c.Canonical);
        }
    }

    [Theory]
    [InlineData(400_000)]
    public void Long_hostile_inputs_are_scanned_in_bounded_time(int length)
    {
        foreach (string unit in new[]
        {
            "1 ", "123 Main St, ", "Name: A ", "SIN: 1 ", "416 555 ", "(416) ", "12345 ", "M5V 2T", "A1A ", "ABCD ", "Passport ", "Account: 1 ", "-", ".", " ",
        })
        {
            string text = string.Concat(Enumerable.Repeat(unit, length / unit.Length + 1))[..length];
            var sw = Stopwatch.StartNew();
            _ = Run(text);
            sw.Stop();
            Console.WriteLine($"PERF '{unit}' {length}: {sw.ElapsedMilliseconds} ms");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(12), $"'{unit}' took {sw.ElapsedMilliseconds} ms");
        }
    }
}
