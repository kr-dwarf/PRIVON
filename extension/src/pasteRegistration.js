// PRIVON paste check: the content script exists on a page only while the user has it switched on (default off), and only on the five
// supported origins. This module registers or removes it and passes the page's questions to the native session.

import { SUPPORTED_ORIGINS } from "./origin.js";

export const PASTE_SCRIPT_ID = "privon-paste";
export const PASTE_SCRIPT_FILES = Object.freeze(["paste/gate.js", "paste/paste.js"]);

export async function syncPasteRegistration(chromeApi) {
  const stored = await chromeApi.storage.local.get("pasteCheck");
  const registered = (await chromeApi.scripting.getRegisteredContentScripts({ ids: [PASTE_SCRIPT_ID] })).length > 0;
  const wanted = stored.pasteCheck === true;

  if (wanted && !registered) {
    await chromeApi.scripting.registerContentScripts([
      {
        id: PASTE_SCRIPT_ID,
        js: [...PASTE_SCRIPT_FILES],
        matches: SUPPORTED_ORIGINS.map((origin) => `${origin}/*`),
        runAt: "document_start",
        allFrames: true,
        persistAcrossSessions: true,
      },
    ]);
  } else if (!wanted && registered) {
    await chromeApi.scripting.unregisterContentScripts({ ids: [PASTE_SCRIPT_ID] });
  }
}

export function startPasteCheck(chromeApi, session) {
  let last = Promise.resolve();
  const sync = () => {
    last = last.then(() => syncPasteRegistration(chromeApi)).catch(() => {});
    return last;
  };

  chromeApi.storage.onChanged.addListener((changes, area) => {
    if (area === "local" && "pasteCheck" in changes) void sync();
  });

  // an update clears registered scripts, so they are put back without waiting for the next reason to start the worker
  chromeApi.runtime.onInstalled?.addListener(() => void sync());
  chromeApi.runtime.onStartup?.addListener(() => void sync());

  chromeApi.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (sender?.id !== chromeApi.runtime.id) return false;
    // the options page asks what is really in place, which is not always what was switched
    if (message?.type === "privon-paste-state") {
      sync()
        .then(async () => ({
          wanted: (await chromeApi.storage.local.get("pasteCheck")).pasteCheck === true,
          registered: (await chromeApi.scripting.getRegisteredContentScripts({ ids: [PASTE_SCRIPT_ID] })).length > 0,
        }))
        .then(sendResponse, () => sendResponse(null));
      return true;
    }
    if (message?.type !== "privon-paste-check") return false;
    session.checkPaste(message.hash).then(
      (allowed) => sendResponse({ allowed }),
      () => sendResponse({ allowed: false }),
    );
    return true; // the answer comes later
  });

  void sync();
}
