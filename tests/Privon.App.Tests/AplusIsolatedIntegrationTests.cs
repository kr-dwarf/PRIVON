#if DEBUG
using System.Reflection;
using System.Runtime.CompilerServices;
using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;
using Privon.Windows.IntegrationTests;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-32, A+ isolated integration tests). One chain, run for real, with ONLY the Windows native boundary replaced by the EXISTING fakes:
//
//   Japan detection pipeline -> ClipboardPrivacyProcessor -> ClipboardPrivacyCoordinator -> ClipboardReadTransport/ClipboardWriteTransport -> the REAL ClipboardChangeMonitor
//   (its real owner thread, guarded read, sequence CAS, rollback buffer, EmptyClipboard/SetClipboardData bracket, read-back verification, self-write marker)
//   -> FakeClipboardMonitorNative + FakeClipboardTextNative + FakeForegroundTargetSource (in-memory; no Win32 call of any kind)
//   -> ClipboardProtectionStatusTracker -> ProtectionStatusPresenter, and ClipboardDecisionActionResolver for a decision.
//
// Before this file the two halves were only tested apart: the App tests scripted the write RESULT (FakeClipboardWriteTransport), the Windows tests ran the monitor with no coordinator. Here a status of
// Verified can only appear after the monitor's own read-back matched. SYNTHETIC data only. No store, no registry, no DPAPI, no tray, no WPF, no composition root: see the isolation tests at the end,
// which fail if any of that is referenced. A PASS here is not Windows device QA, W1b or a §15 result: the real clipboard, history, cloud sync, foreground hooks and ChatGPT are not exercised.
public sealed class AplusIsolatedIntegrationTests
{
    private static readonly ForegroundTargetSnapshot Supported =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    // Synthetic corpus (the QA corpus of TRIGGER-29). The expected texts below are what the real Japan chain produced, checked by hand against the detector rules in docs/japan-pack.md.
    private const string S0 = "電話 03-1234-5678";
    private const string S0Expected = "電話 [전화번호1]";
    private const string O1 = "マイナンバー：123456789018";
    private const string O1Expected = "マイナンバー：[MY-NUMBER1]";
    private const string O2 = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 090-1234-5678\n住所 東京都千代田区千代田1-1";
    private const string O2Expected = "氏名：[이름1]\nマイナンバー：[MY-NUMBER1]\n電話 [전화번호1]\n住所 [주소1]";
    private const string O3 = "名前: 佐藤花子 マイナンバー: 123456789018";
    private const string O3Expected = "名前: [이름1] マイナンバー: [MY-NUMBER1]";
    private const string O4 = "名前: 佐藤花子";
    private const string O4Expected = "名前: [이름1]";
    private const string Original = "ORIGINAL-CLIPBOARD-TEXT";

