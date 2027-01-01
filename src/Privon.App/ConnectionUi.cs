using System.Windows;
using System.Windows.Controls;
using Privon.Connect;

namespace Privon.App;

internal interface IConnectionTraySurface
{
    event EventHandler? ProtectedCopyRequested;

    event EventHandler? ExportRequested;

    event EventHandler? ClaudeConnectionRequested;
}

internal interface IConnectionDialogs
{
    string? PickFolder(string title);

    bool Confirm(string message);

    void Show(string message, bool warning);

    /// <summary>Null when the user cancels. Both choices start off every time.</summary>
    ExportOptions? AskExportOptions();
}

/// <summary>The wording of the connection results. Counts and kinds only -- never a value.</summary>
internal static class ConnectionText
{
    // a file that stayed may be another program's by now, so the user is asked to look, not to delete
    private static string Left(int files) => files == 0 ? "" : "\n" + Ui.T(
        $"{files} file(s) were left in that folder: they could not be removed, or PRIVON cannot confirm they are the ones it wrote. Check the folder yourself.",
        $"파일 {files}개가 그 폴더에 남았습니다. 지우지 못했거나 PRIVON이 만든 파일인지 확인할 수 없습니다. 폴더를 직접 확인하세요.");

    public static string Copy(CopyResult result)
    {
        if (result.NotRemoved > 0 && !result.Succeeded)
            return Ui.T("The protected copy could not be completed. Nothing should be used from it.", "보호 사본을 끝내지 못했습니다. 그 폴더는 쓰지 마세요.") + Left(result.NotRemoved);
        if (!result.Succeeded)
        {
            return result.Failure switch
            {
                CopyFailure.FolderNotAllowed => Ui.T("That folder cannot be used: choose a folder on this computer's own drives (not a network or subst drive), outside the original and outside other copies, with no links on the way.",
                    "그 폴더는 쓸 수 없습니다. 원본과 다른 사본 바깥에서, 이 컴퓨터의 드라이브에 있는 폴더를 고르세요(네트워크·subst 드라이브와 링크는 쓸 수 없습니다)."),
                CopyFailure.DestinationNotEmpty => Ui.T("Choose an empty folder for the copy.", "사본은 빈 폴더에 만드세요."),
                CopyFailure.TooManyFiles => Ui.T("The folder is too large (more than 5,000 files or 200 MB). No copy was made.", "폴더가 너무 큽니다(파일 5,000개 또는 200MB 초과). 사본을 만들지 않았습니다."),
                _ => Ui.T("The protected copy could not be completed and was removed. Nothing should be used from it.", "보호 사본을 끝내지 못해 지웠습니다. 그 폴더는 쓰지 마세요."),
            };
        }

        var skipped = result.Skipped.Values.Sum();
        var text = Ui.T($"Protected copy made: {result.FilesCopied} files, {result.ValuesReplaced} values replaced.",
            $"보호 사본을 만들었습니다: 파일 {result.FilesCopied}개, 값 {result.ValuesReplaced}곳을 표시로 바꿈.");
        if (skipped > 0)
        {
            text += "\n" + Ui.T($"Left out because they could not be checked: {skipped} (not text, too large, links, history or settings folders, names Windows reserves, or names that hold a value).",
                $"확인할 수 없어 뺀 항목: {skipped}개(글이 아님, 너무 큼, 링크, 이력·설정 폴더, Windows 예약 이름, 이름에 값이 있음).");
        }

        return text + "\n\n" + Ui.T("Point the AI tool at the copy only. Values the detectors do not find are still in it.",
            "AI 도구는 사본에서만 쓰세요. 검출기가 찾지 못하는 값은 사본에도 남아 있습니다.");
    }

