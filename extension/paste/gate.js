// PRIVON paste check (docs/app-connections.md §5). Registered only when the user switched it on, only on the five supported origins.
// It reads the pasted text at the moment of pasting, hashes it, and asks the running PRIVON whether that hash is a text it has checked.
// The text is never sent, stored or logged. No page content is read.

(() => {
  function normalize(text) {
    return text.replace(/\r\n?/g, "\n");
  }

  async function sha256Hex(text, subtle = globalThis.crypto.subtle) {
    const digest = await subtle.digest("SHA-256", new TextEncoder().encode(normalize(text)));
    return Array.from(new Uint8Array(digest), (b) => b.toString(16).padStart(2, "0")).join("");
  }

  // Every path that does not end in a clear "allowed" leaves the paste blocked. Switched off, the page is left to itself: a script already in
  // an open page stays there after it is unregistered. "place" notes where the paste was aimed; the answer comes later, and by then the user or
  // the page may have moved on.
  function createPasteHandler({ hash, ask, insert, notify, isTrusted = (event) => event.isTrusted, isOn = () => true, place = () => () => true }) {
    let busy = false;

    return async function onPaste(event) {
      if (!isTrusted(event) || !isOn()) return;
      const data = event.clipboardData;
      const text = data ? data.getData("text/plain") : "";
      // a copied picture can carry markup too: with a file on the clipboard and no plain text, it is left to the page
      const types = !text && data ? Array.from(data.types || []) : [];
      const otherText = !types.includes("Files") && types.some((type) => type.startsWith("text/"));
      if (!text && !otherText) return; // files and images are not checked

      const target = event.target;
      event.preventDefault();
      event.stopImmediatePropagation();
      if (otherText) {
        notify("blocked"); // formatted text with no plain form cannot be checked
        return;
      }
      if (busy) return;
      busy = true;
      const stillThere = place(target);
      try {
        let allowed = false;
        try {
          allowed = (await ask(await hash(text))) === true;
        } catch {
          allowed = false;
        }

        if (!allowed) notify("blocked");
        else if (!stillThere()) notify("moved");
        else if (!insert(target, text)) notify("failed");
      } finally {
        busy = false;
      }
    };
  }

  globalThis.PrivonPasteGate = Object.freeze({ normalize, sha256Hex, createPasteHandler });
})();
