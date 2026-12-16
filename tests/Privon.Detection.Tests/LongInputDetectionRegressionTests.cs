using System.Diagnostics;
using Privon.Core;
using Privon.Detection;

namespace Privon.Detection.Tests;

/// <summary>
/// 0.4.4 operations: a regression guard for the 0.4.3 long-input defect (G1-4), run by the required CI on every pull request. SYNTHETIC input only.
///
/// What it guards, from the contract rather than from the output of the candidate:
///   * A long run of text without spaces is scanned in bounded time by the default pipeline. The bound is the same five seconds as the product's worker
///     stop timeout (a scan longer than that made a pending exit fail); it separates linear from quadratic and is not a speed target. 20,000 characters
///     took about 12 seconds before the fix.
///   * What follows the long run is still found, at its exact span. This is the detector-level half of "the next copy is protected": the coordinator half
///     (follow-up protection, stale write, Verified, clean exit) is LongInputCoordinatorTests in the App tests.
/// The sizes 20,000 / 50,000 / 100,000 are the representative inputs of the operating rules; they are not release numbers.
/// </summary>
public sealed class LongInputDetectionRegressionTests
{
    private const string Phone = "010-1234-5678";
    private const string Mail = "user@example.com";

    public static TheoryData<int, string> Runs()
    {
        var data = new TheoryData<int, string>();
        foreach (var size in new[] { 20_000, 50_000, 100_000 })
        {
            foreach (var shape in new[] { "letters", "digits", "pix-prefix", "dotted" }) data.Add(size, shape);
        }
        return data;
    }

    private static string Run(int size, string shape) => shape switch
    {
        "letters" => new string('a', size),
        "digits" => new string('1', size),
        "pix-prefix" => string.Concat(Enumerable.Repeat("000201", size / 6)),
        "dotted" => string.Concat(Enumerable.Repeat("a.", size / 2)),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
    };

    [Theory]
    [MemberData(nameof(Runs))]
    public void What_follows_a_long_run_is_found_at_its_exact_span_in_bounded_time(int size, string shape)
    {
        var prefix = Run(size, shape) + " tel ";
        var text = prefix + Phone + " " + Mail;
        var phoneStart = prefix.Length;
        var mailStart = phoneStart + Phone.Length + 1;

        var watch = Stopwatch.StartNew();
        var result = DetectionPipeline.CreateDefault().Detect(text);
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{shape} {size}: {watch.Elapsed}");
        // Exact spans, not "covers": what is replaced must be the number and the address, no more (the label "tel" and the long run stay in the text)
        // and no less. A span that grew into the run or the label would replace text that is not personal data.
        var phone = Assert.Single(result.Candidates, c => c.PiiType == PiiType.Phone);
        Assert.Equal(phoneStart, phone.Span.Start);
        Assert.Equal(phoneStart + Phone.Length, phone.Span.End);
        var mail = Assert.Single(result.Candidates, c => c.PiiType == PiiType.Email);
        Assert.Equal(mailStart, mail.Span.Start);
        Assert.Equal(mailStart + Mail.Length, mail.Span.End);
    }

    [Theory]
    [InlineData(20_000)]
    [InlineData(100_000)]
    public void A_long_run_alone_yields_no_address_candidate(int size)
    {
        var result = DetectionPipeline.CreateDefault().Detect(new string('a', size));
        Assert.DoesNotContain(result.Candidates, c => c.PiiType == PiiType.Email);
    }
}
