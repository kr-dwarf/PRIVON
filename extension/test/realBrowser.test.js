// Runs the extension's session module, unchanged, in a module Worker of a real headless Chrome -- the closest thing to the service worker that
// needs no extension install and no dependency. A throwaway profile, a local server, no site is visited. It catches what Node cannot: rules
// that only a browser enforces (the receiver of its timers, among them).
import { test } from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";

const extensionRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

function findBrowser() {
  const candidates = [
    process.env.CHROME_PATH,
    "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
    "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe",
    "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
    "/usr/bin/google-chrome",
    "/usr/bin/chromium",
    "/usr/bin/chromium-browser",
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
  ];
  return candidates.find((c) => c && fs.existsSync(c)) ?? null;
}

const workerSource = `
import { PrivonSession } from "/src/session.js";

const result = { ran: false, errors: [] };
const ports = [];
const event = { addListener() {} };
const chromeApi = {
  runtime: {
    connectNative: () => {
      const port = { posted: [], listeners: {}, disconnect() {} };
      port.postMessage = (m) => port.posted.push(m);
      port.onMessage = { addListener: (f) => { port.listeners.message = f; } };
      port.onDisconnect = { addListener: (f) => { port.listeners.disconnect = f; } };
      ports.push(port);
      return port;
    },
  },
  tabs: { onActivated: event, onUpdated: event, query: async () => [] },
  windows: { onFocusChanged: event, getLastFocused: async () => null },
};

async function step(name, body) {
  try { result[name] = await body(); } catch (e) { result.errors.push(name + ": " + e.message); }
}

const session = new PrivonSession({ chromeApi });
session.start();
ports[0].listeners.message({ v: 1, type: "HelloAck", accepted: true });
await step("answered", async () => {
  const answer = session.checkPaste("a".repeat(64));
  const sent = ports[0].posted.at(-1);
  ports[0].listeners.message({ v: 1, type: "PasteVerdict", id: sent.id, allowed: true });
  return await answer;
});
await step("timedOut", async () => (await session.checkPaste("b".repeat(64))) === false);
await step("reconnected", async () => {
  ports[0].listeners.disconnect();
  await new Promise((resolve) => setTimeout(resolve, 1600));
  return ports.length === 2;
});
result.ran = true;
postMessage(result);
`;

const pageSource = `<!doctype html><meta charset="utf-8"><script type="module">
const send = (result) => fetch("/result", { method: "POST", body: JSON.stringify(result) });
const worker = new Worker("/worker.js", { type: "module" });
worker.onmessage = (e) => send(e.data);
worker.onerror = (e) => send({ ran: false, errors: ["worker: " + e.message] });
</script>`;

// The content scripts, the registration module and the session together in one real page, with a stand-in for chrome.* and the native port.
// The page's own paste event cannot be a trusted one, so the listener paste.js registers is taken and called with a stand-in event; hashing,
// messaging, the verdict and the insertion into the real elements are the browser's own.
const pastePageSource = `<!doctype html><meta charset="utf-8"><textarea id="area"></textarea><div id="rich" contenteditable="true"></div>
<script>
  window.listeners = {};
  const add = window.addEventListener.bind(window);
  window.addEventListener = (type, listener, capture) => { if (type === "paste") window.listeners.paste = listener; else add(type, listener, capture); };
  window.chrome = { runtime: { id: "self", sendMessage: null },
    storage: { local: { get: async () => ({ pasteCheck: true }) }, onChanged: { addListener: (f) => { window.switched = f; } } } };
</script>
<script src="/paste/gate.js"></script>
<script src="/paste/paste.js"></script>
<script type="module">
  import { PrivonSession } from "/src/session.js";
  import { startPasteCheck, syncPasteRegistration } from "/src/pasteRegistration.js";

  const result = { ran: false, errors: [] };
  addEventListener("error", (e) => result.errors.push(e.message));
  try {
    const event = { addListener() {} };
    const port = { listeners: {}, disconnect() {} };
    const checked = new Set();
    port.onMessage = { addListener: (f) => { port.listeners.message = f; } };
    port.onDisconnect = { addListener() {} };
    port.postMessage = (m) => {
      if (m.type === "PasteCheck") setTimeout(() => port.listeners.message({ v: 1, type: "PasteVerdict", id: m.id, allowed: checked.has(m.hash) }), 10);
    };
    let onMessage;
    let registered = [];
    const serviceWorker = {
      runtime: { id: "self", connectNative: () => port, onMessage: { addListener: (f) => { onMessage = f; } } },
      tabs: { onActivated: event, onUpdated: event, query: async () => [] },
      windows: { onFocusChanged: event, getLastFocused: async () => null },
      storage: { local: { get: async () => ({ pasteCheck: true }) }, onChanged: event },
      scripting: {
        getRegisteredContentScripts: async () => registered,
        registerContentScripts: async (scripts) => { registered = scripts; },
        unregisterContentScripts: async () => { registered = []; },
      },
    };
    window.chrome.runtime.sendMessage = (message) => new Promise((resolve) => { if (onMessage(message, { id: "self" }, resolve) !== true) resolve(undefined); });

    const session = new PrivonSession({ chromeApi: serviceWorker });
    session.start();
    port.listeners.message({ v: 1, type: "HelloAck", accepted: true });
    startPasteCheck(serviceWorker, session);
    await syncPasteRegistration(serviceWorker);
    result.registered = registered[0]?.js ?? null;

    const paste = async (target, text) => {
      await window.listeners.paste({ isTrusted: true, target, clipboardData: { getData: () => text, types: ["text/plain"] },
        preventDefault() {}, stopImmediatePropagation() {} });
    };
    const area = document.getElementById("area");
    const rich = document.getElementById("rich");
    checked.add(await globalThis.PrivonPasteGate.sha256Hex("checked line"));
    await paste(area, "checked line");
    await paste(rich, "checked line");
    result.area = area.value;
    result.rich = rich.textContent;
    area.value = "";
    await paste(area, "unchecked line");
    result.unchecked = area.value;
    result.notice = document.querySelector("[role=alert]")?.textContent.startsWith("PRIVON") ?? false;

    // the answer comes after the user has gone to another field: nothing is put anywhere
    const before = rich.textContent;
    area.focus();
    const late = paste(area, "checked line");
    rich.focus();
    await late;
    result.moved = area.value === "" && rich.textContent === before;

    // the same field, but the user has selected what is in it meanwhile: a paste would now replace it
    area.value = "keep me";
    area.focus();
    area.setSelectionRange(7, 7);
    const later = paste(area, "checked line");
    area.select();
    await later;
    result.selected = area.value === "keep me";
    area.value = "";

    // switched off, the script still in the page leaves the paste alone
    window.switched({ pasteCheck: { newValue: false } }, "local");
    let prevented = false;
    await window.listeners.paste({ isTrusted: true, target: area, clipboardData: { getData: () => "unchecked line", types: ["text/plain"] },
      preventDefault() { prevented = true; }, stopImmediatePropagation() {} });
    result.off = prevented === false;
    result.ran = true;
  } catch (e) {
    result.errors.push(e.message);
  }
  fetch("/result", { method: "POST", body: JSON.stringify(result) });
</script>`;

