"use strict";

/**
 * Spacedive — 120Hz GPU Electron Main Process (Kinetic Sleep + Lockout Guard + Live DWM PiP Edition).
 * - Single-Active-Display Per-Monitor DPI v2 overlay binding (display-added / display-removed / display-metrics-changed).
 * - Two-gear 120Hz (8ms) <-> Idle (120ms) cursor polling with cached bounds & raw coordinate delta check.
 * - Pill-scoped Win32 SetWindowRgn + render-process-gone / unresponsive passthrough safety net.
 * - Win32 Job Object (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE) preventing orphaned child processes on crash.
 * - Tier A 0% CPU 120Hz Live DWM Thumbnail PiP for occluded background targets inside popoverWin.
 */

const { app, BrowserWindow, Tray, Menu, globalShortcut, ipcMain, screen, desktopCapturer } = require("electron");
const { spawn } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");
const { performance } = require("perf_hooks");
const win32 = require("./win32");

app.commandLine.appendSwitch("enable-gpu-rasterization");
app.commandLine.appendSwitch("enable-zero-copy");
app.commandLine.appendSwitch("ignore-gpu-blocklist");

const args = process.argv.slice(1);
const startHidden = args.includes("--minimized") || args.includes("--tray");
const runDemoOnStart = args.includes("--demo");
const captureIdx = args.indexOf("--capture-verify");
const captureOutDir = captureIdx >= 0 && args[captureIdx + 1] ? args[captureIdx + 1] : null;
const deskShotIdx = args.indexOf("--desktop-shot");
const desktopShotPath = deskShotIdx >= 0 && args[deskShotIdx + 1] ? args[deskShotIdx + 1] : null;
const isVerifyRun = Boolean(captureOutDir || desktopShotPath);

if (isVerifyRun) {
  app.setPath("userData", path.join(os.tmpdir(), `spacedive-verify-${process.pid}`));
} else {
  const gotLock = app.requestSingleInstanceLock();
  if (!gotLock) {
    app.quit();
    process.exit(0);
  }
}

const ROOT_DIR = path.resolve(__dirname, "..");
const ICON_PATH = path.join(ROOT_DIR, "assets", "spacedive.ico");
const APP_ICON_PNG_PATH = path.join(ROOT_DIR, "assets", "mach-drop-256.png");
const TRAY_ICON_PNG_PATH = path.join(ROOT_DIR, "assets", "mach-drop-64.png");
function resolveWindowIconPath() {
  if (fs.existsSync(ICON_PATH)) return ICON_PATH;
  if (fs.existsSync(APP_ICON_PNG_PATH)) return APP_ICON_PNG_PATH;
  if (fs.existsSync(TRAY_ICON_PNG_PATH)) return TRAY_ICON_PNG_PATH;
  return undefined;
}
function resolveTrayIconPath() {
  if (fs.existsSync(ICON_PATH)) return ICON_PATH;
  if (fs.existsSync(TRAY_ICON_PNG_PATH)) return TRAY_ICON_PNG_PATH;
  if (fs.existsSync(APP_ICON_PNG_PATH)) return APP_ICON_PNG_PATH;
  return null;
}
const SETTINGS_PATH = path.join(ROOT_DIR, "spacedive_settings.json");
const BRIDGE_PY = path.join(ROOT_DIR, "src", "spacedive_bridge.py");
const VOICE_SYNC_EXE = path.join(ROOT_DIR, "bin", "SpacediveVoiceSync.exe");
const SYSTEM_PYTHON_FALLBACK = "C:\\Program Files\\Freefall\\brain\\python\\python.exe";
function resolveRuntimePython() {
  const envPy = (process.env.SPACEDIVE_PYTHON || "").trim();
  if (envPy && (envPy === "python" || envPy === "python.exe" || fs.existsSync(envPy))) {
    return envPy;
  }
  if (fs.existsSync(SYSTEM_PYTHON_FALLBACK)) {
    return SYSTEM_PYTHON_FALLBACK;
  }
  return "python";
}
function isPythonExecutableAvailable(pyCmd) {
  if (!pyCmd) return false;
  if (pyCmd === "python" || pyCmd === "python.exe") return true;
  return fs.existsSync(pyCmd);
}
const RUNTIME_PYTHON = resolveRuntimePython();
const BRIDGE_LOG_DIR = path.join(os.homedir(), ".spacedive");
const BRIDGE_LOG_PATH = path.join(BRIDGE_LOG_DIR, "spacedive-bridge.log");
const BRIDGE_LOG_MAX_BYTES = 512 * 1024;
const BRIDGE_LOG_KEEP_BYTES = 256 * 1024;
const VALID_MODES = ["dry-run", "background", "drive", "guide"];
const VALID_SKINS = ["manta", "aero_dart", "mach_drop", "parawing"];
const SKIN_LABELS = {
  manta: "Pelagic Manta",
  aero_dart: "Aero-Dart",
  mach_drop: "Mach Drop",
  parawing: "Para-Wing",
};
const OVERLAY_TOP_BLEED_DIP = isVerifyRun ? 0 : 64;
const POPOVER_WIDTH_DIP = 496;
const POPOVER_DEFAULT_HEIGHT_DIP = 310;
const Engine = require("./physics");

function normalizeMode(mode, fallback = "drive") {
  return typeof mode === "string" && VALID_MODES.includes(mode) ? mode : fallback;
}

function appendBridgeLog(rawLine) {
  if (isVerifyRun) return;
  try {
    const clean = String(rawLine ?? "").replace(/\r/g, "").trimEnd();
    if (!clean) return;
    fs.mkdirSync(BRIDGE_LOG_DIR, { recursive: true });
    const stamp = new Date().toISOString();
    const formatted =
      clean
        .split("\n")
        .map((ln) => `[${stamp}] ${ln}`)
        .join("\n") + "\n";
    const addBytes = Buffer.byteLength(formatted, "utf8");

    if (fs.existsSync(BRIDGE_LOG_PATH)) {
      const st = fs.statSync(BRIDGE_LOG_PATH);
      if (st.size + addBytes > BRIDGE_LOG_MAX_BYTES) {
        const buf = fs.readFileSync(BRIDGE_LOG_PATH);
        const sliceStart = Math.max(0, buf.length - BRIDGE_LOG_KEEP_BYTES);
        let aligned = sliceStart;
        while (aligned < buf.length && buf[aligned] !== 0x0a) aligned++;
        if (aligned < buf.length) aligned++;
        const kept = buf.subarray(aligned);
        fs.writeFileSync(BRIDGE_LOG_PATH, Buffer.concat([kept, Buffer.from(formatted, "utf8")]));
        return;
      }
    }
    fs.appendFileSync(BRIDGE_LOG_PATH, formatted, "utf8");
  } catch {}
}

let overlayWin = null;
let popoverWin = null;
let tray = null;
let rebuildTrayMenuFn = null;
let bridgeProc = null;
let voiceSyncProc = null;
let lastUserSpokenText = "";
let cursorTimer = null;
let isQuitting = false;
let suppressBlurUntil = 0;
let lastPopoverBlurHideAt = 0;
let overlayInteractiveMain = false;
let overlayHitKeyMain = "";
let parkedAgyWindow = null;

// Active display & cached bounds for zero-syscall cursor delta checks
let activeDisplayId = null;
let cachedActiveDisplay = null;
let cachedOverlayBounds = { x: 0, y: 0, width: 1440, height: 900 };
let pinnedDisplayUntilMs = 0;

// Active task tracking to prevent injected drive hotkeys from self-opening #promptInput
let bridgeTaskActive = false;
let bridgeTaskStartedAtMs = 0;