    public static string Export(ExportResult result)
    {
        if (result.NotRemoved > 0)
        {
            return Ui.T("The export failed, and files that may hold your values were not all removed.",
                "내보내기에 실패했고 원래 값이 들었을 수 있는 파일이 남았습니다.") + Left(result.NotRemoved);
        }

        if (!result.Succeeded)
        {
            return result.Failure switch
            {
                ExportFailure.CopyMissing => Ui.T("The protected copy was not found.", "보호 사본을 찾을 수 없습니다."),
                ExportFailure.FolderNotAllowed => Ui.T("Choose a folder on this computer's own drives (not a network or subst drive), outside every protected copy and original, with no links on the way.",
                    "모든 사본과 원본 바깥에서, 이 컴퓨터의 드라이브에 있는 폴더를 고르세요(네트워크·subst 드라이브와 링크는 쓸 수 없습니다)."),
                ExportFailure.DestinationNotEmpty => Ui.T("Choose an empty folder for the export.", "내보내기는 빈 폴더에 하세요."),
                ExportFailure.TooManyFiles => Ui.T("The copy is too large to export (more than 5,000 files or 200 MB). Nothing was exported.",
                    "사본이 너무 커서 내보낼 수 없습니다(파일 5,000개 또는 200MB 초과). 내보낸 것이 없습니다."),
                _ => Ui.T("The export could not be completed and its files were removed.", "내보내기를 끝내지 못해 만든 파일을 지웠습니다."),
            };
        }

        var text = Ui.T($"Exported {result.FilesWritten} files, {result.Restored} values put back.", $"파일 {result.FilesWritten}개를 내보냈고 값 {result.Restored}곳을 되돌렸습니다.");
        // 0.6.0 (docs/lifetime.md §7): said at once, because nothing takes these files back.
        if (result.Restored > 0) text += "\n" + Ui.T("The exported folder holds original values. PRIVON does not delete it later.", "내보낸 폴더에는 원래 값이 들어 있습니다. PRIVON은 나중에 지우지 않습니다.");
        if (result.LeftLevel3 > 0) text += "\n" + Ui.T($"Left as placeholders (highest sensitivity): {result.LeftLevel3}.", $"가장 민감한 값이라 표시로 남김: {result.LeftLevel3}곳.");
        if (result.LeftInLinks > 0) text += "\n" + Ui.T($"Left as placeholders (inside links): {result.LeftInLinks}.", $"링크 안이라 표시로 남김: {result.LeftInLinks}곳.");
        if (result.LeftSourceChanged > 0) text += "\n" + Ui.T($"Left as placeholders because the original file changed or is gone: {result.LeftSourceChanged}.", $"원본 파일이 바뀌었거나 없어 표시로 남김: {result.LeftSourceChanged}곳.");
        if (result.LeftUnknown > 0) text += "\n" + Ui.T($"Placeholders this copy does not know: {result.LeftUnknown}.", $"이 사본에 없는 표시: {result.LeftUnknown}곳.");
        return text;
    }

    public static string ConnectQuestion(string settingsPath) => Ui.T(
        $"Connect Claude Code to PRIVON?\n\nPRIVON adds two hooks to {settingsPath} (the file as it was is kept beside it).\n\nMeant to block: prompts and @files that hold a value or cannot be checked, attachments that Claude Code shows to the hook, and the Read, Grep, Write and Edit tools on files with values.\nNOT protected: output of shell commands, MCP and web tools, skills and other tools that run commands, files Claude Code loads by itself (CLAUDE.md, memory, git). Claude Code 2.1.299 and earlier did not show the hook documents or pictures attached to a message sent by a program, so they were sent as they are. 2.1.352 and 2.1.358 blocked them in the same test, but checking of attachments is not guaranteed: do not rely on it.\nTried only with a test version of the hook and a stand-in model on a build server, not with this PRIVON.exe or on this computer: prompts, @files, Read, Grep, writing a placeholder, Edit, one command each in Bash and PowerShell, attachments, a failing hook. NotebookEdit was seen only up to 2.1.299, which is no longer supported. MultiEdit and pasting a picture into the interactive screen have not been tried.\nNeeds Claude Code 2.1.352 or later. Versions other than 2.1.352 and 2.1.358 have not been tried and are not guaranteed.\nWhile connected, PRIVON must be running or every checked action is blocked. Disconnect before going back to an older PRIVON.\nA blocked prompt can still be kept in Claude Code's own history.",
        $"Claude Code를 PRIVON에 연결할까요?\n\n{settingsPath}에 훅 두 개를 더합니다(고치기 전 파일은 옆에 남깁니다).\n\n막도록 만든 것: 보호할 값이 있거나 확인할 수 없는 입력·@파일, Claude Code가 훅에 보여 주는 첨부, 값이 있는 파일에 대한 Read·Grep·Write·Edit.\n보호되지 않는 것: 셸 명령 출력, MCP·웹 도구, 스킬 등 명령을 실행하는 다른 도구, Claude Code가 스스로 읽는 파일(CLAUDE.md, 메모리, git). Claude Code 2.1.299 이하는 프로그램이 보낸 메시지의 첨부 문서·그림을 훅에 보여 주지 않아 그대로 전송됐습니다. 2.1.352와 2.1.358은 같은 시험에서 차단했지만 첨부 검사는 보장하지 않으니 의존하지 마세요.\n빌드 서버에서 시험용 훅과 모의 모델로만 시험했으며, 이 PRIVON.exe나 이 컴퓨터에서는 확인하지 않았습니다. 시험한 것: 입력, @파일, Read, Grep, 표시 쓰기, Edit, Bash·PowerShell 명령 각 1건, 첨부, 훅 고장. NotebookEdit은 이제 지원하지 않는 2.1.299까지에서만 확인했습니다. MultiEdit과 대화 화면에 그림을 직접 붙여 넣는 경우는 시험하지 않았습니다.\nClaude Code 2.1.352 이상이 필요합니다. 2.1.352와 2.1.358 밖의 버전은 시험하지 않았으며 보장하지 않습니다.\n연결 중에는 PRIVON이 실행 중이어야 하며, 아니면 검사 대상 작업이 모두 막힙니다. 이전 PRIVON으로 돌아가기 전에 연결을 해제하세요.\n막은 입력도 Claude Code 자체 기록에는 남을 수 있습니다.");

