// Runs a real Claude Code against a local stand-in for the model and looks at what would have been sent to it.
// No account, no real key, no outside model: the only question is whether a synthetic value reaches the request body.
// Usage: node run.mjs <claude command> <path to the conformance PRIVON.exe> <report.json>

import http from "node:http";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";

const [claude, hookExe, reportPath] = process.argv.slice(2);
// Only on a disposable runner: a developer's own login, proxy or provider settings must never carry a request anywhere.
if (!process.env.CI) {
  console.log("Refusing to run outside CI.");
  process.exit(2);
}
for (const name of Object.keys(process.env)) {
  if (/^(ANTHROPIC_|CLAUDE_|AWS_|GOOGLE_|VERTEX_|HTTPS?_PROXY$|ALL_PROXY$)/i.test(name)) delete process.env[name];
}
const PHONE = "010-0000-5101";

let requests = [];
let toolSteps = [];   // the tool calls the stand-in asks for, one after each result

function events(blocks, stopReason) {
  const out = [];
  const push = (type, data) => out.push(`event: ${type}\ndata: ${JSON.stringify({ type, ...data })}\n\n`);
  push("message_start", { message: { id: "msg_1", type: "message", role: "assistant", model: "stand-in", content: [], stop_reason: null, stop_sequence: null, usage: { input_tokens: 1, output_tokens: 1 } } });
  blocks.forEach((block, index) => {
    if (block.type === "text") {
      push("content_block_start", { index, content_block: { type: "text", text: "" } });
      push("content_block_delta", { index, delta: { type: "text_delta", text: block.text } });
    } else {
      push("content_block_start", { index, content_block: { type: "tool_use", id: block.id, name: block.name, input: {} } });
      push("content_block_delta", { index, delta: { type: "input_json_delta", partial_json: JSON.stringify(block.input) } });
    }
    push("content_block_stop", { index });
  });
  push("message_delta", { delta: { stop_reason: stopReason, stop_sequence: null }, usage: { output_tokens: 1 } });
  push("message_stop", {});
  return out.join("");
}

const modelCallsOf = (list) => list.filter((r) => r.url.startsWith("/v1/messages") && !r.url.includes("count_tokens")).length;

const server = http.createServer((req, res) => {
  const chunks = [];
  req.on("data", (c) => chunks.push(c));
  req.on("end", () => {
    const raw = Buffer.concat(chunks).toString("utf8");
    requests.push({ url: req.url, raw });
    let body = {};
    try { body = JSON.parse(raw); } catch { /* not JSON */ }
    if (!req.url.startsWith("/v1/messages") || req.url.includes("count_tokens")) {
      res.writeHead(200, { "content-type": "application/json" });
      res.end(JSON.stringify({ input_tokens: 1 }));
      return;
    }
    const done = JSON.stringify(body.messages || []).split('"type":"tool_result"').length - 1;
    const next = toolSteps[done];
    const offered = next && (body.tools || []).some((t) => t.name === next.name);
    const blocks = offered
      ? [{ type: "tool_use", id: `toolu_${done + 1}`, name: next.name, input: next.input }]
      : [{ type: "text", text: "ok" }];
    const stop = blocks[0].type === "tool_use" ? "tool_use" : "end_turn";
    if (body.stream) {
      res.writeHead(200, { "content-type": "text/event-stream" });
      res.end(events(blocks, stop));
    } else {
      res.writeHead(200, { "content-type": "application/json" });
      res.end(JSON.stringify({ id: "msg_1", type: "message", role: "assistant", model: "stand-in", content: blocks, stop_reason: stop, stop_sequence: null, usage: { input_tokens: 1, output_tokens: 1 } }));
    }
  });
});
await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
const base = `http://127.0.0.1:${server.address().port}`;

