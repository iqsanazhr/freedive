"use strict";

/**
 * Freedive PRISM — 120Hz GPU Electron Main Process (MacBook Obsidian Smoked Prism Edition).
 * - Zero white Windows titlebar: pure transparent:true + frame:false + thickFrame:false + Win32 stripWindowChrome().
 * - True 30px MacBook Apple 27 Liquid Glass popover with GPU desktopCapturer refraction, 1-click Hide (⌄),
 *   click-outside auto-hide (macOS Spotlight/Control Center style), and Ctrl+Space (^Space) toggle.
 * - Win32 SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE = 0x11) + setContentProtection(true).
 */

const { app, BrowserWindow, Tray, Menu, globalShortcut, ipcMain, screen, desktopCapturer } = require("electron");
const { spawn } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");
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
  app.setPath("userData", path.join(os.tmpdir(), `freedive-verify-${process.pid}`));
} else {
  const gotLock = app.requestSingleInstanceLock();
  if (!gotLock) {
    app.quit();
    process.exit(0);
  }
}

const ROOT_DIR = path.resolve(__dirname, "..");
const ICON_PATH = path.join(ROOT_DIR, "assets", "freedive.ico");
const SETTINGS_PATH = path.join(ROOT_DIR, "freedive_settings.json");
const BRIDGE_PY = path.join(ROOT_DIR, "src", "freedive_bridge.py");
const VOICE_SYNC_EXE = path.join(ROOT_DIR, "bin", "FreediveVoiceSync.exe");
const VOICE_STT_PY = path.join(ROOT_DIR, "src", "voice_stt_worker.py");
const VOICESTUDIO_PYTHON = "D:\\VoiceStudio\\runtime\\VoiceStudio\\project\\.venv\\Scripts\\python.exe";
const FREEFALL_PYTHON = "C:\\Program Files\\Freefall\\brain\\python\\python.exe";
const BRIDGE_LOG_DIR = path.join(os.homedir(), ".freefall");
const BRIDGE_LOG_PATH = path.join(BRIDGE_LOG_DIR, "freedive-bridge.log");
const BRIDGE_LOG_MAX_BYTES = 512 * 1024;
const BRIDGE_LOG_KEEP_BYTES = 256 * 1024;
const VALID_MODES = ["dry-run", "background", "drive", "guide"];
// Place overlayWin's top edge 64 DIP (128 physical px @ 200% DPI) ABOVE y=0 of the display so even if
// Windows DWM ever attempted a 23-DIP top frame paint, it lies 100% off-screen above the monitor bezel.
const OVERLAY_TOP_BLEED_DIP = isVerifyRun ? 0 : 64;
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
let voiceSttProc = null;
let lastUserSpokenText = "";
let lastAliceText = "";
let voiceSessionOpen = false;
let userCurrentlySpeakingSeq = 0;
let cursorTimer = null;
let isQuitting = false;
let suppressBlurUntil = 0;
let lastPopoverBlurHideAt = 0;
let overlayInteractiveMain = false;
let parkedAgyWindow = null;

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
  showAliceVoiceOrb: true,
  lightTheme: true,
  popoverOpen: !startHidden,
  followPointer: true,
  showEdgeAura: true,
  // Controls pure-WS_POPUP + WDA_EXCLUDEFROMCAPTURE (0x11) capture shield on overlayWin
  // and smart auto-hide on popoverWin during active AI tasks.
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

let lastBridgeConnected = null;

function broadcastEvent(ev) {
  if (overlayWin && !overlayWin.isDestroyed()) {
    overlayWin.webContents.send("freedive:event", ev);
  }
  if (popoverWin && !popoverWin.isDestroyed()) {
    popoverWin.webContents.send("freedive:event", ev);
  }
}

