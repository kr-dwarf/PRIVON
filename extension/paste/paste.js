// Wires the paste gate (gate.js) into the page. See gate.js for what is and is not read.

(() => {
  if (globalThis.privonPasteWired) return;
  globalThis.privonPasteWired = true;

  const korean = (navigator.language || "").toLowerCase().startsWith("ko");
  const messages = {
    blocked: korean
      ? "PRIVON: 확인하지 않은 글이라 붙여넣기를 막았습니다. 다시 복사한 뒤 붙여 넣으세요."
      : "PRIVON: this text has not been checked, so it was not pasted. Copy it again, then paste.",
    failed: korean ? "PRIVON: 여기에는 넣지 못했습니다." : "PRIVON: the text could not be inserted here.",
    moved: korean
      ? "PRIVON: 확인하는 동안 입력 위치가 바뀌어 넣지 않았습니다. 다시 붙여 넣으세요."
      : "PRIVON: the input changed while the text was checked, so it was not pasted. Paste again.",
    gone: korean
      ? "PRIVON: 확장 프로그램이 다시 시작되었거나 꺼졌습니다. 이 페이지를 새로 고치세요."
      : "PRIVON: the extension was restarted or turned off. Reload this page.",
  };

  let banner = null;
  let timer = null;

  function notify(kind) {
    if (!banner) {
      banner = document.createElement("div");
      banner.setAttribute("role", "alert");
      banner.style.cssText =
        "position:fixed;left:50%;bottom:24px;transform:translateX(-50%);z-index:2147483647;background:#1f2937;color:#fff;" +
        "padding:10px 16px;border-radius:8px;font:14px sans-serif;max-width:80vw";
    }
    // a script left over from before an extension restart can no longer ask, so it says what helps
    banner.textContent = messages[kind === "blocked" && !chrome.runtime?.id ? "gone" : kind];
    (document.body || document.documentElement).appendChild(banner);
    clearTimeout(timer);
    timer = setTimeout(() => banner.remove(), 4000);
  }

  function insert(target, text) {
    if (target && typeof target.focus === "function") target.focus();
    return document.execCommand("insertText", false, text);
  }

  // On until the switch is read, and whenever it cannot be read: not knowing is not "off". The switch is the only thing read here.
  let on = true;
  chrome.storage?.onChanged?.addListener((changes, area) => {
    if (area === "local" && "pasteCheck" in changes) on = changes.pasteCheck.newValue === true;
  });
  chrome.storage?.local?.get("pasteCheck").then((stored) => { on = stored.pasteCheck === true; }, () => {});

  function focused() {
    let element = document.activeElement;
    while (element?.shadowRoot?.activeElement) element = element.shadowRoot.activeElement;
    return element;
  }

  // where the text would go: the caret or selection positions, never what is written there
  function caret(element) {
    if (typeof element?.selectionStart === "number") return [element.selectionStart, element.selectionEnd];
    const selection = document.getSelection();
    return selection ? [selection.anchorNode, selection.anchorOffset, selection.focusNode, selection.focusOffset] : [];
  }

  function place(target) {
    const at = focused();
    const spot = caret(at);
    const inFront = document.hasFocus();
    const address = location.href;
    return () => target?.isConnected !== false && focused() === at && document.hasFocus() === inFront && location.href === address
      && caret(at).every((value, i) => value === spot[i]);
  }

  async function ask(hash) {
    const answer = await chrome.runtime.sendMessage({ type: "privon-paste-check", hash });
    return answer?.allowed === true;
  }

  const { sha256Hex, createPasteHandler } = globalThis.PrivonPasteGate;
  // on window, in the capture phase, registered at document_start: before the page's own listeners
  window.addEventListener("paste", createPasteHandler({ hash: sha256Hex, ask, insert, notify, place, isOn: () => on }), true);
})();