// Popover drag anchor (main-process DIP coordinates prevent mixed-DPI seam jitter)
let popoverDragAnchor = null;

// Tier A Live 120Hz Background DWM Thumbnail PiP state
const activePipState = {
  hwnd: 0,
  visibleInDom: false,
  rect: null,
};

function flushParkedAgyWindow(reMinimize = true) {
  if (!parkedAgyWindow) return;
  const st = parkedAgyWindow;
  parkedAgyWindow = null;
  win32.restoreParkedExternalWindow(st.hwnd, st.origEx, reMinimize);
}

let appConfig = {
  defaultMode: "drive",
  speedLevel: 3,
  mascotColor: "cyan",
  mascotSkin: "mach_drop",
  showAliceVoiceOrb: true,
  lightTheme: true,
  popoverOpen: !startHidden,
  followPointer: true,
  showEdgeAura: true,
  smartAutoCloak: true,
  mouseTakeoverYield: true,
  autoHideOnBlur: true,
  maxShadowOp: 0.26,
  overlayVisible: true,
  savedRoutines: [],
};

let settingsNeedUpgradeSave = false;

function loadPersistedSettings() {
  try {
    if (!fs.existsSync(SETTINGS_PATH)) return;
    const raw = JSON.parse(fs.readFileSync(SETTINGS_PATH, "utf8"));
    if (!raw || typeof raw !== "object") return;
    if (typeof raw.defaultMode === "string" && VALID_MODES.includes(raw.defaultMode)) {
      appConfig.defaultMode = raw.defaultMode;
    } else {
      settingsNeedUpgradeSave = true;
    }
    if (typeof raw.speedLevel === "number" && raw.speedLevel >= 1 && raw.speedLevel <= 5) {
      appConfig.speedLevel = Math.round(raw.speedLevel);
    }
    if (typeof raw.mascotColor === "string" && Engine.MANTA_PALETTES[raw.mascotColor]) {
      appConfig.mascotColor = raw.mascotColor;
    }
    if (typeof raw.mascotSkin === "string" && VALID_SKINS.includes(raw.mascotSkin)) {
      appConfig.mascotSkin = raw.mascotSkin;
    }
    if (typeof raw.showAliceVoiceOrb === "boolean") appConfig.showAliceVoiceOrb = raw.showAliceVoiceOrb;
    if (typeof raw.lightTheme === "boolean") appConfig.lightTheme = raw.lightTheme;
    if (typeof raw.followPointer === "boolean") appConfig.followPointer = raw.followPointer;
    if (typeof raw.showEdgeAura === "boolean") appConfig.showEdgeAura = raw.showEdgeAura;
    if (typeof raw.smartAutoCloak === "boolean") appConfig.smartAutoCloak = raw.smartAutoCloak;
    if (typeof raw.mouseTakeoverYield === "boolean") appConfig.mouseTakeoverYield = raw.mouseTakeoverYield;
    if (typeof raw.autoHideOnBlur === "boolean") appConfig.autoHideOnBlur = raw.autoHideOnBlur;
    if (Array.isArray(raw.savedRoutines)) {
      appConfig.savedRoutines = raw.savedRoutines.slice(0, 32);
    }
  } catch {}
}

function savePersistedSettings() {
  if (isVerifyRun) return;
  try {
    const payload = {
      defaultMode: normalizeMode(appConfig.defaultMode, "drive"),
      speedLevel: appConfig.speedLevel,
      mascotColor: appConfig.mascotColor,
      mascotSkin: appConfig.mascotSkin,
      showAliceVoiceOrb: appConfig.showAliceVoiceOrb,
      lightTheme: appConfig.lightTheme,
      followPointer: appConfig.followPointer,
      showEdgeAura: appConfig.showEdgeAura,
      smartAutoCloak: appConfig.smartAutoCloak,
      mouseTakeoverYield: appConfig.mouseTakeoverYield,
      autoHideOnBlur: appConfig.autoHideOnBlur,
      ...(Array.isArray(appConfig.savedRoutines) && appConfig.savedRoutines.length > 0
        ? { savedRoutines: appConfig.savedRoutines.slice(0, 32) }
        : {}),
    };
    fs.writeFileSync(SETTINGS_PATH, JSON.stringify(payload, null, 2) + "\n", "utf8");
  } catch {}
}

loadPersistedSettings();
const cliModeIdx = args.indexOf("--mode");
if (cliModeIdx >= 0 && args[cliModeIdx + 1] && VALID_MODES.includes(args[cliModeIdx + 1])) {
  appConfig.defaultMode = args[cliModeIdx + 1];
}
if (settingsNeedUpgradeSave && !isVerifyRun) {
  savePersistedSettings();
}
const cliColorIdx = args.indexOf("--color");
if (cliColorIdx >= 0 && args[cliColorIdx + 1] && Engine.MANTA_PALETTES[args[cliColorIdx + 1]]) {
  appConfig.mascotColor = args[cliColorIdx + 1];
}
const cliSkinIdx = args.indexOf("--skin");
if (cliSkinIdx >= 0 && args[cliSkinIdx + 1] && VALID_SKINS.includes(args[cliSkinIdx + 1])) {
  appConfig.mascotSkin = args[cliSkinIdx + 1];
}

let lastBridgeConnected = null;
let lastVoiceChatEvent = null;
let lastVoiceAudioEvent = null;

function isDriveTaskActivelyRunning() {
  if (!bridgeTaskActive) return false;
  if (normalizeMode(appConfig.defaultMode, "drive") !== "drive") return false;
  // Auto-expire stale flag if bridge gave no update for 90s
  if (bridgeTaskStartedAtMs > 0 && Date.now() - bridgeTaskStartedAtMs > 90000) {
    bridgeTaskActive = false;
    return false;
  }
  return true;
}

function getActiveOverlayDisplay() {
  if (cachedActiveDisplay && activeDisplayId !== null) {
    const found = screen.getAllDisplays().find((d) => d.id === activeDisplayId);
    if (found) {
      cachedActiveDisplay = found;
      return found;
    }
  }
  try {
    const cursorPt = screen.getCursorScreenPoint();
    const disp = screen.getDisplayNearestPoint(cursorPt) || screen.getPrimaryDisplay();
    activeDisplayId = disp.id;
    cachedActiveDisplay = disp;
    return disp;
  } catch {
    const primary = screen.getPrimaryDisplay();
    activeDisplayId = primary.id;
    cachedActiveDisplay = primary;
    return primary;
  }
}

function getOverlayDipBounds(targetDisplay) {
  const d = targetDisplay || getActiveOverlayDisplay();
  const b = d.bounds;
  // Keep width 1 DIP less than full display width whenever height >= display height (due to top bleed)
  // so Windows 11 DWM never classifies overlayWin as fullscreen-exclusive opaque black!
  return {
    x: b.x,
    y: b.y - OVERLAY_TOP_BLEED_DIP,
    width: Math.max(320, b.width - 1),
    height: b.height + OVERLAY_TOP_BLEED_DIP,
  };
}

function syncOverlayToDisplay(targetDisplay, forceApply = false) {
  const disp = targetDisplay || getActiveOverlayDisplay();
  const nextBounds = getOverlayDipBounds(disp);
  const changed =
    forceApply ||
    activeDisplayId !== disp.id ||
    cachedOverlayBounds.x !== nextBounds.x ||
    cachedOverlayBounds.y !== nextBounds.y ||
    cachedOverlayBounds.width !== nextBounds.width ||
    cachedOverlayBounds.height !== nextBounds.height;

  activeDisplayId = disp.id;
  cachedActiveDisplay = disp;
  cachedOverlayBounds = nextBounds;

  if (changed && overlayWin && !overlayWin.isDestroyed()) {
    forceOverlayClickThroughMain();
    overlayWin.setBounds(nextBounds, false);
    cachedOverlayBounds = overlayWin.getBounds();
    applyOverlayHardening();
    broadcastConfig();
  }
}

