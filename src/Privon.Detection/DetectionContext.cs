namespace Privon.Detection;

/// <summary>
/// Carrier passed to each detector. Intentionally minimal for Phase 2A -- just the
/// normalized view detectors scan against. Context-boost inputs (surrounding PII signals,
/// combination-risk scoring) are added in a later phase once more than one detector exists.
/// </summary>
public sealed class DetectionContext
{
    public NormalizedView View { get; }

    public DetectionContext(NormalizedView view)
    {
        View = view ?? throw new ArgumentNullException(nameof(view));
    }

    private DetectionContext? _withoutZeroWidth;
    private RawIndexMap? _withoutZeroWidthMap;
    private bool _zeroWidthLooked;

    /// <summary>
    /// PRIVON 0.4.9 -- for the detectors that read the raw text (the country packs). A zero-width character is not part of what the user reads, so <paramref name="scan"/>
    /// also runs over the text without them, and what it finds is reported at the positions of the original text (the invisible characters inside a value are part of it).
    /// What the text as written yields is kept where it overlaps nothing of that: removing a character can also glue a value to what follows it. A text without
    /// zero-width characters is scanned once, exactly as before.
    /// </summary>
    public IReadOnlyList<T> ReadWithoutZeroWidth<T>(Func<DetectionContext, IReadOnlyList<T>> scan, Func<T, RawSpan> spanOf, Func<T, RawSpan, T> withSpan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(spanOf);
        ArgumentNullException.ThrowIfNull(withSpan);

        var asWritten = scan(this);
        var reading = WithoutZeroWidth();
        if (reading is null) return asWritten;

        var result = new List<T>();
        foreach (var found in scan(reading))
        {
            var span = spanOf(found);
            result.Add(withSpan(found, _withoutZeroWidthMap!.ToRawSpan(span.Start, span.Length)));
        }

        int read = result.Count;
        foreach (var found in asWritten)
        {
            var span = spanOf(found);
            bool overlaps = false;
            for (int i = 0; i < read && !overlaps; i++) overlaps = spanOf(result[i]).OverlapsWith(span);
            if (!overlaps) result.Add(found);
        }

        return result;
    }

    /// <summary><see cref="ReadWithoutZeroWidth{T}"/> for detection candidates.</summary>
    public IReadOnlyList<DetectionCandidate> ReadWithoutZeroWidth(Func<DetectionContext, IReadOnlyList<DetectionCandidate>> scan) =>
        ReadWithoutZeroWidth(scan, static candidate => candidate.Span, static (candidate, span) => candidate with { Span = span });

    // Built once per context: every detector of a scan reads the same one, so the per-context e-mail cache is shared too.
    private DetectionContext? WithoutZeroWidth()
    {
        if (_zeroWidthLooked) return _withoutZeroWidth;

        string raw = View.RawText;
        var kept = new List<int>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (!TextNormalizer.IsZeroWidth(raw[i])) kept.Add(i);
        }

        if (kept.Count < raw.Length && kept.Count > 0)
        {
            var text = string.Create(kept.Count, (raw, kept), static (span, state) =>
            {
                for (int i = 0; i < span.Length; i++) span[i] = state.raw[state.kept[i]];
            });
            _withoutZeroWidthMap = new RawIndexMap([.. kept]);
            _withoutZeroWidth = new DetectionContext(NormalizedView.Build(text));
        }

        _zeroWidthLooked = true;
        return _withoutZeroWidth;
    }
}