    // ------------------------------------------------------------------------------------------------------------------ the rig

    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Read() => CountrySettingObservation.Missing;
    }

    private sealed class Activation(CountryChoiceState state) : IUsActivationSource, IJpActivationSource
    {
        public CountryChoiceState Read() => state;
    }

    private sealed class Rig : IDisposable
    {
        private uint _sequence = 10;

        public FakeClipboardMonitorNative Native { get; }
        public FakeClipboardTextNative Text { get; } = new();
        // "ChatGPT", pid 4242, the same package identity the supported target above carries -- what the monitor's own foreground guard compares against
        public FakeForegroundTargetSource Foreground { get; } = new()
        {
            PackageIdentityValue = PackageIdentityResolution.Resolved, PackageFamilyNameValue = "OpenAI.Codex_2p2nqsd0c76g0",
            PackageIdentityValueAfter = PackageIdentityResolution.Resolved, PackageFamilyNameValueAfter = "OpenAI.Codex_2p2nqsd0c76g0",
        };
        public ClipboardChangeMonitor Monitor { get; }
        public ClipboardReadTransport Read { get; }
        public ClipboardWriteTransport Write { get; }
        public FakeForegroundTargetCapture Target { get; } = new() { SnapshotToReturn = Supported };
        public ClipboardDecisionScopeLifecycle Lifecycle { get; } = new();
        public ClipboardProtectionStatusTracker Tracker { get; } = new(scanWatchdog: Timeout.InfiniteTimeSpan);
        public ClipboardOperationGate Gate { get; } = new();
        public FakeClipboardComposerVerificationHandoff Handoff { get; } = new();
        public ClipboardPrivacyProcessor Processor { get; }
        public ClipboardPrivacyCoordinator Coordinator { get; }
        public List<ClipboardWriteDiagnosticEvent> WriteEvents { get; } = [];

        /// <summary>Runs once, on the worker thread, at the START of the next processing attempt: after the guarded read, before any write. Cleared after it runs.</summary>
        public Action? BeforeNextPipeline { get; set; }

        public Rig(ProtectionCategorySettings? settings = null, string initialClipboard = Original)
        {
            Native = new FakeClipboardMonitorNative { UnicodeTextAvailable = true, SequenceNumber = _sequence };
            Text.SetUnicodeTextPayload(initialClipboard);
            Monitor = new ClipboardChangeMonitor(Native, textNative: Text, foregroundSource: Foreground);
            Monitor.WriteDiagnosticObserved += (_, e) => { lock (WriteEvents) WriteEvents.Add(e); };
            Read = new ClipboardReadTransport(Monitor);
            Write = new ClipboardWriteTransport(Monitor);

            var usChoice = new Choice();
            var us = UsGatedOptInOwner.Create(usChoice, new Activation(CountryChoiceState.Missing), UsAuthoritySet.Production);
            var jp = JpGatedOptInOwner.Create(us, usChoice, new Choice(), new Activation(CountryChoiceState.On));
            Processor = new ClipboardPrivacyProcessor(
                () =>
                {
                    var hook = BeforeNextPipeline;
                    BeforeNextPipeline = null;
                    hook?.Invoke();
                    return jp.CurrentPipeline();
                },
                new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(settings ?? ProtectionCategorySettings.AllOn));

            Coordinator = new ClipboardPrivacyCoordinator(
                Read, Target, Processor, Write, Lifecycle, new ClipboardDecisionSessionPublisher(Lifecycle), Gate, Handoff,
                new FakeClipboardComposerVerificationInvalidation(), stopTimeoutOverride: null, diagnostics: Tracker, retryDelay: new FakeClipboardRetryDelay());
            Coordinator.Start();
        }

        public ClipboardDecisionActionResolver NewResolver() => new(Gate, Lifecycle, Target, Read, Write, Processor, Handoff, diagnostics: Tracker);

        /// <summary>A copy by "another application": the new text, a new clipboard sequence number, the update notification the monitor's owner thread turns into Changed.</summary>
        public void Copy(string text)
        {
            Text.SetUnicodeTextPayload(text);
            NewCopyWithoutNotification();
            Native.RaiseClipboardUpdate();
        }

        public uint NewCopyWithoutNotification() => Native.SequenceNumber = ++_sequence;

        public async Task<string> ClipboardAsync()
        {
            var result = await Monitor.ReadTextSnapshotAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(ClipboardReadOutcome.Success, result.Outcome);
            return result.Snapshot!.Value.Text;
        }

        public async Task WaitForAttemptsAsync(long attempts)
        {
            for (int i = 0; i < 500 && Tracker.Current.CompletedAttempts < attempts; i++) await Task.Delay(10);
            Assert.True(Tracker.Current.CompletedAttempts >= attempts, $"expected {attempts} completed attempt(s), saw {Tracker.Current.CompletedAttempts}");
            await Task.Delay(50);   // let a trailing status transition settle
        }

        public async Task WaitForVerifiedAsync()
        {
            for (int i = 0; i < 500 && Tracker.Current.State != ProtectionState.Verified; i++) await Task.Delay(10);
            await Task.Delay(100);
        }

        public IReadOnlyList<ClipboardWriteDiagnosticEvent> Events() { lock (WriteEvents) return WriteEvents.ToArray(); }

        public int WriteCount() => Events().Count(e => e.Kind == ClipboardWriteDiagnosticKind.WriteStarted);

        public string[] TextCalls() => Text.CallLog.ToArray();

        public void Dispose()
        {
            try { Coordinator.Dispose(); } catch (Exception) { }
            try { Tracker.Dispose(); } catch (Exception) { }
            try { Read.Dispose(); } catch (Exception) { }
            Text.Dispose();
        }
    }

    // The proof that the REAL monitor code ran for a successful protection: the write bracket in order, the verification reopen, the read-back and the exact match -- from the monitor's own events and
    // from the native call order -- and the clipboard text is the expected one. A status set by a double could produce none of this.
    private static void AssertRealGuardedWriteAndReadBack(Rig rig)
    {
        var kinds = rig.Events().Select(e => e.Kind).ToList();
        AssertSubsequence(kinds, ClipboardWriteDiagnosticKind.WriteStarted, ClipboardWriteDiagnosticKind.CasSequenceObserved, ClipboardWriteDiagnosticKind.PostSetSequenceCaptured,
            ClipboardWriteDiagnosticKind.VerificationSequenceObserved, ClipboardWriteDiagnosticKind.ReadBackAttempted, ClipboardWriteDiagnosticKind.ReadBackExactMatch, ClipboardWriteDiagnosticKind.WriteCompleted);
        Assert.Contains(rig.Events(), e => e.Kind == ClipboardWriteDiagnosticKind.ReadBackExactMatch && e.ReadBackExactMatch == true);
        var completed = rig.Events().Last(e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted);
        Assert.Equal(ClipboardWriteOutcome.Success, completed.Outcome);
        Assert.True(completed.ClipboardMutated);

        var calls = rig.TextCalls().ToList();
        AssertSubsequence(calls, nameof(FakeClipboardTextNative.TryGlobalAlloc), nameof(FakeClipboardTextNative.OpenClipboard), nameof(FakeClipboardTextNative.EmptyClipboard),
            nameof(FakeClipboardTextNative.TrySetClipboardData), nameof(FakeClipboardTextNative.CloseClipboard),
            nameof(FakeClipboardTextNative.OpenClipboard), nameof(FakeClipboardTextNative.TryGetUnicodeTextHandle), nameof(FakeClipboardTextNative.CloseClipboard));
    }

    private static void AssertSubsequence<T>(IReadOnlyList<T> actual, params T[] expected)
    {
        int at = 0;
        foreach (var item in actual)
        {
            if (at < expected.Length && EqualityComparer<T>.Default.Equals(item, expected[at])) at++;
        }

        Assert.True(at == expected.Length, $"the real call order was not observed; matched {at} of {expected.Length}: [{string.Join(", ", actual)}]");
    }

    private static void AssertVerified(Rig rig)
    {
        var status = rig.Tracker.Current;
        Assert.Equal(ProtectionState.Verified, status.State);
        Assert.True(status.ClaimsProtected);
        Assert.False(status.UnresolvedFailure);
        var shown = ProtectionStatusPresenter.Present(status);
        Assert.Equal(ProtectionState.Verified, shown.State);
        Assert.False(shown.IsWarning);
        Assert.Equal("PRIVON — Last rewrite to protected form verified", shown.Tooltip);
    }

    private static void AssertNeverVerified(Rig rig)
    {
        var status = rig.Tracker.Current;
        Assert.NotEqual(ProtectionState.Verified, status.State);
        Assert.False(status.ClaimsProtected);
        Assert.NotEqual(ProtectionState.Verified, ProtectionStatusPresenter.Present(status).State);
    }

    // ------------------------------------------------------------------------------------------------------------------ A1 .. A4, A6: protection through the real monitor

    [Theory]
    [InlineData(S0, S0Expected)]                                  // A1  a Japan Level 2 value alone
    [InlineData("氏名: 山田太郎", "氏名: [이름1]")]                 // A1  a Japan Level 2 name (explicit boundary)
    [InlineData(O1, O1Expected)]                                  // A2  a Level 3 value alone: protected at once, no decision
    [InlineData(O2, O2Expected)]                                  // A3  Level 2 + Level 3: one write
    [InlineData(O3, O3Expected)]                                  // A4  Level 1 + Level 3: the Level 1 value is protected together with the Level 3 one
    public async Task Protection_is_written_by_the_real_monitor_read_back_and_only_then_Verified(string copied, string expected)
    {
        using var rig = new Rig();

        rig.Copy(copied);
        await rig.WaitForAttemptsAsync(1);

        string onClipboard = await rig.ClipboardAsync();
        Assert.Equal(expected, onClipboard);                      // the text the monitor wrote AND read back is the protected one
        foreach (var raw in new[] { "123456789018", "山田", "佐藤", "03-1234-5678", "090-1234-5678", "千代田1-1" })
            Assert.DoesNotContain(raw, onClipboard, StringComparison.Ordinal);   // no raw value is left on the clipboard
        Assert.Equal(1, rig.WriteCount());
        Assert.False(rig.Lifecycle.HasActiveScope);               // no decision was needed
        AssertRealGuardedWriteAndReadBack(rig);
        AssertVerified(rig);
    }

    [Fact]
    public async Task The_write_is_a_sequence_compare_and_swap_against_the_sequence_the_guarded_read_saw()
    {
        using var rig = new Rig();

        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);

        var cas = rig.Events().First(e => e.Kind == ClipboardWriteDiagnosticKind.CasSequenceObserved);
        Assert.Equal(rig.Native.SequenceNumber, cas.ObservedSequence);                  // the sequence the write saw is the one of the copy that was read
        Assert.True(cas.SequenceMatched);                                               // ... and it matched the sequence the coordinator asked for
    }

    [Fact]
    public async Task The_monitors_own_write_is_not_processed_again_but_the_next_copy_is()
    {
        using var rig = new Rig();
        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);
        Assert.Equal(1, rig.WriteCount());

        rig.Native.RaiseClipboardUpdate();                         // the update Windows raises for PRIVON's OWN write: the self-write marker swallows it
        await Task.Delay(300);
        Assert.Equal(1, rig.Tracker.Current.CompletedAttempts);
        Assert.Equal(1, rig.WriteCount());

        rig.Copy(S0);                                              // a genuinely new copy retires the marker and is processed
        await rig.WaitForAttemptsAsync(2);
        Assert.Equal(S0Expected, await rig.ClipboardAsync());
        Assert.Equal(2, rig.WriteCount());
        AssertVerified(rig);
    }

    // ------------------------------------------------------------------------------------------------------------------ A5: Level 1 alone keeps the decision path

    [Fact]
    public async Task A_Level1_value_alone_is_not_written_and_waits_for_the_decision_then_Protect_All_goes_through_the_real_monitor()
    {
        using var rig = new Rig();

        rig.Copy(O4);
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal(O4, await rig.ClipboardAsync());              // untouched: nothing was written
        Assert.Equal(0, rig.WriteCount());
        Assert.DoesNotContain(nameof(FakeClipboardTextNative.EmptyClipboard), rig.TextCalls());
        Assert.True(rig.Lifecycle.HasActiveScope);
        Assert.Equal(ProtectionState.NeedsDecision, rig.Tracker.Current.State);
        AssertNeverVerified(rig);
        var waiting = ProtectionStatusPresenter.Present(rig.Tracker.Current);
        Assert.Equal("PRIVON — Awaiting your decision, not yet protected", waiting.Tooltip);

        var resolver = rig.NewResolver();
        var scope = rig.Lifecycle.GetActiveScope()!;
        ClipboardDecisionActionOutcome? outcome = null;
        foreach (var item in scope.Items) outcome = (await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect)).Outcome;

        Assert.NotNull(outcome);
        Assert.Equal(O4Expected, await rig.ClipboardAsync());
        Assert.Equal(1, rig.WriteCount());
        AssertRealGuardedWriteAndReadBack(rig);
        AssertVerified(rig);
    }

    // ------------------------------------------------------------------------------------------------------------------ A7: failures and partial failures

    [Fact]
    public async Task A_SetClipboardData_that_keeps_failing_is_rolled_back_every_time_by_the_monitor_and_is_never_Verified()
    {
        using var rig = new Rig();
        // every attempt: the protected text cannot be set (false), then the rollback of the original can (true). Seven attempts (docs/restoration.md §10).
        const int attempts = ClipboardPrivacyCoordinator.MaxAttemptsContractDefault;
        rig.Text.QueueSetClipboardDataResults([.. Enumerable.Range(0, attempts).SelectMany(_ => new[] { (false, 1418), (true, 0) })]);

        rig.Copy(S0);
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal(S0, await rig.ClipboardAsync());                       // the original is back, byte for byte: nothing was lost and nothing protected claims to be there
        var completions = rig.Events().Where(e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted).ToList();
        Assert.Equal(attempts, completions.Count);                          // the coordinator's bounded autonomous retry
        Assert.All(completions, c =>
        {
            Assert.Equal(ClipboardWriteOutcome.NativeFailure, c.Outcome);
            Assert.True(c.ClipboardMutated);                                // a recovered failure still reports that the clipboard was touched
        });
        Assert.Equal(attempts * 2, rig.TextCalls().Count(c => c == nameof(FakeClipboardTextNative.TrySetClipboardData)));   // the replacement, then the rollback, once per attempt
        AssertNeverVerified(rig);
        Assert.True(rig.Tracker.Current.UnprotectedTextMayRemain);
    }

    [Fact]
    public async Task A_transient_SetClipboardData_failure_is_rolled_back_and_the_retry_then_protects_and_verifies()
    {
        using var rig = new Rig();
        rig.Text.QueueSetClipboardDataResults((false, 1418), (true, 0));   // the first attempt cannot set the protected text (the rollback restores the original); the next attempt can

        rig.Copy(S0);
        await rig.WaitForAttemptsAsync(1);

        var completions = rig.Events().Where(e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted).ToList();
        Assert.Equal(2, completions.Count);
        Assert.Equal(ClipboardWriteOutcome.NativeFailure, completions[0].Outcome);
        Assert.True(completions[0].ClipboardMutated);
        Assert.Equal(ClipboardWriteOutcome.Success, completions[1].Outcome);
        Assert.Equal(3, rig.TextCalls().Count(c => c == nameof(FakeClipboardTextNative.TrySetClipboardData)));   // replacement (failed), rollback, replacement (ok)
        Assert.Equal(S0Expected, await rig.ClipboardAsync());
        AssertVerified(rig);
    }

    [Fact]
    public async Task A_read_back_that_does_not_match_is_never_Verified()
    {
        using var rig = new Rig();
        rig.Text.OverridePayloadOnSet = "SOMEONE-ELSE-WROTE-THIS";            // what a reopen reports after PRIVON's Set: different, well-formed text

        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);

        var completed = rig.Events().Last(e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted);
        Assert.Equal(ClipboardWriteOutcome.ReadBackMismatch, completed.Outcome);
        Assert.Contains(rig.Events(), e => e.Kind == ClipboardWriteDiagnosticKind.ReadBackExactMatch && e.ReadBackExactMatch == false);
        AssertNeverVerified(rig);
        Assert.True(rig.Tracker.Current.UnprotectedTextMayRemain);
    }

    [Fact]
    public async Task A_malformed_read_back_is_never_Verified()
    {
        using var rig = new Rig();
        rig.Text.CorruptPayloadOnSet = true;

        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal(ClipboardWriteOutcome.NativeFailure, rig.Events().Last(e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted).Outcome);
        AssertNeverVerified(rig);
    }

    [Fact]
    public async Task A_clipboard_that_stays_busy_for_every_write_attempt_offers_the_decision_for_a_Level3_copy_and_the_decision_then_writes_and_verifies()
    {
        using var rig = new Rig();
        // per attempt: the guarded read opens the clipboard (succeeds), the write's mutation bracket cannot (busy). Seven attempts (docs/restoration.md §10),
        // then the fallback's own guarded re-read, then everything succeeds.
        const int attempts = ClipboardPrivacyCoordinator.MaxAttemptsContractDefault;
        rig.Text.QueueOpenClipboardResults([.. Enumerable.Range(0, attempts).SelectMany(_ => new[] { (true, 0), (false, 1418) }), (true, 0)]);

        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal(O1, await rig.ClipboardAsync());                      // the original stays, and the status says so
        Assert.Equal(0, rig.TextCalls().Count(c => c == nameof(FakeClipboardTextNative.EmptyClipboard)));
        Assert.True(rig.Lifecycle.HasActiveScope);                         // the fallback: the same copy is proven unchanged, so the existing decision is offered
        Assert.Equal(ProtectionState.NeedsDecision, rig.Tracker.Current.State);
        AssertNeverVerified(rig);
        Assert.True(rig.Tracker.Current.UnprotectedTextMayRemain);

        var resolver = rig.NewResolver();
        var scope = rig.Lifecycle.GetActiveScope()!;
        foreach (var item in scope.Items) await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(O1Expected, await rig.ClipboardAsync());
        AssertRealGuardedWriteAndReadBack(rig);
        AssertVerified(rig);
    }

    // ------------------------------------------------------------------------------------------------------------------ A8: a stale attempt never overwrites a newer clipboard

    [Fact]
    public async Task A_new_copy_that_arrives_before_the_write_is_never_overwritten_by_the_stale_protected_text_and_is_then_processed_itself()
    {
        using var rig = new Rig();
        const string Newer = "電話 090-1111-2222";
        rig.BeforeNextPipeline = () =>
        {
            rig.Text.SetUnicodeTextPayload(Newer);                         // another application copies between PRIVON's read and its write
            rig.NewCopyWithoutNotification();
        };

        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);

        Assert.DoesNotContain(nameof(FakeClipboardTextNative.EmptyClipboard), rig.TextCalls());   // the CAS refused: the clipboard was never touched
        Assert.Equal(Newer, await rig.ClipboardAsync());                   // the user's newer copy is exactly as they left it
        var cas = rig.Events().First(e => e.Kind == ClipboardWriteDiagnosticKind.CasSequenceObserved);
        Assert.False(cas.SequenceMatched);
        Assert.Equal(ClipboardWriteOutcome.SequenceChanged, rig.Events().Last(e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted).Outcome);
        AssertNeverVerified(rig);

        rig.Native.RaiseClipboardUpdate();                                 // the notification of the newer copy: it is processed as its own attempt
        await rig.WaitForAttemptsAsync(2);
        Assert.Equal("電話 [전화번호1]", await rig.ClipboardAsync());
        AssertVerified(rig);
    }

    [Fact]
    public async Task A_new_copy_notification_during_processing_leaves_only_the_newer_copys_protected_text_written()
    {
        using var rig = new Rig();
        const string Newer = "電話 090-1111-2222";
        rig.BeforeNextPipeline = () =>
        {
            rig.Text.SetUnicodeTextPayload(Newer);                         // the next copy lands while the first is being processed ...
            rig.NewCopyWithoutNotification();
            rig.Native.RaiseClipboardUpdate();                             // ... and its notification reaches the coordinator through the monitor's own owner thread (a new generation)
        };

        rig.Copy(O1);
        await rig.WaitForVerifiedAsync();                                  // the superseded first attempt reports nothing; the status follows the newest attempt

        Assert.Equal("電話 [전화번호1]", await rig.ClipboardAsync());       // only the newer copy was ever written; the stale Level 3 text of the first copy never was
        Assert.Equal(1, rig.TextCalls().Count(c => c == nameof(FakeClipboardTextNative.EmptyClipboard)));
        Assert.DoesNotContain(rig.Events(), e => e.Kind == ClipboardWriteDiagnosticKind.WriteCompleted && e.Outcome != ClipboardWriteOutcome.Success && e.ClipboardMutated == true);
        AssertVerified(rig);
    }

    [Fact]
    public async Task Stop_while_an_attempt_is_processing_never_lets_it_write()
    {
        using var rig = new Rig();
        using var reached = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        rig.BeforeNextPipeline = () => { reached.Set(); release.Wait(TimeSpan.FromSeconds(10)); };

        rig.Copy(O1);
        Assert.True(reached.Wait(TimeSpan.FromSeconds(5)));
        var stop = Task.Run(rig.Coordinator.Stop);                          // the worker is inside the attempt, past the read; Stop takes the monitor down first
        for (int i = 0; i < 500 && !MonitorStopped(rig); i++) await Task.Delay(10);
        Assert.True(MonitorStopped(rig), "Stop never reached the monitor");
        release.Set();
        await stop.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.DoesNotContain(nameof(FakeClipboardTextNative.EmptyClipboard), rig.TextCalls());
        Assert.Equal(0, rig.WriteCount());
        AssertNeverVerified(rig);
    }

    private static bool MonitorStopped(Rig rig)
    {
        try { return rig.Native.CallLog.ToArray().Contains(nameof(FakeClipboardMonitorNative.RemoveClipboardFormatListener)); }
        catch (Exception) { return false; }
    }

    // ------------------------------------------------------------------------------------------------------------------ A9: what the policy leaves alone stays alone

    [Fact]
    public async Task A_category_switched_off_is_not_forced_into_protection_beside_a_Level3_value()
    {
        using var rig = new Rig(ProtectionCategorySettings.AllOn with { PhoneEnabled = false });

        rig.Copy("電話 03-1234-5678 マイナンバー：123456789018");
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal("電話 03-1234-5678 マイナンバー：[MY-NUMBER1]", await rig.ClipboardAsync());   // the Level 3 value is protected; the phone the user switched off is as it was
        AssertRealGuardedWriteAndReadBack(rig);
        AssertVerified(rig);
    }

    [Fact]
    public async Task A_category_switched_off_alone_writes_nothing()
    {
        using var rig = new Rig(ProtectionCategorySettings.AllOn with { PhoneEnabled = false });

        rig.Copy(S0);
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal(S0, await rig.ClipboardAsync());
        Assert.Equal(0, rig.WriteCount());
        Assert.DoesNotContain(nameof(FakeClipboardTextNative.EmptyClipboard), rig.TextCalls());
        Assert.False(rig.Lifecycle.HasActiveScope);
    }

    [Fact]
    public async Task Text_with_nothing_to_protect_writes_nothing()
    {
        using var rig = new Rig();

        rig.Copy("これは普通の文章です。");
        await rig.WaitForAttemptsAsync(1);

        Assert.Equal("これは普通の文章です。", await rig.ClipboardAsync());
        Assert.Equal(0, rig.WriteCount());
    }

    // ------------------------------------------------------------------------------------------------------------------ A10: isolation, checked structurally

    [Fact]
    public async Task The_monitor_runs_over_the_fakes_only_and_no_Win32_native_type_is_reachable_from_it()
    {
        using var rig = new Rig();
        rig.Copy(O1);
        await rig.WaitForAttemptsAsync(1);

        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var monitorType = typeof(ClipboardChangeMonitor);
        Assert.Same(rig.Native, monitorType.GetField("_native", Instance)!.GetValue(rig.Monitor));
        Assert.Same(rig.Text, monitorType.GetField("_textNative", Instance)!.GetValue(rig.Monitor));
        Assert.Same(rig.Foreground, monitorType.GetField("_foregroundSource", Instance)!.GetValue(rig.Monitor));
        foreach (var name in new[] { "_native", "_textNative", "_foregroundSource" })
            Assert.DoesNotContain("Win32", monitorType.GetField(name, Instance)!.GetValue(rig.Monitor)!.GetType().Name, StringComparison.Ordinal);

        // the listener the monitor registered, and every foreground lookup it made, went to the in-memory doubles
        Assert.Contains(nameof(FakeClipboardMonitorNative.AddClipboardFormatListener), rig.Native.CallLog.ToArray());
        Assert.Contains(nameof(FakeForegroundTargetSource.GetForegroundWindow), rig.Foreground.CallLog.ToArray());
        Assert.NotEmpty(rig.Text.CallLog);
    }

    [Fact]
    public void The_test_assembly_grant_on_Privon_Windows_is_exactly_the_two_test_assemblies_in_Debug()
    {
        var granted = typeof(ClipboardChangeMonitor).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => a.AssemblyName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(["Privon.App.Tests", "Privon.Windows.IntegrationTests"], granted);
    }

    // Tokens are joined here so that this file does not contain them itself.
    private static string J(params string[] parts) => string.Concat(parts);

    private static string[] ForbiddenTokens() =>
    [
        J("PrivonApp", "Composition"), J("PrivonOptIn", "Session"), J("PrivonLocal", "Store"), J("Open", "OrCreate"), J("Create", "Production"), J("ProductionStorage", "RootPath"),
        J("Win32", "Clipboard"), J("Win32", "Foreground"), J("Win32", "Composer"), J("Win32", "SessionLock"), J("Win32", "Process"), J("new ClipboardChange", "Monitor()"),
        J("WindowsAuto", "Start"), J("NativeMessaging", "Host"), J("Hkcu", "Registry"), J("Microsoft.Win32.", "Registry"), J("FileClipboard", "DiagnosticRecorder"),
        J("Dll", "Import"), J("Library", "Import"), J("Local", "ApplicationData"), J("Get", "FolderPath"), J("Protected", "Data"), J("System.Windows.", "Clipboard"),
        J("Notify", "Icon"), J("Process", ".Start"), J("Environment.GetEnvironment", "Variable"), J("PRIVON_ENABLE_", "DIAGNOSTICS"), J("File", ".Write"), J("File", ".Create"),
        J("Directory.Create", "Directory"), J("Path.GetTemp", "Path"),
        J("ForegroundChange", "Monitor"), J("ClipboardForeground", "Trigger"), J("Composer", "TextReader"), J("SessionLock", "Monitor"), J("SingleInstance", "Guard"),
        J("WebServer", "Runtime"), J("NamedPipe", "Server"), J("Win32", "Native"),
    ];

    private static List<string> FindOffenders(string text) => ForbiddenTokens().Where(token => text.Contains(token, StringComparison.Ordinal)).ToList();

    [Fact]
    public void This_integration_test_source_references_no_production_storage_registry_dpapi_native_message_tray_or_diagnostic_file_symbol()
    {
        string file = SourcePath();
        Assert.True(File.Exists(file), $"the test source must be readable to be checked: {file}");

        var offenders = FindOffenders(File.ReadAllText(file));

        Assert.True(offenders.Count == 0, "forbidden production/Windows symbol referenced: " + string.Join("; ", offenders));
    }

    [Fact]
    public void The_forbidden_symbol_guard_flags_every_token_it_lists()
    {
        // a canary: the same scan, run over a snippet that carries one token, flags exactly that token -- an emptied list or a broken match cannot pass silently
        Assert.True(ForbiddenTokens().Length >= 35);
        foreach (var token in ForbiddenTokens())
            Assert.Equal([token], FindOffenders($"var x = 1; {token}; var y = 2;"));
        Assert.Empty(FindOffenders("var rig = new Rig(); rig.Copy(text);"));
    }

    private static string SourcePath([CallerFilePath] string path = "") => path;
}
#endif
