using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

/// <summary>0.6.0 (docs/lifetime.md §8). Reads back what Windows accepted for this test process; no failure is provoked and no dump is made.</summary>
public class ErrorReportingTests
{
    [Fact]
    public void TheHeapIsLeftOutOfErrorReports()
    {
        Assert.True(ErrorReporting.ExcludeHeapFromReports());
        Assert.NotEqual(0u, ErrorReporting.CurrentFlags() & ErrorReporting.NoHeap);
    }
}