function getTaskbarBottomInsetDip() {
  try {
    const primary = screen.getPrimaryDisplay();
    const ob = getOverlayDipBounds();
    const overlayBottom = ob.y + ob.height;
    const workBottom = primary.workArea.y + primary.workArea.height;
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
    overlayWin.webContents.send("freedive:state", payload);
  }
  if (popoverWin && !popoverWin.isDestroyed()) {
    popoverWin.webContents.send("freedive:state", payload);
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

function physToOverlayDip(px, py) {
  const dip = screen.screenToDipPoint({ x: Math.round(Number(px) || 0), y: Math.round(Number(py) || 0) });
  const ob = overlayWin && !overlayWin.isDestroyed() ? overlayWin.getBounds() : { x: 0, y: 0 };
  return { x: dip.x - ob.x, y: dip.y - ob.y };
}

function convertDrawArgsToDip(rawArgs) {
  const a = { ...(rawArgs || {}) };
  const primary = screen.getPrimaryDisplay();
  const sf = primary.scaleFactor || 1;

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
    overlayWin.webContents.send("freedive:voice", payload);
  }
}

function startUserVoiceSttWorker() {
  if (!fs.existsSync(VOICESTUDIO_PYTHON) || !fs.existsSync(VOICE_STT_PY)) return;
  try {
    voiceSttProc = spawn(VOICESTUDIO_PYTHON, ["-B", VOICE_STT_PY], {
      windowsHide: true,
      stdio: ["pipe", "pipe", "ignore"],
    });

    let buf = "";
    voiceSttProc.stdout.setEncoding("utf8");
    voiceSttProc.stdout.on("data", (chunk) => {
      buf += chunk;
      let nl;
      while ((nl = buf.indexOf("\n")) >= 0) {
        const line = buf.slice(0, nl).trim();
        buf = buf.slice(nl + 1);
        if (!line || line[0] !== "{") continue;
        try {
          const msg = JSON.parse(line);
          if (msg.ev === "you_stt" && msg.text && voiceSessionOpen) {
            lastUserSpokenText = String(msg.text).trim();
            // Show live YOU transcript immediately if user is speaking (or before Alice updates her reply)
            if (msg.seq >= userCurrentlySpeakingSeq) {
              broadcastVoice({
                ev: "voice_chat",
                active: true,
                who: "you",
                text: lastUserSpokenText,
                prevUser: "",
              });
            }
          }
        } catch {}
      }
    });

    voiceSttProc.on("exit", () => {
      voiceSttProc = null;
      if (!isQuitting) {
        setTimeout(() => {
          if (!isQuitting) startUserVoiceSttWorker();
        }, 3000);
      }
    });
  } catch {}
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
  broadcastVoice(evObj);
}

function startAliceVoiceSyncDaemon() {
  if (!fs.existsSync(VOICE_SYNC_EXE)) return;
  try {
    voiceSyncProc = spawn(VOICE_SYNC_EXE, [], {
      windowsHide: true,
      stdio: ["pipe", "pipe", "ignore"],
    });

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
  if (!fs.existsSync(FREEFALL_PYTHON) || !fs.existsSync(BRIDGE_PY)) {
    appendBridgeLog(`[freedive] bridge missing: python=${FREEFALL_PYTHON} script=${BRIDGE_PY}`);
    broadcastEvent({ ui: "error", message: "Freefall Python bridge not found" });
    return;
  }

  const initialMode = normalizeMode(appConfig.defaultMode, "drive");
  appendBridgeLog(`[freedive] spawning python session bridge (mode=${initialMode})`);

  bridgeProc = spawn(FREEFALL_PYTHON, ["-B", BRIDGE_PY, "--mode", initialMode], {
    windowsHide: true,
    stdio: ["pipe", "pipe", "pipe"],
    env: { ...process.env, FREEDIVE_DEFAULT_MODE: initialMode },
  });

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
    appendBridgeLog(`[freedive] bridge process error: ${err ? err.message : "unknown"}`);
  });

  bridgeProc.on("exit", (code, signal) => {
    if (stderrBuf.trim().length > 0) {
      appendBridgeLog(stderrBuf.replace(/\r$/, ""));
      stderrBuf = "";
    }
    if (!isQuitting) {
      appendBridgeLog(`[freedive] bridge exited (code=${code}, signal=${signal || "none"}); restarting in 2s`);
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
  if (
    (msg.ui === "fly" || (msg.ui === "task" && msg.state === "active")) &&
    appConfig.smartAutoCloak &&
    popoverWin &&
    !popoverWin.isDestroyed() &&
    popoverWin.isVisible() &&
    !isVerifyRun
  ) {
    // Auto-cloak menu out of AI camera view during live agent actions
    popoverWin.hide();
  }
  if (msg.ui === "connected") {
    const desiredMode = normalizeMode(appConfig.defaultMode, "drive");
    msg = { ...msg, mode: desiredMode };
    lastBridgeConnected = msg;
    sendToBridge({ op: "set_mode", mode: desiredMode });
    sendToBridge({ op: "set_takeover", enabled: Boolean(appConfig.mouseTakeoverYield) });
    if (Array.isArray(appConfig.savedRoutines) && appConfig.savedRoutines.length > 0) {
      sendToBridge({ op: "routines_set", routines: appConfig.savedRoutines.slice(0, 32) });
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
    const p = physToOverlayDip(msg.x, msg.y);
    msg = { ...msg, x: p.x, y: p.y };
  } else if (msg.ui === "draw") {
    msg = {
      ...msg,
      args: convertDrawArgsToDip(msg.args),
      ttl_s: msg.ttl_ms ? Number(msg.ttl_ms) / 1000 : 4.8,
    };
  }
  broadcastEvent(msg);
}

/**
 * NOTE on Windows 11 transparent fullscreen BrowserWindow:
 * Making width/height 1 DIP smaller than exact monitor size OR using workArea/thickFrame:false
 * prevents Windows DWM from entering fullscreen-exclusive mode or flashing a white caption bar at y=0!
 */
function getOverlayDipBounds() {
  const displays = screen.getAllDisplays();
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
  for (const d of displays) {
    minX = Math.min(minX, d.bounds.x);
    minY = Math.min(minY, d.bounds.y);
    maxX = Math.max(maxX, d.bounds.x + d.bounds.width);
    maxY = Math.max(maxY, d.bounds.y + d.bounds.height);
  }
  // Keep width 1 DIP less than full display width whenever height >= display height (due to top bleed)
  // so Windows 11 DWM never classifies overlayWin as fullscreen-exclusive opaque black!
  return {
    x: minX,
    y: minY - OVERLAY_TOP_BLEED_DIP,
    width: Math.max(320, maxX - minX - 1),
    height: maxY - minY + OVERLAY_TOP_BLEED_DIP,
  };
}

function createOverlayWindow() {
  const vb = getOverlayDipBounds();
  // Match popoverWin's exact verified frameless transparent flags (NEVER pass focusable:false or movable:false
  // in BrowserWindow constructor on Windows 11 — Electron #39959 renders a 32px white bar at y=0 when focusable:false is set!).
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
    icon: fs.existsSync(ICON_PATH) ? ICON_PATH : undefined,
    webPreferences: {
      preload: path.join(__dirname, "preload.js"),
      contextIsolation: true,
      nodeIntegration: false,
      backgroundThrottling: false,
    },
  });

  overlayWin.setMenuBarVisibility(false);
  overlayWin.setAlwaysOnTop(true, "screen-saver", 0);
  // Call Electron's setIgnoreMouseEvents(true) ONCE at init (before pure-WS_POPUP shield), then use
  // win32.setOverlayClickThrough() exclusively at runtime so Electron never re-calls DwmExtendFrameIntoClientArea(-1).
  overlayWin.setIgnoreMouseEvents(true);
  applyOverlayHardening();
  win32.setOverlayClickThrough(overlayWin, true);
  overlayWin.loadFile(path.join(__dirname, "overlay.html"));

  overlayWin.on("show", () => applyOverlayHardening());
  overlayWin.once("ready-to-show", () => {
    applyOverlayHardening();
    overlayWin.showInactive();
  });

  overlayWin.webContents.on("did-finish-load", () => {
    applyOverlayHardening();
    broadcastConfig();
    if (lastBridgeConnected) overlayWin.webContents.send("freedive:event", lastBridgeConnected);
  });
}

function positionPopoverNearTray() {
  if (!popoverWin || popoverWin.isDestroyed()) return;
  const cursorDip = screen.getCursorScreenPoint();
  const disp = screen.getDisplayNearestPoint(cursorDip) || screen.getPrimaryDisplay();
  const wa = disp.workArea;
  const [w, h] = popoverWin.getSize();
  const x = wa.x + wa.width - w + 8; // account for 24px transparent shadow margin
  const y = wa.y + wa.height - 372 + 8;
  popoverWin.setPosition(x, y, false);
}

/**
 * Avoids calling Chromium desktopCapturer.getSources() during live popover show/drag on Windows 11:
 * spinning up and tearing down Windows.Graphics.Capture (WGC) causes DWM to switch hardware cursor
 * compositing planes, visibly blinking/flickering the mouse cursor and popover window.
 */
async function refreshPopoverBackdrop() {
  return;
}

function createPopoverWindow() {
  // 452px Apple macOS 27 Light Liquid Glass Window + 22px*2 shadow margin = 496x372 DIP
  // Pure frame:false + transparent:true WITHOUT thickFrame:false or GWL_STYLE mutation so Chromium's
  // WM_NCCALCSIZE removes 100% of the Windows non-client titlebar!
  popoverWin = new BrowserWindow({
    width: 496,
    height: 500,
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
    icon: fs.existsSync(ICON_PATH) ? ICON_PATH : undefined,
    webPreferences: {
      preload: path.join(__dirname, "preload.js"),
      contextIsolation: true,
      nodeIntegration: false,
      backgroundThrottling: false,
    },
  });

  popoverWin.setMenuBarVisibility(false);
  // Keep popoverWin strictly above overlayWin (relativeLevel 1 > 0) so overlayWin never occludes or blurs it
  popoverWin.setAlwaysOnTop(true, "screen-saver", 1);
  applyPopoverHardening(popoverWin);
  applyOverlayHardening();
  positionPopoverNearTray();
  popoverWin.loadFile(path.join(__dirname, "popover.html"));

  popoverWin.on("show", () => {
    appConfig.popoverOpen = true;
    if (overlayInteractiveMain && overlayWin && !overlayWin.isDestroyed()) {
      overlayInteractiveMain = false;
      win32.setOverlayClickThrough(overlayWin, true);
    }
    broadcastConfig();
    applyPopoverHardening(popoverWin);
    popoverWin.webContents.send("freedive:popover-vis", true);
  });

  popoverWin.on("hide", () => {
    appConfig.popoverOpen = false;
    broadcastConfig();
  });

  // MacBook Spotlight / Control Center style click-outside auto-hide!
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
      suppressBlurUntil = Date.now() + 2800; // keep visible during initial launch/demo
      positionPopoverNearTray();
      popoverWin.show();
      popoverWin.focus();
    }
  });

  popoverWin.webContents.on("did-finish-load", () => {
    applyPopoverHardening(popoverWin);
    broadcastConfig();
    if (lastBridgeConnected) popoverWin.webContents.send("freedive:event", lastBridgeConnected);
    refreshPopoverBackdrop();
  });
}

