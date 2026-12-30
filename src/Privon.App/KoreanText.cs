namespace Privon.App;

/// <summary>
/// 0.5.0 (docs/restoration.md §11) -- Korean for the on-screen English text. English stays the canonical wording; this table is applied only where text is drawn.
/// Unknown text is shown unchanged. Short labels match the whole string only; sentences are replaced inside composed texts.
/// </summary>
internal static class KoreanText
{
    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal);
    private static readonly List<(string English, string Korean)> Sentences;

    public static string CountryName(string english) => english switch
    {
        "Japan" => "일본", "United Kingdom" => "영국", "Brazil" => "브라질", "India" => "인도", "Canada" => "캐나다", "Australia" => "호주",
        _ => english,
    };

    public static string Show(string english) => Ui.Language == UiLanguage.Korean ? ToKorean(english) : english;

    internal static string ToKorean(string english)
    {
        if (string.IsNullOrEmpty(english)) return english;
        if (Exact.TryGetValue(english, out var exact)) return exact;
        foreach (var (sentence, korean) in Sentences) english = english.Replace(sentence, korean, StringComparison.Ordinal);
        return english;
    }

    static KoreanText()
    {
        var sentences = new Dictionary<string, string>(StringComparer.Ordinal);
        void Label(string english, string korean) => Exact[english] = korean;
        void Line(string english, string korean) => sentences[english] = korean;

        // Settings window
        Label("PRIVON Settings", "PRIVON 설정");
        Label("Protection", "보호");
        Label("Lifetime", "수명");
        Label("Connections", "연결");
        Label("Language & other", "언어와 기타");
        Label("What remains, and how long...", "남아 있는 것과 수명...");
        Line("How long originals and protected copies may remain is set in its own window, which also shows what remains now.",
            "원문과 보호 사본이 언제까지 남을지는 별도 창에서 정하며, 그 창에서 지금 남아 있는 것도 볼 수 있습니다.");
        Label("Protection Scope", "보호 범위");
        Label("Phone", "전화번호");
        Label("Email", "이메일");
        Label("Country Scope", "국가 범위");
        Label("Reset protection scope", "보호 범위 초기화");
        Line("Reset the protection scope to its defaults?", "보호 범위를 기본값으로 되돌릴까요?");
        Label("User Exceptions", "사용자 예외");
        Label("Add", "추가");
        Label("Delete selected", "선택 삭제");
        Label("Reset exceptions", "예외 초기화");
        Line("Reset all registered exceptions?", "등록한 예외를 모두 지울까요?");
        Label("Chrome Protection", "Chrome 보호");
        Label("Connect Chrome", "Chrome 연결");
        Label("Reconnect Chrome", "Chrome 다시 연결");
        Label("Edge Web/AI Protection Setup", "Edge 웹/AI 보호 설정");
        Label("Set up", "설정하기");
        Label("Repair", "복구");
        Label("Replacement Language", "치환 표시 언어");
        Label("Korean (default)", "한국어(기본)");
        Label("Japanese", "日本語");
        Line("Changes only the labels written in place of protected values. It does not change what is detected.",
            "가린 자리에 쓰는 이름표만 바꿉니다. 무엇을 검출하는지는 바뀌지 않습니다.");
        Line("Chrome: not connected", "Chrome: 연결 안 됨");
        Line("Chrome: connected", "Chrome: 연결됨");
        Line("Chrome: connection needs updating", "Chrome: 연결 갱신 필요");
        Line("Chrome: blocked (already used by another program)", "Chrome: 차단됨(다른 프로그램이 사용 중)");
        Line("Chrome: blocked (conflicting file present)", "Chrome: 차단됨(충돌 파일 있음)");
        Label("Chrome: unavailable", "Chrome: 사용할 수 없음");
        Label("Edge: unavailable", "Edge: 사용할 수 없음");
        Line("Edge: not set up", "Edge: 설정 안 됨");
        Label("Edge: ready", "Edge: 준비됨");
        Label("Edge: needs repair", "Edge: 복구 필요");
        Line("Edge: blocked (already used by another program)", "Edge: 차단됨(다른 프로그램이 사용 중)");
        Line("Edge: blocked (conflicting file present)", "Edge: 차단됨(충돌 파일 있음)");
        Line("PRIVON is running from a temporary folder. Extract it to a permanent folder, then connect Chrome.",
            "PRIVON이 임시 폴더에서 실행 중입니다. 고정 폴더에 압축을 푼 뒤 Chrome을 연결하세요.");
        Line("The request could not be processed. Please try again.", "요청을 처리하지 못했습니다. 다시 시도하세요.");
        Line("The value you entered could not be recognized. Please check it.", "입력한 값을 인식하지 못했습니다. 확인하세요.");
        Line("Please enter only one value.", "값 하나만 입력하세요.");
        Line("The value does not match the selected type.", "값이 선택한 종류와 맞지 않습니다.");
        Line("Could not save the country setting. The setting shown is what could be read from storage just now; it may differ from what you asked for.",
            "국가 설정을 저장하지 못했습니다. 지금 보이는 설정은 저장소에서 읽은 값이며 요청한 것과 다를 수 있습니다.");
        Line("Could not save the country setting, and the country settings could not be read back just now. Their current state cannot be confirmed.",
            "국가 설정을 저장하지 못했고 다시 읽지도 못했습니다. 현재 상태를 확인할 수 없습니다.");
        Line("The country setting was saved, but the country settings could not be read back just now. Their current state cannot be confirmed.",
            "국가 설정은 저장했지만 다시 읽지 못했습니다. 현재 상태를 확인할 수 없습니다.");
        Line("Saved settings are currently unavailable.\nRunning with protective defaults.", "저장 설정을 지금 쓸 수 없습니다.\n보호 기본값으로 동작합니다.");

        // United States (settings and readiness)
        Label("United States personal information detection", "미국 개인정보 검출");
        Line("The current U.S. detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.",
            "미국 검출 설정을 읽지 못해 상태를 확인할 수 없습니다. 다시 읽을 수 있을 때까지 바꿀 수 없습니다.");
        Line("U.S. detection is unavailable because the official source data could not be verified.", "공식 원본 자료를 확인하지 못해 미국 검출을 쓸 수 없습니다.");
        Line("U.S. detection has not been enabled. U.S. detectors remain inactive until you enable this feature. Korean and Global detection continue to operate independently.",
            "미국 검출을 켜지 않았습니다. 켜기 전까지 미국 검출기는 동작하지 않습니다. 한국·공통 검출은 따로 계속 동작합니다.");
        Line("The U.S. detection enablement record could not be verified, so U.S. detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew.",
            "미국 검출 사용 기록을 확인할 수 없어 꺼져 있습니다. 사용자가 고른 것이 아니라 확인 불가 상태입니다. 다시 켜면 새로 기록합니다.");
        Line("The U.S. detection enablement record could not be verified or was written by a newer version, so it cannot be changed. U.S. detection is off.",
            "미국 검출 사용 기록을 확인할 수 없거나 새 버전이 써서 바꿀 수 없습니다. 미국 검출은 꺼져 있습니다.");
        Line("U.S. detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. U.S. detection is Off by default until you enable it.",
            "미국 검출을 켠 적이 있지만 저장된 켜기/끄기 설정을 확인할 수 없어 보호를 위해 켠 상태를 유지합니다. 사용자의 선택으로 확인된 것은 아닙니다. 미국 검출은 켜기 전까지 기본이 꺼짐입니다.");
        Line("The saved country setting could not be verified, so the default (on) applies.", "저장된 국가 설정을 확인할 수 없어 기본값(켜짐)이 적용됩니다.");
        Line("A U.S. on/off setting saved by a newer version exists and cannot be changed. Because U.S. detection was enabled earlier, it stays on as a protective fallback.",
            "새 버전이 저장한 미국 켜기/끄기 설정이 있어 바꿀 수 없습니다. 이전에 켰으므로 보호를 위해 켠 상태를 유지합니다.");
        Line("A country setting saved by a newer version exists and cannot be changed. The default (on) applies.",
            "새 버전이 저장한 국가 설정이 있어 바꿀 수 없습니다. 기본값(켜짐)이 적용됩니다.");
        Line("‘Ready’ means a detector can run. It is not protection of any clipboard item, nor a verified rewrite (Verified). ",
            "‘Ready’는 검출기가 동작할 수 있다는 뜻입니다. 클립보드 항목의 보호나 확인된 다시 쓰기(Verified)가 아닙니다. ");
        Line("This display does not guarantee that sending is safe, and PRIVON does not currently block sending.",
            "이 표시는 전송이 안전함을 보장하지 않으며, PRIVON은 전송을 막지 않습니다.");
        Label("U.S. Detection: Readiness Unknown", "미국 검출: 준비 상태 알 수 없음");
        Line("The current readiness of the U.S. detectors could not be determined. Do not rely on a previously displayed state as the current one. ",
            "미국 검출기의 현재 준비 상태를 확인하지 못했습니다. 이전에 보인 상태를 현재 상태로 믿지 마세요. ");
        Label("U.S. Detection: Unavailable (Official Source Verification Failed)", "미국 검출: 사용 불가(공식 원본 확인 실패)");
        Line("The official source data could not be verified, so U.S. detection is not provided. It is not shown as ready, and U.S. detectors do not run. Korean and Global detection continue to operate independently. ",
            "공식 원본 자료를 확인하지 못해 미국 검출을 제공하지 않습니다. 준비됨으로 표시하지 않으며 미국 검출기는 동작하지 않습니다. 한국·공통 검출은 따로 계속 동작합니다. ");
        Label("U.S. Detection: Not Enabled (Korean and Global detection remain active)", "미국 검출: 사용 안 함(한국·공통 검출은 동작)");
        Line("U.S. detection has not been enabled. U.S. detectors remain inactive until you enable this feature in Settings. Korean and Global detection continue to operate independently. ",
            "미국 검출을 켜지 않았습니다. 설정에서 켜기 전까지 미국 검출기는 동작하지 않습니다. 한국·공통 검출은 따로 계속 동작합니다. ");
        Label("U.S. Detection: Off (enablement record unverified)", "미국 검출: 꺼짐(사용 기록 확인 불가)");
        Line("The saved U.S. detection enablement record could not be verified, so U.S. detection was not turned on. This is not a choice you made; it is an unverified state. You can enable it again in Settings. Korean and Global detection continue to operate independently. ",
            "저장된 미국 검출 사용 기록을 확인할 수 없어 켜지 않았습니다. 사용자가 고른 것이 아니라 확인 불가 상태입니다. 설정에서 다시 켤 수 있습니다. 한국·공통 검출은 따로 계속 동작합니다. ");
        Label("U.S. Detection: Off (Korean and Global detection remain active)", "미국 검출: 꺼짐(한국·공통 검출은 동작)");
        Line("U.S. personal information detection is off. Korean and Global detection continue to operate independently. ",
            "미국 개인정보 검출이 꺼져 있습니다. 한국·공통 검출은 따로 계속 동작합니다. ");
        Line("U.S. Detection: 13/13 Ready (Verified Official Sources)", "미국 검출: 13/13 준비됨(공식 원본 확인)");
        Line("All 13 U.S. detectors are ready to run. Phone and address detection use an Authority verified against official sources",
            "미국 검출기 13개가 모두 준비됐습니다. 전화번호와 주소 검출은 공식 원본과 대조한 자료를 씁니다");
        Line("U.S. Detection: 13/13 Ready (Test Data · Not Production-Verified)", "미국 검출: 13/13 준비됨(시험 자료·정식 확인 아님)");
        Line("All 13 U.S. detectors are ready to run, but the phone and address data are not verified against official sources. ",
            "미국 검출기 13개가 모두 준비됐지만 전화번호와 주소 자료는 공식 원본과 대조되지 않았습니다. ");
        Line("Detectors that are not ready do not detect anything. ", "준비되지 않은 검출기는 아무것도 검출하지 않습니다. ");

        // Said after "could not be verified" for every country with an activation record. 0.6.1: it had no translation, so this one sentence stayed English.
        Line("Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            "사용 기록은 다른 나라 설정과 같은 파일에 저장될 수 있어, 손상된 파일에 새로 저장하면 그 파일 전체가 바뀝니다.");

        // Japan, United Kingdom, Brazil, India, Canada, Australia: the settings window says the same things with the country's name.
        foreach (var (name, shortName, korean, article) in new[]
        {
            ("Japan", "Japan", "일본", "A"), ("United Kingdom", "UK", "영국", "A"), ("Brazil", "Brazil", "브라질", "A"),
            ("India", "India", "인도", "An"), ("Canada", "Canada", "캐나다", "A"), ("Australia", "Australia", "호주", "An"),
        })
        {
            Label($"{name} personal information detection", $"{korean} 개인정보 검출");
            Line($"Text copied before {name} detection was turned on is not re-checked. Detection applies to text you copy afterward.",
                $"{korean} 검출을 켜기 전에 복사한 글은 다시 검사하지 않습니다. 이후 복사하는 글에 적용됩니다.");
            Line($"The current {name} detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.",
                $"{korean} 검출 설정을 읽지 못해 상태를 확인할 수 없습니다. 다시 읽을 수 있을 때까지 바꿀 수 없습니다.");
            Line($"{name} detection has not been enabled, or no verified enablement record was found. {shortName} detectors remain inactive until you enable this feature.",
                $"{korean} 검출을 켜지 않았거나 확인된 사용 기록이 없습니다. 켜기 전까지 {korean} 검출기는 동작하지 않습니다.");
            Line($"The {name} detection enablement record could not be verified, so {shortName} detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew.",
                $"{korean} 검출 사용 기록을 확인할 수 없어 꺼져 있습니다. 사용자가 고른 것이 아니라 확인 불가 상태입니다. 다시 켜면 새로 기록합니다.");
            Line($"The {name} detection enablement record could not be verified or was written by a newer version, so it cannot be changed. {shortName} detection is off.",
                $"{korean} 검출 사용 기록을 확인할 수 없거나 새 버전이 써서 바꿀 수 없습니다. {korean} 검출은 꺼져 있습니다.");
            Line($"{name} detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. {shortName} detection is Off by default until you enable it.",
                $"{korean} 검출을 켠 적이 있지만 저장된 켜기/끄기 설정을 확인할 수 없어 보호를 위해 켠 상태를 유지합니다. 사용자의 선택으로 확인된 것은 아닙니다. {korean} 검출은 켜기 전까지 기본이 꺼짐입니다.");
            Line($"{article} {name} on/off setting saved by a newer version exists and cannot be changed. Because {shortName} detection was enabled earlier, it stays on as a protective fallback.",
                $"새 버전이 저장한 {korean} 켜기/끄기 설정이 있어 바꿀 수 없습니다. 이전에 켰으므로 보호를 위해 켠 상태를 유지합니다.");
        }

        // Japan readiness line (the other five are written in Korean by CountryReadiness itself).
        Label("Japan Detection: Not Enabled", "일본 검출: 사용 안 함");
        Label("Japan Detection: Off (your setting)", "일본 검출: 꺼짐(사용자 설정)");
        Label("Japan Detection: On (configured)", "일본 검출: 켜짐(설정됨)");
        Label("Japan Detection: On (saved setting unverified)", "일본 검출: 켜짐(저장 설정 확인 불가)");
        Label("Japan Detection: Off (enablement record unverified)", "일본 검출: 꺼짐(사용 기록 확인 불가)");
        Label("Japan Detection: status cannot be determined", "일본 검출: 상태를 알 수 없음");
        Line("This line describes Japan detection only.", "이 줄은 일본 검출만 설명합니다.");
        Line("It reflects saved settings only; it does not show that detectors are running, that anything you copied was protected, or that a send is safe.",
            "저장된 설정만 나타냅니다. 검출기가 동작 중이라거나, 복사한 것이 보호되었다거나, 전송이 안전하다는 뜻이 아닙니다.");
        Line("Enablement records can be kept in a file shared with another country's setting; saving a new setting over a missing or damaged file replaces that file as a whole.",
            "사용 기록은 다른 나라 설정과 같은 파일에 저장될 수 있어, 파일이 없거나 손상된 상태에서 새로 저장하면 그 파일 전체가 바뀝니다.");
        Line("No verified record shows that Japan detection was enabled, so Japan detectors are not part of detection. This is not proof that it was never enabled: ",
            "일본 검출을 켠 확인된 기록이 없어 일본 검출기는 검출에 포함되지 않습니다. 한 번도 켠 적이 없다는 증거는 아닙니다. ");
        Line("a missing or replaced settings file looks the same. Enable it in Settings if you want it. ",
            "설정 파일이 없거나 바뀌어도 같게 보입니다. 원하면 설정에서 켜세요. ");
        Line("Japan detection was enabled, and your saved setting turns it off. Japan detectors do not run while this setting is Off. ",
            "일본 검출을 켠 뒤 저장 설정에서 껐습니다. 이 설정이 꺼져 있는 동안 일본 검출기는 동작하지 않습니다. ");
        Line("Japan detection is enabled and your saved setting is On. ", "일본 검출이 켜져 있고 저장 설정도 켜짐입니다. ");
        Line("The saved state of Japan detection could not be read just now. Do not assume it is on or off. ",
            "일본 검출의 저장 상태를 지금 읽지 못했습니다. 켜짐이나 꺼짐으로 가정하지 마세요. ");
        Line("No saved Japan on/off setting was found, so the default (on) applies.", "저장된 일본 켜기/끄기 설정이 없어 기본값(켜짐)이 적용됩니다.");
        Line("The saved Japan on/off setting was written by a newer version and cannot be read, so the default (on) applies.",
            "저장된 일본 켜기/끄기 설정은 새 버전이 쓴 것이라 읽을 수 없어 기본값(켜짐)이 적용됩니다.");
        Line("The saved Japan on/off setting could not be verified, so the default (on) applies. It is not confirmed as your own choice.",
            "저장된 일본 켜기/끄기 설정을 확인할 수 없어 기본값(켜짐)이 적용됩니다. 사용자의 선택으로 확인된 것이 아닙니다.");
        Line("Japan detection is enabled. ", "일본 검출이 켜져 있습니다. ");
        Line("Saved settings are currently unavailable, so the Japan enablement record cannot be verified. Japan detection is off. This is not a choice you made. ",
            "지금 저장 설정을 쓸 수 없어 일본 사용 기록을 확인할 수 없습니다. 일본 검출은 꺼져 있습니다. 사용자가 선택한 것이 아닙니다. ");
        Line("The Japan enablement record was written by a newer version and cannot be changed here. Japan detection is off. This is not a choice you made. ",
            "일본 사용 기록은 새 버전이 쓴 것이라 여기서 바꿀 수 없습니다. 일본 검출은 꺼져 있습니다. 사용자가 선택한 것이 아닙니다. ");
        Line("The Japan enablement record could not be verified, so Japan detection is off. This is not a choice you made. Open Settings to enable it again. ",
            "일본 사용 기록을 확인할 수 없어 일본 검출은 꺼져 있습니다. 사용자가 선택한 것이 아닙니다. 설정에서 다시 켜세요. ");

        // Protection status (tooltips must stay within the tray's 63 characters)
        Line("Protection of personal information could not be confirmed. The original text may remain on the clipboard, and PRIVON does not currently block sending.",
            "개인정보 보호를 확인하지 못했습니다. 원문이 클립보드에 남아 있을 수 있으며, PRIVON은 전송을 막지 않습니다.");
        Line("Protection of personal information could not be fully confirmed. The original text may remain on the clipboard, and PRIVON does not currently block sending.",
            "개인정보 보호를 모두 확인하지 못했습니다. 원문이 클립보드에 남아 있을 수 있으며, PRIVON은 전송을 막지 않습니다.");
        Line("This status does not guarantee that sending is safe, and PRIVON does not currently block sending.",
            "이 상태는 전송이 안전함을 보장하지 않으며, PRIVON은 전송을 막지 않습니다.");
        Label("PRIVON — Running", "PRIVON — 실행 중");
        Label("PRIVON — Scanning, earlier error unresolved", "PRIVON — 검사 중, 이전 오류 미해결");
        Line("Scanning is in progress, but an earlier processing error is still unresolved. ", "검사 중이며, 이전 처리 오류가 아직 해결되지 않았습니다. ");
        Label("PRIVON — Protection unconfirmed, original may remain", "PRIVON — 보호 미확인, 원문이 남을 수 있음");
        Label("PRIVON — Original kept by choice, item not protected", "PRIVON — 원문 유지 선택, 보호 안 함");
        Line("The item you chose to keep as original is not protected, and the original text remains on the clipboard. The one-time allowance has not been confirmed as used. ",
            "원문으로 두기로 고른 항목은 보호되지 않으며 원문이 클립보드에 남아 있습니다. 한 번 허용이 쓰였는지 확인되지 않았습니다. ");
        Label("PRIVON — Copied from unsupported app, not scanned", "PRIVON — 지원하지 않는 앱의 복사, 검사 안 함");
        Line("The last copy was made in an app PRIVON does not support, so it was not scanned. The copied content is unchanged, and the original text may remain on the clipboard. ",
            "마지막 복사는 PRIVON이 지원하지 않는 앱에서 이루어져 검사하지 않았습니다. 내용은 그대로이며 원문이 클립보드에 남아 있을 수 있습니다. ");
        Label("PRIVON — Non-text copy, not scanned", "PRIVON — 글이 아닌 복사, 검사 안 함");
        Line("The last copy was not text, so it was not scanned. ", "마지막 복사는 글이 아니어서 검사하지 않았습니다. ");
        Label("PRIVON — Running, nothing scanned yet", "PRIVON — 실행 중, 아직 검사 없음");
        Line("No clipboard content has been scanned yet. ", "아직 검사한 클립보드 내용이 없습니다. ");
        Label("PRIVON — Protection not fully confirmed", "PRIVON — 보호를 모두 확인하지 못함");
        Label("PRIVON — Awaiting your decision, not yet protected", "PRIVON — 선택 대기, 아직 보호 안 됨");
        Line("Waiting for your decision; the content is not yet protected. The original text remains on the clipboard. ",
            "선택을 기다리는 중이며 아직 보호되지 않았습니다. 원문이 클립보드에 남아 있습니다. ");
        Label("PRIVON — Scanning, not yet protected", "PRIVON — 검사 중, 아직 보호 안 됨");
        Line("Scanning is in progress; the content is not yet protected. ", "검사 중이며 아직 보호되지 않았습니다. ");
        Label("PRIVON — Scan finished, send safety not guaranteed", "PRIVON — 검사 끝, 전송 안전 보장 아님");
        Line("The last scan has finished. ", "마지막 검사가 끝났습니다. ");
        Label("PRIVON — Last rewrite to protected form verified", "PRIVON — 마지막 보호본 다시 쓰기 확인");
        Line("In the last processing attempt, the rewrite to the protected form was confirmed (written and read back). Later input must be checked again. ",
            "마지막 처리에서 보호본으로 다시 쓴 것을 확인했습니다(쓰고 다시 읽음). 이후 입력은 다시 검사해야 합니다. ");
        Label("PRIVON — Protection status unknown", "PRIVON — 보호 상태 알 수 없음");

        // Decision prompt, startup entry and notifications
        Line("Personal information detected.\nSelect Protect All to protect the clipboard content.", "개인정보를 찾았습니다.\n‘모두 보호’를 누르면 클립보드 내용을 보호합니다.");
        Line("Personal information detected. There is too much to keep item by item.\nSelect Protect All to check the whole copy again and protect it. A very long text cannot be undone.",
            "개인정보를 찾았습니다. 양이 많아 항목을 따로 보관하지 않았습니다.\n‘모두 보호’를 누르면 복사 전체를 다시 검사해 보호합니다. 아주 긴 글은 되돌릴 수 없습니다.");
        Label("Protect All", "모두 보호");
        Line("Could not process this. Please copy again.", "처리하지 못했습니다. 다시 복사하세요.");
        Line("Launch at Windows Startup", "Windows 시작 때 실행");
        Line(" (set to another copy - click to use this one)", " (다른 복사본으로 설정됨 - 눌러서 이 복사본 사용)");
        Line(" (old location - click to update)", " (옛 위치 - 눌러서 갱신)");
        Line(" (unavailable: startup entry not recognized)", " (사용 불가: 시작 항목을 알 수 없음)");
        Line(" (unavailable: extract PRIVON first)", " (사용 불가: 먼저 압축을 푸세요)");
        Line("Chrome connection needs updating. Open PRIVON to reconnect.", "Chrome 연결 갱신이 필요합니다. PRIVON을 열어 다시 연결하세요.");
        Line("Windows starts a different copy of PRIVON at sign-in. To use this one, click Launch at Windows Startup in the tray menu.",
            "로그인할 때 다른 PRIVON 복사본이 시작됩니다. 이 복사본을 쓰려면 트레이 메뉴의 Windows 시작 때 실행을 누르세요.");
        Line("PRIVON will not start with Windows: the registered file no longer exists. Click Launch at Windows Startup in the tray menu to update it.",
            "등록된 파일이 없어 PRIVON이 Windows와 함께 시작되지 않습니다. 트레이 메뉴의 Windows 시작 때 실행을 눌러 갱신하세요.");

        // Longer sentences first, so a sentence that contains a shorter one is matched whole.
        Sentences = [.. sentences.OrderByDescending(pair => pair.Key.Length).Select(pair => (pair.Key, pair.Value))];
    }
}
