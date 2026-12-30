using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Detection.Restoration;

public enum UserValueKind { Name, Address }

/// <summary>0.6.0 -- what the session holds right now, as counts and times only: never a value.</summary>
/// <param name="EndsIn">How long until the session ends if nothing more is done; null when it holds nothing.</param>
/// <param name="UndoEndsIn">How long the last protection can still be undone; null when it cannot.</param>
public sealed record SessionSummary(int Values, int NotKept, int UserValues, TimeSpan? EndsIn, TimeSpan? UndoEndsIn);

/// <summary>
/// Everything one PRIVON session remembers so that a replacement can be taken back (docs/restoration.md §2, docs/lifetime.md): the numbers, the letters, the written
/// form of each value that reached the clipboard, the last protected text and the values the user added. MEMORY ONLY -- nothing here is written to disk, a log or a
/// notification. The session ends on <see cref="Clear"/>, after <see cref="IdleLimit"/> without use, or when it is as old as its absolute limit, however much it is
/// used; the next use starts another with new letters and numbers from 1. Whether it is over is decided and the session discarded in one step, under one lock.
/// Every store is bounded. Thread-safe. No method raises <see cref="Ended"/> while holding the lock.
/// </summary>
public sealed class SessionVault
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromHours(4);
    public static readonly TimeSpan DefaultAbsoluteLimit = TimeSpan.FromHours(12);
    /// <summary>How long the whole original of the last protection is kept for Undo.</summary>
    public static readonly TimeSpan UndoLifetime = TimeSpan.FromMinutes(10);
    public const int MaxStoredValues = 5_000;
    public const int MaxStoredValueLength = 4_096;
    public const int MaxStoredCharacters = 1_000_000;
    public const int MaxUndoLength = 1_000_000;
    public const int MaxUserValues = 200;
    // the system clock set back further than a correction would be: how long it has really been is no longer known
    private static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(1);
    public const int MinUserValueLength = 2;
    public const int MaxUserValueLength = 100;
    private const char MaskCharacter = '\u00A4';

    // Addresses, markdown link targets (with a title or in angle brackets) and href/src attributes. Wider than a URL grammar on purpose: a token there is not filled.
    /// <summary>Where a value is not put back unless the user asks: shared by the answer restore and the file export.</summary>
    public static Regex LinkPattern { get; } = new(
        @"(?:https?://|www\.|mailto:)[^\s<>]*|\]\((?:[^()\n]|\([^()\n]*\))*\)|(?:href|src)\s*=\s*(?:""[^""\n]*""|'[^'\n]*'|[^\s>]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _letters;

    private readonly Func<TimeSpan> _absoluteLimit;

    private AliasNumbering _numbering = NewNumbering();
    private readonly Dictionary<(PiiType Type, int Number), (string Written, RiskLevel Level)> _values = [];
    // tokens written to the clipboard whose value was not kept because a limit was reached (type and number only)
    private readonly HashSet<(PiiType Type, int Number)> _notKept = [];
    private int _storedCharacters;
    private readonly List<(UserValueKind Kind, string Value)> _userValues = [];
    private (string Original, string Written, DateTimeOffset At, uint Emptied)? _last;
    private string _session;
    private DateTimeOffset _used;
    private DateTimeOffset _started;
    private bool _holdsSomething;
    private long _ends;

    public SessionVault() : this(new SteadyClock().Now, SessionLetters.Next) { }

    /// <summary>The app's session, with the user's choice of the longest it may last.</summary>
    public SessionVault(Func<TimeSpan> absoluteLimit) : this(new SteadyClock().Now, SessionLetters.Next, absoluteLimit) { }

    /// <param name="absoluteLimit">The user's choice of the longest a session may last, read each time; the default when null.</param>
    public SessionVault(Func<DateTimeOffset> clock, Func<string> letters, Func<TimeSpan>? absoluteLimit = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(letters);
        _clock = clock;
        _letters = letters;
        _absoluteLimit = absoluteLimit ?? (static () => DefaultAbsoluteLimit);
        _session = letters();
        _used = clock();
    }

    /// <summary>Raised after a session ends, so copies already placed on the clipboard can be taken back.</summary>
    public event EventHandler? Ended;

    public AliasMap CreateAliasMap(ReplacementLanguage language)
    {
        bool ended;
        AliasMap map;
        lock (_gate)
        {
            ended = ExpireLocked();
            Hold();
            map = new AliasMap(_numbering, language, _session);
        }

        RaiseIf(ended);
        return map;
    }

    /// <summary>
    /// The text the detectors read: every token THIS session issued is covered by the same number of neutral characters, so nothing is detected inside one.
    /// Positions do not move. A string PRIVON did not issue is never covered.
    /// </summary>
    public string Mask(string rawText)
    {
        ArgumentNullException.ThrowIfNull(rawText);
        ExpireIfIdle();
        lock (_gate)
        {
            char[]? masked = null;
            foreach (var token in AliasTokenScanner.Scan(rawText))
            {
                if (!IsIssued(token)) continue;
                masked ??= rawText.ToCharArray();
                masked.AsSpan(token.Start, token.Length).Fill(MaskCharacter);
            }

            return masked is null ? rawText : new string(masked);
        }
    }

    /// <summary>
    /// Runs detection the way it would run on text without this session's letters: every token this session issued is read in its plain form "[label N]", so a
    /// token takes no more room than before and nothing tells the detectors apart. Spans come back in the positions of <paramref name="rawText"/>, never cutting a
    /// token. A candidate that holds a token is identified by the text as written, so values differing only in the token they hold stay different.
    /// </summary>
    public DetectionResult Detect(string rawText, Func<string, DetectionResult> scan)
    {
        ArgumentNullException.ThrowIfNull(rawText);
        ArgumentNullException.ThrowIfNull(scan);
        ExpireIfIdle();

        List<FoundToken> tokens;
        lock (_gate) tokens = [.. AliasTokenScanner.Scan(rawText).Where(IsIssued)];
        if (tokens.Count == 0) return scan(rawText);

        const int Suffix = SessionLetters.Length + 1;   // "-LLLLLL"
        var text = new StringBuilder(rawText.Length);
        var map = new List<int>(rawText.Length);
        var plain = new List<RawSpan>(tokens.Count);
        int position = 0;
        foreach (var token in tokens)
        {
            for (; position < token.Start; position++) { text.Append(rawText[position]); map.Add(position); }
            int start = text.Length;
            int bracket = token.Start + token.Length - 1;
            for (; position < bracket - Suffix; position++) { text.Append(rawText[position]); map.Add(position); }
            text.Append(rawText[bracket]); map.Add(bracket);
            position = bracket + 1;
            plain.Add(new RawSpan(start, text.Length - start));
        }

        for (; position < rawText.Length; position++) { text.Append(rawText[position]); map.Add(position); }

        var mapped = new List<DetectionCandidate>();
        foreach (var candidate in scan(text.ToString()).Candidates.OrderBy(c => c.Span.Start))
        {
            int start = candidate.Span.Start, end = candidate.Span.End;
            if (plain.Any(token => start >= token.Start && end <= token.End)) continue;   // inside a token: not a value

            bool holdsToken = false;
            foreach (var token in plain)
            {
                if (start >= token.End || end <= token.Start) continue;
                holdsToken = true;
                start = Math.Min(start, token.Start);
                end = Math.Max(end, token.End);
            }

            var span = new RawSpan(map[start], map[end - 1] + 1 - map[start]);
            var moved = candidate with { Span = span };
            if (holdsToken && candidate.Canonical is not null)
                moved = moved with { Canonical = new CanonicalValue(candidate.PiiType, rawText.Substring(span.Start, span.Length)) };

            // Widening two neighbours over one token can make them meet: they become one, at the higher level.
            if (mapped.Count > 0 && mapped[^1].Span.OverlapsWith(moved.Span))
            {
                var previous = mapped[^1];
                var union = new RawSpan(previous.Span.Start, Math.Max(previous.Span.End, moved.Span.End) - previous.Span.Start);
                var stronger = moved.RiskLevel > previous.RiskLevel ? moved : previous;
                mapped[^1] = stronger with { Span = union, Canonical = new CanonicalValue(stronger.PiiType, rawText.Substring(union.Start, union.Length)) };
                continue;
            }

            mapped.Add(moved);
        }

        return new DetectionResult(mapped.AsReadOnly());
    }

    private bool IsIssued(FoundToken token) => token.Session == _session && _numbering.IsIssued(token.Type, token.Number);

    /// <summary>
    /// Call after <paramref name="written"/> is confirmed on the clipboard -- or when a write changed the clipboard and could not be
    /// read back, so that the original can still be taken back: only those tokens can be restored, and it is what Undo takes back. A write made
    /// with the letters of a session that has since ended records nothing.
    /// </summary>
    public void RecordWrite(string rawText, string written, IReadOnlyList<AliasAssignment> assignments, uint emptiedSequence = 0)
    {
        ArgumentNullException.ThrowIfNull(rawText);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentNullException.ThrowIfNull(assignments);
        bool ended;
        lock (_gate)
        {
            ended = ExpireLocked();
            if (assignments.Any(assignment => assignment.Alias?.Session == _session)) Remember(rawText, written, assignments, emptiedSequence);
        }

        RaiseIf(ended);
    }

    private void Remember(string rawText, string written, IReadOnlyList<AliasAssignment> assignments, uint emptiedSequence)
    {
        Hold();
        _last = rawText.Length <= MaxUndoLength ? (rawText, written, _used, emptiedSequence) : null;
        foreach (var assignment in assignments)
        {
            if (assignment.Alias is not { } alias || alias.Session != _session) continue;
            var candidate = assignment.Decision.Candidate.Candidate;
            var key = (alias.PiiType, alias.Number);
            var level = candidate.RiskLevel;
            if (_values.TryGetValue(key, out var known))
                _values[key] = (known.Written, level > known.Level ? level : known.Level);
            else if (_values.Count < MaxStoredValues && candidate.Span.Length <= MaxStoredValueLength && _storedCharacters + candidate.Span.Length <= MaxStoredCharacters)
            {
                _values[key] = (rawText.Substring(candidate.Span.Start, candidate.Span.Length), level);
                _storedCharacters += candidate.Span.Length;
                _notKept.Remove(key);
            }
            else if (_notKept.Count < MaxStoredValues)
                _notKept.Add(key);
        }
    }

    public bool AddUserValue(UserValueKind kind, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = TextNormalizer.Normalize(value.Trim()).Text;
        if (normalized.Length is < MinUserValueLength or > MaxUserValueLength || normalized.AsSpan().ContainsAny('\r', '\n') || normalized.Contains(MaskCharacter)) return false;

        ExpireIfIdle();
        lock (_gate)
        {
            if (!_userValues.Contains((kind, normalized)))
            {
                if (_userValues.Count >= MaxUserValues) return false;
                _userValues.Add((kind, normalized));
            }

            Hold();
            return true;
        }
    }

    public int UserValueCount
    {
        get { lock (_gate) return _userValues.Count; }
    }

    public bool ContainsUserValue(string rawText)
    {
        lock (_gate)
        {
            if (_userValues.Count == 0) return false;
            var text = TextNormalizer.Normalize(rawText).Text;
            return _userValues.Any(user => text.Contains(user.Value, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Adds a Protect decision for every place a user value appears. Where a detector already protects or asks about part of it, that decision stands and only the
    /// uncovered pieces holding a letter or digit are added. A category switched off does not apply to these: the user named the value.
    /// </summary>
    public IReadOnlyList<CandidatePolicyDecision> AddUserValueDecisions(string rawText, IReadOnlyList<CandidatePolicyDecision> decisions)
    {
        ArgumentNullException.ThrowIfNull(rawText);
        ArgumentNullException.ThrowIfNull(decisions);
        (UserValueKind Kind, string Value)[] users;
        lock (_gate) users = [.. _userValues];
        if (users.Length == 0) return decisions;

        var view = NormalizedView.Build(Mask(rawText));
        var taken = new bool[rawText.Length];
        foreach (var decision in decisions)
        {
            if (decision.Disposition == CandidateDisposition.Bypass) continue;
            var span = decision.Candidate.Candidate.Span;
            taken.AsSpan(span.Start, span.Length).Fill(true);
        }

        var result = new List<CandidatePolicyDecision>(decisions);
        foreach (var (kind, value) in users.OrderByDescending(user => user.Value.Length))
        {
            for (int at = view.Text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = view.Text.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            {
                AddUncovered(rawText, view.IndexMap.ToRawSpan(at, value.Length), kind, taken, result);
            }
        }

        return result;
    }

    private static void AddUncovered(string rawText, RawSpan found, UserValueKind kind, bool[] taken, List<CandidatePolicyDecision> result)
    {
        var type = kind == UserValueKind.Name ? PiiType.Name : PiiType.Address;
        int i = found.Start;
        while (i < found.End)
        {
            if (taken[i]) { i++; continue; }
            int end = i;
            while (end < found.End && !taken[end]) end++;

            int start = i;
            int stop = end;
            while (start < stop && !char.IsLetterOrDigit(rawText[start])) start++;
            while (stop > start && !char.IsLetterOrDigit(rawText[stop - 1])) stop--;
            if (stop > start)
            {
                var piece = TextNormalizer.Normalize(rawText.Substring(start, stop - start)).Text;
                var candidate = new DetectionCandidate(type, new RawSpan(start, stop - start), RiskLevel.Level2, DetectionConfidence.High, new CanonicalValue(type, piece),
                    "UserValue", DetectorId: DetectorId.Create("user.value"), Evidence: ResolutionEvidence.NotModelled, ResolutionRank: 0);
                result.Add(new CandidatePolicyDecision(new EvaluatedCandidate(candidate, TrustState.Untrusted), CandidateDisposition.Protect));
                taken.AsSpan(start, stop - start).Fill(true);
            }

            i = end;
        }
    }

    public RestorePlan Plan(string text, RestoreOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= new RestoreOptions();
        ExpireIfIdle();
        lock (_gate)
        {
            _used = _clock();
            var links = LinkPattern.Matches(text).Select(m => new RawSpan(m.Index, m.Length)).ToList();
            var code = CodeSpans(text);
            var items = new List<RestoreItem>();

            foreach (var token in AliasTokenScanner.Scan(text))
            {
                var span = new RawSpan(token.Start, token.Length);
                var status = RestoreItemStatus.Restored;
                string? value = null;
                RiskLevel? level = null;

                if (token.Session is null) status = RestoreItemStatus.Legacy;
                else if (token.Session != _session) status = RestoreItemStatus.OtherSession;
                else if (!_values.TryGetValue((token.Type, token.Number), out var known))
                    status = _notKept.Contains((token.Type, token.Number)) ? RestoreItemStatus.NotKept : RestoreItemStatus.Unknown;
                else
                {
                    value = known.Written;
                    level = known.Level;
                    if (!options.IncludeLinksAndCode && links.Any(link => link.OverlapsWith(span))) status = RestoreItemStatus.InLink;
                    else if (!options.IncludeLinksAndCode && code.Any(block => block.OverlapsWith(span))) status = RestoreItemStatus.InCode;
                    else if (!options.IncludeLevel3 && known.Level == RiskLevel.Level3) status = RestoreItemStatus.Level3Held;
                }

                items.Add(new RestoreItem(token.Start, token.Length, text.Substring(token.Start, token.Length), status, value, level));
            }

            AddStrayLetters(text, _session, items);
            items.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            return new RestorePlan(Rebuild(text, items), items.AsReadOnly());
        }
    }

    private static void AddStrayLetters(string text, string session, List<RestoreItem> items)
    {
        for (int at = text.IndexOf(session, StringComparison.Ordinal); at >= 0; at = text.IndexOf(session, at + session.Length, StringComparison.Ordinal))
        {
            var span = new RawSpan(at, session.Length);
            if (items.Any(item => new RawSpan(item.Start, item.Length).OverlapsWith(span))) continue;
            items.Add(new RestoreItem(at, session.Length, session, RestoreItemStatus.Malformed, null, null));
        }
    }

    private static string Rebuild(string text, List<RestoreItem> items)
    {
        var builder = new StringBuilder(text.Length);
        int position = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Status != RestoreItemStatus.Restored) continue;
            builder.Append(text, position, item.Start - position).Append(item.Value);
            position = item.Start + item.Length;

            // The particle belongs to the value just put back; it is read up to the next restored token.
            int limit = items.Skip(i + 1).FirstOrDefault(next => next.Status == RestoreItemStatus.Restored)?.Start ?? text.Length;
            var tail = text.Substring(position, Math.Min(limit - position, 8));
            var fitted = KoreanParticle.Fit(item.Value!, tail);
            builder.Append(fitted);
            position += tail.Length;
        }

        return builder.Append(text, position, text.Length - position).ToString();
    }

    // Fenced blocks (``` or ~~~; an unclosed one runs to the end) and, outside them, `inline` spans within one line, closed by a run of the same length.
    private static List<RawSpan> CodeSpans(string text)
    {
        var spans = new List<RawSpan>();
        int at = 0;
        while (at < text.Length)
        {
            int backticks = text.IndexOf("```", at, StringComparison.Ordinal);
            int tildes = text.IndexOf("~~~", at, StringComparison.Ordinal);
            int fence = backticks < 0 ? tildes : tildes < 0 ? backticks : Math.Min(backticks, tildes);
            AddInline(text, at, fence < 0 ? text.Length : fence, spans);
            if (fence < 0) break;

            int close = text.IndexOf(text.Substring(fence, 3), fence + 3, StringComparison.Ordinal);
            int end = close < 0 ? text.Length : close + 3;
            spans.Add(new RawSpan(fence, end - fence));
            at = end;
        }

        return spans;
    }

    private static void AddInline(string text, int from, int to, List<RawSpan> spans)
    {
        int open = -1, length = 0;
        for (int i = from; i < to; i++)
        {
            if (text[i] == '\n') { open = -1; continue; }
            if (text[i] != '`') continue;

            int run = 1;
            while (i + run < to && text[i + run] == '`') run++;
            if (open < 0) { open = i; length = run; }
            else if (run == length)
            {
                spans.Add(new RawSpan(open, i + run - open));
                open = -1;
            }

            i += run - 1;
        }
    }

    /// <summary>0.6.0: also the clipboard sequence of the empty clipboard a failed write left, 0 when there is none.</summary>
    public bool TryGetLastProtection(out string original, out string written, out uint emptiedSequence)
    {
        ExpireIfIdle();
        lock (_gate)
        {
            (original, written, emptiedSequence) = _last is { } last ? (last.Original, last.Written, last.Emptied) : (string.Empty, string.Empty, 0u);
            return _last is not null;
        }
    }

    /// <summary>0.6.0: how many sessions have ended. A decision evaluated before an end is not kept after it.</summary>
    public long Ends
    {
        get { lock (_gate) return _ends; }
    }

    /// <summary>0.6.0: a write of the kept original left the clipboard empty: the recovery is for that empty clipboard now.</summary>
    public void NoteEmptied(uint emptiedSequence)
    {
        lock (_gate)
        {
            if (_last is { } last) _last = last with { Emptied = emptiedSequence };
        }
    }

    public bool TryGetLastProtection(out string original, out string written) => TryGetLastProtection(out original, out written, out _);

    /// <summary>
    /// True when the session was over and has been ended: the idle limit or the absolute limit had passed, or the clock was set back so far that they may
    /// have. An original kept for Undo longer than <see cref="UndoLifetime"/> is dropped here too.
    /// </summary>
    public bool ExpireIfIdle()
    {
        bool ended;
        lock (_gate) ended = ExpireLocked();
        RaiseIf(ended);
        return ended;
    }

    /// <summary>What is held right now, for display. Looking is not use: it keeps nothing alive.</summary>
    public SessionSummary Describe()
    {
        bool ended;
        SessionSummary summary;
        lock (_gate)
        {
            ended = ExpireLocked();
            var now = _clock();
            TimeSpan? endsIn = null;
            if (_holdsSomething)
            {
                var idle = IdleLimit - (now - _used);
                var absolute = _absoluteLimit() - (now - _started);
                endsIn = idle < absolute ? idle : absolute;
            }

            summary = new SessionSummary(_values.Count, _notKept.Count, _userValues.Count, endsIn, _last is { } last ? UndoLifetime - (now - last.At) : null);
        }

        RaiseIf(ended);
        return summary;
    }

    public void Clear()
    {
        lock (_gate) DiscardLocked();
        Ended?.Invoke(this, EventArgs.Empty);
    }

    // Under _gate. The decision and the discard are one step: a session started meanwhile by another thread is never the one discarded.
    private bool ExpireLocked()
    {
        var now = _clock();
        if (_last is { } last && !Within(now - last.At, UndoLifetime)) _last = null;
        if (!_holdsSomething || (Within(now - _used, IdleLimit) && Within(now - _started, _absoluteLimit()))) return false;
        DiscardLocked();
        return true;
    }

    // Also false for a time that runs backwards by more than a correction: how long it has really been is then not known.
    private static bool Within(TimeSpan passed, TimeSpan limit) => passed < limit && passed > -ClockSlack;

    private void Hold()
    {
        _used = _clock();
        if (_holdsSomething) return;
        _started = _used;
        _holdsSomething = true;
    }

    private static AliasNumbering NewNumbering() => new(MaxStoredValues, MaxStoredValueLength, MaxStoredCharacters);

    private void DiscardLocked()
    {
        _ends++;
        var previous = _session;
        _numbering = NewNumbering();
        _values.Clear();
        _notKept.Clear();
        _storedCharacters = 0;
        _userValues.Clear();
        _last = null;
        _session = _letters();
        if (_session == previous) _session = SessionLetters.Next();
        _used = _clock();
        _holdsSomething = false;
    }

    private void RaiseIf(bool ended)
    {
        if (ended) Ended?.Invoke(this, EventArgs.Empty);
    }
}