function togglePopover() {
  if (!popoverWin || popoverWin.isDestroyed()) return;
  if (popoverWin.isVisible()) {
    popoverWin.hide();
  } else {
    // Prevent blur->toggle bounce when clicking the system tray icon while popover was open
    if (Date.now() - lastPopoverBlurHideAt < 260) {
      return;
    }
    suppressBlurUntil = Date.now() + 600;
    positionPopoverNearTray();
    popoverWin.show();
    popoverWin.moveTop();
    popoverWin.focus();
  }
}

function createSystemTray() {
  if (!fs.existsSync(ICON_PATH)) return;
  tray = new Tray(ICON_PATH);
  tray.setToolTip("Freedive (Alt+Space)");

  const rebuildMenu = () => {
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
      { label: "Show / Hide Freedive Menu (Alt+Space)", click: () => togglePopover() },
      { label: "Run Pelagic Manta Dive Showcase", click: () => runPelagicDiveShowcase() },
      { type: "separator" },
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
      { label: "Clear Screen Lenses", click: () => broadcastEvent({ ui: "clear_ink" }) },
      { label: "Quit Freedive", click: () => quitFreedive() },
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

  const primary = screen.getPrimaryDisplay();
  const ob = overlayWin ? overlayWin.getBounds() : { x: 0, y: 0 };
  const wa = primary.workArea;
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
      broadcastEvent({ ui: "say", text: "Freedive PRISM 120Hz ready!" });
      broadcastEvent({ ui: "step", summary: "Surfaced ✓ Verified (120 Hz)" });
      broadcastEvent({ ui: "task", title: "Inspect & patch session loop", state: "done", notes: ["Surfaced ✓"] });
    }, 2380)
  );
}