    public static string DisconnectQuestion => Ui.T("PRIVON's hooks are registered in Claude Code's settings. Remove them?", "Claude Code 설정에 PRIVON 훅이 등록되어 있습니다. 지울까요?");
}

internal sealed class ConnectionUiCoordinator : IDisposable
{
    private readonly IConnectionTraySurface _tray;
    private readonly ConnectionService _service;
    private readonly IDispatcherScheduler _scheduler;
    private readonly IConnectionDialogs _dialogs;
    private bool _busy;
    private bool _disposed;

    public ConnectionUiCoordinator(IConnectionTraySurface tray, ConnectionService service, IDispatcherScheduler scheduler, IConnectionDialogs dialogs)
    {
        _tray = tray;
        _service = service;
        _scheduler = scheduler;
        _dialogs = dialogs;
        _tray.ProtectedCopyRequested += OnCopy;
        _tray.ExportRequested += OnExport;
        _tray.ClaudeConnectionRequested += OnClaude;
    }

    internal Task LastCommand { get; private set; } = Task.CompletedTask;

    private void OnCopy(object? sender, EventArgs e) => _scheduler.Post(() => LastCommand = CopyAsync());

    private void OnExport(object? sender, EventArgs e) => _scheduler.Post(() => LastCommand = ExportAsync());

    private void OnClaude(object? sender, EventArgs e) => _scheduler.Post(ToggleClaude);

    private async Task CopyAsync()
    {
        if (_busy || _disposed) return;
        var source = _dialogs.PickFolder(Ui.T("The folder to protect (it is only read)", "보호할 원본 폴더 (읽기만 합니다)"));
        if (source is null) return;
        var destination = _dialogs.PickFolder(Ui.T("An empty folder for the protected copy", "보호 사본을 만들 빈 폴더"));
        if (destination is null) return;
        await RunAsync(() => ConnectionText.Copy(_service.CreateCopy(source, destination))).ConfigureAwait(false);
    }

    private async Task ExportAsync()
    {
        if (_busy || _disposed) return;
        var copy = _dialogs.PickFolder(Ui.T("The protected copy to export", "내보낼 보호 사본 폴더"));
        if (copy is null) return;
        var manifest = _service.Copies().LastOrDefault(m => string.Equals(m.CopyRoot, PathRules.Full(copy), StringComparison.OrdinalIgnoreCase));
        if (manifest is null)
        {
            _dialogs.Show(Ui.T("PRIVON did not make that folder, so it cannot put values back.", "PRIVON이 만든 보호 사본이 아니라 값을 되돌릴 수 없습니다."), warning: true);
            return;
        }

        var options = _dialogs.AskExportOptions();
        if (options is null) return;
        var destination = _dialogs.PickFolder(Ui.T("An empty folder for the result with your values", "값을 되돌린 결과를 둘 빈 폴더"));
        if (destination is null) return;
        await RunAsync(() => ConnectionText.Export(_service.Export(manifest, destination, options))).ConfigureAwait(false);
    }

    private async Task RunAsync(Func<string> work)
    {
        _busy = true;
        string message;
        try { message = await Task.Run(work).ConfigureAwait(false); }
        catch { message = Ui.T("That did not finish. Check the folders before using them.", "끝내지 못했습니다. 폴더를 쓰기 전에 확인하세요."); }

        _scheduler.Post(() =>
        {
            _busy = false;
            if (!_disposed) _dialogs.Show(message, warning: false);
        });
    }

