using Privon.Connect;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Restoration;
using Privon.Storage;
using Privon.Windows;

namespace Privon.App;

/// <summary>
/// Phase 3B STEP4 -- the only production implementation of <see cref="IClipboardPrivacyProcessor"/>,
/// extended in Phase 3B STEP8 with real trust/exception evaluation. Owns one reused
/// <see cref="DetectionPipeline.CreateDefault"/> instance -- <c>DetectionPipeline</c> builds its
/// <c>NormalizedView</c>/<c>DetectionContext</c>/candidate list entirely as locals per
/// <c>Detect()</c> call (confirmed by the Phase 3B STEP3 audit), so it is safe and correct to
/// construct exactly once and reuse across every notification rather than rebuilding it per call.
///
/// STEP12 scope boundary (APP_ALIAS_ASSIGNMENT_BOUNDARY): this type runs
/// <c>DetectionPipeline.Detect(snapshot.Text)</c>, and -- only when candidates were actually
/// detected -- <see cref="ITrustExceptionProvider.Load"/>, the real
/// <see cref="Privon.Detection.ExceptionTrustedEvaluator.Evaluate"/>, the real
/// <see cref="Privon.Detection.CandidatePolicyEvaluator.Evaluate"/> (BASE policy only -- it
/// consumes nothing but each candidate's own (RiskLevel, Confidence, TrustState); no
/// RevisionStamp, no runtime bypass grant, no user decision, no Send intent is read or produced
/// here), and now the real <see cref="Privon.Detection.AliasAssigner.Assign"/> against a
/// <see cref="Privon.Detection.AliasMap"/> constructed FRESH, as a local variable, for this one
/// call only (ALIAS_MAP_LIFETIME_FOR_CLIPBOARD, Phase 3B STEP11 audit, frozen:
/// <c>PER_PROCESS_ATTEMPT</c> -- never a field on this or any other type; see
/// <see cref="ProcessWithAssignments"/>). <see cref="Privon.Detection.AliasReplacer"/>/
/// RevisionTracker/grants/protected write are NOT invoked here -- the real
/// <c>DetectionResult</c>/<c>TrustExceptionSnapshot</c>/
/// <c>IReadOnlyList&lt;EvaluatedCandidate&gt;</c>/<c>IReadOnlyList&lt;CandidatePolicyDecision&gt;</c>/
/// <c>AliasMap</c>/<c>IReadOnlyList&lt;AliasAssignment&gt;</c> (and every
/// <c>DetectionCandidate</c>/<c>CanonicalValue</c>/<c>TrustedPublicValue</c>/
/// <c>AmbiguousExceptionValue</c>/<c>AliasToken</c> any of them carry) stay entirely local to
/// <see cref="ProcessWithAssignments"/> and become unreachable the instant it returns; nothing on
/// this type retains a reference to any of them, to <paramref name="snapshot"/>'s <c>Text</c>, or
/// to any other raw/canonical value across calls -- only reference discard/GC-eligibility is
/// claimed here, never deterministic memory zeroization. The alias assignment list itself is
/// deliberately never returned from the PUBLIC <see cref="Process"/> method or carried forward in
/// a stage object (Phase 3B STEP7 audit's FUTURE_POLICY_HANDOFF finding, Option C) -- Phase 3B
/// STEP14's <c>AliasReplacer</c> call lives in <see cref="Process"/> itself, immediately after
/// calling this method, and only the resulting rewritten string (wrapped in
/// <see cref="ClipboardWritePlan"/>) ever leaves this type.
///
/// BASE_BYPASS_NOT_SEND_AUTHORIZATION / BASE_NEEDSDECISION_UNRESOLVED / BASE_PROTECT_NOT_YET_PROTECTED
/// (Phase 3B STEP9 audit, frozen): the resulting counts describe base policy only.
/// <c>BypassCount</c> never means Send-authorized/Verified/a runtime grant -- only "this
/// candidate needs no masking under base policy" (and has two distinct causes: Trusted, or
/// Level1/Low-confidence non-Trusted -- see <see cref="ClipboardPrivacyProcessingResult"/>'s own
/// doc). <c>NeedsDecisionCount</c> is never silently resolved to Protect or Bypass here.
/// <c>ProtectCount</c> never means an alias was already assigned or the clipboard was already
/// rewritten. No <c>Privon.Core.ProtectionState</c> transition happens in this type.
///
/// ALIAS_ASSIGNMENT_NOT_PROTECTED_TEXT (Phase 3B STEP12, frozen): assigning a
/// <c>Privon.Detection.AliasToken</c> to a <c>Protect</c> candidate does NOT by itself mean the
/// clipboard has been rewritten, the text is safe to paste, or
/// <c>Privon.Core.ProtectionState.Verified</c> has been reached -- see NEEDSDECISION_BLOCKS_REPLACEMENT
/// below for what changed in STEP14. A <c>NeedsDecision</c> candidate's <c>Alias == null</c> means
/// only that runtime decision resolution has not happened yet -- never that raw use was approved,
/// Send was authorized, or the state is Verified.
///
/// NEEDSDECISION_BLOCKS_REPLACEMENT / ALL_BYPASS (Phase 3B STEP13 audit, frozen, implemented in
/// <see cref="Process"/>): the real <c>Privon.Detection.AliasReplacer</c> now runs, but ONLY when
/// <c>Result.NeedsDecisionCount == 0</c> (base policy left nothing unresolved) AND
/// <c>Result.ProtectCount &gt; 0</c> (there is at least one span to actually replace) -- producing
/// a <see cref="ClipboardWritePlan"/> carrying the rewritten string. Any <c>NeedsDecision</c>
/// candidate blocks replacement entirely, even when other candidates in the same attempt are
/// <c>Protect</c> -- there is no partial-replacement text ever produced; instead (Phase 3B
/// STEP19) a <see cref="ClipboardDecisionPlan"/> is produced for the candidates that need one --
/// see APP_DECISION_PLAN_BOUNDARY below. All-<c>Bypass</c> (zero <c>Protect</c>, zero
/// <c>NeedsDecision</c>) produces neither plan -- there is nothing to rewrite and nothing to
/// decide. A non-null <see cref="ClipboardWritePlan"/> still means only "a rewritten string
/// exists, ready for a guarded write" -- not that the clipboard was rewritten, that Send is safe,
/// or that <c>ProtectionState.Verified</c> was reached; see <see cref="ClipboardPrivacyProcessingOutcome"/>'s
/// own doc.
///
/// DETECTION_FAILURE_POLICY (frozen, Phase 3B STEP3 audit): an exception from
/// <c>DetectionPipeline.Detect</c> (itself never swallowing an individual detector's own
/// exception -- see <c>DetectionPipeline</c>'s DETECTOR_FAILURE_POLICY) is never caught here
/// either. A thrown exception must reach the caller as "this attempt did not complete," never be
/// reinterpreted as <c>CandidateCount == 0</c> ("no PII found, safe to proceed") -- those are
/// deliberately distinct, non-equivalent outcomes.
///
/// APP_TRUST_PROVIDER_FAILURE_POLICY (Phase 3B STEP7 audit, implemented here): an unexpected
/// exception from <see cref="ITrustExceptionProvider.Load"/> is likewise never caught or
/// substituted with empty lists here -- <c>PrivonLocalStore</c>'s own Load methods are already
/// total (every KNOWN failure mode already collapses to a safe empty list before reaching the
/// provider), so a thrown exception here signals a genuine unexpected runtime/programming
/// failure, which must never be silently disguised as "no trust/exception data, proceed
/// normally." The only thing that keeps the App worker loop alive across either failure is
/// <see cref="ClipboardPrivacyCoordinator"/>'s own outer per-notification catch; this type adds
/// no redundant catch of its own, and never wraps or rethrows with any text-bearing content.
///
/// REPLACER_FAILURE_POLICY (Phase 3B STEP13 audit, implemented here): an unexpected exception
/// from <c>AliasReplacer.Apply</c> is likewise never caught here -- it propagates exactly like a
/// <c>DetectionPipeline.Detect</c>/<see cref="ITrustExceptionProvider.Load"/> failure already
/// does. No <see cref="ClipboardWritePlan"/> is ever produced from a partially-completed replace,
/// and raw clipboard text is never reinterpreted as safe to write because of this failure -- the
/// same outer coordinator catch is what keeps the worker loop alive.
///
/// APP_DECISION_PLAN_BOUNDARY (Phase 3B STEP19, implemented here): when
/// <c>Result.NeedsDecisionCount &gt; 0</c>, <see cref="Process"/> builds a
/// <see cref="ClipboardDecisionPlan"/> entirely from the REAL local <c>assignments</c> chain
/// <see cref="ProcessWithAssignments"/> already produced -- Detection/
/// <c>CandidatePolicyEvaluator</c> are never re-run, and the policy matrix is never
/// hand-recreated. DECISION_ITEM_IDENTITY (Phase 3B STEP18 audit, frozen): each
/// <see cref="ClipboardDecisionItem"/> carries exactly <c>(CanonicalValue, RiskLevel)</c> --
/// see that type's own doc for why nothing else (TrustState/Confidence/PiiType/RawSpan) is
/// retained. DECISION_PLAN_DUPLICATE_POLICY (frozen): items are deduplicated by exact
/// <c>(CanonicalValue, RiskLevel)</c> structural equality, first-appearance order preserved
/// (<c>assignments</c> is already in raw-span appearance order -- <c>AliasAssigner</c>'s own
/// output-order contract -- so a single first-seen-wins scan suffices; no sort, no
/// re-canonicalization). A genuinely different <c>RiskLevel</c> for the same
/// <c>CanonicalValue</c> is never collapsed -- both items survive as distinct entries
/// (STEP18's DUPLICATE_CANONICAL_POLICY: fail-closed, no information silently lost).
/// </summary>
internal sealed class ClipboardPrivacyProcessor : IClipboardPrivacyProcessor
{
    // Exactly one of these two is set. The shipped constructors set _pipeline (the reused pipeline, as before); only the
    // internal per-attempt-source constructor sets _pipelineSource.
    private readonly DetectionPipeline? _pipeline;
    private readonly Func<DetectionPipeline>? _pipelineSource;
    private readonly ITrustExceptionProvider _trustExceptionProvider;
    private readonly IProtectionCategorySettingsProvider _categorySettingsProvider;
    private readonly IUserExceptionProvider _userExceptionProvider;
    private readonly IReplacementLanguageProvider? _replacementLanguageProvider;
    // 0.5.0 (docs/restoration.md §2): the running app's session memory. Null (every test that does not ask for it) keeps the earlier behaviour: a fresh alias map per call.
    private readonly SessionVault? _vault;