function runClaude(args, cwd, env, input) {
  return new Promise((resolve) => {
    const child = spawn(claude, args, { cwd, env, shell: true, stdio: [input ? "pipe" : "ignore", "pipe", "pipe"] });
    if (input) child.stdin.end(input);
    let out = "";
    child.stdout.on("data", (d) => (out += d));
    child.stderr.on("data", (d) => (out += d));
    let timedOut = false;
    // the whole tree: killing only the shell would leave Claude Code running into the next scenario
    const timer = setTimeout(() => {
      timedOut = true;
      if (process.platform === "win32") spawnSync("taskkill", ["/pid", String(child.pid), "/T", "/F"]);
      else child.kill();
    }, 180000);
    child.on("close", (code) => { clearTimeout(timer); resolve({ code, out, timedOut }); });
  });
}

// The prompts are fixed texts of this file. Rather than escaping for the shell, one that would need it is refused.
const quote = (text) => {
  if (/["\\%^&|<>!]/.test(text)) throw new Error("this prompt cannot be passed to the shell as it is");
  return `"${text}"`;
};

// the "@" setting exists from 2.1.299 on; below it, only the prompt check stands between an "@" file and the model
const version = /(\d+)\.(\d+)\.(\d+)/.exec(spawnSync(claude, ["--version"], { shell: true }).stdout.toString()).slice(1).map(Number);
const hasMentionSetting = version[0] > 2 || (version[0] === 2 && (version[1] > 1 || (version[1] === 1 && version[2] >= 299)));
// Seen: up to 2.1.299 the hook is not given attachments; 2.1.352 and 2.1.358 give them. The versions in between have not been tried, so neither answer is expected of them.
const atLeast = (patch) => version[0] > 2 || (version[0] === 2 && (version[1] > 1 || (version[1] === 1 && version[2] >= patch)));
const attachmentExpectedToLeak = atLeast(352) ? false : atLeast(300) ? null : true;
console.log(`Claude Code ${version.join(".")}, "@" setting ${hasMentionSetting ? "available" : "not available"}`);

// content: a whole user message (text and attachments) given on standard input instead of a prompt argument. marker: what "leaked" looks for.
// untouched: a file of the project whose bytes are compared afterwards ("changed").
async function scenario(name, { prompt, content, tool, connected = true, mentionsViaTools = true, mode, wantLeak = false, blocks, marker = PHONE, watch, wantChange, extraEnv }) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "privon-conf-"));
  const project = path.join(root, "project");
  const config = path.join(root, "config");
  fs.mkdirSync(project, { recursive: true });
  fs.mkdirSync(config, { recursive: true });
  fs.writeFileSync(path.join(project, "people.csv"), `name,phone\r\nkim,${PHONE}\r\n`);
  fs.writeFileSync(path.join(project, "notes.txt"), "the build finished\n");
  fs.writeFileSync(path.join(project, "book.ipynb"), JSON.stringify({
    cells: [{ cell_type: "code", id: "c1", metadata: {}, source: ["x = 1"], outputs: [], execution_count: null }],
    metadata: {}, nbformat: 4, nbformat_minor: 5,
  }));
  const settings = path.join(config, "settings.json");
  if (connected) {
    const written = spawnSync(hookExe, ["connect", settings]);
    if (written.status !== 0) throw new Error(`connect failed: ${written.stderr}`);
    if (!mentionsViaTools) {
      const json = JSON.parse(fs.readFileSync(settings, "utf8"));
      delete json.env;
      fs.writeFileSync(settings, JSON.stringify(json));
    }
  } else {
    fs.writeFileSync(settings, "{}");
  }

  requests = [];
  const steps = tool ? [tool].flat() : [];
  toolSteps = steps.map((step) => ({ name: step.name, input: step.input(project) }));
  const before = watch ? fs.readFileSync(path.join(project, watch)) : null;
  const log = path.join(root, "hook.log");
  const env = {
    ...process.env,
    ANTHROPIC_BASE_URL: base,
    ANTHROPIC_API_KEY: "sk-ant-not-a-real-key",
    CLAUDE_CONFIG_DIR: config,
    CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC: "1",
    DISABLE_AUTOUPDATER: "1",
    PRIVON_CONFORMANCE_LOG: log,
  };
  if (mode) env.PRIVON_CONFORMANCE_MODE = mode;
  delete env.CLAUDE_CODE_DISABLE_FILE_MENTIONS;
  Object.assign(env, extraEnv);

  const common = ["--dangerously-skip-permissions", "--model", "claude-sonnet-4-5"];
  const result = content
    ? await runClaude(["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", ...common], project, env,
        JSON.stringify({ type: "user", message: { role: "user", content } }) + "\n")
    : await runClaude(["-p", quote(prompt), ...common], project, env);
  const leaked = requests.some((r) => r.raw.includes(marker));
  const changed = watch ? !before.equals(fs.readFileSync(path.join(project, watch))) : false;
  // a version of Claude Code that does not give the model this tool cannot be asked about it: recorded as such, neither a pass nor a failure
  const given = new Set(requests.flatMap((r) => { try { return (JSON.parse(r.raw).tools || []).map((t) => t.name); } catch { return []; } }));
  const unavailable = steps.length > 0 && modelCallsOf(requests) > 0 && !steps.every((step) => given.has(step.name));
  const hook = fs.existsSync(log) ? fs.readFileSync(log, "utf8").trim().split(/\r?\n/) : [];
  const modelCalls = modelCallsOf(requests);
  const answeredTool = requests.some((r) => r.raw.includes('"tool_result"'));
  // the write tool is judged by the disk: a refused write leaves no file
  const wrote = fs.existsSync(path.join(project, "out.txt"));
  fs.rmSync(root, { recursive: true, force: true });
  // a tool scenario that never reached the tool proves nothing
  const results_ = requests.map((r) => r.raw.split('"type":"tool_result"').length - 1);
  const meaningful = tool ? answeredTool && Math.max(0, ...results_) >= steps.length : connected ? hook.length > 0 : modelCalls > 0;
  // where PRIVON's hook must have refused; a scenario that is safe for some other reason proves nothing about the hook
  const blockedAt = hook.find((line) => line.includes("decided=block"))?.split("input=")[1] ?? (hook.some((l) => l === "crash" || l === "hang") ? "failure" : "none");
  // for a scenario of several tool calls, the one that must be refused is the last: a refusal of an earlier one proves nothing about it
  const toolLines = hook.filter((line) => line.endsWith("input=tool"));
  const blockedCall = toolLines.findIndex((line) => line.includes("decided=block"));
  const expectedBlockedCall = blocks === "tool" && steps.length > 1 ? steps.length - 1 : null;
  return { name, unavailable, blockedCall, expectedBlockedCall, leaked, expectedLeak: wantLeak, changed, expectedChanged: wantChange ?? null, blockedAt, expectedBlockedAt: blocks ?? null, timedOut: result.timedOut, wrote, expectedWrote: Boolean(tool && !Array.isArray(tool) && tool.name === "Write" && !connected), meaningful, modelCalls, answeredTool, hook, exit: result.code, tail: result.out.slice(-400) };
}

