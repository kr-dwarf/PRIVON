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
  // never accepted: waited for until the time limit, then refused, and nothing but the greeting was sent
  const silent = fakeSession({ connected: false });
  const unanswered = silent.session.checkPaste(HASH);
  silent.timers.at(-1)();
  assert.equal(await unanswered, false);
  assert.deepEqual(silent.posted.map((m) => m.type), ["Hello"]);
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

test("PRE06-03: switched off, an already open page is left to itself", async () => {
  const log = [];
  const handler = createPasteHandler({
    hash: sha256Hex, ask: async () => false, insert: () => true, notify: (k) => log.push(k), isTrusted: () => true, isOn: () => false,
  });
  const event = pasteEvent("text");
  await handler(event);
  assert.equal(event.prevented, false);
  assert.equal(event.stopped, false);
  assert.deepEqual(log, []);
});

test("PRE06-03: a place that changed while the answer was awaited gets nothing", async () => {
  let focused = "box";
  const log = { inserted: [], notices: [] };
  const handler = createPasteHandler({
    hash: sha256Hex,
    ask: async () => { focused = "other"; return true; },
    insert: (_target, text) => { log.inserted.push(text); return true; },
    notify: (kind) => log.notices.push(kind),
    isTrusted: () => true,
    place: () => { const at = focused; return () => focused === at; },
  });
  await handler(pasteEvent("text"));
  assert.deepEqual(log.inserted, []);
  assert.deepEqual(log.notices, ["moved"]);
});

test("PRE06-03: the options page is told what is really registered, also when registering fails", async () => {
  const chrome = fakeChrome({ pasteCheck: true });
  chrome.scripting.registerContentScripts = async () => { throw new Error("refused"); };
  startPasteCheck(chrome, { checkPaste: async () => true });
  assert.deepEqual(await chrome.message({ type: "privon-paste-state" }, { id: "self" }), { wanted: true, registered: false });

  const working = fakeChrome({ pasteCheck: true });
  startPasteCheck(working, { checkPaste: async () => true });
  assert.deepEqual(await working.message({ type: "privon-paste-state" }, { id: "self" }), { wanted: true, registered: true });
});

test("PRE06-03: a paste that finds no accepted connection waits for one, within the same limit", async () => {
  // the handshake has not been answered yet, as just after the worker was started again
  const starting = fakeSession({ connected: false });
  const first = starting.session.checkPaste(HASH);
  starting.listeners.message({ v: 1, type: "HelloAck", accepted: true });
  await new Promise((resolve) => setImmediate(resolve));
  const sent = starting.posted.at(-1);
  assert.equal(sent.type, "PasteCheck");
  starting.listeners.message({ v: 1, type: "PasteVerdict", id: sent.id, allowed: true });
  assert.equal(await first, true);

  // the connection dropped and the next attempt is still waiting its turn: a paste asks for it now
  const dropped = fakeSession();
  dropped.listeners.disconnect();
  const before = dropped.posted.length;
  const second = dropped.session.checkPaste(HASH);
  assert.equal(dropped.posted.at(before).type, "Hello");
  dropped.listeners.message({ v: 1, type: "HelloAck", accepted: true });
  await new Promise((resolve) => setImmediate(resolve));
  dropped.listeners.message({ v: 1, type: "PasteVerdict", id: dropped.posted.at(-1).id, allowed: true });
  assert.equal(await second, true);
});

test("PRE06-01: switching tabs or windows asks for a lost connection now, not at the end of the wait, and not over and over", () => {
  const handlers = {};
  const on = (name) => ({ addListener: (f) => { handlers[name] = f; } });
  let connects = 0;
  let listeners;
  let now = 100000;
  const session = new PrivonSession({
    chromeApi: {
      runtime: { connectNative: () => {
        connects += 1;
        listeners = {};
        return { postMessage() {}, disconnect() {}, onMessage: { addListener() {} }, onDisconnect: { addListener: (f) => { listeners.disconnect = f; } } };
      } },
      tabs: { onActivated: on("tab"), onUpdated: on("updated"), query: async () => [] },
      windows: { onFocusChanged: on("window"), getLastFocused: async () => null },
    },
    setTimeoutFn: () => 1,
    clearTimeoutFn: () => {},
    nowFn: () => now,
  });
  session.start();
  listeners.disconnect();
  assert.equal(connects, 1);

  handlers.window();
  assert.equal(connects, 1, "the attempt was only just made");
  now += 5000;
  handlers.window();
  assert.equal(connects, 2);
  listeners.disconnect();
  handlers.tab();
  assert.equal(connects, 2, "not over and over");
  now += 5000;
  handlers.tab();
  assert.equal(connects, 3);
});