    // 0.5.1 (docs/app-connections.md §5): the texts that may be pasted in Chrome when its paste check is on. Null keeps the earlier behaviour.
    internal PasteLedger? PasteLedger { get; set; }

    public ClipboardPrivacyProcessor(
        ITrustExceptionProvider trustExceptionProvider,
        IProtectionCategorySettingsProvider? categorySettingsProvider = null,
        IUserExceptionProvider? userExceptionProvider = null,
        IReplacementLanguageProvider? replacementLanguageProvider = null,
        SessionVault? vault = null)
        : this(DetectionPipeline.CreateDefault(), trustExceptionProvider, categorySettingsProvider, userExceptionProvider, replacementLanguageProvider, vault)
    {
    }

    /// <summary>
    /// Test-only seam: lets a targeted regression supply a <c>DetectionPipeline</c> built from a
    /// deliberately-throwing <c>IDetector</c> to prove DETECTION_FAILURE_POLICY, and/or a fake
    /// <see cref="ITrustExceptionProvider"/> to prove PROVIDER_LOAD_COUNT/
    /// APP_TRUST_PROVIDER_FAILURE_POLICY, without needing a separate delegate-shaped abstraction
    /// over either Detection or the trust/exception bridge. The production (public) constructor
    /// above always creates exactly one real default pipeline -- this overload is never used
    /// outside tests.
    ///
    /// <paramref name="categorySettingsProvider"/> (PRIVON v0.2.1 Gate 3A) is OPTIONAL on both
    /// constructors, defaulting to an internal always-<see cref="ProtectionCategorySettings.AllOn"/>
    /// provider when omitted -- AllOn categories is a structural no-op for
    /// <see cref="CategoryPolicyEvaluator"/> (see its own doc), so every pre-existing call site
    /// across this assembly's tests keeps its exact prior behavior unchanged without needing to
    /// pass a third argument. <see cref="PrivonAppComposition"/> is the only caller that supplies
    /// a real <see cref="ProtectionCategorySettingsProvider"/>.
    ///
    /// <paramref name="userExceptionProvider"/> (PRIVON v0.2.1 Gate 3B) is likewise OPTIONAL,
    /// defaulting to an internal always-empty provider -- an empty exception set is a structural
    /// no-op for <see cref="UserExceptionPolicyEvaluator"/> (see its own doc), preserving every
    /// pre-existing call site's exact prior behavior.
    /// </summary>
    internal ClipboardPrivacyProcessor(
        DetectionPipeline pipeline,
        ITrustExceptionProvider trustExceptionProvider,
        IProtectionCategorySettingsProvider? categorySettingsProvider = null,
        IUserExceptionProvider? userExceptionProvider = null,
        IReplacementLanguageProvider? replacementLanguageProvider = null,
        SessionVault? vault = null)
    {
        _vault = vault;
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(trustExceptionProvider);
        _pipeline = pipeline;
        _trustExceptionProvider = trustExceptionProvider;
        _categorySettingsProvider = categorySettingsProvider ?? AllOnProtectionCategorySettingsProvider.Instance;
        _userExceptionProvider = userExceptionProvider ?? EmptyUserExceptionProvider.Instance;
        _replacementLanguageProvider = replacementLanguageProvider;
    }

