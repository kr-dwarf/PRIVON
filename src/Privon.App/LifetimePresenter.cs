using Privon.Core;
using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>0.6.0 (docs/lifetime.md) -- the words for what still remains. Built from states, counts and times only: no value is ever given to it.</summary>
internal static class LifetimePresenter
{
    public static IReadOnlyList<string> Remaining(ClipboardProtectionStatus? status, SessionSummary session, int copyRecords, bool coversSuspend)
    {
        var lines = new List<string>
        {
            Ui.T("Clipboard: ", "클립보드: ") + Clipboard(status),
            Session(session),
            session.UndoEndsIn is { } undo
                ? Ui.T($"Undo of the last protection: for {Time(undo)}", $"마지막 보호 되돌리기: {Time(undo)} 동안 가능")
                : Ui.T("Undo of the last protection: nothing to undo", "마지막 보호 되돌리기: 되돌릴 것 없음"),
            Ui.T("Windows clipboard history (Win+V): PRIVON does not delete from it", "Windows 클립보드 기록(Win+V): PRIVON은 여기서 지우지 않음"),
            Ui.T($"Records of protected copies: {copyRecords}", $"보호 사본 기록: {copyRecords}개"),
        };
        if (!coversSuspend)
            lines.Add(Ui.T("Windows does not tell PRIVON when the computer sleeps: the session may not be forgotten at sleep",
                "Windows가 절전 진입을 알려 주지 않음: 절전 때 세션을 지우지 못할 수 있음"));
        return lines;
    }

    // Never a claim of safety: only what the last check showed.
    private static string Clipboard(ClipboardProtectionStatus? status) => status switch
    {
        null => Ui.T("not checked", "확인하지 않음"),
        { State: ProtectionState.Verified, UnresolvedFailure: false, LastNotScanned: UnscannedReason.None } =>
            Ui.T("the last checked copy was replaced with protected text", "마지막으로 검사한 복사는 보호본으로 바꿈"),
        { State: ProtectionState.NeedsDecision } or { UnresolvedFailure: true } or { DecisionKeptOriginal: true } =>
            Ui.T("original text may remain", "원문이 남아 있을 수 있음"),
        _ => Ui.T("not checked", "확인하지 않음"),
    };

    private static string Session(SessionSummary session)
    {
        if (session.EndsIn is not { } ends) return Ui.T("This session: no values remembered", "이번 세션: 기억하는 값 없음");
        var text = Ui.T($"This session: {session.Values} values (+{session.UserValues} added by you), forgotten in {Time(ends)} at the latest if unused",
            $"이번 세션: 값 {session.Values}개(직접 추가 {session.UserValues}개), 쓰지 않으면 늦어도 {Time(ends)} 뒤 지움");
        if (session.NotKept > 0)
            text += Ui.T($"; {session.NotKept} over the limit and not restorable", $", 한도를 넘어 복원할 수 없는 값 {session.NotKept}개");
        return text;
    }

    private static string Time(TimeSpan time)
    {
        var minutes = (int)Math.Ceiling(Math.Max(0, time.TotalMinutes));
        return minutes >= 60
            ? Ui.T($"{minutes / 60} h {minutes % 60} min", $"{minutes / 60}시간 {minutes % 60}분")
            : Ui.T($"{minutes} min", $"{minutes}분");
    }

    public static string Reminder(ReminderKind kind) => kind == ReminderKind.OriginalRemains
        ? Ui.T("The clipboard may still hold the original text of a copy that was not protected.",
            "보호하지 못한 복사의 원문이 클립보드에 남아 있을 수 있습니다.")
        : Ui.T("The clipboard holds personal information copied outside an AI app.",
            "AI 앱 밖에서 복사한 개인정보가 클립보드에 있습니다.");

    public static string Cleanup(CleanupResult result) => result switch
    {
        CleanupResult.Replaced => Ui.T("The clipboard now holds the protected text. You can undo it for 10 minutes.",
            "클립보드를 보호본으로 바꿨습니다. 10분 안에 되돌릴 수 있습니다."),
        CleanupResult.NothingToProtect => Ui.T("Nothing to protect was found in the copied text. It was left as it is.",
            "복사한 글에서 보호할 것을 찾지 못해 그대로 두었습니다."),
        CleanupResult.ClipboardUnavailable => Ui.T("The clipboard text could not be read. Nothing was changed.",
            "클립보드의 글을 읽지 못했습니다. 바꾼 것은 없습니다."),
        _ => Ui.T("The clipboard could not be replaced. The original text may remain.",
            "클립보드를 바꾸지 못했습니다. 원문이 남아 있을 수 있습니다."),
    };
}
