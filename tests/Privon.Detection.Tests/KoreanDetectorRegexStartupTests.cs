using System.Reflection;
using System.Text.RegularExpressions;
using Privon.Detection.Detectors;

namespace Privon.Detection.Tests;

// PRIVON 0.6.2, memory. The two Korean detectors of 0.6.1 built their sixteen expressions with RegexOptions.Compiled: each one is translated to IL and compiled
// when it first runs, and that code stays for the life of the process. The country packs stopped doing this in 0.4.7 (their *RegexStartupTests); this is the
// same guard for two detectors every copied text goes through. The fields are read by reflection, since Privon.Detection shows its internals to no test.
public sealed class KoreanDetectorRegexStartupTests
{
    [Theory]
    [InlineData(typeof(KoreanNameDetector), 10)]
    [InlineData(typeof(KoreanAddressDetector), 6)]
    public void No_expression_of_the_detector_is_compiled_to_IL(Type detector, int expressionsAtLeast)
    {
        var expressions = detector.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(field => field.FieldType == typeof(Regex))
            .Select(field => (field.Name, Regex: (Regex)field.GetValue(null)!))
            .ToList();

        // the guard must not pass because it no longer finds the expressions
        Assert.True(expressions.Count >= expressionsAtLeast, $"{detector.Name}: found {expressions.Count} expressions");
        Assert.Empty(expressions.Where(e => (e.Regex.Options & RegexOptions.Compiled) != 0).Select(e => e.Name));
    }
}