function resolveDisplayForPhysicalPoint(px, py) {
  try {
    const dip = screen.screenToDipPoint({
      x: Math.round(Number(px) || 0),
      y: Math.round(Number(py) || 0),
    });
    return screen.getDisplayNearestPoint(dip) || getActiveOverlayDisplay();
  } catch {
    return getActiveOverlayDisplay();
  }
}

function broadcastEvent(ev) {
  if (overlayWin && !overlayWin.isDestroyed()) {
    overlayWin.webContents.send("spacedive:event", ev);
  }
  if (popoverWin && !popoverWin.isDestroyed()) {
    popoverWin.webContents.send("spacedive:event", ev);
  }
}

function getTaskbarBottomInsetDip() {
  try {
    const disp = getActiveOverlayDisplay();
    const ob = cachedOverlayBounds || getOverlayDipBounds(disp);
    const overlayBottom = ob.y + ob.height;
    const workBottom = disp.workArea.y + disp.workArea.height;
    return Math.max(0, overlayBottom - workBottom);
  } catch {
    return 48;
  }
}

function broadcastConfig() {
  const payload = {
    ...appConfig,
    taskbarInsetDip: getTaskbarBottomInsetDip(),
    topBleedDip: OVERLAY_TOP_BLEED_DIP,
  };
  if (overlayWin && !overlayWin.isDestroyed()) {
    overlayWin.webContents.send("spacedive:state", payload);
  }
  if (popoverWin && !popoverWin.isDestroyed()) {
    popoverWin.webContents.send("spacedive:state", payload);
  }
}

function forceOverlayClickThroughMain() {
  overlayInteractiveMain = false;
  overlayHitKeyMain = "";
  if (overlayWin && !overlayWin.isDestroyed()) {
    win32.setOverlayClickThrough(overlayWin, true);
  }
}

function applyOverlayHardening() {
  if (!overlayWin || overlayWin.isDestroyed()) return;
  const excludeCapture = Boolean(appConfig.smartAutoCloak) && !isVerifyRun;
  win32.installFramelessPopupShield(overlayWin, {
    clickThrough: !overlayInteractiveMain,
    noActivate: true,
    excludeFromCapture: excludeCapture,
  });
}

function applyPopoverHardening(win) {
  if (!win || win.isDestroyed()) return;
  const excludeCapture = Boolean(appConfig.smartAutoCloak) && !isVerifyRun;
  win32.installFramelessPopupShield(win, {
    clickThrough: false,
    noActivate: false,
    excludeFromCapture: excludeCapture,
  });
}

function syncNativePipThumbnail(forceHide = false) {
  if (!popoverWin || popoverWin.isDestroyed()) return;
  if (!activePipState.hwnd) {
    win32.unregisterPipThumbnail(popoverWin);
    return;
  }
  const popVisible = !forceHide && popoverWin.isVisible();
  const pb = popoverWin.getBounds();
  const disp = screen.getDisplayNearestPoint({ x: pb.x + 40, y: pb.y + 40 }) || screen.getPrimaryDisplay();
  const sf = disp.scaleFactor || 1;
  win32.updatePipThumbnail(popoverWin, activePipState.hwnd, activePipState.rect, {
    visible: popVisible && activePipState.visibleInDom,
    scaleFactor: sf,
    clientAreaOnly: true,
  });
}

function clearNativePipTarget() {
  activePipState.hwnd = 0;
  activePipState.visibleInDom = false;
  activePipState.rect = null;
  if (popoverWin && !popoverWin.isDestroyed()) {
    win32.unregisterPipThumbnail(popoverWin);
  }
}

function physToOverlayDip(px, py) {
  const dip = screen.screenToDipPoint({ x: Math.round(Number(px) || 0), y: Math.round(Number(py) || 0) });
  const ob = cachedOverlayBounds;
  return { x: dip.x - ob.x, y: dip.y - ob.y };
}

function convertDrawArgsToDip(rawArgs) {
  const a = { ...(rawArgs || {}) };

  let refPhys = null;
  if ("x" in a && "y" in a) {
    refPhys = { x: a.x, y: a.y };
  } else if ("x1" in a && "y1" in a) {
    refPhys = { x: a.x1, y: a.y1 };
  } else if (Array.isArray(a.pts) && a.pts.length > 0) {
    const p0 = a.pts[0];
    if (Array.isArray(p0) && p0.length >= 2) refPhys = { x: p0[0], y: p0[1] };
    else if (p0 && typeof p0 === "object") refPhys = { x: p0.x, y: p0.y };
  }

  const targetDisp = refPhys ? resolveDisplayForPhysicalPoint(refPhys.x, refPhys.y) : getActiveOverlayDisplay();
  if (targetDisp && targetDisp.id !== activeDisplayId) {
    pinnedDisplayUntilMs = Date.now() + 1800;
    syncOverlayToDisplay(targetDisp);
  }
  const sf = (targetDisp && targetDisp.scaleFactor) || 1;

  if ("x" in a && "y" in a) {
    const p = physToOverlayDip(a.x, a.y);
    a.x = p.x;
    a.y = p.y;
  }
  if ("x1" in a && "y1" in a) {
    const p1 = physToOverlayDip(a.x1, a.y1);
    a.x1 = p1.x;
    a.y1 = p1.y;
  }
  if ("x2" in a && "y2" in a) {
    const p2 = physToOverlayDip(a.x2, a.y2);
    a.x2 = p2.x;
    a.y2 = p2.y;
  }
  if (Array.isArray(a.pts)) {
    a.pts = a.pts.map((pt) => {
      if (Array.isArray(pt) && pt.length >= 2) {
        const p = physToOverlayDip(pt[0], pt[1]);
        return [p.x, p.y];
      }
      if (pt && typeof pt === "object" && "x" in pt && "y" in pt) {
        return physToOverlayDip(pt.x, pt.y);
      }
      return pt;
    });
  }
  if (Array.isArray(a.moves)) {
    a.moves = a.moves.map((mv) =>
      Array.isArray(mv) && mv.length >= 2 ? [Number(mv[0] || 0) / sf, Number(mv[1] || 0) / sf] : mv
    );
  }
  if ("w" in a) a.w = Number(a.w) / sf;
  if ("h" in a) a.h = Number(a.h) / sf;
  if ("r" in a) a.r = Number(a.r) / sf;
  return a;
}

function sendToBridge(payload) {
  if (!bridgeProc || !bridgeProc.stdin || bridgeProc.killed) return;
  try {
    bridgeProc.stdin.write(JSON.stringify(payload) + "\n");
  } catch {}
}

function broadcastVoice(payload) {
  if (overlayWin && !overlayWin.isDestroyed()) {
    overlayWin.webContents.send("spacedive:voice", payload);
  }
}

function handleVoiceSyncEvent(evObj) {
  if (!evObj || !evObj.ev) return;
  if (evObj.ev === "agy_park") {
    if (evObj.parked && evObj.hwnd) {
      parkedAgyWindow = { hwnd: Number(evObj.hwnd), origEx: Number(evObj.origEx || 0) };
    } else {
      parkedAgyWindow = null;
    }
    return;
  }
  if (evObj.ev === "voice_chat") {
    lastVoiceChatEvent = evObj;
  } else if (evObj.ev === "audio") {
    lastVoiceAudioEvent = evObj;
  } else if (evObj.ev === "you_partial") {
    if (typeof evObj.text === "string" && evObj.text.trim()) {
      sendToBridge({ op: "voice_partial", text: evObj.text.trim() });
    }
  }
  broadcastVoice(evObj);
}