    private void ToggleClaude()
    {
        if (_disposed) return;
        var state = _service.ClaudeState();
        if (state == ClaudeConnection.Unreadable)
        {
            _dialogs.Show(Ui.T($"The Claude Code settings file cannot be rewritten safely, so it was left as it is: {_service.ClaudeSettingsPath}",
                $"Claude Code 설정 파일을 안전하게 고칠 수 없어 그대로 두었습니다: {_service.ClaudeSettingsPath}"), warning: true);
            return;
        }

        // hooks that are switched off check nothing, whatever PRIVON writes: only removing them is offered
        bool disconnect = state is ClaudeConnection.Connected or ClaudeConnection.HooksDisabled or ClaudeConnection.FileMentionsKept;
        var question = state == ClaudeConnection.HooksDisabled
            ? Ui.T("The settings file has \"disableAllHooks\", so PRIVON checks nothing in Claude Code and does not connect. Remove that setting first.\n\nRemove PRIVON's hooks, if any are there?",
                "설정 파일에 \"disableAllHooks\"가 있어 Claude Code에서는 아무것도 검사하지 않으며 연결하지 않습니다. 먼저 그 설정을 지우세요.\n\nPRIVON 훅이 있다면 지울까요?")
            : state == ClaudeConnection.FileMentionsKept
            ? Ui.T("PRIVON's hooks are registered. Your setting CLAUDE_CODE_DISABLE_FILE_MENTIONS is not \"1\", so \"@\" files are stopped by the prompt check only. PRIVON leaves your setting as it is.\n\nRemove PRIVON's hooks?",
                "PRIVON 훅이 등록되어 있습니다. 직접 두신 CLAUDE_CODE_DISABLE_FILE_MENTIONS 값이 \"1\"이 아니어서 \"@\" 파일은 입력 검사로만 막습니다. PRIVON은 그 값을 바꾸지 않습니다.\n\nPRIVON 훅을 지울까요?")
            : disconnect ? ConnectionText.DisconnectQuestion : ConnectionText.ConnectQuestion(_service.ClaudeSettingsPath);
        if (!_dialogs.Confirm(question)) return;
        bool done;
        try
        {
            done = disconnect ? _service.DisconnectClaude() : _service.ConnectClaude();
        }
        catch (SettingsSetAsideException ex)
        {
            _dialogs.Show(Ui.T($"The settings file WAS changed, and something another program wrote at the same moment could not be put back. It is kept here:\n{ex.KeptAt}\n\nCheck the settings file.",
                $"설정 파일이 바뀌었고, 같은 순간에 다른 프로그램이 쓴 내용을 되돌리지 못했습니다. 그 내용은 여기에 있습니다:\n{ex.KeptAt}\n\n설정 파일을 확인하세요."), warning: true);
            return;
        }

        _dialogs.Show(done
            ? disconnect ? Ui.T("PRIVON's hooks were removed from the settings file.", "설정 파일에서 PRIVON 훅을 지웠습니다.")
                : Ui.T("PRIVON's hooks are in the settings file. Start a new Claude Code session.\n\nPRIVON cannot see whether Claude Code runs them: it needs version 2.1.352 or later, and project or managed settings can switch hooks off.",
                    "설정 파일에 PRIVON 훅을 등록했습니다. Claude Code를 새로 시작하세요.\n\nClaude Code가 실제로 훅을 실행하는지는 PRIVON이 알 수 없습니다. 2.1.352 이상이 필요하고, 프로젝트·관리 설정이 훅을 끌 수 있습니다.")
            : Ui.T("The settings file was not changed.", "설정 파일을 바꾸지 못했습니다."), warning: !done);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tray.ProtectedCopyRequested -= OnCopy;
        _tray.ExportRequested -= OnExport;
        _tray.ClaudeConnectionRequested -= OnClaude;
    }
}

internal sealed class WpfConnectionDialogs : IConnectionDialogs
{
    public string? PickFolder(string title)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public bool Confirm(string message) =>
        System.Windows.MessageBox.Show(message, "PRIVON", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    public void Show(string message, bool warning) =>
        System.Windows.MessageBox.Show(message, "PRIVON", MessageBoxButton.OK, warning ? MessageBoxImage.Warning : MessageBoxImage.Information);

    public ExportOptions? AskExportOptions()
    {
        var level3 = new System.Windows.Controls.CheckBox { Content = Ui.T("Also put back highest-sensitivity values (ID numbers, passwords, keys)", "가장 민감한 값(주민번호·비밀번호·키 등)도 되돌리기"), Margin = new Thickness(0, 0, 0, 8) };
        var links = new System.Windows.Controls.CheckBox { Content = Ui.T("Also put back values inside links (they can be sent out when the file runs)", "링크 안의 값도 되돌리기 (실행하면 밖으로 나갈 수 있음)"), Margin = new Thickness(0, 0, 0, 12) };
        var ok = new System.Windows.Controls.Button { Content = Ui.T("Continue", "계속"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new System.Windows.Controls.Button { Content = Ui.T("Cancel", "취소"), MinWidth = 90, IsCancel = true };
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(level3);
        panel.Children.Add(links);
        panel.Children.Add(buttons);
        var window = new Window { Title = "PRIVON", Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true ? new ExportOptions(level3.IsChecked == true, links.IsChecked == true) : null;
    }
}
