using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>0.5.0 -- the words of the restore / undo window and of the notifications (docs/restoration.md §4-§6).</summary>
internal static class RestorationPresenter
{
    public static string RestoreTitle => Ui.T("PRIVON — Restore an AI answer", "PRIVON — AI 답변 복원");

    public static string UndoTitle => Ui.T("PRIVON — Undo last protection", "PRIVON — 마지막 보호 되돌리기");

    public static RestoreWindowModel Preview(RestorePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var lines = plan.Items.Select(Line).ToList();
        var message = plan.Items.Count == 0
            ? Ui.T("The copied text has no PRIVON tokens of this session.", "복사한 글에 이번 세션의 PRIVON 표시가 없습니다.")
            : Ui.T($"{plan.RestoredCount} of {plan.Items.Count} token(s) can be filled in. Check that each value belongs to the right person before copying.",
                   $"표시 {plan.Items.Count}개 중 {plan.RestoredCount}개를 채울 수 있습니다. 복사하기 전에 값이 맞는 사람의 것인지 확인하세요.");
        return new RestoreWindowModel(RestoreTitle, message, lines, plan.ResultText, ShowChoices: true, CanCopy: plan.RestoredCount > 0,
            Ui.T("Copy restored text", "복원한 글 복사"));
    }

    public static RestoreWindowModel Undo() => new(
        UndoTitle,
        Ui.T("Puts the text back as it was before PRIVON protected it, if the clipboard still holds the protected text.",
             "클립보드에 보호한 글이 그대로 있으면, PRIVON이 보호하기 전의 글로 되돌립니다."),
        [], null, ShowChoices: false, CanCopy: true, Ui.T("Copy original text", "원래 글 복사"));

    private static string Line(RestoreItem item) => item.Status switch
    {
        RestoreItemStatus.Restored => $"{item.Token} → {item.Value}",
        RestoreItemStatus.OtherSession => $"{item.Token} — " + Ui.T("another session: left as written", "다른 세션: 그대로 둠"),
        RestoreItemStatus.NotKept => $"{item.Token} — " + Ui.T("over this session's limit, not kept: left as written", "이번 세션의 한도를 넘어 보관하지 않음: 그대로 둠"),
        RestoreItemStatus.Unknown => $"{item.Token} — " + Ui.T("not one PRIVON made: left as written", "PRIVON이 만든 표시가 아님: 그대로 둠"),
        RestoreItemStatus.Legacy => $"{item.Token} — " + Ui.T("made by an earlier version: never restored", "이전 버전의 표시: 복원하지 않음"),
        RestoreItemStatus.Malformed => $"{item.Token} — " + Ui.T("looks changed: left as written", "모양이 바뀐 표시: 그대로 둠"),
        RestoreItemStatus.InLink => $"{item.Token} — " + Ui.T("inside a link: not filled", "링크 안: 채우지 않음"),
        RestoreItemStatus.InCode => $"{item.Token} — " + Ui.T("inside code: not filled", "코드 안: 채우지 않음"),
        RestoreItemStatus.Level3Held => $"{item.Token} — " + Ui.T("sensitive (Level 3): not filled unless chosen", "민감 값(3등급): 선택해야 채움"),
        _ => item.Token,
    };

    public static string Status(RestorationResult result) => result switch
    {
        RestorationResult.Done => Ui.T("Copied. Click the app you want to paste into. After a short time (60 seconds unless you chose otherwise) the clipboard goes back to the protected text.",
                                       "복사했습니다. 붙여 넣을 앱을 클릭하세요. 잠시 뒤(따로 고르지 않았으면 60초) 클립보드는 보호본으로 돌아갑니다."),
        RestorationResult.TooLarge => Ui.T("This text is too long to restore.", "글이 너무 길어 복원할 수 없습니다."),
        RestorationResult.NothingToRestore => Ui.T("Nothing in this text can be filled in.", "이 글에서 채울 수 있는 표시가 없습니다."),
        RestorationResult.NothingToUndo => Ui.T("There is nothing to undo in this session.", "이번 세션에서 되돌릴 것이 없습니다."),
        RestorationResult.ClipboardNoLongerProtected => Ui.T("The clipboard no longer holds the last protected text. Nothing was changed.",
                                                             "클립보드에 마지막 보호본이 없습니다. 아무것도 바꾸지 않았습니다."),
        RestorationResult.ClipboardChanged => Ui.T("The clipboard changed after this preview. Close it and open Restore again.",
                                                   "미리보기 뒤에 클립보드가 바뀌었습니다. 닫고 다시 여세요."),
        RestorationResult.ClipboardUnavailable => Ui.T("The clipboard could not be read. Copy the text again and retry.",
                                                       "클립보드를 읽지 못했습니다. 글을 다시 복사한 뒤 시도하세요."),
        RestorationResult.NotInFront => Ui.T("Nothing was written. Click this window first, then try again.",
                                             "쓰지 않았습니다. 이 창을 먼저 클릭한 뒤 다시 시도하세요."),
        RestorationResult.WriteFailed => Ui.T("The clipboard could not be written. No original value was left there.",
                                              "클립보드에 쓰지 못했습니다. 원래 값은 남기지 않았습니다."),
        RestorationResult.InvalidValue => Ui.T("Copy one line of 2 to 100 characters, then try again.", "한 줄, 2~100자를 복사한 뒤 다시 시도하세요."),
        _ => string.Empty,
    };

    public static string Added(UserValueKind kind) => kind == UserValueKind.Name
        ? Ui.T("Added: this text is now replaced as a name, until you lock Windows or exit PRIVON.", "추가했습니다. Windows를 잠그거나 PRIVON을 끄기 전까지 이 글을 이름으로 가립니다.")
        : Ui.T("Added: this text is now replaced as an address, until you lock Windows or exit PRIVON.", "추가했습니다. Windows를 잠그거나 PRIVON을 끄기 전까지 이 글을 주소로 가립니다.");

    public static string Forgotten => Ui.T("Session values forgotten. Tokens made before now can no longer be restored.",
                                           "세션 값을 지웠습니다. 지금까지 만든 표시는 더 이상 복원할 수 없습니다.");

    public static string Notice(RestorationNotice notice) => notice switch
    {
        RestorationNotice.CopyMayRemain => Ui.T("PRIVON could not remove original values from the clipboard. Copy something else now to replace them.",
                                                "PRIVON이 클립보드의 원래 값을 지우지 못했습니다. 지금 다른 것을 복사해 덮어쓰세요."),
        RestorationNotice.LeftoverRemoved => Ui.T("Original values left on the clipboard by an earlier run were removed.",
                                                  "이전 실행이 클립보드에 남긴 원래 값을 지웠습니다."),
        _ => string.Empty,
    };
}
