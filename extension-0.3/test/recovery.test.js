// PRE06 recovery, carried to the 0.3.x line: a greeting that is never answered, a focus change the browser did not report, and a lost
// connection asked for again when the user switches to a tab or window.
import { test } from "node:test";
import assert from "node:assert/strict";
import { PrivonSession } from "../src/session.js";

function rig({ focused = false } = {}) {
  const ports = [];
  const timers = [];
  const world = { focused, url: "https://claude.ai/x", hold: null };
  const event = { addListener() {} };
  const listeners = {};
  const on = (name) => ({ addListener: (f) => { listeners[name] = f; } });
  const session = new PrivonSession({
    chromeApi: {
      runtime: {
        connectNative: () => {
          const port = { posted: [], closed: false, listeners: {} };
          port.postMessage = (m) => port.posted.push(m);
          port.disconnect = () => { port.closed = true; };
          port.onMessage = { addListener: (f) => { port.listeners.message = f; } };
          port.onDisconnect = { addListener: (f) => { port.listeners.disconnect = f; } };
          ports.push(port);
          return port;
        },
      },
      tabs: {
        onActivated: on("tab"), onUpdated: event,
        query: async () => {
          const seen = [{ url: world.url, windowId: 1 }];   // what the browser saw when it was asked
          if (world.hold) { const held = world.hold; world.hold = null; await held; }
          return seen;
        },
      },
      windows: { onFocusChanged: event, getLastFocused: async () => ({ id: 1, focused: world.focused }) },
    },
    setTimeoutFn: (fn, ms) => { const timer = { fn, ms, cancelled: false }; timers.push(timer); return timer; },
    clearTimeoutFn: (timer) => { timer.cancelled = true; },
  });
  session.start();
  const fire = (ms) => { for (const timer of timers.filter((t) => !t.cancelled && t.ms === ms)) { timer.cancelled = true; timer.fn(); } };
  return { session, ports, world, listeners, fire, settle: () => new Promise((resolve) => setImmediate(resolve)) };
}

const accept = (port) => port.listeners.message({ v: 1, type: "HelloAck", accepted: true });
const nonce = "A".repeat(43);

test("a greeting that is never answered is given up and tried again", () => {
  const { ports, fire } = rig();

  fire(10000);
  assert.equal(ports[0].closed, true);
  fire(1000);

  assert.equal(ports.length, 2);
  assert.deepEqual(ports[1].posted.map((m) => m.type), ["Hello"]);
});

test("an answered greeting is left alone when the limit passes", async () => {
  const { ports, fire, settle } = rig();
  accept(ports[0]);
  await settle();

  fire(10000);

  assert.equal(ports[0].closed, false);
  assert.equal(ports.length, 1);
});

test("a focus change the browser never reported is told before the question is answered", async () => {
  const { ports, world, settle } = rig({ focused: false });
  accept(ports[0]);
  await settle();
  assert.equal(ports[0].posted.at(-1).focus, "NotFocused");

  world.focused = true;   // the window is in front now, and no event said so
  const before = ports[0].posted.length;
  ports[0].listeners.message({ v: 1, type: "ChallengeRequest", nonce });
  await settle();

  // answered as observed, and the state is told as well; PRIVON refuses this question and agrees with the next
  const sent = ports[0].posted.slice(before);
  assert.deepEqual(sent.map((m) => m.type).sort(), ["ChallengeResponse", "StateAssert", "StateInvalidate"]);
  assert.equal(sent.find((m) => m.type === "StateAssert").focus, "Focused");
  assert.equal(sent.find((m) => m.type === "ChallengeResponse").focus, "Focused");
});

test("a question answered late never puts an older state over a newer one", async () => {
  const { ports, world, listeners, settle } = rig({ focused: false });
  accept(ports[0]);
  await settle();

  world.focused = true;
  let release;
  world.hold = new Promise((resolve) => { release = resolve; });
  ports[0].listeners.message({ v: 1, type: "ChallengeRequest", nonce });   // observes the supported page, then waits
  await settle();
  world.url = "https://example.test/";   // the user moves to another tab meanwhile
  listeners.tab();
  await settle();
  release();
  await settle();
  await settle();

  const last = ports[0].posted.filter((m) => m.type === "StateAssert").at(-1);
  assert.equal(last.originResolution, "Unsupported");
  // and no state is ever asserted twice without taking the first back (PRIVON closes the connection on that)
  let asserted = false;
  for (const m of ports[0].posted) {
    if (m.type === "StateAssert") { assert.equal(asserted, false); asserted = true; }
    if (m.type === "StateInvalidate") asserted = false;
  }
});

test("an unchanged state is answered and nothing else", async () => {
  const { ports, settle } = rig({ focused: true });
  accept(ports[0]);
  await settle();

  const before = ports[0].posted.length;
  ports[0].listeners.message({ v: 1, type: "ChallengeRequest", nonce });
  await settle();

  assert.deepEqual(ports[0].posted.slice(before).map((m) => m.type), ["ChallengeResponse"]);
});

test("switching tabs or windows asks for a lost connection now, not at the end of the wait, and not over and over", () => {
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

test("an early reconnect takes over from the waiting retry: the old timer opens nothing more", () => {
  const handlers = {};
  const on = (name) => ({ addListener: (f) => { handlers[name] = f; } });
  const ports = [];
  const timers = [];
  let now = 100000;
  const session = new PrivonSession({
    chromeApi: {
      runtime: { connectNative: () => {
        const port = { listeners: {}, postMessage() {}, disconnect() {} };
        port.onMessage = { addListener: (f) => { port.listeners.message = f; } };
        port.onDisconnect = { addListener: (f) => { port.listeners.disconnect = f; } };
        ports.push(port);
        return port;
      } },
      tabs: { onActivated: on("tab"), onUpdated: on("updated"), query: async () => [] },
      windows: { onFocusChanged: on("window"), getLastFocused: async () => null },
    },
    setTimeoutFn: (fn, ms) => { const timer = { fn, ms, cancelled: false }; timers.push(timer); return timer; },
    clearTimeoutFn: (timer) => { timer.cancelled = true; },
    nowFn: () => now,
  });
  session.start();
  ports[0].listeners.disconnect();
  now += 5000;
  handlers.tab();
  assert.equal(ports.length, 2);

  for (const timer of timers.filter((t) => !t.cancelled && t.ms === 1000)) timer.fn();

  assert.equal(ports.length, 2);
  session.stop();
});

