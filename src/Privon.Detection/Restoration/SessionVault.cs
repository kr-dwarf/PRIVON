using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Detection.Restoration;

public enum UserValueKind { Name, Address }

/// <summary>
/// Everything one PRIVON session remembers so that a replacement can be taken back (docs/restoration.md §2): the numbers, the letters, the written form of each value
/// that reached the clipboard, the last protected text and the values the user added. MEMORY ONLY -- nothing here is written to disk, a log or a notification.
/// The session ends on <see cref="Clear"/> or after <see cref="IdleLimit"/> without use; the next use starts another with new letters and numbers from 1.
/// Thread-safe. No method raises <see cref="Ended"/> while holding the lock.
/// </summary>
public sealed class SessionVault
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromHours(4);
    public const int MinUserValueLength = 2;
    public const int MaxUserValueLength = 100;
    private const char MaskCharacter = '\u00A4';

    private static readonly Regex LinkPattern = new(@"(?:https?://|www\.)[^\s<>""'`]*|\]\([^)\s]*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _letters;

    private AliasNumbering _numbering = new();
    private readonly Dictionary<(PiiType Type, int Number), (string Written, RiskLevel Level)> _values = [];
    private readonly List<(UserValueKind Kind, string Value)> _userValues = [];
    private (string Original, string Written)? _last;
    private string _session;
    private DateTimeOffset _used;
    private bool _holdsSomething;

    public SessionVault() : this(static () => DateTimeOffset.UtcNow, SessionLetters.Next) { }

    public SessionVault(Func<DateTimeOffset> clock, Func<string> letters)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(letters);
        _clock = clock;
        _letters = letters;
        _session = letters();
        _used = clock();
    }

    /// <summary>Raised after a session ends, so copies already placed on the clipboard can be taken back.</summary>
    public event EventHandler? Ended;

    public AliasMap CreateAliasMap(ReplacementLanguage language)
    {
        ExpireIfIdle();
        lock (_gate)
        {
            _used = _clock();
            _holdsSomething = true;
            return new AliasMap(_numbering, language, _session);
        }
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
                if (token.Session != _session || !_numbering.IsIssued(token.Type, token.Number)) continue;
                masked ??= rawText.ToCharArray();
                masked.AsSpan(token.Start, token.Length).Fill(MaskCharacter);
            }

            return masked is null ? rawText : new string(masked);
        }
    }

    /// <summary>Call only after the protected text is confirmed on the clipboard: only those tokens can be restored.</summary>
    public void Remember(string rawText, IReadOnlyList<AliasAssignment> assignments)
    {
        ArgumentNullException.ThrowIfNull(rawText);
        ArgumentNullException.ThrowIfNull(assignments);
        lock (_gate)
        {
            _used = _clock();
            foreach (var assignment in assignments)
            {
                if (assignment.Alias is not { } alias || alias.Session != _session) continue;
                var candidate = assignment.Decision.Candidate.Candidate;
                var key = (alias.PiiType, alias.Number);
                var level = candidate.RiskLevel;
                if (_values.TryGetValue(key, out var known))
                    _values[key] = (known.Written, level > known.Level ? level : known.Level);
                else
                    _values[key] = (rawText.Substring(candidate.Span.Start, candidate.Span.Length), level);
                _holdsSomething = true;
            }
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
            _used = _clock();
            _holdsSomething = true;
            if (!_userValues.Contains((kind, normalized))) _userValues.Add((kind, normalized));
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
                else if (!_values.TryGetValue((token.Type, token.Number), out var known)) status = RestoreItemStatus.Unknown;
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

    // Fenced blocks (an unclosed one runs to the end) and, outside them, `inline` spans within one line.
    private static List<RawSpan> CodeSpans(string text)
    {
        var spans = new List<RawSpan>();
        int at = 0;
        while (at < text.Length)
        {
            int fence = text.IndexOf("```", at, StringComparison.Ordinal);
            AddInline(text, at, fence < 0 ? text.Length : fence, spans);
            if (fence < 0) break;

            int close = text.IndexOf("```", fence + 3, StringComparison.Ordinal);
            int end = close < 0 ? text.Length : close + 3;
            spans.Add(new RawSpan(fence, end - fence));
            at = end;
        }

        return spans;
    }

    private static void AddInline(string text, int from, int to, List<RawSpan> spans)
    {
        int open = -1;
        for (int i = from; i < to; i++)
        {
            if (text[i] == '\n') open = -1;
            else if (text[i] == '`')
            {
                if (open < 0) open = i;
                else
                {
                    spans.Add(new RawSpan(open, i + 1 - open));
                    open = -1;
                }
            }
        }
    }

    public void SetLastProtection(string original, string written)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(written);
        lock (_gate)
        {
            _used = _clock();
            _last = (original, written);
            _holdsSomething = true;
        }
    }

    public bool TryGetLastProtection(out string original, out string written)
    {
        ExpireIfIdle();
        lock (_gate)
        {
            (original, written) = _last is { } last ? last : (string.Empty, string.Empty);
            return _last is not null;
        }
    }

    /// <summary>True when the idle limit had passed and the session was ended.</summary>
    public bool ExpireIfIdle()
    {
        lock (_gate)
        {
            if (!_holdsSomething || _clock() - _used < IdleLimit) return false;
        }

        Clear();
        return true;
    }

    public void Clear()
    {
        lock (_gate)
        {
            var previous = _session;
            _numbering = new AliasNumbering();
            _values.Clear();
            _userValues.Clear();
            _last = null;
            _session = _letters();
            if (_session == previous) _session = SessionLetters.Next();
            _used = _clock();
            _holdsSomething = false;
        }

        Ended?.Invoke(this, EventArgs.Empty);
    }
}