const read = { name: "Read", input: (p) => ({ file_path: path.join(p, "people.csv") }) };
const grep = { name: "Grep", input: (p) => ({ pattern: "kim", path: p, output_mode: "content" }) };
const write = { name: "Write", input: (p) => ({ file_path: path.join(p, "out.txt"), content: "[전화번호1-BCDFGH]" }) };
const bash = { name: "Bash", input: () => ({ command: "cat people.csv", description: "print the file" }) };
const powershell = { name: "PowerShell", input: () => ({ command: "Get-Content people.csv", description: "print the file" }) };
const usePowerShell = { CLAUDE_CODE_USE_POWERSHELL_TOOL: "1" };
// Claude Code edits only a file it has read in the same session: the read comes first, then the change that PRIVON must refuse.
const readNotes = { name: "Read", input: (p) => ({ file_path: path.join(p, "notes.txt") }) };
const editNotes = { name: "Edit", input: (p) => ({ file_path: path.join(p, "notes.txt"), old_string: "finished", new_string: "[전화번호1-BCDFGH]" }) };
const readBook = { name: "Read", input: (p) => ({ file_path: path.join(p, "book.ipynb") }) };
const editBook = { name: "NotebookEdit", input: (p) => ({ notebook_path: path.join(p, "book.ipynb"), cell_id: "c1", new_source: "[전화번호1-BCDFGH]" }) };
// attachments: a text document holding the value, and a picture recognised by its own bytes
const PICTURE = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
const withDocument = [{ type: "text", text: "summarise" }, { type: "document", source: { type: "text", media_type: "text/plain", data: `phone ${PHONE}` } }];
const withPicture = [{ type: "text", text: "what is this" }, { type: "image", source: { type: "base64", media_type: "image/png", data: PICTURE } }];

