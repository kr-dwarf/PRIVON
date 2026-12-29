// In a browser, setTimeout and clearTimeout refuse to run with any "this" but the global object ("TypeError: Illegal invocation"). Node's do not,
// and every other test injects its own timers, so the session built the way background.js builds it was never exercised. Found on a real device
// (QA 051co3): no paste check was ever answered and the automatic reconnect failed.
import { test } from "node:test";
import assert from "node:assert/strict";
import { PrivonSession } from "../src/session.js";

// Runs "body" with global timers that check their receiver as a browser does; the calls are recorded and run by hand.
async function withBrowserTimers(body) {
  const original = { setTimeout: globalThis.setTimeout, clearTimeout: globalThis.clearTimeout };
  const scheduled = [];
  const cleared = [];
  const check = (receiver) => {
    if (receiver !== undefined && receiver !== globalThis) throw new TypeError("Illegal invocation");
  };
  globalThis.setTimeout = function (fn, ms) {
    check(this);
    scheduled.push({ fn, ms });
    return scheduled.length;
  };
  globalThis.clearTimeout = function (handle) {
    check(this);
    cleared.push(handle);
  };
  try {
    await body({ scheduled, cleared });
  } finally {
    Object.assign(globalThis, original);
  }
}

function productionSession() {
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

  // no injected timers: exactly what background.js does
  return { session: new PrivonSession({ chromeApi }), ports };
}

test("a disconnected session reconnects with the browser's own timers", async () => {
  await withBrowserTimers(async ({ scheduled }) => {
    const { session, ports } = productionSession();
    session.start();
    ports[0].listeners.disconnect();

    // the greeting's time limit and, after the drop, the retry
    assert.deepEqual(scheduled.map((t) => t.ms), [10000, 1000]);
    scheduled[1].fn();
    assert.equal(ports.length, 2);
    session.stop();
  });
});

test("a paste check is sent, answered and timed out with the browser's own timers", async () => {
  await withBrowserTimers(async ({ scheduled, cleared }) => {
    const { session, ports } = productionSession();
    session.start();
    ports[0].listeners.message({ v: 1, type: "HelloAck", accepted: true });

    const answered = session.checkPaste("a".repeat(64));
    const sent = ports[0].posted.at(-1);
    assert.equal(sent.type, "PasteCheck");
    ports[0].listeners.message({ v: 1, type: "PasteVerdict", id: sent.id, allowed: true });
    assert.equal(await answered, true);
    assert.equal(cleared.length, 2);   // the greeting's limit and the answered check's

    const unanswered = session.checkPaste("b".repeat(64));
    scheduled.at(-1).fn();
    assert.equal(await unanswered, false);
    session.stop();
  });
});

test("stopping while a reconnect is waiting cancels it", async () => {
  await withBrowserTimers(async ({ cleared }) => {
    const { session, ports } = productionSession();
    session.start();
    ports[0].listeners.disconnect();
    session.stop();

    assert.equal(cleared.length, 2);   // the greeting's limit when the port dropped, the retry when stopped
  });
});
