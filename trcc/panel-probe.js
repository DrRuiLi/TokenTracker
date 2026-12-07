// Presence of the Thermalright side screen (USB 87AD:70DB).
// Asks Windows which devices are plugged in. Does not load libusb and does
// not open the panel. Missing hardware fails closed so the host is not started.
// Lives under trcc/ so an upstream merge does not carry this file in src/.

const { execFile } = require("node:child_process");

const VID = "87AD";
const PID = "70DB";

const panelState = { present: false, checked: false };

function notePanelPresence(present) {
  panelState.present = Boolean(present);
  panelState.checked = true;
}

function readPanelState() {
  return { present: panelState.present, checked: panelState.checked };
}

function resetPanelState() {
  panelState.present = false;
  panelState.checked = false;
}

function probeCommand() {
  return [
    "$id = 'USB\\VID_87AD&PID_70DB*'",
    "$d = @(Get-PnpDevice -PresentOnly -InstanceId $id -ErrorAction SilentlyContinue)",
    "if ($d.Count -gt 0) { 'present' } else { 'absent' }",
  ].join("; ");
}

function outputSaysPresent(text) {
  return /\bpresent\b/i.test(String(text || ""));
}

function probePanelPresent({
  platform = process.platform,
  env = process.env,
  execFileImpl = execFile,
} = {}) {
  if (String(env.TOKENTRACKER_TRCC_FORCE || "") === "1") return Promise.resolve(true);
  if (String(env.TOKENTRACKER_TRCC_DISABLE || "") === "1") return Promise.resolve(false);
  if (platform !== "win32") return Promise.resolve(false);
  return new Promise((resolve) => {
    let settled = false;
    const finish = (value) => {
      if (settled) return;
      settled = true;
      resolve(Boolean(value));
    };
    try {
      const child = execFileImpl(
        "powershell.exe",
        ["-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", probeCommand()],
        { windowsHide: true, timeout: 8000, encoding: "utf8" },
        (err, stdout) => finish(!err && outputSaysPresent(stdout)),
      );
      if (child && typeof child.on === "function") child.on("error", () => finish(false));
    } catch {
      finish(false);
    }
  });
}

function launchWhenPanelPresent(opts, launch) {
  const log = opts.log || ((line) => process.stdout.write(line));
  const presentFn = typeof opts.panelPresent === "function"
    ? opts.panelPresent
    : () => probePanelPresent({ env: opts.env || process.env });
  const pollMs = opts.pollMs ?? 15000;
  const setIntervalImpl = opts.setIntervalImpl || setInterval;
  const clearIntervalImpl = opts.clearIntervalImpl || clearInterval;
  const handle = { child: null, stop() {} };
  let stopped = false;
  let timer = null;
  let starting = false;
  let loggedAbsent = false;
  let launched = null;

  const stop = () => {
    if (stopped) return;
    stopped = true;
    process.removeListener("exit", stop);
    if (timer != null) clearIntervalImpl(timer);
    timer = null;
    try { launched?.stop(); } catch { /* already gone */ }
  };
  handle.stop = stop;
  process.on("exit", stop);

  const spawnNow = () => {
    if (stopped || starting || launched) return;
    starting = true;
    if (timer != null) {
      clearIntervalImpl(timer);
      timer = null;
    }
    launched = launch();
    handle.child = launched?.child || null;
  };

  const tick = () => {
    if (stopped || starting || launched) return;
    Promise.resolve()
      .then(() => presentFn())
      .then((present) => {
        if (stopped || starting || launched) return;
        notePanelPresence(Boolean(present));
        if (!present) {
          if (!loggedAbsent) {
            loggedAbsent = true;
            log("[trcc] no side screen USB 87AD:70DB; side-screen host stays off (set TOKENTRACKER_TRCC_FORCE=1 to start anyway)\n");
          }
          return;
        }
        spawnNow();
      })
      .catch((error) => {
        if (stopped || starting || launched) return;
        notePanelPresence(false);
        if (!loggedAbsent) {
          loggedAbsent = true;
          log(`[trcc] side screen probe failed; host stays off: ${error?.message || error}\n`);
        }
      });
  };

  tick();
  timer = setIntervalImpl(tick, pollMs);
  if (timer && typeof timer.unref === "function") timer.unref();
  return handle;
}

module.exports = {
  VID,
  PID,
  notePanelPresence,
  readPanelState,
  resetPanelState,
  probeCommand,
  outputSaysPresent,
  probePanelPresent,
  launchWhenPanelPresent,
};