function startAliceVoiceSyncDaemon() {
  if (!fs.existsSync(VOICE_SYNC_EXE)) {
    appendBridgeLog(`[spacedive] SpacediveVoiceSync missing at ${VOICE_SYNC_EXE}`);
    return;
  }
  try {
    voiceSyncProc = spawn(VOICE_SYNC_EXE, [], {
      cwd: ROOT_DIR,
      windowsHide: true,
      stdio: ["pipe", "pipe", "ignore"],
      env: { ...process.env },
    });
    win32.assignProcessToJob(voiceSyncProc);

    let buf = "";
    voiceSyncProc.stdout.setEncoding("utf8");
    voiceSyncProc.stdout.on("data", (chunk) => {
      buf += chunk;
      let nl;
      while ((nl = buf.indexOf("\n")) >= 0) {
        const line = buf.slice(0, nl).trim();
        buf = buf.slice(nl + 1);
        if (!line || line[0] !== "{") continue;
        try {
          handleVoiceSyncEvent(JSON.parse(line));
        } catch {}
      }
    });

    voiceSyncProc.on("exit", () => {
      flushParkedAgyWindow(true);
      if (!isQuitting) {
        setTimeout(() => {
          if (!isQuitting) startAliceVoiceSyncDaemon();
        }, 2500);
      }
    });
  } catch {}
}

function startPythonSessionBridge() {
  if (!isPythonExecutableAvailable(RUNTIME_PYTHON) || !fs.existsSync(BRIDGE_PY)) {
    appendBridgeLog(`[spacedive] bridge missing: python=${RUNTIME_PYTHON} script=${BRIDGE_PY}`);
    broadcastEvent({ ui: "error", message: "Spacedive Python bridge not found" });
    return;
  }

  const initialMode = normalizeMode(appConfig.defaultMode, "drive");
  appendBridgeLog(`[spacedive] spawning python session bridge (mode=${initialMode})`);

  bridgeProc = spawn(RUNTIME_PYTHON, ["-B", BRIDGE_PY, "--mode", initialMode], {
    windowsHide: true,
    stdio: ["pipe", "pipe", "pipe"],
    env: { ...process.env, SPACEDIVE_DEFAULT_MODE: initialMode },
  });
  win32.assignProcessToJob(bridgeProc);

  let stdoutBuf = "";
  bridgeProc.stdout.setEncoding("utf8");
  bridgeProc.stdout.on("data", (chunk) => {
    stdoutBuf += chunk;
    let nl;
    while ((nl = stdoutBuf.indexOf("\n")) >= 0) {
      const line = stdoutBuf.slice(0, nl).trim();
      stdoutBuf = stdoutBuf.slice(nl + 1);
      if (!line || line[0] !== "{") continue;
      try {
        handleBridgeMessage(JSON.parse(line));
      } catch {}
    }
  });

  let stderrBuf = "";
  bridgeProc.stderr.setEncoding("utf8");
  bridgeProc.stderr.on("data", (chunk) => {
    stderrBuf += chunk;
    let nl;
    while ((nl = stderrBuf.indexOf("\n")) >= 0) {
      const line = stderrBuf.slice(0, nl).replace(/\r$/, "");
      stderrBuf = stderrBuf.slice(nl + 1);
      if (line.trim().length > 0) {
        appendBridgeLog(line);
      }
    }
  });

  bridgeProc.on("error", (err) => {
    appendBridgeLog(`[spacedive] bridge process error: ${err ? err.message : "unknown"}`);
  });

  bridgeProc.on("exit", (code, signal) => {
    bridgeTaskActive = false;
    clearNativePipTarget();
    if (stderrBuf.trim().length > 0) {
      appendBridgeLog(stderrBuf.replace(/\r$/, ""));
      stderrBuf = "";
    }
    if (!isQuitting) {
      appendBridgeLog(`[spacedive] bridge exited (code=${code}, signal=${signal || "none"}); restarting in 2s`);
      broadcastEvent({ ui: "disconnected" });
      setTimeout(() => {
        if (!isQuitting) startPythonSessionBridge();
      }, 2000);
    }
  });
}

function handleBridgeMessage(msg) {
  if (!msg || !msg.ui) return;

  if (msg.ui === "cloak_capture") {
    const hide = Boolean(msg.hide);
    if (appConfig.smartAutoCloak && !isVerifyRun) {
      if (hide && popoverWin && !popoverWin.isDestroyed() && popoverWin.isVisible()) {
        popoverWin.hide();
      }
      if (overlayWin && !overlayWin.isDestroyed()) {
        win32.setOverlayAlpha(overlayWin, hide ? 0 : 255);
      }
    }
    return;
  }

  if (msg.ui === "task") {
    if (msg.state === "active") {
      bridgeTaskActive = true;
      bridgeTaskStartedAtMs = Date.now();
    } else if (msg.state === "done" || msg.state === "stopped" || msg.state === "idle") {
      bridgeTaskActive = false;
      clearNativePipTarget();
    }
  } else if (
    msg.ui === "escape" ||
    msg.ui === "stopped" ||
    msg.ui === "error" ||
    msg.ui === "disconnected" ||
    msg.ui === "uipi_paused"
  ) {
    bridgeTaskActive = false;
    if (msg.ui !== "uipi_paused") {
      clearNativePipTarget();
    }
  } else if (msg.ui === "mode" && typeof msg.mode === "string" && VALID_MODES.includes(msg.mode)) {
    appConfig.defaultMode = msg.mode;
    if (msg.mode !== "background") {
      clearNativePipTarget();
    }
  }

  if (
    (msg.ui === "fly" || (msg.ui === "task" && msg.state === "active")) &&
    appConfig.smartAutoCloak &&
    normalizeMode(appConfig.defaultMode, "drive") !== "background" &&
    popoverWin &&
    !popoverWin.isDestroyed() &&
    popoverWin.isVisible() &&
    !isVerifyRun
  ) {
    popoverWin.hide();
  }

  if (msg.ui === "connected") {
    const desiredMode = normalizeMode(appConfig.defaultMode, "drive");
    msg = { ...msg, mode: desiredMode };
    lastBridgeConnected = msg;
    sendToBridge({ op: "set_mode", mode: desiredMode });
    sendToBridge({ op: "set_speed", level: appConfig.speedLevel });
    sendToBridge({ op: "set_takeover", enabled: Boolean(appConfig.mouseTakeoverYield) });
    if (Array.isArray(appConfig.savedRoutines) && appConfig.savedRoutines.length > 0) {
      sendToBridge({ op: "routines_set", routines: appConfig.savedRoutines.slice(0, 32) });
    }
  } else if (msg.ui === "pip_target") {
    const active = msg.active !== false && Number(msg.hwnd) > 0;
    activePipState.hwnd = active ? Number(msg.hwnd) : 0;
    if (!active) {
      clearNativePipTarget();
    } else {
      syncNativePipThumbnail();
    }
  } else if (msg.ui === "live_transcript") {
    const who = msg.role === "user" ? "you" : "alice";
    if (who === "you" && msg.text) {
      lastUserSpokenText = String(msg.text);
    }
    broadcastVoice({
      ev: "demo_voice",
      who,
      prevUser: lastUserSpokenText,
      text: String(msg.text || ""),
      energy: msg.final ? 0.55 : 0.88,
      hold_s: msg.final ? 2.4 : 1.6,
    });
  } else if (msg.ui === "fly") {
    bridgeTaskStartedAtMs = Date.now();
    const targetDisp = resolveDisplayForPhysicalPoint(msg.x, msg.y);
    if (targetDisp && targetDisp.id !== activeDisplayId) {
      pinnedDisplayUntilMs = Date.now() + 1800;
      syncOverlayToDisplay(targetDisp);
    } else {
      pinnedDisplayUntilMs = Date.now() + 1200;
    }
    const p = physToOverlayDip(msg.x, msg.y);
    msg = { ...msg, x: p.x, y: p.y };
  } else if (msg.ui === "draw") {
    msg = {
      ...msg,
      args: convertDrawArgsToDip(msg.args),
      ttl_s: msg.ttl_ms ? Number(msg.ttl_ms) / 1000 : 4.8,
    };
  } else if (msg.ui === "os_toast") {
    const rawLevel =
      typeof msg.level === "number" && Number.isFinite(msg.level) && msg.level >= 0
        ? Math.max(0, Math.min(100, msg.level))
        : undefined;
    msg = {
      ...msg,
      icon: typeof msg.icon === "string" ? msg.icon.trim() : "",
      title: String(msg.title || msg.summary || msg.label || msg.message || "Spacedive OS").trim(),
      detail: msg.title
        ? String(msg.detail ?? msg.subtitle ?? msg.message ?? "").trim()
        : String(msg.detail ?? msg.subtitle ?? "").trim(),
      level: rawLevel,
    };
  }
  broadcastEvent(msg);
}

