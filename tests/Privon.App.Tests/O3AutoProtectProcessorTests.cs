using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-23, O-3). Controller-approved revision, for the clipboard coordinator's own path only: when at least one Level 3 candidate needs a decision, every detected
// Level 1/2/3 candidate of the same authorized snapshot is protected in ONE write plan (the decision plan stays alongside it as the coordinator's fallback). Level 1 alone keeps the decision
// prompt. IClipboardPrivacyProcessor.Process, the resolver, the prompt and the session model are unchanged. R1-R4, R14 (processor side). SYNTHETIC data only.
public sealed class O3AutoProtectProcessorTests
{
    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private const string Rrn = "901231-1234567";            // Level 3, Korean
    private const string Phone = "010-1234-5678";           // Level 2, Korean
    private const string Gps = "37.5665,126.9780";          // Level 1 (Medium) -> NeedsDecision
    private const string Card = "4111-1111-1111-1111";      // Level 3, Global

    private static ClipboardTextSnapshot Snapshot(string text, uint sequence = 7) => new(sequence, HasReliableSequence: true, text);

    private static IClipboardPrivacyProcessor Processor() => new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider());

    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Read() => CountrySettingObservation.Missing;
    }

    private sealed class Activation(CountryChoiceState state) : IUsActivationSource, IJpActivationSource
    {
        public CountryChoiceState Read() => state;
    }

    private static IClipboardPrivacyProcessor JapanAndUsProcessor()
    {
        var usChoice = new Choice();
        var us = UsGatedOptInOwner.Create(usChoice, new Activation(CountryChoiceState.On), UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, new Choice(), new Activation(CountryChoiceState.On));
        return new ClipboardPrivacyProcessor(jp.CurrentPipeline(), new FakeTrustExceptionProvider());
    }

    // ------------------------------------------------------------------------------------------------------------------ R1-R3: a Level 3 candidate -> everything detected is protected at once

    [Fact]
    public void R1_a_Level3_candidate_alone_gets_a_write_plan_that_protects_it()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot(Rrn));

        Assert.Equal(1, outcome.Result.NeedsDecisionCount);                       // the detection facts are unchanged
        Assert.NotNull(outcome.WritePlan);
        Assert.Equal("[주민등록번호1]", outcome.WritePlan!.ReplacementText);
        Assert.NotNull(outcome.DecisionPlan);                                     // the coordinator's fallback, never published unless the write fails
        Assert.Equal(RiskLevel.Level3, Assert.Single(outcome.DecisionPlan!.Items).RiskLevel);
    }

    [Fact]
    public void R1_a_global_Level3_card_is_protected_the_same_way()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot(Card));

        Assert.NotNull(outcome.WritePlan);
        Assert.Equal("[카드번호1]", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void R2_Level3_plus_Level2_are_protected_together_in_one_plan()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot($"{Phone} {Rrn}"));

        Assert.NotNull(outcome.WritePlan);
        Assert.Equal("[전화번호1] [주민등록번호1]", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void R3_Level3_plus_Level1_protects_every_detected_item()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot($"{Gps} {Rrn}"));

        Assert.Equal(2, outcome.Result.NeedsDecisionCount);
        Assert.NotNull(outcome.WritePlan);
        Assert.Equal("[GPS좌표1] [주민등록번호1]", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void R3_all_three_levels_in_one_text_are_protected_and_the_other_text_is_untouched()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot($"연락처 {Phone}, 위치 {Gps}, 번호 {Rrn} 입니다."));

        Assert.NotNull(outcome.WritePlan);
        Assert.Equal("연락처 [전화번호1], 위치 [GPS좌표1], 번호 [주민등록번호1] 입니다.", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void R2_the_same_value_gets_the_same_alias_and_a_second_call_starts_a_fresh_map()
    {
        var processor = Processor();
        var first = processor.ProcessWithAutoProtect(ChatGpt, Snapshot($"{Rrn} 그리고 다시 {Rrn}"));
        var second = processor.ProcessWithAutoProtect(ChatGpt, Snapshot(Rrn));

        Assert.Equal("[주민등록번호1] 그리고 다시 [주민등록번호1]", first.WritePlan!.ReplacementText);
        Assert.Equal("[주민등록번호1]", second.WritePlan!.ReplacementText);     // FRESH_ALIASMAP: numbering never carries over from an earlier attempt
    }

    [Fact]
    public void R2_two_different_Level3_values_get_two_aliases()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot($"{Rrn} / 900101-1234567"));

        Assert.Equal("[주민등록번호1] / [주민등록번호2]", outcome.WritePlan!.ReplacementText);
    }

    // ------------------------------------------------------------------------------------------------------------------ R4: Level 1 without Level 3 keeps the decision prompt

    [Fact]
    public void R4_Level1_alone_keeps_the_decision_plan_and_gets_no_write_plan()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot(Gps));

        Assert.Equal(1, outcome.Result.NeedsDecisionCount);
        Assert.Null(outcome.WritePlan);
        Assert.Equal(RiskLevel.Level1, Assert.Single(outcome.DecisionPlan!.Items).RiskLevel);
    }

    [Fact]
    public void R4_Level1_plus_Level2_without_Level3_still_waits_for_the_decision()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot($"{Gps} {Phone}"));

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
    }

    [Fact]
    public void R4_Level2_only_and_no_PII_are_unchanged()
    {
        var protectOnly = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot(Phone));
        Assert.Equal("[전화번호1]", protectOnly.WritePlan!.ReplacementText);
        Assert.Null(protectOnly.DecisionPlan);

        var none = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot("오늘 날씨가 좋네요"));
        Assert.Null(none.WritePlan);
        Assert.Null(none.DecisionPlan);
    }

    // ------------------------------------------------------------------------------------------------------------------ Korean / Global / U.S. / Japan mixed input

    [Fact]
    public void Mixed_Korean_Global_US_and_Japanese_values_are_all_protected_in_one_plan()
    {
        const string text = "마이넘버 マイナンバー：123456789018 / SSN: 321-54-9876 / 카드 4111-1111-1111-1111 / 주민 901231-1234567 / 電話 03-1234-5678";

        var outcome = JapanAndUsProcessor().ProcessWithAutoProtect(ChatGpt, Snapshot(text));

        Assert.NotNull(outcome.WritePlan);
        string replaced = outcome.WritePlan!.ReplacementText;
        foreach (var raw in new[] { "123456789018", "321-54-9876", "4111-1111-1111-1111", "901231-1234567", "03-1234-5678" })
            Assert.DoesNotContain(raw, replaced);
        Assert.Contains("[카드번호1]", replaced);
        Assert.Contains("[주민등록번호1]", replaced);
        Assert.Contains("마이넘버", replaced);          // the surrounding words are not replaced
    }

    // ------------------------------------------------------------------------------------------------------------------ R14: what must not change

    [Fact]
    public void R14_Process_itself_still_blocks_replacement_for_a_NeedsDecision_candidate()
    {
        var outcome = Processor().Process(ChatGpt, Snapshot($"{Phone} {Rrn}"));

        Assert.Null(outcome.WritePlan);                    // NEEDSDECISION_BLOCKS_REPLACEMENT keeps holding for Process; the revision is the new entry point only
        Assert.NotNull(outcome.DecisionPlan);
    }

    [Fact]
    public void R14_the_only_production_implementation_overrides_ProcessWithAutoProtect_so_nothing_silently_falls_back_to_Process()
    {
        // The interface default of ProcessWithAutoProtect delegates to Process: an implementation that forgot to override it (or a decorator added later) would silently bring back the
        // pre-revision behavior. The production composition builds exactly ClipboardPrivacyProcessor and hands it to the coordinator.
        var implementers = typeof(IClipboardPrivacyProcessor).Assembly.GetTypes()
            .Where(t => !t.IsInterface && typeof(IClipboardPrivacyProcessor).IsAssignableFrom(t)).ToArray();
        Assert.Equal([typeof(ClipboardPrivacyProcessor)], implementers);

        var map = typeof(ClipboardPrivacyProcessor).GetInterfaceMap(typeof(IClipboardPrivacyProcessor));
        int index = Array.FindIndex(map.InterfaceMethods, m => m.Name == nameof(IClipboardPrivacyProcessor.ProcessWithAutoProtect));
        Assert.True(index >= 0);
        Assert.NotNull(map.TargetMethods[index]);
        Assert.Equal(typeof(ClipboardPrivacyProcessor), map.TargetMethods[index].DeclaringType);     // overridden by the class, not the interface's default body
    }

    [Fact]
    public void R14_the_outcome_still_carries_no_raw_text()
    {
        var outcome = Processor().ProcessWithAutoProtect(ChatGpt, Snapshot($"{Phone} {Rrn}"));

        string shown = outcome.ToString() + outcome.Result + outcome.WritePlan + outcome.DecisionPlan;
        Assert.DoesNotContain("901231", shown);
        Assert.DoesNotContain("1234-5678", shown);
        Assert.DoesNotContain("01012345678", shown);
    }
}
