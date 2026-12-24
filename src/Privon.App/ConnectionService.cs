using System.IO;
using Privon.Connect;
using Privon.Detection;
using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>The app's side of the connections (docs/app-connections.md): one scanner -- the running PRIVON's own -- for the file copy, the export
/// and the Claude Code hook. Connector scans run one at a time and never take the clipboard's operation gate.</summary>
internal sealed class ConnectionService(
    SensitiveScanner scanner,
    Func<ReplacementLanguage> language,
    IWorkspaceFiles files,
    CopyRecordStore records,
    ClaudeSettingsFile claude,
    string? executablePath)
{
    private readonly object _scanGate = new();

    private IReadOnlyList<CandidatePolicyDecision> Scan(string text)
    {
        lock (_scanGate) return scanner(text);
    }

    public IReadOnlyList<CopyManifest> Copies() => records.LoadAll();

    private IReadOnlyList<string> KnownRoots() => [.. records.LoadAll().SelectMany(m => new[] { m.CopyRoot, m.SourceRoot })];

    public CopyResult CreateCopy(string source, string destination)
    {
        var result = ProtectedCopy.Create(files, source, destination, Scan, language(), SessionLetters.Next(), Guid.NewGuid().ToString("N"), KnownRoots());
        if (result.Manifest is { } manifest)
        {
            try
            {
                records.Save(manifest);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                // without its record the copy could never be exported: it is not left behind looking usable
                int left = 0;
                foreach (var path in result.Written)
                {
                    try { files.DeleteFile(path); }
                    catch (IOException) { left++; }
                    catch (UnauthorizedAccessException) { left++; }
                }

                return new CopyResult(CopyFailure.WriteFailed, null, 0, 0, result.Skipped) { NotRemoved = left };
            }
        }

        return result;
    }

    public ExportResult Export(CopyManifest manifest, string destination, ExportOptions options) =>
        ProtectedExport.Run(files, manifest, destination, options, KnownRoots());

    public ClaudeConnection ClaudeState()
    {
        if (executablePath is null) return ClaudeConnection.Unreadable;
        try { return ClaudeSettings.Inspect(claude.Read(), executablePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ClaudeConnection.Unreadable; }
    }

    public string ClaudeSettingsPath => claude.FilePath;

    public bool ConnectClaude() => ChangeClaude(json => executablePath is null ? null : ClaudeSettings.Connect(json, executablePath));

    public bool DisconnectClaude() => ChangeClaude(ClaudeSettings.Disconnect);

    private bool ChangeClaude(Func<string?, string?> change)
    {
        try
        {
            if (change(claude.Read()) is not { } json) return false;
            claude.Write(json);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public HookAnswer AnswerHook(string input)
    {
        try
        {
            var texts = new HookTexts(
                SensitivePrompt: Ui.T("PRIVON: this prompt holds a value to protect, so it was not sent. Remove it or paste the protected text.",
                    "PRIVON: 보호할 값이 있어 보내지 않았습니다. 값을 지우거나 보호된 글을 붙여 주세요."),
                SensitiveFile: Ui.T("PRIVON: this file holds a value to protect. Work in a protected copy made with PRIVON.",
                    "PRIVON: 보호할 값이 있는 파일입니다. PRIVON에서 만든 보호 사본에서 작업하세요."),
                UnverifiableFile: Ui.T("PRIVON: this file cannot be checked (not text, or too large), so it was not opened.",
                    "PRIVON: 확인할 수 없는 파일(글이 아니거나 너무 큼)이라 열지 않았습니다."),
                TokenOutsideCopy: Ui.T("PRIVON: placeholders are only written inside a protected copy. Export the copy with PRIVON to put values back.",
                    "PRIVON: 표시는 보호 사본 안에만 씁니다. 값을 되돌리려면 PRIVON에서 사본을 내보내세요."),
                SettingsChange: Ui.T("PRIVON: Claude Code settings are not changed while PRIVON is connected.",
                    "PRIVON: 연결 중에는 Claude Code 설정을 바꾸지 않습니다."),
                CannotCheck: Ui.T("PRIVON: this could not be checked, so it was blocked.", "PRIVON: 확인할 수 없어 막았습니다."));
            var copies = records.LoadAll().Select(m => m.CopyRoot).ToList();
            return new ClaudeCodeHook(files, Scan, () => copies, texts, claude.FilePath).Handle(input);
        }
        catch (Exception)
        {
            return HookAnswer.Blocked(Ui.T("PRIVON: this could not be checked, so it was blocked.", "PRIVON: 확인할 수 없어 막았습니다."));
        }
    }
}