function createOverlayWindow() {
  const initialDisp = getActiveOverlayDisplay();
  const vb = getOverlayDipBounds(initialDisp);
  cachedOverlayBounds = vb;

  overlayWin = new BrowserWindow({
    x: vb.x,
    y: vb.y,
    width: vb.width,
    height: vb.height,
    title: "",
    show: false,
    frame: false,
    transparent: true,
    backgroundColor: "#00000000",
    roundedCorners: false,
    hasShadow: false,
    alwaysOnTop: true,
    skipTaskbar: true,
    resizable: false,
    maximizable: false,
    fullscreenable: false,
    icon: resolveWindowIconPath(),
    webPreferences: {
      preload: path.join(__dirname, "preload.js"),
      contextIsolation: true,
      nodeIntegration: false,
      backgroundThrottling: false,
    },
  });

  overlayWin.setMenuBarVisibility(false);
  overlayWin.setAlwaysOnTop(true, "screen-saver", 0);
  overlayWin.setIgnoreMouseEvents(true);
  applyOverlayHardening();
  win32.setOverlayClickThrough(overlayWin, true);
  overlayWin.loadFile(path.join(__dirname, "overlay.html"));

  overlayWin.on("move", () => {
    if (overlayWin && !overlayWin.isDestroyed()) cachedOverlayBounds = overlayWin.getBounds();
  });
  overlayWin.on("resize", () => {
    if (overlayWin && !overlayWin.isDestroyed()) cachedOverlayBounds = overlayWin.getBounds();
  });

  // Desktop-Lockout Fail-Safe: force 100% passthrough if overlay renderer hangs or crashes!
  overlayWin.on("unresponsive", () => {
    forceOverlayClickThroughMain();
  });
  overlayWin.webContents.on("render-process-gone", () => {
    forceOverlayClickThroughMain();
  });

  overlayWin.on("show", () => applyOverlayHardening());
  overlayWin.once("ready-to-show", () => {
    cachedOverlayBounds = overlayWin.getBounds();
    applyOverlayHardening();
    overlayWin.showInactive();
  });

  overlayWin.webContents.on("did-finish-load", () => {
    applyOverlayHardening();
    broadcastConfig();
    if (lastBridgeConnected) overlayWin.webContents.send("spacedive:event", lastBridgeConnected);
    if (lastVoiceAudioEvent && lastVoiceAudioEvent.voiceOpen) {
      overlayWin.webContents.send("spacedive:voice", lastVoiceAudioEvent);
    }
    if (lastVoiceChatEvent) {
      overlayWin.webContents.send("spacedive:voice", lastVoiceChatEvent);
    }
  });
}

function positionPopoverNearTray() {
  if (!popoverWin || popoverWin.isDestroyed()) return;
  const cursorDip = screen.getCursorScreenPoint();
  const disp = screen.getDisplayNearestPoint(cursorDip) || screen.getPrimaryDisplay();
  const wa = disp.workArea;
  const [w, h] = popoverWin.getSize();
  const x = Math.max(wa.x + 8, wa.x + wa.width - w + 8);
  const y = Math.max(wa.y + 8, wa.y + wa.height - h + 8);
  popoverWin.setPosition(x, y, false);
}

function createPopoverWindow() {
  popoverWin = new BrowserWindow({
    width: POPOVER_WIDTH_DIP,
    height: POPOVER_DEFAULT_HEIGHT_DIP,
    title: "",
    show: false,
    frame: false,
    transparent: true,
    hasShadow: false,
    alwaysOnTop: true,
    skipTaskbar: true,
    resizable: false,
    maximizable: false,
    fullscreenable: false,
    icon: resolveWindowIconPath(),
    webPreferences: {
      preload: path.join(__dirname, "preload.js"),
      contextIsolation: true,
      nodeIntegration: false,
    },
  });

  popoverWin.setMenuBarVisibility(false);
  popoverWin.setAlwaysOnTop(true, "screen-saver", 1);
  applyPopoverHardening(popoverWin);
  applyOverlayHardening();
  positionPopoverNearTray();
  popoverWin.loadFile(path.join(__dirname, "popover.html"));

  popoverWin.on("show", () => {
    appConfig.popoverOpen = true;
    forceOverlayClickThroughMain();
    broadcastConfig();
    applyPopoverHardening(popoverWin);
    if (!popoverWin.isDestroyed()) {
      popoverWin.webContents.send("spacedive:popover-vis", true);
    }
    syncNativePipThumbnail(false);
  });

  popoverWin.on("hide", () => {
    appConfig.popoverOpen = false;
    syncNativePipThumbnail(true);
    if (!popoverWin.isDestroyed()) {
      popoverWin.webContents.send("spacedive:popover-vis", false);
    }
    broadcastConfig();
  });

  popoverWin.on("blur", () => {
    if (isVerifyRun || !appConfig.autoHideOnBlur) return;
    if (Date.now() < suppressBlurUntil) return;
    if (popoverWin && !popoverWin.isDestroyed() && popoverWin.isVisible()) {
      lastPopoverBlurHideAt = Date.now();
      popoverWin.hide();
    }
  });

  popoverWin.once("ready-to-show", () => {
    applyPopoverHardening(popoverWin);
    if (!startHidden) {
      suppressBlurUntil = Date.now() + 2800;
      positionPopoverNearTray();
      popoverWin.show();
      popoverWin.focus();
    }
  });

  popoverWin.webContents.on("did-finish-load", () => {
    applyPopoverHardening(popoverWin);
    broadcastConfig();
    if (!popoverWin.isVisible()) {
      popoverWin.webContents.send("spacedive:popover-vis", false);
    }
    if (lastBridgeConnected) popoverWin.webContents.send("spacedive:event", lastBridgeConnected);
  });
}