// the extension files the local server hands out, listed from disk: a request only ever names one of these, it never builds a path
const scripts = new Map(["src", "paste"].flatMap((folder) =>
  fs.readdirSync(path.join(extensionRoot, folder)).map((name) => [`/${folder}/${name}`, fs.readFileSync(path.join(extensionRoot, folder, name))])));

async function runInBrowser(browser, page = "/") {
  let report;
  const reported = new Promise((resolve) => { report = resolve; });
  const server = http.createServer((req, res) => {
    const reply = (type, body) => { res.writeHead(200, { "content-type": type }); res.end(body); };
    if (req.method === "POST" && req.url === "/result") {
      let body = "";
      req.on("data", (d) => (body += d));
      req.on("end", () => { reply("text/plain", "ok"); report(JSON.parse(body)); });
    } else if (req.url === "/") reply("text/html", pageSource);
    else if (req.url === "/paste-page") reply("text/html", pastePageSource);
    else if (req.url === "/worker.js") reply("text/javascript", workerSource);
    else if (scripts.has(req.url)) reply("text/javascript", scripts.get(req.url));
    else { res.writeHead(404); res.end(); }
  });
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), "privon-browser-test-"));
  const flags = ["--headless=new", "--no-first-run", "--no-default-browser-check", "--disable-gpu", "--disable-extensions", `--user-data-dir=${profile}`];
  if (process.env.CI && process.platform === "linux") flags.push("--no-sandbox");
  const child = spawn(browser, [...flags, `http://127.0.0.1:${server.address().port}${page}`], { stdio: "ignore" });
  let timer;
  try {
    return await Promise.race([
      reported,
      new Promise((_, reject) => { timer = setTimeout(() => reject(new Error("the browser reported nothing in 45 s")), 45000); }),
    ]);
  } finally {
    clearTimeout(timer);
    if (process.platform === "win32") spawnSync("taskkill", ["/pid", String(child.pid), "/T", "/F"], { stdio: "ignore" });
    else child.kill("SIGKILL");
    server.closeAllConnections();
    server.close();
    try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 }); } catch { /* the OS clears its temp folder */ }
  }
}

const browser = findBrowser();
const skip = !browser && !process.env.CI ? "no Chrome or Edge on this computer" : false;

test("the session works in a real browser worker", { skip }, async () => {
  assert.ok(browser, "CI must have a browser: without one this check would silently not happen");
  const result = await runInBrowser(browser);

  assert.deepEqual(result, { ran: true, errors: [], answered: true, timedOut: true, reconnected: true });
});

test("the paste check allows a checked text into real elements and blocks an unchecked one", { skip }, async () => {
  assert.ok(browser, "CI must have a browser: without one this check would silently not happen");
  const result = await runInBrowser(browser, "/paste-page");

  assert.deepEqual(result, {
    ran: true, errors: [], registered: ["paste/gate.js", "paste/paste.js"], area: "checked line", rich: "checked line", unchecked: "", notice: true, moved: true, selected: true, off: true,
  });
});