    /// <summary>
    /// The pipeline is resolved at the START of every processing attempt, the same fresh-per-attempt policy every other
    /// provider here follows. A source that throws, or returns null, fails the attempt: it is never caught, never replaced
    /// by a previous pipeline and never reported as "no candidates". An attempt that already resolved its pipeline finishes
    /// with that (immutable) pipeline.
    /// </summary>
    internal ClipboardPrivacyProcessor(
        Func<DetectionPipeline> pipelineSource,
        ITrustExceptionProvider trustExceptionProvider,
        IProtectionCategorySettingsProvider? categorySettingsProvider = null,
        IUserExceptionProvider? userExceptionProvider = null,
        IReplacementLanguageProvider? replacementLanguageProvider = null,
        SessionVault? vault = null)
    {
        _vault = vault;
        ArgumentNullException.ThrowIfNull(pipelineSource);
        ArgumentNullException.ThrowIfNull(trustExceptionProvider);
        _pipelineSource = pipelineSource;
        _trustExceptionProvider = trustExceptionProvider;
        _categorySettingsProvider = categorySettingsProvider ?? AllOnProtectionCategorySettingsProvider.Instance;
        _userExceptionProvider = userExceptionProvider ?? EmptyUserExceptionProvider.Instance;
        _replacementLanguageProvider = replacementLanguageProvider;
    }

