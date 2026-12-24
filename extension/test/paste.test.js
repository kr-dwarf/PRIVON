import { test } from "node:test";
import assert from "node:assert/strict";
import "../paste/gate.js";
import { PrivonSession } from "../src/session.js";
import { syncPasteRegistration, startPasteCheck, PASTE_SCRIPT_ID } from "../src/pasteRegistration.js";
import { buildPasteCheck, parsePasteVerdict } from "../src/protocol.js";

const { sha256Hex, createPasteHandler } = globalThis.PrivonPasteGate;

function pasteEvent(text) {
  const event = {
    target: { id: "box" },
    prevented: false,
    stopped: false,
    clipboardData: { getData: (type) => (type === "text/plain" ? text : "") },
    preventDefault() { this.prevented = true; },
    stopImmediatePropagation() { this.stopped = true; },
  };
  return event;
}

function handlerWith(ask) {
  const log = { inserted: [], notices: [], asked: [] };
  const handler = createPasteHandler({
    hash: sha256Hex,
    ask: async (hash) => { log.asked.push(hash); return ask(hash); },
    insert: (_target, text) => { log.inserted.push(text); return true; },
    notify: (kind) => log.notices.push(kind),
    isTrusted: () => true,
  });
  return { handler, log };
}

test("line ends are hashed as \\n, and only the hash is asked about", async () => {
  assert.equal(await sha256Hex("a\r\nb"), await sha256Hex("a\nb"));
  const { handler, log } = handlerWith(() => true);
  await handler(pasteEvent("합성 글"));
  assert.match(log.asked[0], /^[0-9a-f]{64}$/);
  assert.equal(log.asked[0].includes("합성"), false);
});

test("an allowed text is inserted; a refused one, an error or a missing answer is not", async () => {
  for (const [ask, inserted] of [[() => true, 1], [() => false, 0], [() => undefined, 0], [() => "true", 0], [() => { throw new Error("x"); }, 0]]) {
    const { handler, log } = handlerWith(ask);
    const event = pasteEvent("text");
    await handler(event);
    assert.equal(event.prevented, true);
    assert.equal(log.inserted.length, inserted);
    assert.deepEqual(log.notices, inserted ? [] : ["blocked"]);
  }
});

test("a paste without text is left to the page; a second paste while one is being asked is dropped", async () => {
  const formatted = handlerWith(() => true);
  const html = pasteEvent("");
  html.clipboardData.types = ["text/html"];
  await formatted.handler(html);
  assert.equal(html.prevented, true);
  assert.deepEqual(formatted.log.notices, ["blocked"]);
  assert.deepEqual(formatted.log.asked, []);

  const picture = handlerWith(() => true);
  const image = pasteEvent("");
  image.clipboardData.types = ["text/html", "Files"];
  await picture.handler(image);
  assert.equal(image.prevented, false);

  const empty = handlerWith(() => true);
  const files = pasteEvent("");
  await empty.handler(files);
  assert.equal(files.prevented, false);

  let answer;
  const slow = handlerWith(() => new Promise((resolve) => { answer = resolve; }));
  const first = slow.handler(pasteEvent("one"));
  const second = pasteEvent("two");
  await slow.handler(second);
  assert.equal(second.prevented, true);
  while (!answer) await new Promise((resolve) => setImmediate(resolve));
  answer(true);
  await first;
  assert.deepEqual(slow.log.inserted, ["one"]);
});

function fakeSession({ connected = true } = {}) {
  const posted = [];
  const listeners = {};
  const port = {
    postMessage: (m) => posted.push(m),
    onMessage: { addListener: (f) => { listeners.message = f; } },
    onDisconnect: { addListener: (f) => { listeners.disconnect = f; } },
    disconnect() {},
  };
  const event = { addListener() {} };
  const timers = [];
  const session = new PrivonSession({
    chromeApi: {
      runtime: { connectNative: () => port },
      tabs: { onActivated: event, onUpdated: event, query: async () => [] },
      windows: { onFocusChanged: event, getLastFocused: async () => null },
    },
    setTimeoutFn: (fn) => { timers.push(fn); return timers.length; },
    clearTimeoutFn: () => {},
  });
  session.start();
  if (connected) listeners.message({ v: 1, type: "HelloAck", accepted: true });
  return { session, posted, listeners, timers };
}

const HASH = "a".repeat(64);

test("the session asks with a hash and believes only its own verdict", async () => {
  const { session, posted, listeners } = fakeSession();
  const answer = session.checkPaste(HASH);
  const sent = posted.at(-1);
  assert.deepEqual(sent, buildPasteCheck(sent.id, HASH));
  listeners.message({ v: 1, type: "PasteVerdict", id: "other", allowed: true });
  listeners.message({ v: 1, type: "PasteVerdict", id: sent.id, allowed: true, extra: 1 });
  listeners.message({ v: 1, type: "PasteVerdict", id: sent.id, allowed: true });
  assert.equal(await answer, true);
  assert.equal(parsePasteVerdict({ v: 1, type: "PasteVerdict", id: "p1", allowed: "yes" }), null);
});

test("no connection, a bad hash, a timeout and a disconnect all refuse", async () => {
  assert.equal(await fakeSession({ connected: false }).session.checkPaste(HASH), false);
  assert.equal(await fakeSession().session.checkPaste("ABC"), false);

  const timed = fakeSession();
  const late = timed.session.checkPaste(HASH);
  timed.timers.at(-1)();
  assert.equal(await late, false);

  const dropped = fakeSession();
  const pending = dropped.session.checkPaste(HASH);
  dropped.listeners.disconnect();
  assert.equal(await pending, false);
});

function fakeChrome(stored) {
  const calls = [];
  let registered = [];
  let onMessage;
  return {
    calls,
    message: (m, sender) => new Promise((resolve) => { if (onMessage(m, sender, resolve) !== true) resolve(undefined); }),
    storage: { local: { get: async () => stored }, onChanged: { addListener() {} } },
    scripting: {
      getRegisteredContentScripts: async () => registered,
      registerContentScripts: async (scripts) => { calls.push(scripts[0]); registered = scripts; },
      unregisterContentScripts: async () => { calls.push("unregister"); registered = []; },
    },
    runtime: { id: "self", onMessage: { addListener: (f) => { onMessage = f; } } },
  };
}

test("off by default; on registers exactly the two files on the five origins; off again removes them", async () => {
  const off = fakeChrome({});
  await syncPasteRegistration(off);
  assert.deepEqual(off.calls, []);

  const stored = { pasteCheck: true };
  const chrome = fakeChrome(stored);
  await syncPasteRegistration(chrome);
  assert.equal(chrome.calls[0].id, PASTE_SCRIPT_ID);
  assert.deepEqual(chrome.calls[0].js, ["paste/gate.js", "paste/paste.js"]);
  assert.equal(chrome.calls[0].matches.length, 5);
  stored.pasteCheck = false;
  await syncPasteRegistration(chrome);
  assert.equal(chrome.calls[1], "unregister");
});

test("only this extension's own page script is answered", async () => {
  const chrome = fakeChrome({});
  startPasteCheck(chrome, { checkPaste: async () => true });
  assert.deepEqual(await chrome.message({ type: "privon-paste-check", hash: HASH }, { id: "self" }), { allowed: true });
  assert.equal(await chrome.message({ type: "privon-paste-check", hash: HASH }, { id: "other" }), undefined);
  assert.equal(await chrome.message({ type: "something" }, { id: "self" }), undefined);
});
