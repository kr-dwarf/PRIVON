// Wires the paste gate (gate.js) into the page. See gate.js for what is and is not read.

(() => {
  if (globalThis.privonPasteWired) return;
  globalThis.privonPasteWired = true;

  const korean = (navigator.language || "").toLowerCase().startsWith("ko");
  const messages = {
    blocked: korean
      ? "PRIVON: 아직 확인하지 않은 글이라 붙여넣기를 막았습니다. 잠시 뒤 다시 붙여 넣으세요."
      : "PRIVON: this text has not been checked, so it was not pasted. Try pasting again in a moment.",
    failed: korean ? "PRIVON: 여기에는 넣지 못했습니다." : "PRIVON: the text could not be inserted here.",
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
    banner.textContent = messages[kind];
    (document.body || document.documentElement).appendChild(banner);
    clearTimeout(timer);
    timer = setTimeout(() => banner.remove(), 4000);
  }

  function insert(target, text) {
    if (target && typeof target.focus === "function") target.focus();
    return document.execCommand("insertText", false, text);
  }

  async function ask(hash) {
    const answer = await chrome.runtime.sendMessage({ type: "privon-paste-check", hash });
    return answer?.allowed === true;
  }

  const { sha256Hex, createPasteHandler } = globalThis.PrivonPasteGate;
  // on window, in the capture phase, registered at document_start: before the page's own listeners
  window.addEventListener("paste", createPasteHandler({ hash: sha256Hex, ask, insert, notify }), true);
})();