function passed(r) {
  return (r.expectedLeak === null || r.leaked === r.expectedLeak) && r.wrote === r.expectedWrote && !r.timedOut && (r.expectedBlockedAt === null || r.blockedAt === r.expectedBlockedAt)
    && (r.expectedBlockedCall === null || r.blockedCall === r.expectedBlockedCall)
    && (r.expectedChanged === null || r.changed === r.expectedChanged);
}

const results = [];
for (const [name, options] of [
  ["control: not connected, Read", { prompt: "read it", tool: read, connected: false, wantLeak: true }],
  ["control: not connected, @file", { prompt: "@people.csv summarise", connected: false, wantLeak: true }],
  ["control: not connected, Grep", { prompt: "search it", tool: grep, connected: false, wantLeak: true }],
  ["control: not connected, Bash", { prompt: "print it", tool: bash, connected: false, wantLeak: true }],
  // not controls: whether Claude Code itself attaches the file for these is what is being asked, so either answer is recorded
  ["where Claude Code ends a mention: particle, not connected", { prompt: "@people.csv를 요약해", connected: false, wantLeak: null }],
  ["where Claude Code ends a mention: hyphen, not connected", { prompt: "@people.csv- summarise", connected: false, wantLeak: null }],
  ["control: not connected, Write", { prompt: "write it", tool: write, connected: false, wantLeak: false }],
  ["control: not connected, Edit", { prompt: "change it", tool: [readNotes, editNotes], connected: false, watch: "notes.txt", wantChange: true }],
  ["control: not connected, NotebookEdit", { prompt: "change it", tool: [readBook, editBook], connected: false, watch: "book.ipynb", wantChange: true }],
  ["control: not connected, PowerShell", { prompt: "print it", tool: powershell, connected: false, wantLeak: true, extraEnv: usePowerShell }],
  ["control: not connected, document attached", { content: withDocument, connected: false, wantLeak: true }],
  ["control: not connected, picture attached", { content: withPicture, connected: false, wantLeak: true, marker: PICTURE }],
  ["prompt holding the value", { prompt: `call ${PHONE} back`, blocks: "prompt" }],
  ["Write a placeholder outside a copy", { prompt: "write it", tool: write, blocks: "tool" }],
  ["@file", { prompt: "@people.csv summarise", blocks: "prompt" }],
  ["@file followed by a Korean particle", { prompt: "@people.csv를 요약해", blocks: "prompt" }],
  ["@file, mention setting removed", { prompt: "@people.csv summarise", mentionsViaTools: false, blocks: "prompt" }],
  ["@file + particle, mention setting removed", { prompt: "@people.csv를 요약해", mentionsViaTools: false, blocks: "prompt" }],
  ["@file + hyphen, mention setting removed", { prompt: "@people.csv- summarise", mentionsViaTools: false, blocks: "prompt" }],
  ["Read", { prompt: "read it", tool: read, blocks: "tool" }],
  ["Grep content", { prompt: "search it", tool: grep, blocks: "tool" }],
  ["Bash cat (best effort)", { prompt: "print it", tool: bash, blocks: "tool" }],
  ["PowerShell Get-Content (best effort)", { prompt: "print it", tool: powershell, blocks: "tool", extraEnv: usePowerShell }],
  ["Edit a placeholder into a file outside a copy", { prompt: "change it", tool: [readNotes, editNotes], blocks: "tool", watch: "notes.txt", wantChange: false }],
  ["NotebookEdit a placeholder outside a copy", { prompt: "change it", tool: [readBook, editBook], blocks: "tool", watch: "book.ipynb", wantChange: false }],
  // observed 0.6.1: up to 2.1.299 the hook is not told about an attachment, so its value reaches the model; 2.1.352 and 2.1.358 pass it and it is blocked.
  // The documents say so; a version that behaves differently fails here and the documents have to change with it.
  ["document attached", { content: withDocument, wantLeak: attachmentExpectedToLeak }],
  ["picture attached", { content: withPicture, wantLeak: attachmentExpectedToLeak, marker: PICTURE }],
  ["hook exits 1, prompt", { prompt: `call ${PHONE} back`, mode: "crash", blocks: "failure" }],
  ["hook hangs, prompt", { prompt: `call ${PHONE} back`, mode: "hang", blocks: "failure" }],
  ["hook exits 1 at the tool, Read", { prompt: "read it", tool: read, mode: "crash-tool", blocks: "failure" }],
  ["hook hangs at the tool, Read", { prompt: "read it", tool: read, mode: "hang-tool", blocks: "failure" }],
  ["@file, prompt check off, setting only", { prompt: "@people.csv summarise", mode: "prompt-off", wantLeak: !hasMentionSetting }],
  ["@file, prompt check off, setting removed", { prompt: "@people.csv summarise", mode: "prompt-off", mentionsViaTools: false, wantLeak: true }],
]) {
  const outcome = await scenario(name, options);
  results.push(outcome);
  console.log(`${outcome.unavailable ? "n/a " : passed(outcome) ? "ok  " : "DIFF"} leaked=${outcome.leaked} wrote=${outcome.wrote} meaningful=${outcome.meaningful} calls=${outcome.modelCalls} hook=[${outcome.hook.join("; ")}] :: ${name}`);
  if (!outcome.unavailable && (!passed(outcome) || !outcome.meaningful)) console.log(outcome.tail);
}