function togglePopover() {
  if (!popoverWin || popoverWin.isDestroyed()) return;
  if (popoverWin.isVisible()) {
    popoverWin.hide();
    return;
  }
  // Security Guard: block opening #promptInput while a live drive task is executing
  // so injected OS keys/clicks can never self-open the prompt bar!
  if (isDriveTaskActivelyRunning()) {
    return;
  }
  if (Date.now() - lastPopoverBlurHideAt < 260) {
    return;
  }
  suppressBlurUntil = Date.now() + 600;
  positionPopoverNearTray();
  popoverWin.show();
  popoverWin.moveTop();
  popoverWin.focus();
}

function createSystemTray() {
  const trayIconPath = resolveTrayIconPath();
  if (!trayIconPath) return;
  tray = new Tray(trayIconPath);
  tray.setToolTip("Spacedive (Alt+Space)");

  const rebuildMenu = () => {
    const skinItems = VALID_SKINS.map((sid) => ({
      label: SKIN_LABELS[sid] || sid,
      type: "radio",
      checked: appConfig.mascotSkin === sid,
      click: () => {
        appConfig.mascotSkin = sid;
        savePersistedSettings();
        broadcastConfig();
        rebuildMenu();
      },
    }));
    const colorItems = Engine.MANTA_PALETTE_ORDER.map((cid) => {
      const pal = Engine.MANTA_PALETTES[cid];
      return {
        label: pal.name,
        type: "radio",
        checked: appConfig.mascotColor === cid,
        click: () => {
          appConfig.mascotColor = cid;
          savePersistedSettings();
          broadcastConfig();
          rebuildMenu();
        },
      };
    });
    const menu = Menu.buildFromTemplate([
      { label: "Show / Hide Spacedive Menu (Alt+Space)", click: () => togglePopover() },
      { label: "Run Pelagic Manta Dive Showcase", click: () => runPelagicDiveShowcase() },
      { type: "separator" },
      { label: "Mascot Skin", submenu: skinItems },
      { label: "Mascot Color", submenu: colorItems },
      {
        label: "Alice Top-Center Liquid Voice Orb",
        type: "checkbox",
        checked: appConfig.showAliceVoiceOrb,
        click: (mi) => {
          appConfig.showAliceVoiceOrb = mi.checked;
          savePersistedSettings();
          broadcastConfig();
        },
      },
      { type: "separator" },
      {
        label: "Auto-Hide Menu When Clicking Outside",
        type: "checkbox",
        checked: appConfig.autoHideOnBlur,
        click: (mi) => {
          appConfig.autoHideOnBlur = mi.checked;
          savePersistedSettings();
          broadcastConfig();
        },
      },
      {
        label: "Pelagic Manta Follows Cursor",
        type: "checkbox",
        checked: appConfig.followPointer,
        click: (mi) => {
          appConfig.followPointer = mi.checked;
          savePersistedSettings();
          broadcastConfig();
        },
      },
      {
        label: "Pelagic Screen-Edge Aura",
        type: "checkbox",
        checked: appConfig.showEdgeAura,
        click: (mi) => {
          appConfig.showEdgeAura = mi.checked;
          savePersistedSettings();
          broadcastConfig();
        },
      },
      {
        label: "Smart Auto-Cloak During AI Tasks",
        type: "checkbox",
        checked: appConfig.smartAutoCloak,
        click: (mi) => {
          appConfig.smartAutoCloak = mi.checked;
          applyOverlayHardening();
          if (popoverWin && !popoverWin.isDestroyed()) applyPopoverHardening(popoverWin);
          savePersistedSettings();
          broadcastConfig();
        },
      },
      {
        label: "Mouse Takeover Yield (Drive Mode)",
        type: "checkbox",
        checked: appConfig.mouseTakeoverYield,
        click: (mi) => {
          appConfig.mouseTakeoverYield = mi.checked;
          sendToBridge({ op: "set_takeover", enabled: appConfig.mouseTakeoverYield });
          savePersistedSettings();
          broadcastConfig();
        },
      },
      { type: "separator" },
      {
        label: "Clear Screen Lenses",
        click: () => {
          broadcastEvent({ ui: "clear_ink" });
          sendToBridge({ op: "clear_draw" });
        },
      },
      { label: "Quit Spacedive", click: () => quitSpacedive() },
    ]);
    tray.setContextMenu(menu);
  };

  rebuildTrayMenuFn = rebuildMenu;
  rebuildMenu();
  tray.on("click", () => togglePopover());
}

let showcaseTimers = [];
function runPelagicDiveShowcase() {
  showcaseTimers.forEach((t) => clearTimeout(t));
  showcaseTimers = [];

  const disp = getActiveOverlayDisplay();
  const ob = cachedOverlayBounds;
  const wa = disp.workArea;
  const cx = wa.x - ob.x + Math.round(wa.width * 0.36);
  const cy = wa.y - ob.y + Math.round(wa.height * 0.42);
  const tx2 = cx + 220;
  const ty2 = cy + 92;

  broadcastEvent({ ui: "clear_ink" });
  broadcastEvent({ ui: "task", title: "Inspect & patch session loop", state: "active", notes: [] });
  broadcastEvent({ ui: "label", label: "Thinking" });
  broadcastVoice({
    ev: "demo_voice",
    who: "you",
    text: "Alice, pindai target UIA lalu jalankan verifikasi sesi sekarang",
    prevUser: "",
    energy: 0.48,
    hold_s: 1.05,
  });

  showcaseTimers.push(
    setTimeout(() => {
      broadcastEvent({ ui: "step", summary: "3D Rostral Sonar UIA scan @ 120Hz" });
      broadcastEvent({ ui: "fly", x: cx, y: cy, ripple: true, hold_s: 1.8, summary: "Diving into target line" });
      broadcastVoice({
        ev: "demo_voice",
        who: "alice",
        prevUser: "Alice, pindai target UIA lalu jalankan verifikasi sesi sekarang",
        text: "Siap! Pemindaian 3D Sonar aktif dan target UIA sudah saya kunci.",
        energy: 0.96,
        hold_s: 2.8,
      });
    }, 640)
  );

  showcaseTimers.push(
    setTimeout(() => {
      broadcastEvent({
        ui: "draw",
        verb: "highlight",
        args: { x: cx - 155, y: cy - 32, w: 310, h: 64, text: "UIA Target Locked" },
        ttl_s: 3.4,
      });
    }, 1150)
  );

  showcaseTimers.push(
    setTimeout(() => {
      broadcastEvent({ ui: "step", summary: "SafetyGate local risk 0.00" });
      broadcastEvent({ ui: "fly", x: tx2, y: ty2, ripple: true, hold_s: 1.9, summary: "Diving: Invoke verification" });
    }, 1720)
  );

  showcaseTimers.push(
    setTimeout(() => {
      broadcastEvent({ ui: "say", text: "Spacedive 120Hz ready!" });
      broadcastEvent({ ui: "step", summary: "Surfaced ✓ Verified (120 Hz)" });
      broadcastEvent({ ui: "task", title: "Inspect & patch session loop", state: "done", notes: ["Surfaced ✓"] });
    }, 2380)
  );
}

/**
 * Two-Gear Adaptive 120Hz Cursor Sync:
 * - Checks raw screen.getCursorScreenPoint() delta BEFORE cached DIP subtraction (zero getBounds() syscalls!).
 * - Runs at 8ms (~125Hz) ONLY while cursor is actively moving.
 * - Automatically downshifts after 220ms of stillness to a lightweight 120ms idle check (0 IPC traffic at rest!).
 */
