using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.InProductIntegration;

namespace Privon.InProductIntegration.Tests;

// PRIVON 0.4.4 (IN-WP01): the India cores. SYNTHETIC values only. The expected results come from the support contract in docs/in-pack.md (written before the code), not
// from what the code returns. The failure families found during the UK and Brazil work are tested from the start: numbers mixed with dates, times, amounts and counts;
// neighbours that must survive untouched; a value replaced only in part; labels and separators; conflicts between detectors; long hostile input.
public sealed class InDetectorTests
{
    private const string Aadhaar = "2341 2341 2346";        // Verhoeff-valid, first digit 2
    private const string AadhaarTogether = "234123412346";
    private const string AadhaarDashed = "2341-2341-2346";
    private const string Vid = "9123 4567 8901 2345";
    private const string PanPerson = "ABCPD1234E";
    private const string PanCompany = "ABCCD1234E";
    private const string Gstin = "27ABCPD1234E1Z5";
    private const string GstinCompany = "27ABCCD1234E1Z5";

    private static List<DetectionCandidate> Run(string text) =>
        InIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text)))).ToList();

    private static List<string> Found(string text, string detectorId) =>
        Run(text).Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start)
            .Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    private static void One(string text, string detectorId, string value, RiskLevel? level = null)
    {
        Assert.Equal([value], Found(text, detectorId));
        if (level is { } expected) Assert.Equal(expected, Run(text).Single(c => c.DetectorId!.Value == detectorId).RiskLevel);
    }

    private static void None(string text, string detectorId) => Assert.Empty(Found(text, detectorId));

    private static void NoIndiaCandidate(string text) =>
        Assert.DoesNotContain(Run(text), c => c.DetectorId!.Value.StartsWith("in.", StringComparison.Ordinal));

    // An independent restatement of the Verhoeff check (the published multiplication and permutation tables, held by the test and not shared with the product code),
    // used to pick synthetic numbers.
    private static readonly int[][] Multiplication =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], [1, 2, 3, 4, 0, 6, 7, 8, 9, 5], [2, 3, 4, 0, 1, 7, 8, 9, 5, 6], [3, 4, 0, 1, 2, 8, 9, 5, 6, 7], [4, 0, 1, 2, 3, 9, 5, 6, 7, 8],
        [5, 9, 8, 7, 6, 0, 4, 3, 2, 1], [6, 5, 9, 8, 7, 1, 0, 4, 3, 2], [7, 6, 5, 9, 8, 2, 1, 0, 4, 3], [8, 7, 6, 5, 9, 3, 2, 1, 0, 4], [9, 8, 7, 6, 5, 4, 3, 2, 1, 0],
    ];

    private static readonly int[][] Permutation =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], [1, 5, 7, 6, 2, 8, 3, 0, 9, 4], [5, 8, 0, 3, 7, 9, 6, 1, 4, 2], [8, 9, 1, 6, 0, 4, 3, 5, 2, 7],
        [9, 4, 5, 3, 1, 2, 6, 8, 7, 0], [4, 2, 8, 6, 5, 7, 3, 9, 0, 1], [2, 7, 9, 3, 8, 0, 6, 4, 1, 5], [7, 0, 4, 6, 9, 1, 3, 2, 5, 8],
    ];

    private static string WithVerhoeff(string eleven)
    {
        for (int check = 0; check < 10; check++)
        {
            string candidate = eleven + check;
            if (VerhoeffZero(candidate)) return candidate;
        }

        throw new InvalidOperationException();
    }

    private static bool VerhoeffZero(string digits)
    {
        int c = 0;
        for (int i = 0; i < digits.Length; i++) c = Multiplication[c][Permutation[i % 8][digits[digits.Length - 1 - i] - '0']];
        return c == 0;
    }

    // ------------------------------------------------------------------------------------------------------------------ Aadhaar

    [Theory]
    [InlineData("234123412346", true)]
    [InlineData("234123412347", false)]
    [InlineData("987654321096", true)]
    [InlineData("456789012341", true)]
    [InlineData("134123412346", false)]        // first digit 1
    [InlineData("034123412346", false)]        // first digit 0
    [InlineData("23412341234", false)]         // eleven digits
    [InlineData("2341234123466", false)]       // thirteen digits
    [InlineData("23412341234a", false)]
    [InlineData(null, false)]
    public void Aadhaar_check_rule(string? value, bool valid) => Assert.Equal(valid, InAadhaar.IsValid(value));

    [Fact]
    public void Aadhaar_rule_agrees_with_an_independent_restatement_of_the_check()
    {
        var random = new Random(20261216);
        for (int n = 0; n < 2000; n++)
        {
            string eleven = random.Next(2, 10) + string.Concat(Enumerable.Range(0, 10).Select(_ => random.Next(10)));
            string valid = WithVerhoeff(eleven);
            Assert.True(InAadhaar.IsValid(valid), valid);
            string broken = eleven + (valid[11] - '0' + 1 + random.Next(9)) % 10;
            Assert.False(InAadhaar.IsValid(broken), broken);
        }
    }

    [Theory]
    [InlineData("Aadhaar: 2341 2341 2346", Aadhaar)]
    [InlineData("Aadhaar No. 234123412346", AadhaarTogether)]
    [InlineData("UID - 2341-2341-2346", AadhaarDashed)]
    [InlineData("my aadhar number is 2341 2341 2346 ok", Aadhaar)]
    [InlineData("AADHAAR CARD NO: 2341 2341 2346", "2341 2341 2346")]
    [InlineData("UIDAI number = 234123412346.", AadhaarTogether)]
    [InlineData("Aadhaar:\n2341 2341 2346", Aadhaar)]
    public void A_labelled_aadhaar_is_level_3(string text, string value) => One(text, "in.aadhaar", value, RiskLevel.Level3);

    [Theory]
    [InlineData("Aadhaar: 1111 2222 3333")]          // a label is enough: no check digit is needed
    [InlineData("Aadhaar: 000000000000")]
    public void A_label_does_not_need_a_valid_check_digit(string text) => Assert.Single(Found(text, "in.aadhaar"));

    [Theory]
    [InlineData("Aadhaar: 2341 2341 234")]            // eleven digits
    [InlineData("Aadhaar: 2341 2341 23467")]          // thirteen digits
    [InlineData("Aadhaar: XXXX XXXX 2346")]
    public void A_labelled_run_of_the_wrong_length_is_not_an_aadhaar_number(string text) => None(text, "in.aadhaar");

    [Theory]
    [InlineData("send 2341 2341 2346 please", Aadhaar)]
    [InlineData("id 2341-2341-2346.", AadhaarDashed)]
    [InlineData("(2341 2341 2346)", Aadhaar)]
    [InlineData("आधार संख्या: 2341 2341 2346", Aadhaar)]          // an Indic label is not read; the grouped value still is
    public void Grouped_twelve_digits_with_a_valid_check_digit_and_no_label_are_a_question(string text, string value) =>
        One(text, "in.aadhaar", value, RiskLevel.Level1);

    [Theory]
    [InlineData("send 2341 2341 2347 please")]          // wrong check digit
    [InlineData("send 234123412346 please")]            // written together, no label
    [InlineData("send 2341 23412346 please")]           // uneven groups
    [InlineData("send 2341.2341.2346 please")]          // dots
    [InlineData("order 4111 1111 1111 1111 paid")]      // sixteen digits in groups of four: a card number
    [InlineData("order 2341 2341 2346 1234 paid")]      // the first twelve of sixteen
    public void Other_digit_runs_are_not_read_as_an_aadhaar_number_without_a_label(string text) => None(text, "in.aadhaar");

    [Fact]
    public void An_aadhaar_with_a_first_digit_of_0_or_1_is_not_read_without_a_label_even_with_a_valid_check()
    {
        foreach (char first in "01")
        {
            string valid = WithVerhoeff(first + "2341234123");
            string grouped = valid[..4] + " " + valid[4..8] + " " + valid[8..];
            None("x " + grouped + " y", "in.aadhaar");
        }
    }

    [Theory]
    [InlineData("XXXX XXXX 2346")]
    [InlineData("**** **** 2346")]
    [InlineData("xxxx-xxxx-2346")]
    [InlineData("Aadhaar: XXXX XXXX 2346")]
    [InlineData("Masked Aadhaar **** **** 2346 (last 4 visible)")]
    public void A_masked_aadhaar_is_left_as_written(string text) => NoIndiaCandidate(text);

    [Theory]
    [InlineData("Paid on 12/03/2026 at 14:30 - Aadhaar: 2341 2341 2346 for ₹1,234 (3 items)", Aadhaar)]
    [InlineData("12-03-2026, Aadhaar 2341 2341 2346; 16:45", Aadhaar)]
    public void Neighbouring_dates_times_amounts_and_counts_survive(string text, string value)
    {
        var hit = Run(text).Single(c => c.DetectorId!.Value == "in.aadhaar");
        Assert.Equal(value, text.Substring(hit.Span.Start, hit.Span.Length));
        Assert.DoesNotContain(Run(text), c => c.DetectorId!.Value.StartsWith("in.", StringComparison.Ordinal) && c.DetectorId.Value != "in.aadhaar");
    }

    [Fact]
    public void A_value_a_label_identified_is_protected_wherever_else_its_digits_stand()
    {
        const string text = "Aadhaar: 2341 2341 2346, scan file 234123412346.pdf and again 2341-2341-2346 here";
        var hits = Run(text).Where(c => c.DetectorId!.Value == "in.aadhaar").OrderBy(c => c.Span.Start).ToList();
        Assert.Equal(["2341 2341 2346", "234123412346", "2341-2341-2346"], hits.Select(c => text.Substring(c.Span.Start, c.Span.Length)));
        Assert.All(hits, c => Assert.Equal(RiskLevel.Level3, c.RiskLevel));
        Assert.Single(hits.Select(c => c.Canonical!.Value).Distinct());      // one value, so one placeholder
    }

    // ------------------------------------------------------------------------------------------------------------------ VID

    [Theory]
    [InlineData("VID: 9123 4567 8901 2345", Vid)]
    [InlineData("Virtual ID 9123456789012345", "9123456789012345")]
    [InlineData("my virtual identifier is 9123-4567-8901-2345.", "9123-4567-8901-2345")]
    public void A_labelled_vid_is_level_3(string text, string value) => One(text, "in.vid", value, RiskLevel.Level3);

    [Theory]
    [InlineData("9123 4567 8901 2345")]                // no label: sixteen digits are also a card number
    [InlineData("VID: 9123 4567 8901 234")]            // fifteen digits
    [InlineData("VID: 9123 4567 8901 23456")]          // seventeen digits
    public void An_unlabelled_or_mis_sized_run_is_not_a_vid(string text) => None(text, "in.vid");

    // ------------------------------------------------------------------------------------------------------------------ PAN

    [Theory]
    [InlineData("PAN: ABCPD1234E", PanPerson, RiskLevel.Level3)]
    [InlineData("my PAN number is ABCPD1234E.", PanPerson, RiskLevel.Level3)]
    [InlineData("PAN: ABCCD1234E", PanCompany, RiskLevel.Level2)]
    [InlineData("ABCPD1234E is mine", PanPerson, RiskLevel.Level3)]
    [InlineData("ABCCD1234E is the company's", PanCompany, RiskLevel.Level2)]
    [InlineData("PAN: abcpd1234e", "abcpd1234e", RiskLevel.Level3)]            // lower case only behind the label
    public void A_pan_is_read_with_the_holder_type_deciding_the_level(string text, string value, RiskLevel level) => One(text, "in.pan", value, level);

    [Theory]
    [InlineData("ABCZD1234E")]               // the fourth letter must be a holder type
    [InlineData("ABCPD12345")]               // the last character is a letter
    [InlineData("ABCPD1234")]
    [InlineData("XABCPD1234E")]
    [InlineData("ABCPD1234EX")]
    [InlineData("ABCPD1234E1")]
    [InlineData("abcpd1234e")]               // no label: upper case only
    [InlineData("ABC-PD1234E")]
    public void A_shape_that_is_not_a_pan_is_left_alone(string text) => None(text, "in.pan");

    [Theory]
    [InlineData("ABCAD1234E")]
    [InlineData("ABCBD1234E")]
    [InlineData("ABCCD1234E")]
    [InlineData("ABCFD1234E")]
    [InlineData("ABCGD1234E")]
    [InlineData("ABCHD1234E")]
    [InlineData("ABCJD1234E")]
    [InlineData("ABCLD1234E")]
    [InlineData("ABCPD1234E")]
    [InlineData("ABCTD1234E")]
    public void Every_holder_type_the_income_tax_department_lists_is_accepted(string pan) => One("x " + pan + " y", "in.pan", pan);

    // ------------------------------------------------------------------------------------------------------------------ TAN

    [Theory]
    [InlineData("TAN: DELM12345L", "DELM12345L")]
    [InlineData("Tax Deduction Account Number is MUMA01234B.", "MUMA01234B")]
    public void A_labelled_tan_is_level_2(string text, string value) => One(text, "in.tan", value, RiskLevel.Level2);

    [Theory]
    [InlineData("DELM12345L")]                  // no label
    [InlineData("TAN: DELM1234L")]
    [InlineData("TAN: DEL123456L")]
    public void An_unlabelled_or_mis_shaped_tan_is_not_read(string text) => None(text, "in.tan");

    // ------------------------------------------------------------------------------------------------------------------ GSTIN

    [Theory]
    [InlineData("GSTIN: 27ABCPD1234E1Z5", Gstin, RiskLevel.Level3)]       // the PAN inside is an individual's
    [InlineData("invoice to 27ABCCD1234E1Z5, thanks", GstinCompany, RiskLevel.Level2)]
    [InlineData("GST No. 07ABCCD1234E2ZK", "07ABCCD1234E2ZK", RiskLevel.Level2)]
    [InlineData("27DELM12345L1Z1", "27DELM12345L1Z1", RiskLevel.Level2)]   // a TAN core
    public void A_gstin_is_one_value_with_the_level_of_what_it_contains(string text, string value, RiskLevel level) => One(text, "in.gstin", value, level);

    [Theory]
    [InlineData("27ABCCD1234E1Z")]                 // fourteen characters
    [InlineData("27ABCCD1234E1Z55")]               // sixteen
    [InlineData("00ABCCD1234E1Z5")]                // no state 00
    [InlineData("27ABCZD1234E1Z5")]                // the core is not a PAN
    [InlineData("27abccd1234e1z5")]                // upper case only without a label
    [InlineData("A27ABCCD1234E1Z5")]
    public void A_shape_that_is_not_a_gstin_is_left_alone(string text) => None(text, "in.gstin");

    [Theory]
    [InlineData("GSTIN: 27ABCPD1234E1Z5")]
    [InlineData("27ABCCD1234E1Z5")]
    public void A_pan_inside_a_gstin_is_not_a_second_candidate(string text)
    {
        None(text, "in.pan");
        var all = Run(text);
        Assert.Single(all);                       // one candidate covers the whole GSTIN: no part of the embedded PAN stays in the text
        Assert.Equal(15, all[0].Span.Length);
    }

    // ------------------------------------------------------------------------------------------------------------------ EPIC, passport, driving licence

    [Theory]
    [InlineData("Voter ID: ABC1234567", "ABC1234567")]
    [InlineData("EPIC No. XYZ7654321", "XYZ7654321")]
    [InlineData("Elector Photo Identity Card number is ABC1234567.", "ABC1234567")]
    public void A_labelled_epic_is_level_3(string text, string value) => One(text, "in.epic", value, RiskLevel.Level3);

    [Theory]
    [InlineData("ABC1234567")]
    [InlineData("Voter ID: ABC123456")]
    [InlineData("Voter ID: AB12345678")]
    [InlineData("Voter ID: ABC12345678")]
    public void An_unlabelled_or_mis_shaped_epic_is_not_read(string text) => None(text, "in.epic");

    [Theory]
    [InlineData("Passport No: A1234567", "A1234567")]
    [InlineData("passport number - Z7654321.", "Z7654321")]
    [InlineData("Passport: P1234567", "P1234567")]
    public void A_labelled_passport_is_level_3(string text, string value) => One(text, "in.passport", value, RiskLevel.Level3);

    [Theory]
    [InlineData("A1234567")]
    [InlineData("Passport: 12345678")]
    [InlineData("Passport: A123456")]
    [InlineData("Passport: AB1234567")]
    public void An_unlabelled_or_mis_shaped_passport_is_not_read(string text) => None(text, "in.passport");

    [Theory]
    [InlineData("Driving Licence: MH12 20110012345", "MH12 20110012345")]
    [InlineData("DL No. DL-0420110149646", "DL-0420110149646")]
    [InlineData("driving license number MH-12-2011-0012345.", "MH-12-2011-0012345")]
    [InlineData("DL: KA0120190001234", "KA0120190001234")]
    public void A_labelled_driving_licence_is_level_3(string text, string value) => One(text, "in.dl", value, RiskLevel.Level3);

    [Theory]
    [InlineData("MH12 20110012345")]
    [InlineData("DL-0420110149646")]
    [InlineData("Driving Licence: MH12 18110012345")]       // a year before 19xx
    [InlineData("Driving Licence: MH12 2011001234")]       // six-digit serial
    [InlineData("DL 0420110149646")]                        // "DL" needs a separator
    public void An_unlabelled_or_mis_shaped_driving_licence_is_not_read(string text) => None(text, "in.dl");

    // ------------------------------------------------------------------------------------------------------------------ UPI

    [Theory]
    [InlineData("UPI ID: rahul.sharma@okaxis", "rahul.sharma@okaxis")]
    [InlineData("VPA: 9876543210@ybl", "9876543210@ybl")]
    [InlineData("Virtual Payment Address = anita_k-1@paytm.", "anita_k-1@paytm")]
    [InlineData("pay to UPI rahul@oksbi now", "rahul@oksbi")]
    public void A_labelled_upi_id_is_level_3(string text, string value) => One(text, "in.upi", value, RiskLevel.Level3);

    [Theory]
    [InlineData("rahul.sharma@okaxis")]                 // no label: no handle list is embedded
    [InlineData("contact me at rahul@ybl")]
    [InlineData("UPI: john@example.com")]               // a dotted domain is an e-mail address
    [InlineData("UPI: john@example(dot)com")]           // so is one written with "(dot)"
    [InlineData("UPI: @ybl")]
    [InlineData("UPI: a@ybl")]                          // one-character local part
    public void An_unlabelled_upi_id_or_an_email_address_is_not_a_upi_candidate(string text) => None(text, "in.upi");

    // A handle that runs on through hyphens into a dotted domain is an address for the Global detector; the Level 3 UPI value then covers the whole address.
    [Fact]
    public void A_upi_handle_that_runs_on_into_an_address_covers_the_whole_address()
    {
        const string text = "UPI: john@okaxis--pay.com";
        Assert.Equal(["john@okaxis--pay.com"], Found(text, "in.upi"));
    }

    [Fact]
    public void An_email_address_after_a_upi_label_is_still_an_email_for_the_email_detector()
    {
        var all = DetectionPipeline.CreateDefault().Detect("UPI: john@example.com").Candidates;
        Assert.Single(all, c => c.PiiType == PiiType.Email);
    }

    [Theory]
    [InlineData("UPI ID: rahul@okaxis--x", "rahul@okaxis")]        // the Global detector reports no address here, so the value is the pack's own
    [InlineData("UPI ID: rahul@okaxis..com", "rahul@okaxis")]
    public void A_labelled_upi_id_the_global_detector_does_not_report_is_still_covered(string text, string value) => One(text, "in.upi", value, RiskLevel.Level3);

    // ------------------------------------------------------------------------------------------------------------------ bank account and IFSC

    [Theory]
    [InlineData("Account No: 123456789012", "123456789012")]
    [InlineData("A/c: 50100123456789", "50100123456789")]
    [InlineData("Savings account number is 123456789", "123456789")]
    [InlineData("Bank account no. 123456789012345678", "123456789012345678")]
    [InlineData("Account No: 1234 5678 9012", "1234 5678 9012")]
    [InlineData("A/c no 1234-5678-9012-3456.", "1234-5678-9012-3456")]
    [InlineData("account: 123456789012", "123456789012")]
    public void A_labelled_account_number_is_level_3(string text, string value) => One(text, "in.bank_account", value, RiskLevel.Level3);

    [Theory]
    [InlineData("Account No: 12345678")]            // eight digits
    [InlineData("Account No: 1234567890123456789")]  // nineteen digits
    [InlineData("123456789012")]                     // no label
    [InlineData("Account 123456789012")]             // the bare word needs a separator
    [InlineData("Account No: 1234-5678-901")]        // groups of four only
    public void A_number_that_is_not_a_labelled_account_is_left_alone(string text) => None(text, "in.bank_account");

    [Fact]
    public void The_public_ifsc_stays_in_the_text_beside_the_account_number()
    {
        const string text = "A/c No: 50100123456789, IFSC: HDFC0001234, Branch: MG Road";
        One(text, "in.bank_account", "50100123456789");
        Assert.DoesNotContain(Run(text), c => text.Substring(c.Span.Start, c.Span.Length).Contains("HDFC0001234", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------------------------------------------------------ phone

    [Theory]
    [InlineData("call +91 98765 43210 now", "+91 98765 43210")]
    [InlineData("call +91-9876543210 now", "+91-9876543210")]
    [InlineData("call +919876543210.", "+919876543210")]
    [InlineData("call 0091 9876543210 now", "0091 9876543210")]
    [InlineData("call +91 11 2345 6789 now", "+91 11 2345 6789")]
    [InlineData("call +91 (11) 23456789 now", "+91 (11) 23456789")]
    public void A_91_number_is_a_phone_number(string text, string value) => One(text, "in.phone", value, RiskLevel.Level2);

    [Theory]
    [InlineData("Mobile: 9876543210", "9876543210")]
    [InlineData("Ph. 98765-43210", "98765-43210")]
    [InlineData("WhatsApp - 098765 43210", "098765 43210")]
    [InlineData("Contact no: 91 9876543210", "91 9876543210")]
    public void A_phone_label_makes_ten_digits_a_phone_number(string text, string value) => One(text, "in.phone", value, RiskLevel.Level2);

    [Theory]
    [InlineData("call 98765 43210 now", "98765 43210")]
    [InlineData("call 98765-43210 now", "98765-43210")]
    public void Five_and_five_with_a_mobile_first_digit_is_a_phone_number_without_a_label(string text, string value) => One(text, "in.phone", value, RiskLevel.Level2);

    [Theory]
    [InlineData("order 9876543210 shipped")]            // ten digits together, no label
    [InlineData("Tel: 011-23456789")]                   // behind a label only a mobile shape is read; a landline needs +91
    [InlineData("phone: 080 2345 6789")]
    [InlineData("Tel: 020 7946 0123")]                  // a UK landline behind the same label
    [InlineData("Tel: 07700 900123")]                   // a UK mobile
    [InlineData("Tel: 07700 900 123")]
    [InlineData("Tel: 650 555 0132")]                   // a U.S. number
    [InlineData("Mobile: 5876543210")]                  // first digit below 6
    [InlineData("send 12345 67890 now")]                // first digit 1
    [InlineData("on 12/03/2026 at 14:30")]
    [InlineData("paid ₹98765 for 43210 items")]
    [InlineData("Mobile: 987654321")]                   // nine digits
    [InlineData("Mobile: 98765432101")]                 // eleven digits
    [InlineData("v1.98765 43210.2")]
    [InlineData("+91 98765")]
    public void A_number_that_is_not_a_phone_number_is_left_alone(string text) => None(text, "in.phone");

    [Fact]
    public void A_phone_number_does_not_take_its_neighbours()
    {
        const string text = "Call +91 98765 43210 after 5 pm on 12/03/2026";
        One(text, "in.phone", "+91 98765 43210");
    }

    // ------------------------------------------------------------------------------------------------------------------ address and PIN

    [Theory]
    [InlineData("Flat 402, Sunrise Apartments, MG Road, Bengaluru - 560001")]
    [InlineData("H.No. 12-3-45, Banjara Hills, Hyderabad, Telangana 500034")]
    [InlineData("Plot 45, Sector 12, Noida, Uttar Pradesh - 201301")]
    [InlineData("House No 7, Gandhi Nagar, Pune, Maharashtra, PIN: 411001")]
    [InlineData("Shop 12, Main Bazaar, Jaipur, Rajasthan 302 001")]
    public void A_house_token_parts_and_a_pin_are_one_address(string address)
    {
        string text = "Address: " + address + ".";
        One(text, "in.address", address, RiskLevel.Level2);
    }

    [Theory]
    [InlineData("Flat 402, Sunrise Apartments, MG Road, Bengaluru")]            // no PIN
    [InlineData("Order 560001 shipped")]                                        // a PIN-shaped number with no address around it
    [InlineData("Flat 402, Sunrise Apartments, MG Road - 060001")]              // a PIN does not start with 0
    [InlineData("Flat 402, Sunrise Apartments, MG Road - 5600011")]             // seven digits
    [InlineData("on 12/03/2026, 14:30, 560001 items")]
    public void Without_a_house_token_and_a_pin_there_is_no_address(string text) => None(text, "in.address");

    [Theory]
    [InlineData("Pincode: 560001", "560001")]
    [InlineData("PIN code 560 001", "560 001")]
    [InlineData("Postal Code - 110001", "110001")]
    [InlineData("PIN: 400001", "400001")]
    public void A_pin_behind_its_label_is_a_question(string text, string value) => One(text, "in.address", value, RiskLevel.Level1);

    [Theory]
    [InlineData("PIN: 060001")]
    [InlineData("PIN: 56000")]
    [InlineData("PIN: 5600011")]
    [InlineData("560001")]
    public void A_pin_that_is_not_one_or_has_no_label_is_left_alone(string text) => None(text, "in.address");

    [Fact]
    public void A_full_address_with_a_pin_label_is_one_candidate_not_two()
    {
        const string text = "Flat 402, Sunrise Apartments, MG Road, Bengaluru, Pincode: 560001";
        var hits = Run(text).Where(c => c.DetectorId!.Value == "in.address").ToList();
        Assert.Single(hits);
        Assert.Equal(text, text.Substring(hits[0].Span.Start, hits[0].Span.Length));
    }

    // ------------------------------------------------------------------------------------------------------------------ name

    [Theory]
    [InlineData("Full Name: Rahul Sharma", "Rahul Sharma", RiskLevel.Level2)]
    [InlineData("Father's Name: Ramesh Kumar Sharma", "Ramesh Kumar Sharma", RiskLevel.Level2)]
    [InlineData("Name of Applicant: Priya Nair", "Priya Nair", RiskLevel.Level2)]
    [InlineData("Account holder name - Anita Desai", "Anita Desai", RiskLevel.Level2)]
    [InlineData("Rahul Sharma S/o Ramesh Sharma", "Ramesh Sharma", RiskLevel.Level2)]
    [InlineData("Name: Rahul Sharma", "Rahul Sharma", RiskLevel.Level1)]
    [InlineData("Mr. Rahul Sharma", "Rahul Sharma", RiskLevel.Level1)]
    [InlineData("Shri Ramesh Kumar", "Ramesh Kumar", RiskLevel.Level1)]
    [InlineData("Smt. Lakshmi Iyer wrote", "Lakshmi Iyer", RiskLevel.Level1)]
    public void A_name_is_read_next_to_a_label_or_an_honorific(string text, string value, RiskLevel level) => One(text, "in.name", value, level);

    [Theory]
    [InlineData("Rahul Sharma")]
    [InlineData("name: rahul sharma")]
    [InlineData("Full Name: ")]
    [InlineData("the name Rahul appears")]
    public void A_name_without_a_label_or_an_honorific_is_not_read(string text) => None(text, "in.name");

    [Fact]
    public void A_name_ends_before_the_label_of_the_next_field()
    {
        One("Full Name: Rahul Sharma PAN: ABCPD1234E", "in.name", "Rahul Sharma");
        One("Full Name: Rahul Sharma Mobile: 9876543210", "in.name", "Rahul Sharma");
    }

    // ------------------------------------------------------------------------------------------------------------------ other scripts

    [Theory]
    [InlineData("आधार: २३४१ २३४१ २३४६")]
    [InlineData("पैन: ABCPD1234E")]                  // the Latin-script PAN itself is still read (see below); only the label is unsupported
    [InlineData("मोबाइल: ९८७६५४३२१०")]
    [InlineData("नाम: राहुल शर्मा")]
    [InlineData("०१२३४५६७८९")]
    public void Text_in_indic_scripts_is_left_alone_and_never_raises(string text)
    {
        var all = Run(text);
        Assert.All(all, c => Assert.True(c.Span.Start >= 0 && c.Span.End <= text.Length));
        Assert.DoesNotContain(all, c => c.DetectorId!.Value is "in.aadhaar" or "in.phone" or "in.name" or "in.vid");
    }

    // ------------------------------------------------------------------------------------------------------------------ conflicts between detectors

    [Fact]
    public void A_gstin_is_one_candidate_among_all_the_india_detectors()
    {
        var all = Run("GSTIN: 27ABCCD1234E1Z5");
        Assert.Equal("in.gstin", Assert.Single(all).DetectorId!.Value);
    }

    [Fact]
    public void A_upi_id_that_starts_with_a_phone_number_is_one_candidate()
    {
        var all = Run("UPI ID: 9876543210@ybl");
        Assert.Equal("in.upi", Assert.Single(all).DetectorId!.Value);
    }

    [Fact]
    public void A_phone_number_behind_a_phone_label_is_not_also_an_account_or_an_aadhaar_number()
    {
        var all = Run("Mobile: 9876543210");
        Assert.Equal("in.phone", Assert.Single(all).DetectorId!.Value);
    }

    [Fact]
    public void Candidates_never_overlap_and_stay_inside_the_text_for_a_mixed_record()
    {
        const string text =
            "Full Name: Rahul Sharma\nAadhaar: 2341 2341 2346\nPAN: ABCPD1234E\nGSTIN: 27ABCPD1234E1Z5\nMobile: +91 98765 43210\nUPI ID: rahul@okaxis\n" +
            "A/c No: 50100123456789 IFSC: HDFC0001234\nVoter ID: ABC1234567\nPassport No: A1234567\nDL No: MH12 20110012345\n" +
            "Address: Flat 402, Sunrise Apartments, MG Road, Bengaluru - 560001\nVID: 9123 4567 8901 2345\nTAN: DELM12345L";
        var all = Run(text).OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < all.Count; i++) Assert.True(all[i - 1].Span.End <= all[i].Span.Start, $"{all[i - 1].DetectorId} overlaps {all[i].DetectorId}");

        var ids = all.Select(c => c.DetectorId!.Value).ToHashSet();
        foreach (var id in new[] { "in.name", "in.aadhaar", "in.pan", "in.gstin", "in.phone", "in.upi", "in.bank_account", "in.epic", "in.passport", "in.dl", "in.address", "in.vid", "in.tan" })
        {
            Assert.Contains(id, ids);
        }

        Assert.DoesNotContain(all, c => text.Substring(c.Span.Start, c.Span.Length).Contains("HDFC0001234", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------------------------------------------------------ review round 1 (Opus): the cases it proved

    [Theory]
    [InlineData("PAN: ABCPD1234E_front.jpg", "in.pan", "ABCPD1234E")]
    [InlineData("PAN_ABCPD1234E.pdf", "in.pan", "ABCPD1234E")]
    [InlineData("ABCPD1234E_scan.pdf", "in.pan", "ABCPD1234E")]
    [InlineData("27ABCPD1234E1Z5_inv.pdf", "in.gstin", "27ABCPD1234E1Z5")]
    [InlineData("Account No: 123456789012_stmt.pdf", "in.bank_account", "123456789012")]
    [InlineData("upload/ABCPD1234E_aadhaar_2341_2341_2346.pdf", "in.pan", "ABCPD1234E")]
    public void An_identifier_in_a_file_name_is_read_an_underscore_is_not_a_boundary(string text, string detectorId, string value) => One(text, detectorId, value);

    [Theory]
    [InlineData("call +91 (020) 2345 6789 now", "+91 (020) 2345 6789")]
    [InlineData("call +91 020 2345 6789 now", "+91 020 2345 6789")]
    [InlineData("call 0091 020 2345 6789 now", "0091 020 2345 6789")]
    [InlineData("call +91 080-2345-6789 now", "+91 080-2345-6789")]
    [InlineData("call +91 20 2345 6789 now", "+91 20 2345 6789")]
    public void A_91_landline_written_with_its_trunk_zero_is_one_phone_number(string text, string value) => One(text, "in.phone", value, RiskLevel.Level2);

    [Fact]
    public void A_pan_found_in_upper_case_is_protected_where_it_stands_again_in_lower_case()
    {
        const string text = "ABCPD1234E and abcpd1234e";
        var hits = Run(text).Where(c => c.DetectorId!.Value == "in.pan").OrderBy(c => c.Span.Start).ToList();
        Assert.Equal(["ABCPD1234E", "abcpd1234e"], hits.Select(c => text.Substring(c.Span.Start, c.Span.Length)));
        Assert.Single(hits.Select(c => c.Canonical!.Value).Distinct());
    }

    [Theory]
    [InlineData("Flat 12, Opp. City Mall, MG Road, Pune 411001")]
    [InlineData("Plot 7, St. Mary's Road, Chennai 600001")]
    [InlineData("Flat 12,\nShanti Apartments,\nMG Road, Pune 411001")]
    [InlineData("Flat 12,\r\nShanti Apartments,\r\nMG Road, Pune - 411001")]
    public void An_address_may_have_a_full_stop_in_a_part_and_run_over_several_lines(string address)
    {
        string text = "Ship to " + address + " today";
        One(text, "in.address", address, RiskLevel.Level2);
    }

    [Theory]
    [InlineData("Room 101, rate 150000")]
    [InlineData("Unit 2, price 250000")]
    [InlineData("Shop 4 - total 125000")]
    [InlineData("Shop 4 - 125000")]
    [InlineData("Plot 9 150000")]
    [InlineData("Room 101, Rate 150000")]
    [InlineData("Unit 2, Price 250000")]
    [InlineData("Shop 4, Qty 12, Total 125000")]
    [InlineData("Room 101,\nTotal due,\nRs 150000")]
    [InlineData("Flat 3, the meeting is at Noon 110001")]
    [InlineData("Flat 12, Shanti Apts, MG Road. Total, Rs 411001")]
    public void An_amount_after_a_house_token_is_not_a_pin(string text) => None(text, "in.address");

    [Theory]
    [InlineData("We visited Sri Lanka last year")]
    [InlineData("12 Km North of Pune")]
    public void An_honorific_look_alike_in_ordinary_text_is_not_a_name(string text) => None(text, "in.name");

    [Fact]
    public void A_relation_word_is_not_part_of_the_name_before_it()
    {
        const string text = "Name: Rahul Sharma S/o Ramesh Kumar";
        Assert.Equal(["Rahul Sharma", "Ramesh Kumar"], Found(text, "in.name"));
    }

    [Fact]
    public void A_name_may_be_written_with_a_no_break_space_between_its_words() => One("Name: Ravi Kumar\u00A0Sharma", "in.name", "Ravi Kumar\u00A0Sharma", RiskLevel.Level1);

    [Theory]
    [InlineData("Aadhaar (UID): 2341 2341 2346", "2341 2341 2346")]
    [InlineData("Aadhaar: 2341  2341  2346", "2341  2341  2346")]
    [InlineData("Aadhaar (UID): 1111 2222 3333", "1111 2222 3333")]
    public void A_label_may_carry_a_qualifier_and_the_groups_may_be_separated_by_two_blanks(string text, string value) => One(text, "in.aadhaar", value, RiskLevel.Level3);

    // ------------------------------------------------------------------------------------------------------------------ review round 2 (Opus)

    [Theory]
    [InlineData("Aadhaar: 2341 2341 2346@home", "in.aadhaar", "2341 2341 2346", RiskLevel.Level3)]      // no e-mail address (no dotted domain): the value keeps its level
    [InlineData("PAN ABCPD1234E@ thanks", "in.pan", "ABCPD1234E", RiskLevel.Level3)]
    [InlineData("follow @ABCPD1234E on X", "in.pan", "ABCPD1234E", RiskLevel.Level3)]
    public void A_value_is_lowered_only_inside_a_real_email_address(string text, string detectorId, string value, RiskLevel level) => One(text, detectorId, value, level);

    [Theory]
    [InlineData("file_name: Report", "in.name")]
    [InlineData("first_name: Rahul", "in.name")]
    [InlineData("build_98765-43210", "in.phone")]
    [InlineData("id_98765 43210", "in.phone")]
    [InlineData("log_2341-2341-2346", "in.aadhaar")]
    public void An_underscore_before_a_label_or_a_grouped_number_is_an_identifier_not_a_label(string text, string detectorId) => None(text, detectorId);

    [Theory]
    [InlineData("Name: Ramesh/Suresh Kumar", "Ramesh/Suresh Kumar")]
    [InlineData("Name: Ramesh Kumar D/o Suresh Kumar", "Ramesh Kumar")]
    public void A_name_may_hold_a_slash_and_a_relation_word_still_ends_it(string text, string firstName) => Assert.Equal(firstName, Found(text, "in.name")[0]);

    // ------------------------------------------------------------------------------------------------------------------ long hostile input (the G1-4 family)

    public static TheoryData<int, string> Runs()
    {
        var data = new TheoryData<int, string>();
        foreach (var size in new[] { 20_000, 50_000, 100_000 })
        {
            foreach (var shape in new[] { "letters", "digits", "grouped", "commas", "flats", "plus91", "upper" }) data.Add(size, shape);
        }

        return data;
    }

    private static string RunOf(int size, string shape) => shape switch
    {
        "letters" => new string('a', size),
        "digits" => new string('1', size),
        "grouped" => string.Concat(Enumerable.Repeat("2341 ", size / 5)),
        "commas" => string.Concat(Enumerable.Repeat("Flat 1,", size / 7)),
        "flats" => string.Concat(Enumerable.Repeat("H.No. 1-2, ", size / 11)),
        "plus91" => string.Concat(Enumerable.Repeat("+91 ", size / 4)),
        "upper" => new string('A', size),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    // The bound is the product's own worker stop timeout (five seconds). It separates linear from quadratic; it is not a speed target.
    [Theory]
    [MemberData(nameof(Runs))]
    public void A_long_run_is_scanned_in_bounded_time_and_what_follows_it_is_found(int size, string shape)
    {
        string prefix = RunOf(size, shape) + "\nAadhaar: ";
        string text = prefix + Aadhaar + "\nMobile: 9876543210";
        var watch = Stopwatch.StartNew();
        var all = Run(text);
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{shape} {size}: {watch.Elapsed}");
        var aadhaar = all.Single(c => c.DetectorId!.Value == "in.aadhaar" && c.RiskLevel == RiskLevel.Level3);
        Assert.Equal(prefix.Length, aadhaar.Span.Start);
        Assert.Equal(Aadhaar.Length, aadhaar.Span.Length);
        Assert.Contains(all, c => c.DetectorId!.Value == "in.phone" && text.Substring(c.Span.Start, c.Span.Length) == "9876543210" && c.Span.Start == text.Length - 10);
    }
}
