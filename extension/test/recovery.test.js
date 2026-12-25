// PRE06 QA (W1-W5): a connection that never gets its answer, and a browser that did not report a focus change.
import { test } from "node:test";
import assert from "node:assert/strict";
import { PrivonSession } from "../src/session.js";

function rig({ focused = false } = {}) {
  const ports = [];
  const timers = [];
  const world = { focused };
  const event = { addListener() {} };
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
      tabs: { onActivated: event, onUpdated: event, query: async () => [{ url: "https://claude.ai/x", windowId: 1 }] },
      windows: { onFocusChanged: event, getLastFocused: async () => ({ id: 1, focused: world.focused }) },
    },
    setTimeoutFn: (fn, ms) => { const timer = { fn, ms, cancelled: false }; timers.push(timer); return timer; },
    clearTimeoutFn: (timer) => { timer.cancelled = true; },
  });
  session.start();
  const fire = (ms) => { for (const timer of timers.filter((t) => !t.cancelled && t.ms === ms)) { timer.cancelled = true; timer.fn(); } };
  return { session, ports, world, fire, settle: () => new Promise((resolve) => setImmediate(resolve)) };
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

  const sent = ports[0].posted.slice(before);
  assert.deepEqual(sent.map((m) => m.type), ["StateInvalidate", "StateAssert", "ChallengeResponse"]);
  assert.equal(sent[1].focus, "Focused");
  assert.equal(sent[2].focus, "Focused");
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