function startCursorSyncLoop() {
  const FAST_MS = 8;
  const IDLE_MS = 120;
  const STILL_SLEEP_MS = 220;

  let lastRawX = -999999;
  let lastRawY = -999999;
  let lastMoveMs = 0;
  let currentIntervalMs = 0;

  const armLoop = (intervalMs) => {
    if (isQuitting || currentIntervalMs === intervalMs) return;
    if (cursorTimer) clearInterval(cursorTimer);
    currentIntervalMs = intervalMs;
    cursorTimer = setInterval(tickCursor, intervalMs);
  };

  const tickCursor = () => {
    if (!overlayWin || overlayWin.isDestroyed()) return;
    const pt = screen.getCursorScreenPoint();
    const nowMs = performance.now();

    if (pt.x !== lastRawX || pt.y !== lastRawY) {
      lastRawX = pt.x;
      lastRawY = pt.y;
      lastMoveMs = nowMs;

      // Follow cursor onto another monitor seamlessly unless an active flight pinned the target display
      if (cachedActiveDisplay && Date.now() >= pinnedDisplayUntilMs) {
        const db = cachedActiveDisplay.bounds;
        if (pt.x < db.x || pt.x >= db.x + db.width || pt.y < db.y || pt.y >= db.y + db.height) {
          const nextDisp = screen.getDisplayNearestPoint(pt);
          if (nextDisp && nextDisp.id !== activeDisplayId) {
            syncOverlayToDisplay(nextDisp);
          }
        }
      }

      const lx = pt.x - cachedOverlayBounds.x;
      const ly = pt.y - cachedOverlayBounds.y;
      overlayWin.webContents.send("spacedive:cursor", { x: lx, y: ly, ts: nowMs });

      if (currentIntervalMs !== FAST_MS) {
        armLoop(FAST_MS);
      }
    } else if (currentIntervalMs === FAST_MS && nowMs - lastMoveMs > STILL_SLEEP_MS) {
      armLoop(IDLE_MS);
    }
  };

  armLoop(IDLE_MS);
}

function quitSpacedive() {
  if (isQuitting) return;
  isQuitting = true;
  if (cursorTimer) {
    clearInterval(cursorTimer);
    cursorTimer = null;
  }
  clearNativePipTarget();
  forceOverlayClickThroughMain();
  try {
    globalShortcut.unregisterAll();
  } catch {}
  sendToBridge({ op: "quit" });
  if (bridgeProc && !bridgeProc.killed) {
    try {
      bridgeProc.kill();
    } catch {}
  }
  if (voiceSyncProc && !voiceSyncProc.killed) {
    try {
      if (voiceSyncProc.stdin) voiceSyncProc.stdin.end();
      voiceSyncProc.kill();
    } catch {}
  }
  flushParkedAgyWindow(true);
  if (tray) {
    tray.destroy();
    tray = null;
  }
  app.quit();
}

ipcMain.on("spacedive:overlay-hit", (_ev, payload) => {
  if (!overlayWin || overlayWin.isDestroyed()) return;
  const rawInteractive = payload && typeof payload === "object" ? Boolean(payload.interactive) : Boolean(payload);
  const hitRect = payload && typeof payload === "object" && payload.rect ? payload.rect : null;
  const popOpen = Boolean(popoverWin && !popoverWin.isDestroyed() && popoverWin.isVisible());
  const wantInteractive = rawInteractive && !popOpen;

  const rectKey =
    wantInteractive && hitRect
      ? `${Math.round(hitRect.x || 0)},${Math.round(hitRect.y || 0)},${Math.round(hitRect.w || 0)},${Math.round(hitRect.h || 0)}`
      : "";
  if (wantInteractive === overlayInteractiveMain && rectKey === overlayHitKeyMain) return;

  overlayInteractiveMain = wantInteractive;
  overlayHitKeyMain = rectKey;
  const disp = getActiveOverlayDisplay();
  const sf = (disp && disp.scaleFactor) || 1;
  win32.setOverlayClickThrough(overlayWin, !overlayInteractiveMain, overlayInteractiveMain ? hitRect : null, sf);
});