    // Same "default to the real/no-op production implementation when a test doesn't override it"
    // pattern already used elsewhere in this codebase (e.g. ClipboardChangeMonitor's own
    // `_textNative = textNative ?? new Win32ClipboardTextNative();`) -- a stateless singleton, not
    // a new subsystem. Deliberately private/nested: this is an implementation detail of
    // ClipboardPrivacyProcessor's own backward-compatible constructor defaulting, never meant to
    // be referenced or faked independently (use FakeProtectionCategorySettingsProvider for that).
    private sealed class AllOnProtectionCategorySettingsProvider : IProtectionCategorySettingsProvider
    {
        public static readonly AllOnProtectionCategorySettingsProvider Instance = new();
        public ProtectionCategorySettings Load() => ProtectionCategorySettings.AllOn;
    }

    // Identical rationale/pattern as AllOnProtectionCategorySettingsProvider above, for
    // UserExceptionPolicyEvaluator's own structural no-op input (an empty exception set).
    private sealed class EmptyUserExceptionProvider : IUserExceptionProvider
    {
        public static readonly EmptyUserExceptionProvider Instance = new();
        public IReadOnlyList<UserExceptionValue> Load() => [];
    }

    /// <summary>PRIVON 0.4.9 -- the display language of replacement tokens (default when no provider was given). One operation reads it once and uses it for every token.</summary>
    internal ReplacementLanguage CurrentReplacementLanguage() => _replacementLanguageProvider?.Load() ?? ReplacementLanguage.ContractDefault;

    /// <summary>The session's numbering when the app has one, otherwise a map for this one operation.</summary>
    internal AliasMap CreateAliasMap(ReplacementLanguage language) => _vault?.CreateAliasMap(language) ?? new AliasMap(language);

    /// <summary>
    /// Records a protected text that is confirmed on the clipboard, so that it can be taken back. A failure here only ends what can be restored: protection
    /// already happened and is not undone or reported differently.
    /// </summary>
    internal void ConfirmWritten(string rawText, string writtenText, IReadOnlyList<AliasAssignment> assignments, string? policyAtCheck = null)
    {
        PasteLedger?.Allow(writtenText, policyAtCheck);   // every verified write, the decision prompt's included
        KeepForUndo(rawText, writtenText, assignments);
    }

    /// <summary>0.6.0: keeps the pair for Undo without saying that the write happened. <paramref name="emptiedSequence"/>: the write left the clipboard empty.</summary>
    internal void KeepForUndo(string rawText, string writtenText, IReadOnlyList<AliasAssignment> assignments, uint emptiedSequence = 0)
    {
        if (_vault is null) return;
        try
        {
            _vault.RecordWrite(rawText, writtenText, assignments, emptiedSequence);
        }
        catch
        {
            try { _vault.Clear(); }
            catch { /* nothing further to do: the original values stay only in memory that is about to be dropped with the process */ }
        }
    }

    private ClipboardWritePlan Plan(string rawText, string writtenText, IReadOnlyList<AliasAssignment> assignments, string? policy = null) =>
        new(writtenText, _vault is null && PasteLedger is null ? null : () => ConfirmWritten(rawText, writtenText, assignments, policy),
            _vault is null ? null : emptied => KeepForUndo(rawText, writtenText, assignments, emptied));

    /// <summary>0.6.0: whether the session really holds this pair for Undo, so that nothing is promised that is not there.</summary>
    internal bool CanUndo(string original, string written) =>
        _vault is not null && _vault.TryGetLastProtection(out var keptOriginal, out var keptWritten)
        && string.Equals(keptOriginal, original, StringComparison.Ordinal) && string.Equals(keptWritten, written, StringComparison.Ordinal);

    // 0.6.0: the session this look belongs to, taken before it starts (what is over already is ended first, so the look never refuses itself).
    private long? SessionEndsNow()
    {
        if (_vault is null) return null;
        _vault.ExpireIfIdle();
        return _vault.Ends;
    }

