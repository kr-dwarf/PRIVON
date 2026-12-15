using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.Detection.Tests;

/// <summary>
/// 0.4.3 (G1-4): the three address patterns run in linear time, and what they detect did not change. SYNTHETIC input only.
///
/// The reference below RESTATES the detector as it was before (the same three patterns on the backtracking engine and the same boundary rule), independently of the
/// production code, so a later change to either side shows up as a difference.
/// </summary>
public sealed class EmailLinearTimeTests
{
    private const string LocalPart = @"[A-Za-z0-9_+-]+(?:\.[A-Za-z0-9_+-]+)*";
    private const string DomainLabel = @"[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?";
    private const string Tld = @"[A-Za-z]{2,}";
    private const string DotOrMarker = @"\s*(?:\.|\(\s*dot\s*\))\s*";
    private const string AtWordMarker = @"(?:\(\s*at\s*\)|\[\s*at\s*\])";

    private static readonly Regex Standard = new($@"(?<local>{LocalPart})@(?<domain>{DomainLabel}(?:\.{DomainLabel})*\.{Tld})");

    private static readonly Regex ObfuscatedAt = new(
        $@"(?<local>{LocalPart})\s*{AtWordMarker}\s*(?<domain>{DomainLabel}(?:{DotOrMarker}{DomainLabel})*{DotOrMarker}{Tld})", RegexOptions.IgnoreCase);

    private static readonly Regex ObfuscatedDot = new(
        $@"(?<local>{LocalPart})@(?<domain>{DomainLabel}(?:{DotOrMarker}{DomainLabel})*{DotOrMarker}{Tld})", RegexOptions.IgnoreCase);

    private static IEnumerable<(int Start, int Length, string Canonical, DetectionConfidence Confidence)> Reference(string text)
    {
        static bool Clean(string t, Match m)
        {
            if (m.Index > 0 && (char.IsAsciiLetterOrDigit(t[m.Index - 1]) || t[m.Index - 1] is '_' or '+' or '-' or '.' or '@')) return false;
            int end = m.Index + m.Length;
            return !(end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] is '-' or '@'));
        }

        var view = NormalizedView.Build(text);
        foreach (var (pattern, confidence, needsMarker) in new[] { (Standard, DetectionConfidence.High, false), (ObfuscatedAt, DetectionConfidence.Medium, false), (ObfuscatedDot, DetectionConfidence.Medium, true) })
        {
            foreach (Match m in pattern.Matches(view.Text))
            {
                if (needsMarker && !Regex.IsMatch(m.Groups["domain"].Value, @"\(\s*dot\s*\)", RegexOptions.IgnoreCase)) continue;
                if (!Clean(view.Text, m)) continue;
                var span = view.IndexMap.ToRawSpan(m.Index, m.Length);
                string domain = Regex.Replace(m.Groups["domain"].Value, @"\s*(?:\.|\(\s*dot\s*\))\s*", ".", RegexOptions.IgnoreCase);
                yield return (span.Start, span.Length, (m.Groups["local"].Value + "@" + domain).ToLowerInvariant(), confidence);
            }
        }
    }

    private static IEnumerable<(int Start, int Length, string Canonical, DetectionConfidence Confidence)> Detected(string text) =>
        new EmailDetector().Detect(new DetectionContext(NormalizedView.Build(text)))
            .Select(c => (c.Span.Start, c.Span.Length, c.Canonical!.Value.Value, c.Confidence));

    [Theory]
    [InlineData("user@example.com")]
    [InlineData("first.last@example.co.kr, user+tag@example.net.")]
    [InlineData("user(at)example.com / user [at] example (dot) com")]
    [InlineData("user@example(dot)com")]
    [InlineData("user..name@example.com")]
    [InlineData("x (at) y (dot) com (at) z.com")]
    [InlineData("23com (at) 23.comİ1 (at) co.com . ,bc")]     // inputs a left-boundary variant of the patterns would have lost a match on
    [InlineData("+@@K@b.codotİ_@b.co")]
    [InlineData("1 . )@_a@b.coKİ1@b.co+")]
    public void The_linear_engine_detects_exactly_what_the_patterns_detected_before(string text) =>
        Assert.Equal(Reference(text).ToList(), Detected(text).ToList());

    [Fact]
    public void Detection_is_identical_on_colliding_token_soup()
    {
        string[] tokens =
        [
            "a", "bc", "x", "com", "co", "K", "K", "İ", "ı", "é", "한", "１", "1", "23", ".", "..", "@", "(dot)", "(at)", "[at]", " (dot) ", " (at) ", " [at] ", " ", "  ",
            " ", "\t", "-", "_", "+", "\n", ",", "(", ")", "dot", "at", "DOT", "AT", "a@", "@b.co", ".com", "(dot)com", " . ", "@@", ".co.kr",
        ];
        var random = new Random(20261215);
        int found = 0;
        for (int n = 0; n < 40_000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(3, 24)).Select(_ => tokens[random.Next(tokens.Length)]));
            var expected = Reference(text).ToList();
            found += expected.Count;
            Assert.Equal(expected, Detected(text).ToList());
        }

        Assert.True(found > 1_000, found.ToString());       // the comparison is not vacuous
    }

    // A structural guard: an address pattern added or changed without the linear engine would bring the delay back.
    [Fact]
    public void Every_address_pattern_runs_on_the_linear_engine()
    {
        var patterns = typeof(EmailDetector).GetFields(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Regex) && f.Name.EndsWith("Pattern", StringComparison.Ordinal)).Select(f => (Regex)f.GetValue(null)!).ToList();

        Assert.Equal(3, patterns.Count);
        Assert.All(patterns, p => Assert.True(p.Options.HasFlag(RegexOptions.NonBacktracking)));
    }

    public static TheoryData<string> LongRuns() =>
    [
        new string('a', 100_000),
        new string('1', 100_000),
        new string('İ', 100_000),
        new string('K', 100_000),
        string.Concat(Enumerable.Repeat("000201", 16_666)),
        string.Concat(Enumerable.Repeat("a..", 33_000)),
        "x@" + string.Concat(Enumerable.Repeat("a.", 50_000)),
        "a" + string.Concat(Enumerable.Repeat(" (at) a", 14_000)),
    ];

    // 20,000 characters of one run took about 12 seconds before. The bound is generous on purpose: it separates linear from quadratic, not fast from slow.
    [Theory]
    [MemberData(nameof(LongRuns))]
    public void A_long_unbroken_run_is_scanned_in_bounded_time(string text)
    {
        var watch = Stopwatch.StartNew();
        DetectionPipeline.CreateDefault().Detect(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }
}
