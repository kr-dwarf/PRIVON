using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-WP01R). One test group per reported defect B-1..B-8 plus the light fixes. The tests were written against the WP01 code first and run: 85 of the
// 139 cases FAILED on behaviour (not on a compile error) -- the defect-reproducing cases of B-1, B-2, B-3, B-4, B-5, B-6, B-7, B-8, E3 and the L1-L4 fixes. The remaining
// cases PASSED already against WP01 and are regression GUARDS, not RED evidence: the linear-scaling ratio test, most negative cases of B-2/B-3/B-6/B-8 (a few B-2 gap-length negatives did fail), the positives of B-7,
// the surrogate-shift/zero-width/fullwidth-plus cases of B-4, and the E1/E2 Japan ON/OFF equivalence cases. SYNTHETIC data only.
public sealed class JpRemediationTests
{
    private static IReadOnlyList<DetectionCandidate> Run(IDetector detector, string text) =>
        detector.Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    private static void AssertNoSplitSurrogate(string text, DetectionCandidate c)
    {
        Assert.False(char.IsLowSurrogate(text[c.Span.Start]), "span starts inside a surrogate pair");
        Assert.False(char.IsHighSurrogate(text[c.Span.End - 1]), "span ends inside a surrogate pair");
    }

    private static DetectionResult Pipeline(string text, bool japanOn = true)
    {
        var usChoice = new Choice();
        var jpChoice = new Choice();
        var jpAct = new Activation { Value = japanOn ? CountryChoiceState.On : CountryChoiceState.Missing };
        var us = UsGatedOptInOwner.Create(usChoice, new Activation(), UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, jpChoice, jpAct);
        return jp.CurrentPipeline().Detect(text);
    }

    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Read() => CountrySettingObservation.Missing;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource
    {
        public CountryChoiceState Value = CountryChoiceState.Missing;
        public CountryChoiceState Read() => Value;
    }

    // ------------------------------------------------------------------------------------------------------------------ B-5 performance

