using System.Reflection;
using System.Text.RegularExpressions;
using Privon.Detection.Detectors;

namespace Privon.Detection.Tests;

// PRIVON 0.6.2, memory. The two Korean detectors of 0.6.1 built their sixteen expressions with RegexOptions.Compiled: each one is translated to IL and compiled
// when it first runs, and that code stays for the life of the process. The country packs stopped doing this in 0.4.7 (their *RegexStartupTests); this is the
// same guard for two detectors every copied text goes through. One stays compiled on purpose: the address value, which interpreted is about 2.3 times slower
// on repeated short address labels, past the five seconds the long-input tests allow. That input is near five seconds even compiled (as in 0.6.1), so it is not
// one of their cases. The fields are read by reflection, since Privon.Detection shows its internals to no test.
public sealed class KoreanDetectorRegexStartupTests
{
    [Theory]
    [InlineData(typeof(KoreanNameDetector), 10, "")]
    [InlineData(typeof(KoreanAddressDetector), 6, "Value")]
    public void Only_the_named_expression_of_the_detector_is_compiled_to_IL(Type detector, int expressionsAtLeast, string compiled)
    {
        var expressions = detector.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(field => field.FieldType == typeof(Regex))
            .Select(field => (field.Name, Regex: (Regex)field.GetValue(null)!))
            .ToList();

        // the guard must not pass because it no longer finds the expressions
        Assert.True(expressions.Count >= expressionsAtLeast, $"{detector.Name}: found {expressions.Count} expressions");
        Assert.Equal(
            compiled.Split(',', StringSplitOptions.RemoveEmptyEntries),
            expressions.Where(e => (e.Regex.Options & RegexOptions.Compiled) != 0).Select(e => e.Name));
    }
}