function startCursorSyncLoop() {
  let lastX = -99999;
  let lastY = -99999;
  cursorTimer = setInterval(() => {
    if (!overlayWin || overlayWin.isDestroyed()) return;
    const pt = screen.getCursorScreenPoint();
    const ob = overlayWin.getBounds();
    const lx = pt.x - ob.x;
    const ly = pt.y - ob.y;
    if (lx !== lastX || ly !== lastY) {
      lastX = lx;
      lastY = ly;
      overlayWin.webContents.send("freedive:cursor", { x: lx, y: ly });
    }
  }, 16);
}

function quitFreedive() {
  if (isQuitting) return;
  isQuitting = true;
  if (cursorTimer) clearInterval(cursorTimer);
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
  if (voiceSttProc && !voiceSttProc.killed) {
    try {
      if (voiceSttProc.stdin) voiceSttProc.stdin.end();
      voiceSttProc.kill();
    } catch {}
  }
  if (tray) {
    tray.destroy();
    tray = null;
  }
  app.quit();
}

ipcMain.on("freedive:overlay-hit", (_ev, interactive) => {
  if (!overlayWin || overlayWin.isDestroyed()) return;
  // Never make full-screen overlay interactive while the menu popover is open
  const wantInteractive = Boolean(interactive) && !(popoverWin && !popoverWin.isDestroyed() && popoverWin.isVisible());
  if (wantInteractive === overlayInteractiveMain) return;
  overlayInteractiveMain = wantInteractive;
  win32.setOverlayClickThrough(overlayWin, !overlayInteractiveMain);
});