    public ClipboardPrivacyProcessingOutcome Process(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
    {
        var sessionEnds = SessionEndsNow();
        var language = CurrentReplacementLanguage();
        var policy = PasteLedger?.Policy();
        var (result, assignments) = ProcessWithAssignments(expectedTarget, snapshot, language);
        return BuildOutcome(result, assignments, snapshot, autoProtectLevel3: false, language, policy, sessionEnds);
    }

    /// <summary>
    /// 041-JP-TRIGGER-23 (O-3, Controller-approved revision of NEEDSDECISION_BLOCKS_REPLACEMENT for the clipboard coordinator's path ONLY): the same single evaluation as
    /// <see cref="Process"/>; the only difference is the outcome when at least one NeedsDecision candidate is Level 3. Then every NeedsDecision candidate of this very snapshot
    /// (Level 1 and Level 3) is treated as Protect, so ONE write plan protects everything detected, and the decision plan stays alongside it as the coordinator's fallback.
    /// Without a Level 3 candidate (Level 1 alone, or Level 1 with Level 2) nothing differs from <see cref="Process"/>. <see cref="Process"/>, the decision resolver, the prompt
    /// and the session model are not touched.
    /// </summary>
    public ClipboardPrivacyProcessingOutcome ProcessWithAutoProtect(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
    {
        var sessionEnds = SessionEndsNow();
        var language = CurrentReplacementLanguage();
        var policy = PasteLedger?.Policy();
        var (result, assignments) = ProcessWithAssignments(expectedTarget, snapshot, language);
        return BuildOutcome(result, assignments, snapshot, autoProtectLevel3: true, language, policy, sessionEnds);
    }

    /// <summary>
    /// 0.6.0 (docs/lifetime.md §5) -- the write plan for the user's own "replace with the protected text": everything the policy protects or would ask
    /// about is protected. Trusted values, exceptions and switched-off categories stay as they are. Null when there is nothing to protect.
    /// </summary>
    internal ClipboardWritePlan? ProtectEverything(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
    {
        var language = CurrentReplacementLanguage();
        var policy = PasteLedger?.Policy();
        var (result, assignments) = ProcessWithAssignments(expectedTarget, snapshot, language);
        if (assignments is null || result.ProtectCount + result.NeedsDecisionCount == 0) return null;

        if (result.NeedsDecisionCount > 0)
        {
            var decisions = assignments.Select(assignment => assignment.Decision.Disposition == CandidateDisposition.NeedsDecision
                ? assignment.Decision with { Disposition = CandidateDisposition.Protect }
                : assignment.Decision).ToList();
            assignments = AliasAssigner.Assign(decisions, CreateAliasMap(language));
        }

        PasteLedger?.Forbid(snapshot.Text);
        return Plan(snapshot.Text, AliasReplacer.Apply(snapshot.Text, assignments, language), assignments, policy);
    }

    private ClipboardPrivacyProcessingOutcome BuildOutcome(
        ClipboardPrivacyProcessingResult result, IReadOnlyList<AliasAssignment>? assignments, ClipboardTextSnapshot snapshot, bool autoProtectLevel3, ReplacementLanguage language,
        string? policy, long? sessionEnds)
    {
        // NEEDSDECISION_BLOCKS_REPLACEMENT (frozen): any NeedsDecision candidate blocks
        // AliasReplacer entirely -- this attempt yields a DecisionPlan for the candidates that
        // need one instead, and never a write plan. (041-JP-TRIGGER-23: the one revision is TryBuildAutoProtectPlan, below.)
        // 0.5.1: a text with nothing to protect may be pasted; one that needs protection or a decision may not (the protected text is allowed once written).
        if (result.NeedsDecisionCount > 0 || result.ProtectCount > 0) PasteLedger?.Forbid(snapshot.Text);
        else PasteLedger?.Allow(snapshot.Text, policy);

        if (result.NeedsDecisionCount > 0)
        {
            var decisionPlan = new ClipboardDecisionPlan(BuildDecisionPlan(assignments!).Items) { SessionEnds = sessionEnds };
            if (autoProtectLevel3 && TryBuildAutoProtectPlan(snapshot.Text, assignments!, language, policy, out var autoProtectPlan))
                return new ClipboardPrivacyProcessingOutcome(result, autoProtectPlan, decisionPlan);

            return new ClipboardPrivacyProcessingOutcome(result, WritePlan: null, decisionPlan);
        }

        // ALL_BYPASS (frozen): nothing to protect and nothing to decide -- neither plan.
        if (result.ProtectCount == 0)
            return new ClipboardPrivacyProcessingOutcome(result, WritePlan: null, DecisionPlan: null);

        // REPLACER_FAILURE_POLICY: an AliasReplacer failure is never caught here -- see this
        // type's own class doc.
        var replacementText = AliasReplacer.Apply(snapshot.Text, assignments!, language);
        return new ClipboardPrivacyProcessingOutcome(result, Plan(snapshot.Text, replacementText, assignments!, policy), DecisionPlan: null);
    }

    // 041-JP-TRIGGER-23. Only when a Level 3 candidate needs a decision: the base decisions of this attempt's OWN assignments are overlaid so every NeedsDecision candidate becomes Protect
    // (a plain record `with`, exactly the overlay the resolver applies to a final choice -- CandidatePolicyEvaluator is not touched), a brand-new AliasMap is used for exactly this one
    // AliasAssigner.Assign call (FRESH_ALIASMAP) and the replacement is applied to the SAME authorized snapshot text. A NeedsDecision candidate that carries no canonical value cannot be
    // given an alias, so "everything the policy protects or asks about is protected" could not be promised: then no write plan is made. (Since 041-JP-TRIGGER-25 ProcessWithAssignments ends such an
    // attempt before it gets here, so this check is defense in depth that can no longer be reached through the production chain.)
    private bool TryBuildAutoProtectPlan(string text, IReadOnlyList<AliasAssignment> assignments, ReplacementLanguage language, string? policy, out ClipboardWritePlan plan)
    {
        plan = null!;
        bool anyLevel3 = false;
        var overlaid = new List<CandidatePolicyDecision>(assignments.Count);
        foreach (var assignment in assignments)
        {
            var decision = assignment.Decision;
            if (decision.Disposition != CandidateDisposition.NeedsDecision)
            {
                overlaid.Add(decision);
                continue;
            }

            var candidate = decision.Candidate.Candidate;
            if (candidate.Canonical is null) return false;
            if (candidate.RiskLevel == RiskLevel.Level3) anyLevel3 = true;
            overlaid.Add(decision with { Disposition = CandidateDisposition.Protect });
        }

        if (!anyLevel3) return false;

        var finalAssignments = AliasAssigner.Assign(overlaid, CreateAliasMap(language));
        plan = Plan(text, AliasReplacer.Apply(text, finalAssignments, language), finalAssignments, policy);
        return true;
    }

    // APP_DECISION_PLAN_BOUNDARY / DECISION_ITEM_IDENTITY / DECISION_PLAN_DUPLICATE_POLICY (Phase
    // 3B STEP19, implemented here per the Phase 3B STEP18 audit's frozen contract) -- see this
    // class's own doc above for the full reasoning.
    private static ClipboardDecisionPlan BuildDecisionPlan(IReadOnlyList<AliasAssignment> assignments)
    {
        var seen = new HashSet<ClipboardDecisionItem>();
        var items = new List<ClipboardDecisionItem>();

        foreach (var assignment in assignments)
        {
            if (assignment.Decision.Disposition != CandidateDisposition.NeedsDecision) continue;

            var candidate = assignment.Decision.Candidate.Candidate;
            // D3B0-A A.9 §7.2 site 3 -- explicit PRESENT check; ClipboardDecisionItem.Canonical
            // stays non-nullable, so an ABSENT candidate yields no decision item.
            if (candidate.Canonical is not { } itemCanonical) continue;
            var item = new ClipboardDecisionItem(itemCanonical, candidate.RiskLevel, candidate.DetectorId);
            if (seen.Add(item))
            {
                items.Add(item);
            }
        }

        // NeedsDecisionCount > 0 (the only way this method is called) guarantees at least one
        // NeedsDecision assignment exists in the SAME `assignments` list this count was derived
        // from -- an empty plan here would mean that invariant silently broke somewhere upstream.
        // Fail closed rather than returning a plan that claims "nothing to decide" for an attempt
        // the caller already knows has something.
        if (items.Count == 0)
        {
            throw new InvalidOperationException(
                "BuildDecisionPlan was called for an attempt with NeedsDecisionCount > 0 but produced zero decision items.");
        }

        return new ClipboardDecisionPlan(items);
    }

    /// <summary>
    /// ONE_REVISION_PASS (PRIVON 0.4.0, D3A POL-L1-ONCE-R1/R2): evaluates the current text exactly like <see cref="ProcessWithAssignments"/>
    /// does -- the same detection, trust, base policy, category and user-exception stages, nothing hand-recreated -- and then applies the
    /// scope's live one-revision passes. A candidate is allowed as typed ONLY when ALL of these hold:
    /// <list type="number">
    /// <item>the policy outcome of this very evaluation is <c>NeedsDecision</c> at Level 1 (a Protect, a Bypass, a Level-2 or a Level-3
    /// candidate is never touched, and no pass is spent on it);</item>
    /// <item>the candidate carries a detector id, and the scope holds a Level-1 item for that detector and canonical;</item>
    /// <item>the CURRENT text's revision (the scope's own tracker, never a new one) equals the revision the pass was minted for;</item>
    /// <item>that pass is still live, and this call is the one that removes it (<see cref="ClipboardDecisionScope.TryConsumeBypassGrant"/>
    /// is a compare-and-swap: of any number of concurrent attempts at most one succeeds).</item>
    /// </list>
    /// Passing writes nothing, rewrites nothing and never produces a <see cref="ClipboardWritePlan"/>: the original text is simply left as
    /// typed for this evaluation only. Other candidates of the same text keep their own decisions -- a pass covers exactly its own
    /// {revision, detectorId, canonical}, never "the whole text". Consumption is the LAST step: any failure before it (detection, trust
    /// provider, policy) propagates as an exception with the pass untouched, and nothing after consumption can throw -- a failure is never
    /// reinterpreted as a pass. The caller holds the operation gate (the scope's tracker is single-threaded by design).
    /// </summary>
    internal ClipboardOneRevisionPassEvaluation EvaluateOneRevisionPass(
        ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot, ClipboardDecisionScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var (_, assignments) = ProcessWithAssignments(expectedTarget, snapshot);
        var revision = scope.ObserveCurrent(snapshot.Text);

        // One row per distinct identity (the decision plan's own dedup), keeping the STRICTEST policy outcome seen for it.
        var order = new List<ClipboardDecisionItem>();
        var strictest = new Dictionary<ClipboardDecisionItem, CandidateDisposition>();
        foreach (var assignment in assignments ?? [])
        {
            var candidate = assignment.Decision.Candidate.Candidate;
            if (candidate.Canonical is not { } canonical) continue;   // no canonical -> no identity -> no row (as BuildDecisionPlan)
            var item = new ClipboardDecisionItem(canonical, candidate.RiskLevel, candidate.DetectorId);
            var disposition = assignment.Decision.Disposition;
            if (!strictest.TryGetValue(item, out var seen))
            {
                order.Add(item);
                strictest[item] = disposition;
            }
            else if (Strictness(disposition) > Strictness(seen))
            {
                strictest[item] = disposition;
            }
        }

        var rows = new List<ClipboardOneRevisionPassCandidate>(order.Count);
        foreach (var item in order)
        {
            var disposition = strictest[item];
            if (disposition == CandidateDisposition.NeedsDecision && item.RiskLevel == RiskLevel.Level1)
            {
                bool passed = scope.TryConsumeBypassGrant(revision, item.DetectorId, item.Canonical);
                rows.Add(new ClipboardOneRevisionPassCandidate(
                    item,
                    passed ? ClipboardOneRevisionPassDisposition.AllowOriginalOnce : ClipboardOneRevisionPassDisposition.NeedsDecision,
                    passed ? ClipboardOneRevisionPassTrust.OneRevisionPassExact : ClipboardOneRevisionPassTrust.Untrusted,
                    PassRemainsAfter: scope.HasBypassGrant(revision, item.DetectorId, item.Canonical)));
                continue;
            }

            rows.Add(new ClipboardOneRevisionPassCandidate(
                item,
                disposition switch
                {
                    CandidateDisposition.Protect => ClipboardOneRevisionPassDisposition.Protect,
                    CandidateDisposition.NeedsDecision => ClipboardOneRevisionPassDisposition.NeedsDecision,   // Level 3 (or any non-Level-1)
                    _ => ClipboardOneRevisionPassDisposition.Bypass,
                },
                ClipboardOneRevisionPassTrust.Untrusted,
                PassRemainsAfter: false));
        }

        return new ClipboardOneRevisionPassEvaluation(rows);
    }

    private static int Strictness(CandidateDisposition disposition) => disposition switch
    {
        CandidateDisposition.Protect => 2,
        CandidateDisposition.NeedsDecision => 1,
        _ => 0,
    };

    /// <summary>
    /// Test-only seam (internal, never called by production code beyond <see cref="Process"/>
    /// itself): the actual chain, additionally returning the alias assignment list so a targeted
    /// App-level regression can prove real <c>AliasAssigner</c> wiring/lifetime (same-canonical
    /// reuse, distinct-value numbering, fresh-per-call reset) without widening
    /// <see cref="ClipboardPrivacyProcessingResult"/>'s intentionally metadata-only public shape.
    /// <c>Assignments</c> is <c>null</c> for the NO_PII fast path (the alias stage was never
    /// reached at all -- a stronger, more honest signal than an empty list, which would leave
    /// "ran with zero results" ambiguous with "never ran"). The <see cref="AliasMap"/> instance
    /// itself is constructed here, used, and discarded -- it is NEVER part of this return value
    /// and never escapes this method in any other way either.
    /// </summary>
    /// <summary>The policy's answer for one text: every candidate with its final disposition. Null when nothing was detected.</summary>
    private sealed record Evaluation(
        IReadOnlyList<CandidatePolicyDecision> Decisions, int CandidateCount, int TrustedCount, int ProtectCount, int NeedsDecisionCount, int BypassCount);

    private Evaluation? Evaluate(string text)
    {
        var pipeline = _pipeline
            ?? _pipelineSource!()
            ?? throw new InvalidOperationException("The detection pipeline source returned no pipeline.");
        // 0.5.0: tokens this session issued are read in their plain form; spans come back in the positions of the text as copied, which replacement below uses.
        var detectionResult = _vault is null ? pipeline.Detect(text) : _vault.Detect(text, pipeline.Detect);

        // NO_PII fast path (Phase 3B STEP7 audit's LOAD_TIMING finding): the trust/exception
        // provider is never touched when nothing was detected -- no DPAPI/AES-GCM/file IO, and
        // no sensitive canonical trust/exception values ever enter memory for an attempt that
        // has nothing to evaluate them against. CandidatePolicyEvaluator/AliasAssigner are
        // likewise never reached -- there is nothing for either to act on.
        if (detectionResult.Candidates.Count == 0 && _vault?.ContainsUserValue(text) != true)
        {
            return null;
        }

        var trust = _trustExceptionProvider.Load();

        // EVALUATOR_CALL_FLOW (Phase 3B STEP7 audit): ExceptionTrustedEvaluator.Evaluate takes
        // exceptions BEFORE trustedPublic -- the exact opposite of TrustExceptionSnapshot's own
        // property declaration order. Swapping these two arguments would silently swap which
        // list Level1 vs Level2 candidates get checked against -- do not "fix" this call to match
        // the snapshot's property order.
        var evaluated = ExceptionTrustedEvaluator.Evaluate(detectionResult, trust.Exceptions, trust.TrustedPublic);

        int trustedCount = 0;
        foreach (var candidate in evaluated)
        {
            if (candidate.TrustState == TrustState.Trusted) trustedCount++;
        }

        // BASE policy only (see APP_ALIAS_ASSIGNMENT_BOUNDARY doc above) -- CandidatePolicyEvaluator
        // is a pure function of each candidate's own (RiskLevel, Confidence, TrustState); no
        // revision/grant/Send-intent state is read or produced here.
        var baseDecisions = CandidatePolicyEvaluator.Evaluate(evaluated);

        // CATEGORY_POLICY_INSERTION (PRIVON v0.2.1 Gate 3A): runs strictly between base policy and
        // AliasAssigner -- see CategoryPolicyEvaluator's own doc for the full contract (Protect-only
        // transform, NeedsDecision/Bypass untouched, Level3 priority automatic). Loaded once per
        // attempt whenever any candidate exists, matching _trustExceptionProvider's own fresh-per-
        // attempt/no-cache policy -- never loaded on the NO_PII fast path above.
        var categorySettings = _categorySettingsProvider.Load();
        var categoryDecisions = CategoryPolicyEvaluator.Apply(baseDecisions, categorySettings);

        // USER_EXCEPTION_POLICY_INSERTION (PRIVON v0.2.1 Gate 3B): runs strictly after
        // CategoryPolicyEvaluator and before AliasAssigner -- see UserExceptionPolicyEvaluator's
        // own doc for the full contract (Protect-only transform, NeedsDecision/Bypass untouched,
        // Level3 priority automatic, identical shape to CategoryPolicyEvaluator). Loaded once per
        // attempt, same fresh-per-attempt/no-cache policy as every other provider here.
        var userExceptions = _userExceptionProvider.Load();
        var decisions = UserExceptionPolicyEvaluator.Apply(categoryDecisions, userExceptions);

        // 0.5.0 (docs/restoration.md §7): the values the user added. Added after the category and exception stages, so neither switches them off.
        int detectedCount = decisions.Count;
        if (_vault is not null) decisions = _vault.AddUserValueDecisions(text, decisions);

        // 0.6.1: last, a weakly labelled Korean name or address is rewritten together with whatever is rewritten at once, instead of holding it back.
        decisions = LabelledValuePolicy.Apply(decisions);

        // Counted from the FINAL (post-category, post-user-exception) decisions, not
        // baseDecisions/categoryDecisions -- these counts drive NEEDSDECISION_BLOCKS_REPLACEMENT/
        // ALL_BYPASS branching in Process() below, so they must reflect what AliasAssigner/
        // AliasReplacer actually do with this attempt, not merely what an earlier stage alone
        // would have produced.
        int protectCount = 0, needsDecisionCount = 0, bypassCount = 0;
        foreach (var decision in decisions)
        {
            switch (decision.Disposition)
            {
                case CandidateDisposition.Protect: protectCount++; break;
                case CandidateDisposition.NeedsDecision: needsDecisionCount++; break;
                case CandidateDisposition.Bypass: bypassCount++; break;
            }
        }

        // 041-JP-TRIGGER-25 (O-3 security refinement) -- FAIL CLOSED on a candidate that cannot be named. A candidate the policy must PROTECT (it needs an alias) or ASK ABOUT (it needs a decision
        // item) has to carry a canonical value. Before this check such a candidate was silently left out of the decision plan and out of the resolver's overlay, so beside a second normal value
        // the user could press Protect All and get Verified while the canonical-less raw value was still in the written text. The attempt now ends HERE, before any alias, plan, prompt or write:
        // the caller reports it as a processing failure (ProtectionState.Error, the exception TYPE only, "the original text may remain"), nothing is written, nothing claims protection and
        // nothing is deleted. A Bypass candidate (category OFF, trusted, low-confidence Level 1) needs no canonical and is never forced into protection. This runs in the evaluation every path
        // shares (Process, ProcessWithAutoProtect, the resolver's fresh evaluation, the one-revision pass). The message names no value.
        foreach (var decision in decisions)
        {
            if (decision.Disposition is CandidateDisposition.Protect or CandidateDisposition.NeedsDecision && decision.Candidate.Candidate.Canonical is null)
                throw new InvalidOperationException("A candidate that must be protected or decided carries no canonical value; the attempt is ended before any plan or write.");
        }

        return new Evaluation(
            decisions, detectionResult.Candidates.Count + (decisions.Count - detectedCount), trustedCount, protectCount, needsDecisionCount, bypassCount);
    }

    /// <summary>0.5.1 (docs/app-connections.md §1): what a connection must protect in a text -- the candidates the policy protects or would ask about.
    /// The same chain as the clipboard, with no alias, plan, prompt or write.</summary>
    internal IReadOnlyList<CandidatePolicyDecision> FindSensitive(string text) =>
        Evaluate(text) is { } evaluation ? [.. evaluation.Decisions.Where(d => d.Disposition != CandidateDisposition.Bypass)] : [];

    internal (ClipboardPrivacyProcessingResult Result, IReadOnlyList<AliasAssignment>? Assignments) ProcessWithAssignments(
        ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot, ReplacementLanguage? language = null)
    {
        if (Evaluate(snapshot.Text) is not { } evaluation)
            return (new ClipboardPrivacyProcessingResult(CandidateCount: 0, TrustedCount: 0, ProtectCount: 0, NeedsDecisionCount: 0, BypassCount: 0), null);

        // ALIAS_MAP_LIFETIME_FOR_CLIPBOARD (Phase 3B STEP11 audit, frozen): PER_PROCESS_ATTEMPT
        // -- a brand-new AliasMap for this call only, never a field anywhere. It retains real
        // canonical PII internally for as long as it is reachable, so it must never outlive this
        // method; it is used here and nowhere else, and this local variable is the map's only
        // reference.
        var aliasMap = CreateAliasMap(language ?? CurrentReplacementLanguage());
        var assignments = AliasAssigner.Assign(evaluation.Decisions, aliasMap);

        var result = new ClipboardPrivacyProcessingResult(
            evaluation.CandidateCount, evaluation.TrustedCount, evaluation.ProtectCount, evaluation.NeedsDecisionCount, evaluation.BypassCount);

        return (result, assignments);
    }
}