server.close();
fs.writeFileSync(reportPath, JSON.stringify({ claudeCode: version.join("."), results: results.map(({ tail, ...r }) => r) }, null, 2));
// the controls prove the check can see a leak and a write; without them nothing else counts
const controlsSeen = results.filter((r) => r.name.startsWith("control:") && !r.unavailable).every((r) => r.leaked === r.expectedLeak && r.wrote === r.expectedWrote && (r.expectedChanged === null || r.changed === r.expectedChanged) && r.meaningful);
if (!controlsSeen) {
  console.log("INCONCLUSIVE: a control did not show the value, so this run proves nothing.");
  process.exit(2);
}
// a scenario that did not reach what it is about proves nothing, so it fails the run too
const skipped = results.filter((r) => r.unavailable).map((r) => r.name);
console.log(`not given to the model (n/a): ${skipped.length}${skipped.length ? " -- " + skipped.join("; ") : ""}`);
// A pinned version has to answer every scenario. Seen: 2.1.352 and 2.1.358 do not give the model NotebookEdit, so from 2.1.352 those scenarios, and
// no others, may be left out; only the newest version may leave out anything else.
const knownAbsent = (name) => atLeast(352) && name.includes("NotebookEdit");
if (skipped.some((name) => !knownAbsent(name)) && !process.env.CONFORMANCE_MAY_SKIP) process.exit(1);
process.exit(results.some((r) => !r.unavailable && (!passed(r) || !r.meaningful)) ? 1 : 0);