ipcMain.on("freedive:action", (_ev, msg) => {
  if (!msg || !msg.action) return;
  switch (msg.action) {
    case "ask":
      if (appConfig.smartAutoCloak && popoverWin && !popoverWin.isDestroyed() && popoverWin.isVisible() && !isVerifyRun) {
        popoverWin.hide();
      }
      sendToBridge({ op: "ask", text: msg.text || "" });
      break;
    case "set_mode": {
      const nextMode = normalizeMode(msg.mode, appConfig.defaultMode);
      appConfig.defaultMode = nextMode;
      savePersistedSettings();
      broadcastConfig();
      if (rebuildTrayMenuFn) rebuildTrayMenuFn();
      sendToBridge({ op: "set_mode", mode: nextMode });
      break;
    }
    case "stop":
      broadcastEvent({ ui: "clear_ink" });
      sendToBridge({ op: "stop" });
      break;
    case "confirm":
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
      if (popoverWin && !popoverWin.isDestroyed()) {
        if (overlayInteractiveMain && overlayWin && !overlayWin.isDestroyed()) {
          overlayInteractiveMain = false;
          win32.setOverlayClickThrough(overlayWin, true);
        }
        suppressBlurUntil = Date.now() + 600;
        positionPopoverNearTray();
        popoverWin.show();
        popoverWin.moveTop();
        popoverWin.focus();
      }
      break;
    case "move_popover_by":
      if (popoverWin && !popoverWin.isDestroyed()) {
        const [cx, cy] = popoverWin.getPosition();
        popoverWin.setPosition(cx + Math.round(msg.dx || 0), cy + Math.round(msg.dy || 0), false);
      }
      break;
    case "refresh_backdrop":
      refreshPopoverBackdrop();
      break;
    case "config":
      if (typeof msg.mascotColor === "string" && Engine.MANTA_PALETTES[msg.mascotColor]) {
        appConfig.mascotColor = msg.mascotColor;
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
      }
      savePersistedSettings();
      broadcastConfig();
      if (rebuildTrayMenuFn) rebuildTrayMenuFn();
      break;
    case "quit":
      quitFreedive();
      break;
  }
});

app.on("second-instance", () => {
  togglePopover();
});

app.whenReady().then(() => {
  createOverlayWindow();
  createPopoverWindow();
  createSystemTray();
  startCursorSyncLoop();

  if (!isVerifyRun) {
    // Register Alt+Space (MacBook thumb Spotlight position, verified free!) + Ctrl+Shift+Space backup
    for (const accel of ["Alt+Space", "CommandOrControl+Shift+Space", "CommandOrControl+Space"]) {
      try {
        globalShortcut.register(accel, () => togglePopover());
      } catch {}
    }
    startPythonSessionBridge();
    startAliceVoiceSyncDaemon();
  }

  screen.on("display-metrics-changed", () => {
    if (overlayWin && !overlayWin.isDestroyed()) {
      overlayWin.setBounds(getOverlayDipBounds());
      applyOverlayHardening();
    }
    positionPopoverNearTray();
    broadcastConfig();
  });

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
        quitFreedive();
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
          fs.writeFileSync(path.join(captureOutDir, "freedive_macbook_popover.png"), popClosed.toPNG());

          await popoverWin.webContents.executeJavaScript("document.getElementById('btnGear').click();");
          await new Promise((r) => setTimeout(r, 200));
          const popGear = await popoverWin.webContents.capturePage();
          fs.writeFileSync(path.join(captureOutDir, "freedive_macbook_settings_open.png"), popGear.toPNG());
        }
        if (overlayWin && !overlayWin.isDestroyed()) {
          const ovImg = await overlayWin.webContents.capturePage();
          fs.writeFileSync(path.join(captureOutDir, "freedive_demo_badges_verified.png"), ovImg.toPNG());
        }
      } catch (e) {
        console.error("[CaptureVerify]", e);
      } finally {
        quitFreedive();
      }
    }, 1550);
  }
});

app.on("will-quit", () => {
  try {
    globalShortcut.unregisterAll();
  } catch {}
});
