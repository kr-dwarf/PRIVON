using System.Text.RegularExpressions;
using Privon.CaProductIntegration;

namespace Privon.CaProductIntegration.Tests;

// PRIVON 0.4.7 (COMMON-WP01), first-protection delay. The pack's regular expressions are built when the pack is first used (the first scan after a country is switched on or the app
// starts). Built with RegexOptions.Compiled each one is translated to IL at that moment: about 0.3-5 s of CPU per pack on a development machine (13.6 s CPU for all seven), which is what a
// user waits for at the first protection. The interpreter builds in microseconds and scans a few times slower, which clipboard-sized text does not notice (see docs/release-gate.md, 0.4.7).
public sealed class CaRegexStartupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APackExpression_IsNotCompiledToILAtFirstUse(bool ignoreCase)
    {
        var regex = CaPatterns.Make("[0-9]{3}[ ]x", ignoreCase);
        Assert.Equal(RegexOptions.None, regex.Options & RegexOptions.Compiled);
        Assert.NotEqual(Timeout.InfiniteTimeSpan, regex.MatchTimeout);        // the match timeout (fail-closed on a runaway expression) stays
        Assert.True(regex.IsMatch("123 x"));
    }
}
