const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");
const { startTrccSidecar } = require("../src/lib/trcc-sidecar");
const { readPanelState, resetPanelState } = require("./panel-probe");

function flush() {
  return new Promise((resolve) => setImmediate(resolve));
}

function fakeChild() {
  return {
    pid: 42,
    exitCode: null,
    signalCode: null,
    on() { return this; },
    kill() { this.exitCode = 0; },
  };
}

function launchEnv(dir) {
  const python = path.join(dir, "python.exe");
  const main = path.join(dir, "main.py");
  fs.writeFileSync(python, "");
  fs.writeFileSync(main, "");
  return {
    TOKENTRACKER_TRCC_PYTHON: python,
    TOKENTRACKER_TRCC_MAIN: main,
  };
}

test("side-screen host stays off when no panel is plugged in", async () => {
  resetPanelState();
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "tt-trcc-off-"));
  const spawned = [];
  const logs = [];
  const handle = startTrccSidecar({
    env: launchEnv(dir),
    usageFile: path.join(dir, "merged-usage.jsonl"),
    panelPresent: () => false,
    pollMs: 60000,
    setIntervalImpl: () => 1,
    clearIntervalImpl: () => {},
    log: (line) => logs.push(line),
    spawnImpl: (cmd, args) => {
      spawned.push({ cmd, args });
      return fakeChild();
    },
  });
  await flush();
  assert.equal(spawned.length, 0);
  assert.equal(handle.child, null);
  assert.equal(readPanelState().present, false);
  assert.equal(readPanelState().checked, true);
  assert.match(logs.join(""), /side-screen host stays off/);
  handle.stop();
  resetPanelState();
});

test("side-screen host starts after the panel appears", async () => {
  resetPanelState();
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "tt-trcc-on-"));
  const spawned = [];
  let present = false;
  const ticks = [];
  const handle = startTrccSidecar({
    env: launchEnv(dir),
    panelPresent: () => present,
    pollMs: 15000,
    setIntervalImpl: (fn) => {
      ticks.push(fn);
      return 1;
    },
    clearIntervalImpl: () => {},
    log: () => {},
    spawnImpl: (cmd, args) => {
      spawned.push({ cmd, args });
      return fakeChild();
    },
  });
  await flush();
  assert.equal(spawned.length, 0);
  present = true;
  ticks[0]();
  await flush();
  assert.equal(spawned.length, 1);
  assert.ok(spawned[0].args.includes("--serve"));
  assert.ok(spawned[0].args.includes("--parent-pid"));
  assert.equal(handle.child.pid, 42);
  ticks[0]();
  await flush();
  assert.equal(spawned.length, 1);
  handle.stop();
  assert.equal(handle.child.exitCode, 0);
  resetPanelState();
});

test("disabling the side screen still skips launch before the probe", async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "tt-trcc-disable-"));
  const spawned = [];
  const handle = startTrccSidecar({
    env: { ...launchEnv(dir), TOKENTRACKER_TRCC_DISABLE: "1" },
    panelPresent: () => true,
    setIntervalImpl: () => { throw new Error("should not poll"); },
    log: () => {},
    spawnImpl: () => {
      spawned.push(1);
      return fakeChild();
    },
  });
  await flush();
  assert.equal(handle, null);
  assert.equal(spawned.length, 0);
});
