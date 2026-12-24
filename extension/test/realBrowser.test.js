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
await step("reconnected", async () => {
  ports[0].listeners.disconnect();
  await new Promise((resolve) => setTimeout(resolve, 1600));
  return ports.length === 2;
});
await step("stopped", async () => {
  ports.at(-1).listeners.disconnect();
  session.stop();
  return true;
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

// the extension files the local server hands out, listed from disk: a request only ever names one of these, it never builds a path
const scripts = new Map(fs.readdirSync(path.join(extensionRoot, "src")).map((name) => [`/src/${name}`, fs.readFileSync(path.join(extensionRoot, "src", name))]));

async function runInBrowser(browser) {
  let report;
  const reported = new Promise((resolve) => { report = resolve; });
  const server = http.createServer((req, res) => {
    const reply = (type, body) => { res.writeHead(200, { "content-type": type }); res.end(body); };
    if (req.method === "POST" && req.url === "/result") {
      let body = "";
      req.on("data", (d) => (body += d));
      req.on("end", () => { reply("text/plain", "ok"); report(JSON.parse(body)); });
    } else if (req.url === "/") reply("text/html", pageSource);
    else if (req.url === "/worker.js") reply("text/javascript", workerSource);
    else if (scripts.has(req.url)) reply("text/javascript", scripts.get(req.url));
    else { res.writeHead(404); res.end(); }
  });
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), "privon-browser-test-"));
  const flags = ["--headless=new", "--no-first-run", "--no-default-browser-check", "--disable-gpu", "--disable-extensions", `--user-data-dir=${profile}`];
  if (process.env.CI && process.platform === "linux") flags.push("--no-sandbox");
  const child = spawn(browser, [...flags, `http://127.0.0.1:${server.address().port}/`], { stdio: "ignore" });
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

test("the session reconnects in a real browser worker", { skip: !browser && !process.env.CI ? "no Chrome or Edge on this computer" : false }, async () => {
  assert.ok(browser, "CI must have a browser: without one this check would silently not happen");
  const result = await runInBrowser(browser);

  assert.deepEqual(result, { ran: true, errors: [], reconnected: true, stopped: true });
});