    [Fact]
    public void B5_bank_label_followed_by_a_very_long_blank_run_completes_without_a_timeout()
    {
        // WP01: "普通" + 25,000 blanks made the bank core throw RegexMatchTimeoutException (2 s) -- and an exception from any detector fails the whole scan.
        foreach (string blank in new[] { " ", "　", "\t" })
        {
            foreach (string label in new[] { "普通", "当座預金", "口座番号", "口座" })
            {
                string text = label + string.Concat(Enumerable.Repeat(blank, 60_000)) + "x";
                var sw = Stopwatch.StartNew();
                foreach (var detector in JpIntegrationCandidates.CreateDetectors()) Run(detector, text);
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1.5), $"{label} + {blank.Length}x blank took {sw.Elapsed}");
            }
        }
    }

    [Fact]
    public void B5_a_hostile_japanese_input_does_not_take_korean_and_global_protection_down_with_it()
    {
        // Korean phone, e-mail, card and RRN around a payload that used to make a Japan regex time out: with Japan ON the scan must finish and still find them.
        string hostile = "普通" + new string(' ', 60_000) + "x";
        string text = "연락처 010-1234-5678 " + hostile + " 이메일 user@example.test";
        var result = Pipeline(text);
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.Phone && c.DetectorId.Value == "kr.phone");
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.Email);
    }

    [Fact]
    public void B5_many_phone_numbers_are_scanned_in_roughly_linear_time()
    {
        // WP01: the overlap bookkeeping was quadratic (40k numbers: 1.6 s, doubling the input quadrupled the time).
        string text = string.Concat(Enumerable.Repeat("090-1234-5678 (03)1234-5678 +81 90-1234-5678\n", 40_000));
        var sw = Stopwatch.StartNew();
        var hits = Run(new JpPhoneCandidateDetector(), text);
        Assert.Equal(120_000, hits.Count);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"took {sw.Elapsed}");
    }

    [Fact]
    public void B5_scan_time_grows_about_linearly_with_input_size_for_every_detector()
    {
        // A ratio, not an absolute: doubling the input must not come anywhere near quadrupling the time. Warm up first; best of three to ignore a busy machine.
        string unit = "氏名：山田 太郎 マイナンバー：123456789018 090-1234-5678 東京都千代田区千代田1-1 口座番号 1234567 普通 7654321 旅券番号 TK1234567\n";
        TimeSpan Measure(int copies)
        {
            string text = string.Concat(Enumerable.Repeat(unit, copies));
            var best = TimeSpan.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                var sw = Stopwatch.StartNew();
                foreach (var d in JpIntegrationCandidates.CreateDetectors()) Run(d, text);
                if (sw.Elapsed < best) best = sw.Elapsed;
            }

            return best;
        }

        Measure(500);
        var small = Measure(8_000);
        var large = Measure(16_000);
        Assert.True(large.TotalMilliseconds < Math.Max(small.TotalMilliseconds * 3.2, 80), $"8k copies {small.TotalMilliseconds:0} ms, 16k copies {large.TotalMilliseconds:0} ms");
    }

    // ------------------------------------------------------------------------------------------------------------------ B-1 names

    [Theory]
    [InlineData("氏名を入力してください")]
    [InlineData("氏名または名称")]
    [InlineData("氏名及び住所")]
    [InlineData("名前を付けて保存")]
    [InlineData("名前解決")]
    [InlineData("氏名 または 名称")]
    [InlineData("氏名 及び 住所")]
    [InlineData("氏名は必須です")]
    [InlineData("名前は変更できません")]
    [InlineData("氏名が表示されます")]
    [InlineData("お名前を教えてください")]
    [InlineData("氏名：または名称")]
    [InlineData("氏名：必須")]
    [InlineData("氏名\n住所")]
    public void B1_ordinary_sentences_are_never_a_name_and_never_ask_for_a_decision(string text)
    {
        Assert.Empty(Run(new JpNameCandidateDetector(), text));
        Assert.DoesNotContain(Pipeline(text).Candidates, c => c.DetectorId.Value == "jp.name");
    }

    [Theory]
    [InlineData("氏名：山田 太郎", "山田 太郎")]
    [InlineData("氏名: 山田太郎", "山田太郎")]
    [InlineData("氏名\t山田太郎", "山田太郎")]
    [InlineData("| 氏名 | 山田 太郎 |", "山田 太郎")]
    [InlineData("氏名「山田太郎」", "山田太郎")]
    [InlineData("氏名（山田太郎）", "山田太郎")]
    [InlineData("氏名\n山田太郎", "山田太郎")]
    [InlineData("お名前　佐藤　花子", "佐藤　花子")]
    [InlineData("フリガナ：ヤマダ タロウ", "ヤマダ タロウ")]
    public void B1_a_real_name_after_an_explicit_boundary_is_still_found(string text, string expected)
    {
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Fact]
    public void B1_the_subject_particle_form_is_kept_but_only_as_a_question_and_only_with_a_copula()
    {
        string text = "氏名は田中一郎です";
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        Assert.Equal("田中一郎", Slice(text, found));
        Assert.Equal(RiskLevel.Level1, found.RiskLevel);                      // asks the user; never rewrites silently
        Assert.Equal(DetectionConfidence.Medium, found.Confidence);
        Assert.Empty(Run(new JpNameCandidateDetector(), "氏名は田中一郎"));    // no copula: prose, not a statement of a name
    }

    [Fact]
    public void B1_a_name_longer_than_a_name_can_be_is_refused_rather_than_cut()
    {
        Assert.Empty(Run(new JpNameCandidateDetector(), "氏名：" + new string('山', 40)));
    }

    // ------------------------------------------------------------------------------------------------------------------ B-2 tabular forms

    [Theory]
    [InlineData("マイナンバー\t123456789018", "123456789018")]
    [InlineData("マイナンバー\n1234 5678 9018", "1234 5678 9018")]
    [InlineData("マイナンバー\r\n123456789018", "123456789018")]
    [InlineData("| マイナンバー | 123456789018 |", "123456789018")]
    [InlineData("個人番号,123456789018", "123456789018")]
    [InlineData("個人番号、123456789018", "123456789018")]
    public void B2_my_number_in_tabular_forms_is_found(string text, string expected)
    {
        var found = Assert.Single(Run(new JpMyNumberCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Theory]
    [InlineData("| 口座番号 | 1234567 |", "1234567")]
    [InlineData("口座番号\t1234567", "1234567")]
    [InlineData("口座番号\n1234567", "1234567")]
    [InlineData("普通\t1234567", "1234567")]
    public void B2_bank_account_in_tabular_forms_is_found(string text, string expected)
    {
        var found = Assert.Single(Run(new JpBankAccountCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Fact]
    public void B2_passport_licence_and_card_in_tabular_forms_are_found()
    {
        Assert.Single(Run(new JpPassportCandidateDetector(), "旅券番号\tTK1234567"));
        Assert.Single(Run(new JpDriverLicenseCandidateDetector(), "| 運転免許証番号 | 123456789012 |"));
        Assert.Single(Run(new JpResidenceCardCandidateDetector(), "在留カード番号\nAB12345678CD"));
    }

    [Theory]
    [InlineData("マイナンバー\n\n123456789018")]                          // a blank line breaks the row
    [InlineData("マイナンバー\n氏名\n123456789018")]                       // a different field in between
    [InlineData("マイナンバー\n\n\n\n1234 5678 9018")]
    [InlineData("| マイナンバー | 氏名 |\n| 123456789018 | 山田 |")]       // header row / value row: columns are not paired (documented limit)
    [InlineData("マイナンバー        123456789018")]                      // more blanks than the label-to-value distance allows
    [InlineData("マイナンバー | | | | | | | | 123456789018")]
    public void B2_label_and_value_on_unrelated_rows_or_too_far_apart_are_not_joined(string text) =>
        Assert.Empty(Run(new JpMyNumberCandidateDetector(), text));

    [Theory]
    [InlineData("口座番号\n\n1234567")]
    [InlineData("口座番号\n住所\n1234567")]
    [InlineData("口座番号                1234567")]
    public void B2_bank_label_and_value_on_unrelated_rows_or_too_far_apart_are_not_joined(string text) =>
        Assert.Empty(Run(new JpBankAccountCandidateDetector(), text));

    [Fact]
    public void B2_the_value_of_one_row_is_never_taken_for_another_rows_label()
    {
        string text = "マイナンバー\t(未記入)\n口座番号\t1234567\n";
        Assert.Empty(Run(new JpMyNumberCandidateDetector(), text));
        var bank = Assert.Single(Run(new JpBankAccountCandidateDetector(), text));
        Assert.Equal("1234567", Slice(text, bank));
    }

    // ------------------------------------------------------------------------------------------------------------------ B-3 short labels

    [Theory]
    [InlineData("パスポート：TK1234567", "TK1234567")]
    [InlineData("旅券: TK1234567", "TK1234567")]
    [InlineData("パスポート TK1234567", "TK1234567")]
    [InlineData("旅券No. TK1234567", "TK1234567")]
    [InlineData("パスポート\tTK1234567", "TK1234567")]
    public void B3_passport_short_labels_are_found(string text, string expected)
    {
        var found = Assert.Single(Run(new JpPassportCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Theory]
    [InlineData("免許証：123456789012", "123456789012")]
    [InlineData("運転免許証 | 123456789012", "123456789012")]
    [InlineData("免許\t123456789012", "123456789012")]
    [InlineData("免許証：1234-5678-9012", "1234-5678-9012")]
    public void B3_driver_licence_short_labels_with_a_separator_are_found(string text, string expected)
    {
        var found = Assert.Single(Run(new JpDriverLicenseCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Theory]
    [InlineData("口座：1234567", "1234567")]
    [InlineData("口座\t1234567", "1234567")]
    [InlineData("口座 | 1234567", "1234567")]
    [InlineData("預金口座：1234567", "1234567")]
    public void B3_bank_short_labels_with_a_separator_are_found(string text, string expected)
    {
        var found = Assert.Single(Run(new JpBankAccountCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Theory]
    [InlineData("免許証 123456789012")]                 // a short licence label with only a blank is not enough for a bare number
    [InlineData("運転免許証を取得して123456789012")]
    [InlineData("免許 1234567890123")]
    [InlineData("免許証の更新は123456789012")]
    public void B3_a_short_licence_label_without_a_separator_does_not_claim_a_number(string text) =>
        Assert.Empty(Run(new JpDriverLicenseCandidateDetector(), text));

    [Theory]
    [InlineData("口座 1234567")]
    [InlineData("口座を開設 1234567")]
    [InlineData("口座数 1234567")]
    [InlineData("口座：123456")]
    [InlineData("口座：12345678")]
    public void B3_a_short_bank_label_without_a_separator_or_the_exact_shape_does_not_claim_a_number(string text) =>
        Assert.Empty(Run(new JpBankAccountCandidateDetector(), text));

    [Theory]
    [InlineData("パスポートを取得 2024")]
    [InlineData("パスポート TK12345678")]
    [InlineData("旅券 T1234567")]
    public void B3_passport_short_labels_do_not_claim_other_shapes(string text) =>
        Assert.Empty(Run(new JpPassportCandidateDetector(), text));

    // ------------------------------------------------------------------------------------------------------------------ B-4 character compatibility

    [Fact]
    public void B4_fullwidth_latin_passport_is_found_and_the_span_covers_the_original_characters()
    {
        string text = "旅券番号：ＴＫ１２３４５６７";
        var found = Assert.Single(Run(new JpPassportCandidateDetector(), text));
        Assert.Equal("ＴＫ１２３４５６７", Slice(text, found));
        Assert.Equal("TK1234567", found.Canonical!.Value.Value);
    }

    [Fact]
    public void B4_fullwidth_residence_card_and_mynumber_label_forms_are_found()
    {
        string card = "在留カード番号：ＡＢ１２３４５６７８ＣＤ";
        Assert.Equal("ＡＢ１２３４５６７８ＣＤ", Slice(card, Assert.Single(Run(new JpResidenceCardCandidateDetector(), card))));

        string number = "Ｍｙ　Ｎｕｍｂｅｒ：１２３４５６７８９０１８";
        Assert.Single(Run(new JpMyNumberCandidateDetector(), number));
    }

    [Fact]
    public void B4_halfwidth_katakana_label_with_the_halfwidth_prolonged_mark_is_found()
    {
        string text = "ﾏｲﾅﾝﾊﾞｰ：123456789018";                  // ｰ is U+FF70, ﾞ is U+FF9E
        var found = Assert.Single(Run(new JpMyNumberCandidateDetector(), text));
        Assert.Equal("123456789018", Slice(text, found));
    }

    [Fact]
    public void B4_halfwidth_katakana_name_is_found_and_normalizes_to_the_fullwidth_form()
    {
        string text = "氏名：ﾔﾏﾀﾞ ﾀﾛｳ";
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        Assert.Equal("ﾔﾏﾀﾞ ﾀﾛｳ", Slice(text, found));
        Assert.Equal("ヤマダタロウ", found.Canonical!.Value.Value);
        AssertNoSplitSurrogate(text, found);

        string full = "氏名：ヤマダ タロウ";
        Assert.Equal("ヤマダタロウ", Assert.Single(Run(new JpNameCandidateDetector(), full)).Canonical!.Value.Value);   // one alias for both widths
    }

    [Fact]
    public void B4_a_compatibility_ideograph_in_a_name_is_found_and_unified_in_the_canonical_value()
    {
        string text = "氏名：神田 太郎";                     // U+FA19 is a compatibility form of U+795E ("kami"): NFC unifies it
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        Assert.Equal("神田 太郎", Slice(text, found));
        Assert.Equal("神田太郎", found.Canonical!.Value.Value);

        // U+FA11 has no canonical decomposition (it is one of the compatibility-block ideographs that are unified characters): found, and kept as it is.
        string kept = "氏名：﨑田 太郎";
        var foundKept = Assert.Single(Run(new JpNameCandidateDetector(), kept));
        Assert.Equal("﨑田 太郎", Slice(kept, foundKept));
        Assert.Equal("﨑田太郎", foundKept.Canonical!.Value.Value);
    }

    [Theory]
    [InlineData("氏名：𠮷田 太郎")]                             // U+20BB7 (a surrogate pair) at the start
    [InlineData("氏名：山田 𠮷")]                               // ... and at the very end
    [InlineData("氏名：𠮷田𠮷")]
    [InlineData("| 氏名 | 𠮷野 家 |")]
    public void B4_a_name_with_a_surrogate_pair_kanji_is_found_and_the_span_never_splits_the_pair(string text)
    {
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        AssertNoSplitSurrogate(text, found);
        Assert.Contains("𠮷", Slice(text, found));
    }

    [Fact]
    public void B4_a_surrogate_pair_before_the_value_does_not_shift_later_spans()
    {
        string text = "𠮷𠮷𠮷 マイナンバー：123456789018 𠮷 旅券番号：TK1234567";
        Assert.Equal("123456789018", Slice(text, Assert.Single(Run(new JpMyNumberCandidateDetector(), text))));
        Assert.Equal("TK1234567", Slice(text, Assert.Single(Run(new JpPassportCandidateDetector(), text))));
    }

    [Fact]
    public void B4_fullwidth_plus_and_ideographic_space_phone_forms_are_found()
    {
        string text = "＋８１　９０－１２３４－５６７８";
        var found = Assert.Single(Run(new JpPhoneCandidateDetector(), text));
        Assert.Equal(text, Slice(text, found));
        Assert.Equal("09012345678", found.Canonical!.Value.Value);
    }

    [Fact]
    public void B4_a_zero_width_character_inside_a_value_does_not_break_detection_or_shift_the_span()
    {
        string text = "マイナンバー：1234​56789018 x";
        var found = Assert.Single(Run(new JpMyNumberCandidateDetector(), text));
        Assert.Equal("1234​56789018", Slice(text, found));
    }

    // ------------------------------------------------------------------------------------------------------------------ B-6 area code 04

    [Theory]
    [InlineData("04-2998-1111", "0429981111")]
    [InlineData("04‐2998‐1111", "0429981111")]                 // U+2010, as the city's own page prints it
    [InlineData("(04)2998-1111", "0429981111")]
    [InlineData("+81 4-2998-1111", "0429981111")]
    [InlineData("042-998-1111", "0429981111")]
    [InlineData("０４－２９９８－１１１１", "0429981111")]
    public void B6_area_code_04_numbers_are_found(string text, string canonical)
    {
        var found = Assert.Single(Run(new JpPhoneCandidateDetector(), text));
        Assert.Equal(canonical, found.Canonical!.Value.Value);
    }

    [Theory]
    [InlineData("05-1234-5678")]
    [InlineData("02-1234-5678")]
    [InlineData("01-1234-5678")]
    [InlineData("04-298-1111")]            // 04 + 3-digit exchange: not 10 digits
    [InlineData("04-29981-1111")]
    public void B6_other_two_digit_area_codes_and_wrong_lengths_are_still_not_phone_numbers(string text) =>
        Assert.Empty(Run(new JpPhoneCandidateDetector(), text));

    // ------------------------------------------------------------------------------------------------------------------ B-7 amounts

    [Theory]
    [InlineData("普通預金 1234567円")]
    [InlineData("当座：5000000円")]
    [InlineData("普通 1234567 円")]
    [InlineData("普通 1234567万円")]
    [InlineData("普通預金 1234567ドル")]
    [InlineData("口座番号：1234567円")]
    [InlineData("普通 1234567.5")]
    [InlineData("普通 1234567,000")]
    [InlineData("普通預金 7654321件")]
    public void B7_an_amount_is_not_an_account_number(string text) =>
        Assert.Empty(Run(new JpBankAccountCandidateDetector(), text));

    [Theory]
    [InlineData("普通 1234567です", "1234567")]
    [InlineData("普通 1234567。", "1234567")]
    [InlineData("普通 1234567.", "1234567")]
    [InlineData("普通預金 1234567 名義 ヤマダ", "1234567")]
    [InlineData("当座：1234567\n", "1234567")]
    [InlineData("口座番号 1234567, 支店名 新宿", "1234567")]
    public void B7_a_real_account_number_is_still_found_next_to_ordinary_text(string text, string expected)
    {
        var found = Assert.Single(Run(new JpBankAccountCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    // ------------------------------------------------------------------------------------------------------------------ B-8 addresses

    [Theory]
    [InlineData("東京都新宿区西新宿2丁目8")]
    [InlineData("東京都新宿区西新宿2丁目8番地")]
    [InlineData("東京都新宿区西新宿2丁目8番1号")]
    [InlineData("東京都新宿区西新宿2丁目8-1")]
    [InlineData("東京都渋谷区神南1-2-3パークビル101号室")]
    [InlineData("東京都渋谷区神南1-2-3 パークビル 101号室")]
    [InlineData("東京都渋谷区神南1-2-3　パークビル　101号室")]
    [InlineData("東京都 新宿区 西新宿2-8-1")]
    [InlineData("東京都　新宿区　西新宿2-8-1")]
    [InlineData("東京都 新宿区 西新宿2丁目8")]
    [InlineData("〒160-0023 東京都 新宿区 西新宿2-8-1")]
    [InlineData("東京都新宿区西新宿2-8-1 ABCタワー 3F")]
    [InlineData("東京都新宿区西新宿２－８－１")]
    public void B8_the_whole_address_is_covered_with_nothing_left_in_plain_text(string address)
    {
        string text = "送付先 " + address;
        var found = Assert.Single(Run(new JpAddressCandidateDetector(), text));
        Assert.Equal(address, Slice(text, found));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1に送ってください", "東京都新宿区西新宿2-8-1")]
    [InlineData("東京都新宿区西新宿2丁目8です", "東京都新宿区西新宿2丁目8")]
    [InlineData("東京都新宿区西新宿2-8-1 に送ってください", "東京都新宿区西新宿2-8-1")]
    public void B8_prose_after_the_address_is_not_swallowed(string text, string expected)
    {
        var found = Assert.Single(Run(new JpAddressCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
    }

    [Theory]
    [InlineData("西新宿2丁目8")]                      // no prefecture: not claimed, so never half-protected either
    [InlineData("新宿区西新宿2-8-1")]
    [InlineData("東京都 新宿区")]
    public void B8_an_address_that_cannot_be_delimited_is_not_claimed_at_all(string text) =>
        Assert.Empty(Run(new JpAddressCandidateDetector(), text));

    // ------------------------------------------------------------------------------------------------------------------ light fixes

    [Fact]
    public void L1_a_hit_never_prints_the_canonical_value()
    {
        var hit = new JpHit(3, 12, "SECRET-CANONICAL-123", RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        Assert.DoesNotContain("SECRET", hit.ToString());
        Assert.DoesNotContain("CANONICAL", hit.ToString());
        Assert.DoesNotContain("123", hit.ToString().Replace("12", string.Empty).Replace("3", string.Empty));
    }

    [Fact]
    public void L2_060_numbers_remain_a_future_compatible_format_and_the_docs_say_exactly_that()
    {
        // The detector keeps recognising the 060 format (the plan change exists) -- no policy expansion -- but the docs must not call it an in-service number.
        Assert.Single(Run(new JpPhoneCandidateDetector(), "060-1234-5678"));
        string docs = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "japan-pack.md"));
        Assert.Contains("2026-07-08", docs);
        Assert.Contains("postponed", docs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("060 added by the December 2024 plan change", docs);
    }

    [Fact]
    public void L3_the_docs_describe_the_japan_post_bank_symbol_number_format_and_keep_it_deferred()
    {
        string docs = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "japan-pack.md"));
        Assert.Contains("記号", docs);
        Assert.Contains("5", docs);
        Assert.Contains("8-digit", docs);
        Assert.Contains("DEFERRED", docs);
    }

    [Fact]
    public void L4_the_docs_no_longer_claim_that_only_03_and_06_are_two_digit_area_codes()
    {
        string docs = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "japan-pack.md"));
        Assert.DoesNotContain("`0A-BBBB-CCCC` for 03/06", docs);
        Assert.Contains("03/04/06", docs);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PRIVON.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    // ------------------------------------------------------------------------------------------------------------------ Japan ON / OFF equivalence

    private static readonly string[] KoreanAndGlobalCorpus =
    [
        "연락처 010-1234-5678 이메일 user@example.test",
        "주민번호 901231-1234567 카드 4111 1111 1111 1111",
        "계좌번호 110-123-456789 서버 192.168.10.20 MAC 00:1A:2B:3C:4D:5E",
        "전화 02-123-4567 / 031-123-4567 / 070-1234-5678 / 050-1234-5678",
        "위치 37.5665, 126.9780 비밀번호: Passw0rd!x token=abcDEF123456789xyz",
        "api_key=sk_test_1234567890abcdef1234567890 email a.b@c.example",
        "계좌 123456789012 은행 110-234-567890",
    ];

    [Fact]
    public void E1_turning_japan_on_never_removes_a_korean_or_global_protection()
    {
        // For every candidate the shipped pipeline produces, the Japan-ON pipeline must still cover the SAME span with the SAME kind of protection, except where a
        // Japan candidate (with an equal or higher claim) now owns that exact span. The corpus has no Japanese text, so no Japan candidate may appear at all
        // except the documented 070/050 overlap, which stays with the Korean detector.
        foreach (string text in KoreanAndGlobalCorpus)
        {
            var off = Pipeline(text, japanOn: false).Candidates.OrderBy(c => c.Span.Start).ToList();
            var on = Pipeline(text, japanOn: true).Candidates.OrderBy(c => c.Span.Start).ToList();
            Assert.Equal(off.Select(Key), on.Select(Key));
            Assert.DoesNotContain(on, c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void E2_mixed_korean_global_and_japanese_text_keeps_every_korean_and_global_candidate()
    {
        foreach (string korean in KoreanAndGlobalCorpus)
        {
            string text = korean + "\n氏名：山田 太郎\nマイナンバー：123456789018\n電話 090-1234-5678\n住所 東京都千代田区千代田1-1\n口座番号 1234567\n";
            var off = Pipeline(text, japanOn: false).Candidates.Where(c => c.Span.Start < korean.Length).OrderBy(c => c.Span.Start).Select(Key).ToList();
            var on = Pipeline(text, japanOn: true).Candidates.Where(c => c.Span.Start < korean.Length).OrderBy(c => c.Span.Start).Select(Key).ToList();
            Assert.Equal(off, on);
            Assert.True(Pipeline(text, japanOn: true).Candidates.Count(c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal)) >= 5);
        }
    }

    [Fact]
    public void E3_a_japanese_hostile_payload_among_korean_text_leaves_the_korean_candidates_identical()
    {
        string korean = KoreanAndGlobalCorpus[0];
        string hostile = "\n普通" + new string(' ', 30_000) + "x\n口座" + new string('\t', 30_000) + "y\n氏名" + new string('山', 5_000) + "\n";
        var off = Pipeline(korean + hostile, japanOn: false).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();
        var on = Pipeline(korean + hostile, japanOn: true).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();
        Assert.Equal(off, on);
    }

    private static string Key(DetectionCandidate c) => $"{c.DetectorId.Value}|{c.PiiType}|{c.Span.Start}+{c.Span.Length}|{c.RiskLevel}|{c.Canonical?.Value}";
}
