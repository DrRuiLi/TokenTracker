const assert = require("node:assert/strict");
const { test } = require("node:test");
const {
  notePanelPresence,
  outputSaysPresent,
  probeCommand,
  probePanelPresent,
  readPanelState,
  resetPanelState,
} = require("./panel-probe");

test("side-screen probe treats powershell output as present or absent", () => {
  assert.equal(outputSaysPresent("present\r\n"), true);
  assert.equal(outputSaysPresent("absent"), false);
  assert.match(probeCommand(), /VID_87AD&PID_70DB/);
});

test("side-screen probe fails closed off Windows and when the command errors", async () => {
  assert.equal(await probePanelPresent({ platform: "linux", env: {} }), false);
  assert.equal(await probePanelPresent({ platform: "win32", env: { TOKENTRACKER_TRCC_FORCE: "1" } }), true);
  assert.equal(await probePanelPresent({
    platform: "win32",
    env: { TOKENTRACKER_TRCC_FORCE: "1", TOKENTRACKER_TRCC_DISABLE: "1" },
  }), true);
  assert.equal(await probePanelPresent({ platform: "win32", env: { TOKENTRACKER_TRCC_DISABLE: "1" } }), false);
  assert.equal(await probePanelPresent({
    platform: "win32",
    env: {},
    execFileImpl: () => { throw new Error("powershell missing"); },
  }), false);
});

test("side-screen probe reads a present device from the command callback", async () => {
  const present = await probePanelPresent({
    platform: "win32",
    env: {},
    execFileImpl: (_cmd, _args, _opts, cb) => {
      cb(null, "present\n");
      return { on() {} };
    },
  });
  assert.equal(present, true);
  const absent = await probePanelPresent({
    platform: "win32",
    env: {},
    execFileImpl: (_cmd, _args, _opts, cb) => {
      cb(new Error("timeout"));
      return { on() {} };
    },
  });
  assert.equal(absent, false);
});

test("panel presence state records the last probe", () => {
  resetPanelState();
  assert.deepEqual(readPanelState(), { present: false, checked: false });
  notePanelPresence(false);
  assert.deepEqual(readPanelState(), { present: false, checked: true });
  resetPanelState();
});
