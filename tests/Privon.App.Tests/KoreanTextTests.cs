using System.Text.RegularExpressions;
using Privon.App;

namespace Privon.App.Tests;

// 0.5.0 (docs/restoration.md §11) -- every sentence the settings window, the status line, the Japan line and the startup entry can show has Korean text.
public sealed class KoreanTextTests
{
    private static string Source(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Privon.App"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "src", "Privon.App", file));
    }

    [Theory]
    [InlineData("SettingsWindow.cs")]
    [InlineData("ProtectionStatusPresenter.cs")]
    [InlineData("JapanReadiness.cs")]
    [InlineData("AutoStartPresentation.cs")]
    [InlineData("SettingsCoordinator.cs")]
    public void EverySentenceHasKorean(string file)
    {
        var code = string.Join('\n', Source(file).Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        var missing = Regex.Matches(code, "\"((?:[^\"\\\\\\n]|\\\\.)*)\"")
            .Select(match => match.Groups[1].Value.Replace("\\n", "\n").Replace("\\'", "'"))
            .Where(text => !text.Contains('{') && Regex.Matches(text, "[A-Za-z]{2,} ").Count >= 3)
            .Where(text => !text.StartsWith("Start has already", StringComparison.Ordinal) && !text.Contains("instance", StringComparison.Ordinal))
            .Where(text => KoreanText.ToKorean(text) == text)
            .ToList();

        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Fact]
    public void ToolTipsStayWithinTheTrayLimit_AndUnknownTextIsUnchanged()
    {
        foreach (Match match in Regex.Matches(Source("ProtectionStatusPresenter.cs"), "\"(PRIVON — [^\"]*)\""))
            Assert.True(KoreanText.ToKorean(match.Groups[1].Value).Length <= ProtectionStatusPresenter.MaxTooltipLength, match.Groups[1].Value);
        Assert.Equal("synthetic unknown text", KoreanText.ToKorean("synthetic unknown text"));
    }
}