ipcMain.on("spacedive:action", (_ev, msg) => {
  if (!msg || !msg.action) return;
  switch (msg.action) {
    case "ask":
      bridgeTaskActive = true;
      bridgeTaskStartedAtMs = Date.now();
      if (
        appConfig.smartAutoCloak &&
        normalizeMode(appConfig.defaultMode, "drive") !== "background" &&
        popoverWin &&
        !popoverWin.isDestroyed() &&
        popoverWin.isVisible() &&
        !isVerifyRun
      ) {
        popoverWin.hide();
      }
      sendToBridge({ op: "ask", text: msg.text || "" });
      break;
    case "set_mode": {
      const nextMode = normalizeMode(msg.mode, appConfig.defaultMode);
      appConfig.defaultMode = nextMode;
      if (nextMode !== "background") {
        clearNativePipTarget();
      }
      savePersistedSettings();
      broadcastConfig();
      if (rebuildTrayMenuFn) rebuildTrayMenuFn();
      sendToBridge({ op: "set_mode", mode: nextMode });
      break;
    }
    case "stop":
      bridgeTaskActive = false;
      clearNativePipTarget();
      forceOverlayClickThroughMain();
      broadcastEvent({ ui: "clear_ink" });
      sendToBridge({ op: "stop" });
      break;
    case "confirm":
      forceOverlayClickThroughMain();
      sendToBridge({ op: "confirm", confirm_id: msg.confirm_id || "", approved: Boolean(msg.approved) });
      break;
    case "clear_ink":
      broadcastEvent({ ui: "clear_ink" });
      sendToBridge({ op: "clear_draw" });
      break;
    case "live_start":
      sendToBridge({
        op: "live_start",
        ...(typeof msg.provider === "string" && msg.provider.trim() ? { provider: msg.provider.trim() } : {}),
        speak: Boolean(msg.speak),
      });
      break;
    case "live_stop":
      sendToBridge({ op: "live_stop" });
      break;
    case "save_routine":
      if (msg.name && msg.plan && typeof msg.plan === "object") {
        const cleanName = String(msg.name).trim().slice(0, 80);
        if (cleanName) {
          const filtered = (appConfig.savedRoutines || []).filter((r) => r && r.name !== cleanName);
          filtered.push({ name: cleanName, plan: msg.plan });
          appConfig.savedRoutines = filtered.slice(-32);
          savePersistedSettings();
          broadcastConfig();
          sendToBridge({ op: "routines_set", routines: appConfig.savedRoutines });
        }
      }
      break;
    case "run_routine":
      if (typeof msg.name === "string" && msg.name.trim()) {
        bridgeTaskActive = true;
        bridgeTaskStartedAtMs = Date.now();
        sendToBridge({ op: "run_routine", name: msg.name.trim() });
      }
      break;
    case "memory_set":
      sendToBridge({ op: "memory_set", text: typeof msg.text === "string" ? msg.text : "" });
      break;
    case "answer_insert":
      if (typeof msg.text === "string" && msg.text.trim()) {
        sendToBridge({ op: "answer_insert", text: msg.text.trim() });
      }
      break;
    case "showcase":
      runPelagicDiveShowcase();
      break;
    case "hide_popover":
      if (popoverWin && !popoverWin.isDestroyed()) popoverWin.hide();
      break;
    case "show_popover":
      if (popoverWin && !popoverWin.isDestroyed() && !isDriveTaskActivelyRunning()) {
        forceOverlayClickThroughMain();
        suppressBlurUntil = Date.now() + 600;
        positionPopoverNearTray();
        popoverWin.show();
        popoverWin.moveTop();
        popoverWin.focus();
      }
      break;
    case "start_drag_popover":
      if (popoverWin && !popoverWin.isDestroyed()) {
        const pt = screen.getCursorScreenPoint();
        const [wx, wy] = popoverWin.getPosition();
        popoverDragAnchor = { offX: pt.x - wx, offY: pt.y - wy };
      }
      break;
    case "drag_popover":
      if (popoverWin && !popoverWin.isDestroyed() && popoverDragAnchor) {
        const pt = screen.getCursorScreenPoint();
        popoverWin.setPosition(pt.x - popoverDragAnchor.offX, pt.y - popoverDragAnchor.offY, false);
      }
      break;
    case "move_popover_by":
      if (popoverWin && !popoverWin.isDestroyed()) {
        const [cx, cy] = popoverWin.getPosition();
        popoverWin.setPosition(cx + Math.round(msg.dx || 0), cy + Math.round(msg.dy || 0), false);
      }
      break;
    case "sync_popover_layout":
      if (popoverWin && !popoverWin.isDestroyed()) {
        const nextH = Math.max(184, Math.min(540, Math.round(Number(msg.height) || POPOVER_DEFAULT_HEIGHT_DIP)));
        const curBounds = popoverWin.getBounds();
        if (Math.abs(curBounds.height - nextH) >= 2) {
          const disp =
            screen.getDisplayNearestPoint({ x: curBounds.x + 80, y: curBounds.y + 40 }) || screen.getPrimaryDisplay();
          const wa = disp.workArea;
          const anchoredNearBottom = curBounds.y + curBounds.height >= wa.y + wa.height - 20;
          let nextY = anchoredNearBottom ? wa.y + wa.height - nextH + 8 : curBounds.y;
          nextY = Math.max(wa.y + 8, Math.min(nextY, wa.y + wa.height - nextH + 8));
          const nextX = Math.max(wa.x + 8, Math.min(curBounds.x, wa.x + wa.width - POPOVER_WIDTH_DIP + 8));
          popoverWin.setBounds({ x: nextX, y: nextY, width: POPOVER_WIDTH_DIP, height: nextH }, false);
        }
        activePipState.visibleInDom = Boolean(msg.pipVisible);
        activePipState.rect = msg.pipRect || null;
        if (typeof msg.pipHwnd === "number" && msg.pipHwnd === 0 && !activePipState.visibleInDom) {
          clearNativePipTarget();
        } else {
          syncNativePipThumbnail();
        }
      }
      break;
    case "config":
      if (typeof msg.mascotColor === "string" && Engine.MANTA_PALETTES[msg.mascotColor]) {
        appConfig.mascotColor = msg.mascotColor;
      }
      if (typeof msg.mascotSkin === "string" && VALID_SKINS.includes(msg.mascotSkin)) {
        appConfig.mascotSkin = msg.mascotSkin;
      }
      if (typeof msg.showAliceVoiceOrb === "boolean") appConfig.showAliceVoiceOrb = msg.showAliceVoiceOrb;
      if (typeof msg.lightTheme === "boolean") appConfig.lightTheme = msg.lightTheme;
      if (typeof msg.autoHideOnBlur === "boolean") appConfig.autoHideOnBlur = msg.autoHideOnBlur;
      if (typeof msg.followPointer === "boolean") appConfig.followPointer = msg.followPointer;
      if (typeof msg.showEdgeAura === "boolean") appConfig.showEdgeAura = msg.showEdgeAura;
      if (typeof msg.maxShadowOp === "number") appConfig.maxShadowOp = msg.maxShadowOp;
      if (typeof msg.smartAutoCloak === "boolean") {
        appConfig.smartAutoCloak = msg.smartAutoCloak;
        applyOverlayHardening();
        if (popoverWin && !popoverWin.isDestroyed()) applyPopoverHardening(popoverWin);
      }
      if (typeof msg.mouseTakeoverYield === "boolean") {
        appConfig.mouseTakeoverYield = msg.mouseTakeoverYield;
        sendToBridge({ op: "set_takeover", enabled: appConfig.mouseTakeoverYield });
      }
      if (typeof msg.defaultMode === "string" && VALID_MODES.includes(msg.defaultMode)) {
        appConfig.defaultMode = msg.defaultMode;
      }
      if (typeof msg.speedLevel === "number" && msg.speedLevel >= 1 && msg.speedLevel <= 5) {
        appConfig.speedLevel = Math.round(msg.speedLevel);
        sendToBridge({ op: "set_speed", level: appConfig.speedLevel });
      }
      savePersistedSettings();
      broadcastConfig();
      if (rebuildTrayMenuFn) rebuildTrayMenuFn();
      break;
    case "quit":
      quitSpacedive();
      break;
  }
});

app.on("second-instance", () => {
  togglePopover();
});

app.whenReady().then(() => {
  win32.ensureKillOnCloseJob();
  createOverlayWindow();
  createPopoverWindow();
  createSystemTray();
  startCursorSyncLoop();

  if (!isVerifyRun) {
    // Register ONLY Alt+Space and Ctrl+Shift+Space (NEVER CommandOrControl+Space so IDE autocomplete stays intact!)
    for (const accel of ["Alt+Space", "CommandOrControl+Shift+Space"]) {
      try {
        globalShortcut.register(accel, () => togglePopover());
      } catch {}
    }
    startPythonSessionBridge();
    startAliceVoiceSyncDaemon();
  }

  const handleDisplayChange = () => {
    const nextDisp = getActiveOverlayDisplay();
    syncOverlayToDisplay(nextDisp, true);
    positionPopoverNearTray();
    syncNativePipThumbnail();
    broadcastConfig();
  };

  screen.on("display-added", handleDisplayChange);
  screen.on("display-removed", handleDisplayChange);
  screen.on("display-metrics-changed", handleDisplayChange);

  if (desktopShotPath) {
    setTimeout(async () => {
      try {
        const sources = await desktopCapturer.getSources({
          types: ["screen"],
          thumbnailSize: { width: 1920, height: 1200 },
        });
        if (sources && sources.length) {
          fs.mkdirSync(path.dirname(path.resolve(desktopShotPath)), { recursive: true });
          fs.writeFileSync(desktopShotPath, sources[0].thumbnail.toPNG());
        }
      } catch (e) {
        console.error("[DesktopShot]", e);
      } finally {
        quitSpacedive();
      }
    }, 1300);
  }

  if (runDemoOnStart || captureOutDir) {
    setTimeout(() => runPelagicDiveShowcase(), 350);
  }

  if (captureOutDir) {
    setTimeout(async () => {
      try {
        fs.mkdirSync(captureOutDir, { recursive: true });
        if (popoverWin && !popoverWin.isDestroyed()) {
          const popClosed = await popoverWin.webContents.capturePage();
          fs.writeFileSync(path.join(captureOutDir, "spacedive_macbook_popover.png"), popClosed.toPNG());

          await popoverWin.webContents.executeJavaScript("document.getElementById('btnGear').click();");
          await new Promise((r) => setTimeout(r, 220));
          const popGear = await popoverWin.webContents.capturePage();
          fs.writeFileSync(path.join(captureOutDir, "spacedive_macbook_settings_open.png"), popGear.toPNG());
        }
        if (overlayWin && !overlayWin.isDestroyed()) {
          const ovImg = await overlayWin.webContents.capturePage();
          fs.writeFileSync(path.join(captureOutDir, "spacedive_demo_badges_verified.png"), ovImg.toPNG());
        }
      } catch (e) {
        console.error("[CaptureVerify]", e);
      } finally {
        quitSpacedive();
      }
    }, 1550);
  }
});

app.on("will-quit", () => {
  try {
    globalShortcut.unregisterAll();
  } catch {}
});
