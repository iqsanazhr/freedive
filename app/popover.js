"use strict";

/**
 * Spacedive — Apple macOS 27 Light Liquid Glass Window Controller (/emil-design-eng).
 * - Kinetic Sleep: 0.0% idle CPU/GPU whenever hidden (animateHeader rAF halted completely when vis === false)
 * - Zero dead SVG feDisplacementMap / blur(38px) filters
 * - Dynamic content-fitted window height (~310 DIP closed / ~450-488 DIP gear or PiP open / ~188 DIP compact)
 * - Tier A 0% CPU 120Hz Live DWM Background Target PiP slot
 */
(function () {
  const Engine = window.PelagicEngine;
  const bridge = window.spacediveBridge;

  // Gradient-only SVG defs (0 <filter> tags!) for crisp 19x19 titlebar icon
  document.getElementById("miniDefs").innerHTML = Engine.getPelagicSvgDefsMarkup("cyan", "", false);
  const miniMantaSvg = document.getElementById("miniMantaSvg");
  const miniRig = Engine.createPelagicMantaRig(document.getElementById("miniMantaGroup"), false, "cyan", "", false);
  const miniSkinCanvas = document.getElementById("miniSkinCanvas");
  const miniSkinCtx = miniSkinCanvas ? miniSkinCanvas.getContext("2d", { alpha: true }) : null;

  const macWindow = document.getElementById("macWindow");
  const dragHeader = document.getElementById("dragHeader");
  const btnTlClose = document.getElementById("btnTlClose");
  const btnTlMin = document.getElementById("btnTlMin");
  const btnTlZoom = document.getElementById("btnTlZoom");

  const statusPill = document.getElementById("statusPill");
  const beaconDot = document.getElementById("beaconDot");
  const statusBadgeText = document.getElementById("statusBadgeText");
  const promptInput = document.getElementById("promptInput");
  const btnCmdOrb = document.getElementById("btnCmdOrb");
  const btnStopKeycap = document.getElementById("btnStopKeycap");
  const modeSlidingThumb = document.getElementById("modeSlidingThumb");
  const modeHintText = document.getElementById("modeHintText");
  const taskTitleEl = document.getElementById("taskTitleEl");
  const telemetryRows = document.getElementById("telemetryRows");

  const pipCard = document.getElementById("pipCard");
  const pipHeader = document.getElementById("pipHeader");
  const pipTargetTitle = document.getElementById("pipTargetTitle");
  const btnPipToggle = document.getElementById("btnPipToggle");
  const pipViewport = document.getElementById("pipViewport");

  const btnGear = document.getElementById("btnGear");
  const gearDrawer = document.getElementById("gearDrawer");
  const mascotSkinLabel = document.getElementById("mascotSkinLabel");
  const skinPillBtns = Array.from(document.querySelectorAll(".skin-pill-btn"));
  const skinPreviewCanvases = Array.from(document.querySelectorAll(".skin-preview-canvas"));
  const mascotColorLabel = document.getElementById("mascotColorLabel");
  const colorDotBtns = Array.from(document.querySelectorAll(".color-dot-btn"));
  const swAliceOrb = document.getElementById("swAliceOrb");
  const swLightMode = document.getElementById("swLightMode");
  const swAutoHide = document.getElementById("swAutoHide");
  const swFollow = document.getElementById("swFollow");
  const swCapture = document.getElementById("swCapture");
  const swTakeover = document.getElementById("swTakeover");

  const MODES = ["dry-run", "background", "drive", "guide"];
  const MODE_HINTS = {
    "dry-run": "Dry-run safety preview. Plans actions without injecting input.",
    background: "Silent background UIA dive. Your physical pointer stays untouched.",
    drive: "Foreground live OS input dive. Press Esc twice within 1s to halt.",
    guide: "Visual glass guidance lenses without OS input injection.",
  };

  const VALID_SKINS = ["manta", "aero_dart", "mach_drop", "parawing"];
  const SKIN_NAMES = {
    manta: "Pelagic Manta",
    aero_dart: "Aero-Dart",
    mach_drop: "Mach Drop",
    parawing: "Para-Wing",
  };

  let currentMode = "drive";
  let lastSyncedDefaultMode = null;
  let mascotColor = "cyan";
  let mascotSkin = "mach_drop";
  let phase = 0.18;
  let showAliceVoiceOrb = true;
  let lightTheme = true;
  let connected = false;
  let connectedPort = 8765;
  let connectedDecider = "local";
  let liveVoiceActive = false;
  let compactMode = false;
  let gearOpen = false;
  let autoHideOnBlur = true;
  let followPointer = true;
  let speedLevel = 3;
  let excludeFromCapture = true;
  let mouseTakeoverYield = true;

  let pipActive = false;
  let pipHwnd = 0;
  let pipTitle = "";
  let pipCollapsed = false;

  let popoverVisible = false;
  let headerRafId = 0;
  let hideTimerId = null;
  let lastSentLayoutKey = "";
  let layoutRafId = 0;

  let taskTitle = "";
  let taskState = "idle";
  let taskStartSec = 0;
  let steps = [];
  let lastStepAt = 0;

  function getActiveSkin(skinId) {
    const sid = skinId || mascotSkin;
    return sid !== "manta" && window.SpacediveSkins && window.SpacediveSkins[sid] ? window.SpacediveSkins[sid] : null;
  }

  function renderMiniRigStatic(phaseVal, tsMs) {
    const miniMode =
      statusBadgeText.textContent === "Scanning"
        ? "sonar"
        : statusBadgeText.textContent === "Surfaced"
          ? "done"
          : "idle";
    const activeSkin = getActiveSkin();
    if (activeSkin && miniSkinCtx && miniSkinCanvas) {
      if (miniMantaSvg) miniMantaSvg.style.display = "none";
      miniSkinCanvas.style.display = "block";
      miniSkinCtx.save();
      miniSkinCtx.setTransform(1, 0, 0, 1, 0, 0);
      miniSkinCtx.clearRect(0, 0, miniSkinCanvas.width, miniSkinCanvas.height);
      miniSkinCtx.scale(2, 2);
      try {
        activeSkin.drawCanvas(
          miniSkinCtx,
          {
            x: 11.5,
            y: 11.5,
            unitScale: 0.34,
            headingDeg: tsMs ? Math.sin((tsMs / 1000) * 2.1) * 4.0 : 0,
            phase: phaseVal || 0.18,
            flapAmp: 0.9,
            fluidLoad: 0.22,
            turnBias: 0,
            alt: 0.65,
            mode: miniMode,
            maxShadowOp: 0,
            showFloorShadow: false,
          },
          mascotColor
        );
      } catch {}
      miniSkinCtx.restore();
      return;
    }

    if (miniSkinCanvas) miniSkinCanvas.style.display = "none";
    if (miniMantaSvg) miniMantaSvg.style.display = "";
    Engine.updatePelagicMantaRig(miniRig, {
      x: 28,
      y: 28,
      unitScale: 0.96,
      headingDeg: tsMs ? Math.sin((tsMs / 1000) * 2.1) * 4.0 : 0,
      phase: phaseVal || 0.18,
      flapAmp: 0.9,
      fluidLoad: 0.15,
      turnBias: 0,
      alt: 0.65,
      mode: miniMode,
    });
  }
  // Render 1 static frame at boot so capturePage() / first open has zero blank frame while using 0.0% idle CPU
  renderMiniRigStatic(0.18, 0);

  function renderSkinPreviews() {
    skinPreviewCanvases.forEach((canvas) => {
      const sid = canvas.dataset.skinPreview || "manta";
      const ctx = canvas.getContext("2d", { alpha: true });
      if (!ctx) return;
      ctx.save();
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.clearRect(0, 0, canvas.width, canvas.height);
      ctx.scale(2, 2);
      const opts = {
        x: 8.5,
        y: 8.5,
        unitScale: 0.25,
        headingDeg: 0,
        phase: 0.18,
        flapAmp: 0.85,
        fluidLoad: 0.25,
        turnBias: 0,
        alt: 0.65,
        mode: "idle",
        maxShadowOp: 0,
        showFloorShadow: false,
      };
      try {
        if (sid === "manta") {
          Engine.drawPelagicMantaCanvas(ctx, opts, mascotColor);
        } else if (window.SpacediveSkins && window.SpacediveSkins[sid]) {
          window.SpacediveSkins[sid].drawCanvas(ctx, opts, mascotColor);
        }
      } catch {}
      ctx.restore();
    });
  }

  function syncPopoverLayoutNow() {
    layoutRafId = 0;
    if (!bridge || !macWindow) return;
    // Stage vertical padding is 10px top + 18px bottom = 28px (+6px breathing margin)
    const winH = Math.ceil(macWindow.offsetHeight || 272) + 30;
    let neededH = winH;
    if (gearOpen && gearDrawer) {
      const drawerBottom = Math.ceil((gearDrawer.offsetTop || 58) + (gearDrawer.offsetHeight || 238) + 20);
      if (drawerBottom > neededH) neededH = drawerBottom;
    }
    const clampedH = Math.max(184, Math.min(540, neededH));

    const showPipSurface = Boolean(
      popoverVisible && pipActive && pipHwnd > 0 && !pipCollapsed && !compactMode && !gearOpen
    );
    let pipRect = null;
    if (showPipSurface && pipViewport) {
      const r = pipViewport.getBoundingClientRect();
      if (r && r.width > 8 && r.height > 8) {
        pipRect = {
          x: Math.round(r.left),
          y: Math.round(r.top),
          w: Math.round(r.width),
          h: Math.round(r.height),
        };
      }
    }

    const key = `${clampedH}|${showPipSurface ? 1 : 0}|${pipHwnd}|${
      pipRect ? `${pipRect.x},${pipRect.y},${pipRect.w},${pipRect.h}` : "none"
    }`;
    if (key !== lastSentLayoutKey) {
      lastSentLayoutKey = key;
      bridge.sendAction("sync_popover_layout", {
        height: clampedH,
        pipVisible: Boolean(showPipSurface && pipRect),
        pipHwnd: pipActive ? pipHwnd : 0,
        pipRect,
      });
    }
  }

  function schedulePopoverLayoutSync() {
    if (layoutRafId) return;
    layoutRafId = requestAnimationFrame(syncPopoverLayoutNow);
  }

  if (typeof ResizeObserver === "function" && macWindow) {
    const ro = new ResizeObserver(() => schedulePopoverLayoutSync());
    ro.observe(macWindow);
  }

  const SPEED_LABELS = {
    1: "Level 1 (Smooth)",
    2: "Level 2 (Relaxed)",
    3: "Level 3 (Normal)",
    4: "Level 4 (Fast)",
    5: "Level 5 (Instant)",
  };
  function applySpeedUi(lvl) {
    speedLevel = Math.max(1, Math.min(5, Math.round(lvl || 3)));
    const lbl = document.getElementById("speedLevelLabel");
    if (lbl) lbl.textContent = SPEED_LABELS[speedLevel] || `Level ${speedLevel}`;
    document.querySelectorAll("#speedLevelRow .speed-btn").forEach((btn) => {
      const active = Number(btn.dataset.speed) === speedLevel;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-checked", active ? "true" : "false");
    });
  }
  document.querySelectorAll("#speedLevelRow .speed-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      const lvl = Number(btn.dataset.speed) || 3;
      applySpeedUi(lvl);
      if (bridge) bridge.sendAction("config", { speedLevel: lvl });
    });
  });

  window.addEventListener("focus", () => macWindow.classList.remove("unfocused"));
  window.addEventListener("blur", () => macWindow.classList.add("unfocused"));

  // Mixed-DPI-safe main-process cursor-anchored dragging (fixes 200% <-> 100% seam oscillation!)
  let dragging = false;
  dragHeader.addEventListener("pointerdown", (e) => {
    if (e.button !== 0 || e.target.closest("#trafficLights") || e.target.closest("#toolbarRight")) return;
    dragging = true;
    if (bridge) bridge.sendAction("start_drag_popover");
    try {
      dragHeader.setPointerCapture(e.pointerId);
    } catch {}
  });
  dragHeader.addEventListener("pointermove", () => {
    if (!dragging) return;
    if (bridge) bridge.sendAction("drag_popover");
  });
  dragHeader.addEventListener("pointerup", (e) => {
    if (!dragging) return;
    dragging = false;
    try {
      dragHeader.releasePointerCapture(e.pointerId);
    } catch {}
  });

  function setGearOpen(open) {
    gearOpen = Boolean(open);
    gearDrawer.classList.toggle("open", gearOpen);
    macWindow.classList.toggle("gear-open", gearOpen);
    if (btnGear) btnGear.setAttribute("aria-expanded", gearOpen ? "true" : "false");
    if (gearOpen) renderSkinPreviews();
    schedulePopoverLayoutSync();
  }

  function applyMascotSkinUI(skinId) {
    const sid = typeof skinId === "string" && VALID_SKINS.includes(skinId) ? skinId : "mach_drop";
    mascotSkin = sid;
    const loadedSkin = getActiveSkin(sid);
    if (mascotSkinLabel) {
      mascotSkinLabel.textContent = (loadedSkin && loadedSkin.name) || SKIN_NAMES[sid] || "Mach Drop";
    }
    skinPillBtns.forEach((btn) => {
      const active = btn.dataset.skin === sid;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-checked", active ? "true" : "false");
    });
    renderMiniRigStatic(phase, 0);
  }

  skinPillBtns.forEach((btn) => {
    btn.addEventListener("click", (e) => {
      e.stopPropagation();
      const sid = btn.dataset.skin || "manta";
      applyMascotSkinUI(sid);
      if (bridge) bridge.sendAction("config", { mascotSkin: sid });
    });
  });

  function applyMascotColorUI(colorId) {
    const pal = Engine.applyMantaPalette(document, colorId);
    mascotColor = pal.id;
    if (mascotColorLabel) mascotColorLabel.textContent = pal.name;
    colorDotBtns.forEach((btn) => {
      const active = btn.dataset.color === pal.id;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-pressed", active ? "true" : "false");
    });
    renderSkinPreviews();
    renderMiniRigStatic(phase, 0);
  }
  applyMascotColorUI("cyan");
  applyMascotSkinUI("mach_drop");

  colorDotBtns.forEach((btn) => {
    btn.addEventListener("click", (e) => {
      e.stopPropagation();
      const cid = btn.dataset.color || "cyan";
      applyMascotColorUI(cid);
      if (bridge) bridge.sendAction("config", { mascotColor: cid });
    });
  });

  function clearPendingHideTimer() {
    if (hideTimerId) {
      clearTimeout(hideTimerId);
      hideTimerId = null;
    }
  }

  function hideByMouse() {
    clearPendingHideTimer();
    setGearOpen(false);
    macWindow.classList.add("mouse-hiding");
    hideTimerId = setTimeout(() => {
      hideTimerId = null;
      if (bridge) bridge.sendAction("hide_popover");
      macWindow.classList.remove("mouse-hiding");
    }, 135);
  }

  function hideInstantByKeyboard() {
    clearPendingHideTimer();
    setGearOpen(false);
    macWindow.classList.remove("mouse-hiding");
    if (bridge) bridge.sendAction("hide_popover");
  }

  btnTlClose.addEventListener("click", (e) => {
    e.stopPropagation();
    hideByMouse();
  });
  btnTlMin.addEventListener("click", (e) => {
    e.stopPropagation();
    hideByMouse();
  });
  btnTlZoom.addEventListener("click", (e) => {
    e.stopPropagation();
    compactMode = !compactMode;
    macWindow.classList.toggle("compact", compactMode);
    schedulePopoverLayoutSync();
  });

  if (pipHeader) {
    pipHeader.addEventListener("click", (e) => {
      e.stopPropagation();
      pipCollapsed = !pipCollapsed;
      if (pipCard) pipCard.classList.toggle("collapsed", pipCollapsed);
      if (btnPipToggle) btnPipToggle.setAttribute("aria-expanded", pipCollapsed ? "false" : "true");
      schedulePopoverLayoutSync();
    });
  }

  function applyPipTargetUI(active, hwndNum, titleStr) {
    pipActive = Boolean(active) && Number(hwndNum) > 0;
    pipHwnd = pipActive ? Number(hwndNum) : 0;
    pipTitle = String(titleStr || "").trim();
    if (pipCard) {
      pipCard.classList.toggle("visible", pipActive);
      if (pipTargetTitle) {
        pipTargetTitle.textContent = pipTitle ? `Live: ${pipTitle}` : "Live Background Target";
      }
    }
    schedulePopoverLayoutSync();
  }

  function applyModeUI(mode) {
    const idx = Math.max(0, MODES.indexOf(mode));
    currentMode = MODES[idx];
    modeSlidingThumb.style.transform = `translateX(${idx * 100}%)`;
    document.querySelectorAll(".mode-btn").forEach((b) => {
      const active = b.dataset.mode === currentMode;
      b.classList.toggle("active", active);
      b.setAttribute("aria-checked", active ? "true" : "false");
    });
    modeHintText.textContent = MODE_HINTS[currentMode] || MODE_HINTS.drive;
  }
  applyModeUI("drive");

  document.querySelectorAll(".mode-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      const m = btn.dataset.mode;
      lastSyncedDefaultMode = m;
      applyModeUI(m);
      if (m !== "background" && pipActive) {
        applyPipTargetUI(false, 0, "");
      }
      if (bridge) bridge.sendAction("set_mode", { mode: m });
    });
  });

  function setStatusBadge(word, dotColor, tooltipText) {
    statusBadgeText.textContent = word;
    beaconDot.style.background = dotColor;
    if (statusPill) {
      statusPill.title = tooltipText || "";
    }
    if (!popoverVisible) {
      renderMiniRigStatic(0.18, 0);
    }
  }
  setStatusBadge("Ready", "#1D1D1F");

  function escapeHtml(s) {
    return String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  }

  function renderSteps(fpsText) {
    const hz = fpsText || "120 Hz";
    if (!taskTitle) {
      taskTitleEl.textContent = liveVoiceActive ? "Live Duplex Ready" : "Session Ready";
      btnStopKeycap.textContent = liveVoiceActive ? "Stop" : "⎋ ×2";
      btnStopKeycap.classList.toggle("running", liveVoiceActive);
      const deciderShort = String(connectedDecider || "local").split(":").pop();
      const deciderLabel =
        deciderShort === "local" ? "Local safety decider ready" : `Safety gate (${escapeHtml(deciderShort)})`;
      const deciderMetric = deciderShort === "local" ? "0 ms" : "v0.5";
      telemetryRows.innerHTML = `
        <div class="t-row">
          <span class="t-left"><span class="mark-ok">✓</span>&nbsp; 120Hz GPU DirectComposition</span>
          <span class="tnum" id="fpsBadge">${hz}</span>
        </div>
        <div class="t-row">
          <span class="t-left"><span class="mark-ok">✓</span>&nbsp; ${deciderLabel}</span>
          <span class="tnum">${deciderMetric}</span>
        </div>
        <div class="t-row active-step">
          <span class="t-left">${connected ? "✓" : "●"}&nbsp; ${
        connected ? `Session 127.0.0.1:${connectedPort} connected` : "Linking local session bridge..."
      }</span>
          <span class="tnum">${connected ? "v0.5" : String(connectedPort)}</span>
        </div>`;
      return;
    }

    taskTitleEl.textContent = taskTitle;
    const active = taskState === "active";
    btnStopKeycap.textContent = active ? "Stop" : "⎋ ×2";
    btnStopKeycap.classList.toggle("running", active);

    const nowSec = performance.now() / 1000;
    const elapsed = Math.max(0, Math.floor(nowSec - taskStartSec));
    const timerStr = `${Math.floor(elapsed / 60)}:${String(elapsed % 60).padStart(2, "0")}`;

    const tail = steps.slice(-3);
    if (tail.length === 0) {
      telemetryRows.innerHTML = `
        <div class="t-row active-step">
          <span class="t-left">●&nbsp; 3D Rostral Sonar scanning target...</span>
          <span class="tnum">${timerStr}</span>
        </div>`;
      return;
    }

    telemetryRows.innerHTML = tail
      .map((st) => {
        if (st.done) {
          const ms = st.ms < 1000 ? `${Math.max(8, Math.round(st.ms))} ms` : `${(st.ms / 1000).toFixed(1)} s`;
          return `<div class="t-row">
            <span class="t-left"><span class="mark-ok">✓</span>&nbsp; ${escapeHtml(st.summary)}</span>
            <span class="tnum">${ms}</span>
          </div>`;
        }
        return `<div class="t-row active-step">
          <span class="t-left">●&nbsp; ${escapeHtml(st.summary)}</span>
          <span class="tnum">${timerStr}</span>
        </div>`;
      })
      .join("");
  }

  function recordStep(summary, instantDoneMs) {
    const now = performance.now();
    if (steps.length > 0 && !steps[steps.length - 1].done) {
      steps[steps.length - 1].done = true;
      steps[steps.length - 1].ms = Math.max(12, now - lastStepAt);
    }
    const isDone = typeof instantDoneMs === "number" && Number.isFinite(instantDoneMs) && instantDoneMs > 0;
    steps.push({ summary, done: isDone, ms: isDone ? instantDoneMs : 0 });
    if (steps.length > 8) steps.shift();
    lastStepAt = now;
    renderSteps();
    schedulePopoverLayoutSync();
  }

  function submitOrShowcase() {
    const txt = promptInput.value.trim();
    if (txt.length > 0) {
      promptInput.value = "";
      taskTitle = txt;
      taskState = "active";
      taskStartSec = performance.now() / 1000;
      steps = [];
      lastStepAt = performance.now();
      setStatusBadge("Scanning", "#0071E3");
      renderSteps();
      if (bridge) bridge.sendAction("ask", { text: txt });
    } else if (bridge) {
      bridge.sendAction("showcase");
    }
  }

  btnCmdOrb.addEventListener("click", submitOrShowcase);
  promptInput.addEventListener("keydown", (e) => {
    if (e.key === "Enter") {
      e.preventDefault();
      submitOrShowcase();
    } else if (e.key === "Escape") {
      e.preventDefault();
      if (gearOpen) setGearOpen(false);
      else hideInstantByKeyboard();
    }
  });

  window.addEventListener("keydown", (e) => {
    if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === "r") {
      e.preventDefault();
      if (bridge) bridge.sendAction("showcase");
    } else if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === "q") {
      e.preventDefault();
      if (bridge) bridge.sendAction("quit");
    } else if (e.key === "Escape" && document.activeElement !== promptInput) {
      if (gearOpen) setGearOpen(false);
      else hideInstantByKeyboard();
    }
  });

  btnStopKeycap.addEventListener("click", () => {
    if (bridge) bridge.sendAction("stop");
  });

  btnGear.addEventListener("click", (e) => {
    e.stopPropagation();
    setGearOpen(!gearOpen);
  });
  document.addEventListener("click", (e) => {
    if (gearOpen && !e.target.closest("#gearDrawer") && !e.target.closest("#btnGear")) {
      setGearOpen(false);
    }
  });

  function syncSwitchAria(btnId, switchEl, onVal) {
    if (switchEl) switchEl.classList.toggle("on", Boolean(onVal));
    const btn = document.getElementById(btnId);
    if (btn) btn.setAttribute("aria-checked", onVal ? "true" : "false");
  }

  document.getElementById("miShowcase").addEventListener("click", () => {
    setGearOpen(false);
    if (bridge) bridge.sendAction("showcase");
  });

  document.getElementById("miAliceOrb").addEventListener("click", () => {
    showAliceVoiceOrb = !showAliceVoiceOrb;
    syncSwitchAria("miAliceOrb", swAliceOrb, showAliceVoiceOrb);
    if (bridge) bridge.sendAction("config", { showAliceVoiceOrb });
  });

  document.getElementById("miLightMode").addEventListener("click", () => {
    lightTheme = !lightTheme;
    syncSwitchAria("miLightMode", swLightMode, lightTheme);
    macWindow.classList.toggle("dark-theme", !lightTheme);
    document.body.classList.toggle("dark-drawer", !lightTheme);
    if (bridge) bridge.sendAction("config", { lightTheme });
  });

  document.getElementById("miAutoHide").addEventListener("click", () => {
    autoHideOnBlur = !autoHideOnBlur;
    syncSwitchAria("miAutoHide", swAutoHide, autoHideOnBlur);
    if (bridge) bridge.sendAction("config", { autoHideOnBlur });
  });

  document.getElementById("miFollow").addEventListener("click", () => {
    followPointer = !followPointer;
    syncSwitchAria("miFollow", swFollow, followPointer);
    if (bridge) bridge.sendAction("config", { followPointer });
  });

  document.getElementById("miCapture").addEventListener("click", () => {
    excludeFromCapture = !excludeFromCapture;
    syncSwitchAria("miCapture", swCapture, excludeFromCapture);
    if (bridge) bridge.sendAction("config", { smartAutoCloak: excludeFromCapture });
  });

  const miTakeoverEl = document.getElementById("miTakeover");
  if (miTakeoverEl) {
    miTakeoverEl.addEventListener("click", () => {
      mouseTakeoverYield = !mouseTakeoverYield;
      syncSwitchAria("miTakeover", swTakeover, mouseTakeoverYield);
      if (bridge) bridge.sendAction("config", { mouseTakeoverYield });
    });
  }

  document.getElementById("miClear").addEventListener("click", () => {
    setGearOpen(false);
    if (bridge) bridge.sendAction("clear_ink");
  });

  document.getElementById("miQuit").addEventListener("click", () => {
    if (bridge) bridge.sendAction("quit");
  });

  // Kinetic Sleep Governor for animateHeader (runs ONLY while popoverWin is visible!)
  let lastTs = performance.now();
  let fpsEst = 120;
  let tickCount = 0;

  function setPopoverVisibilityState(vis) {
    const nextVis = Boolean(vis);
    if (nextVis) {
      clearPendingHideTimer();
      macWindow.classList.remove("mouse-hiding");
      macWindow.classList.remove("unfocused");
    } else {
      if (gearOpen) {
        gearOpen = false;
        gearDrawer.classList.remove("open");
        macWindow.classList.remove("gear-open");
        if (btnGear) btnGear.setAttribute("aria-expanded", "false");
      }
    }
    if (nextVis === popoverVisible) {
      schedulePopoverLayoutSync();
      return;
    }
    popoverVisible = nextVis;
    if (popoverVisible) {
      lastTs = performance.now();
      if (!headerRafId) {
        headerRafId = requestAnimationFrame(animateHeader);
      }
      promptInput.focus();
    } else if (headerRafId) {
      cancelAnimationFrame(headerRafId);
      headerRafId = 0;
    }
    schedulePopoverLayoutSync();
  }

  document.addEventListener("visibilitychange", () => {
    if (document.hidden && headerRafId) {
      cancelAnimationFrame(headerRafId);
      headerRafId = 0;
    } else if (!document.hidden && popoverVisible && !headerRafId) {
      lastTs = performance.now();
      headerRafId = requestAnimationFrame(animateHeader);
    }
  });

  function animateHeader(ts) {
    headerRafId = 0;
    if (!popoverVisible || document.hidden) return;

    const dt = Math.min(0.033, Math.max(0.001, (ts - lastTs) / 1000));
    lastTs = ts;
    fpsEst += (1 / dt - fpsEst) * 0.06;
    phase = Engine.wrap01(phase + dt * 0.56);

    renderMiniRigStatic(phase, ts);

    tickCount++;
    if (tickCount % 30 === 0) {
      const hz = `${Math.round(fpsEst)} Hz`;
      const badge = document.getElementById("fpsBadge");
      if (badge) badge.textContent = hz;
      if (taskState === "active" && taskTitle) {
        const activeTimer = telemetryRows.querySelector(".active-step .tnum");
        if (activeTimer) {
          const elapsed = Math.max(0, Math.floor(performance.now() / 1000 - taskStartSec));
          activeTimer.textContent = `${Math.floor(elapsed / 60)}:${String(elapsed % 60).padStart(2, "0")}`;
        }
      }
    }

    headerRafId = requestAnimationFrame(animateHeader);
  }

  if (bridge) {
    bridge.onState((cfg) => {
      if (!cfg) return;
      if (
        typeof cfg.defaultMode === "string" &&
        MODES.includes(cfg.defaultMode) &&
        cfg.defaultMode !== lastSyncedDefaultMode
      ) {
        lastSyncedDefaultMode = cfg.defaultMode;
        applyModeUI(cfg.defaultMode);
      }
      if (typeof cfg.mascotColor === "string" && cfg.mascotColor !== mascotColor) {
        applyMascotColorUI(cfg.mascotColor);
      }
      if (typeof cfg.mascotSkin === "string" && cfg.mascotSkin !== mascotSkin) {
        applyMascotSkinUI(cfg.mascotSkin);
      }
      if (typeof cfg.showAliceVoiceOrb === "boolean") {
        showAliceVoiceOrb = cfg.showAliceVoiceOrb;
        syncSwitchAria("miAliceOrb", swAliceOrb, showAliceVoiceOrb);
      }
      if (typeof cfg.lightTheme === "boolean") {
        lightTheme = cfg.lightTheme;
        syncSwitchAria("miLightMode", swLightMode, lightTheme);
        macWindow.classList.toggle("dark-theme", !lightTheme);
        document.body.classList.toggle("dark-drawer", !lightTheme);
      }
      if (typeof cfg.autoHideOnBlur === "boolean") {
        autoHideOnBlur = cfg.autoHideOnBlur;
        syncSwitchAria("miAutoHide", swAutoHide, autoHideOnBlur);
      }
      if (typeof cfg.followPointer === "boolean") {
        followPointer = cfg.followPointer;
        syncSwitchAria("miFollow", swFollow, followPointer);
      }
      if (typeof cfg.speedLevel === "number") {
        applySpeedUi(cfg.speedLevel);
      }
      if (typeof cfg.smartAutoCloak === "boolean") {
        excludeFromCapture = cfg.smartAutoCloak;
        syncSwitchAria("miCapture", swCapture, excludeFromCapture);
      }
      if (typeof cfg.mouseTakeoverYield === "boolean") {
        mouseTakeoverYield = cfg.mouseTakeoverYield;
        syncSwitchAria("miTakeover", swTakeover, mouseTakeoverYield);
      }
      if (typeof cfg.popoverOpen === "boolean" && cfg.popoverOpen !== popoverVisible) {
        setPopoverVisibilityState(cfg.popoverOpen);
      }
      schedulePopoverLayoutSync();
    });

    bridge.onPopoverVisibility((vis) => {
      setPopoverVisibilityState(vis);
    });

    bridge.onEvent((ev) => {
      if (!ev) return;
      const readyDot = lightTheme ? "#1D1D1F" : "#F5F5F7";
      switch (ev.ui) {
        case "connected":
          connected = true;
          if (typeof ev.port === "number" && ev.port > 0) connectedPort = ev.port;
          if (typeof ev.decider === "string" && ev.decider) connectedDecider = ev.decider;
          if (ev.mode) applyModeUI(ev.mode);
          setStatusBadge(liveVoiceActive ? "Live" : "Ready", liveVoiceActive ? "#28CD41" : readyDot);
          renderSteps();
          break;
        case "live_state":
          liveVoiceActive = Boolean(ev.on);
          if (liveVoiceActive) {
            setStatusBadge("Live", "#28CD41");
          } else if (taskState !== "active") {
            setStatusBadge("Ready", readyDot);
          }
          renderSteps();
          break;
        case "disconnected":
          connected = false;
          applyPipTargetUI(false, 0, "");
          setStatusBadge("Linking", "#8E8E93");
          renderSteps();
          break;
        case "mode":
          if (ev.mode) applyModeUI(ev.mode);
          break;
        case "label":
          if (ev.label === "Working") setStatusBadge("Diving", "#0071E3");
          else if (ev.label === "Thinking" || ev.label === "Listening") {
            if (taskState === "active") setStatusBadge("Scanning", "#0071E3");
          } else if (ev.label === "Paused") setStatusBadge("Paused", "#8E8E93");
          else if (taskState !== "active") setStatusBadge("Ready", readyDot);
          break;
        case "step":
          if (ev.summary) recordStep(ev.summary);
          break;
        case "os_toast":
          if (popoverVisible) {
            const rawTitle = String(ev.title || ev.summary || ev.label || ev.message || "Spacedive OS").trim();
            let detail = ev.title
              ? String(ev.detail ?? ev.subtitle ?? ev.message ?? "").trim()
              : String(ev.detail ?? ev.subtitle ?? "").trim();
            const hasLevel = typeof ev.level === "number" && Number.isFinite(ev.level) && ev.level >= 0;
            if (!detail && hasLevel && !rawTitle.includes("%")) {
              detail = `${Math.round(Math.max(0, Math.min(100, ev.level)))}%`;
            }
            const stepSummary = detail ? `${rawTitle} • ${detail}` : rawTitle;
            if (!taskTitle) {
              taskTitle = "OS Symbiosis • v0.5";
              taskState = "done";
              taskStartSec = performance.now() / 1000;
            }
            const stepMs =
              typeof ev.elapsed_ms === "number" && ev.elapsed_ms > 0
                ? ev.elapsed_ms
                : typeof ev.ms === "number" && ev.ms > 0
                  ? ev.ms
                  : 12;
            recordStep(stepSummary, taskState === "active" ? undefined : stepMs);
          }
          break;
        case "fly":
          setStatusBadge("Diving", "#0071E3");
          break;
        case "pip_target":
          applyPipTargetUI(ev.active !== false, ev.hwnd, ev.title || "");
          break;
        case "uipi_paused":
          setStatusBadge("Admin UIPI", "#F59E0B", ev.message || "Paused: Elevated Admin Window Active");
          recordStep(ev.message || "Paused: Admin Window Active (UIPI)");
          break;
        case "task":
          if (ev.title && ev.title !== taskTitle) {
            taskTitle = ev.title;
            taskStartSec = performance.now() / 1000;
            steps = [];
            lastStepAt = performance.now();
          }
          taskState = ev.state || taskState;
          if (ev.state === "done") {
            steps.forEach((s) => {
              if (!s.done) {
                s.done = true;
                s.ms = Math.max(14, performance.now() - lastStepAt);
              }
            });
            setStatusBadge("Surfaced", "#28CD41");
            if (pipActive) applyPipTargetUI(false, 0, "");
          } else if (ev.state === "stopped") {
            setStatusBadge("Paused", "#8E8E93");
            if (pipActive) applyPipTargetUI(false, 0, "");
          } else if (ev.state === "active") {
            setStatusBadge("Diving", "#0071E3");
          }
          renderSteps();
          break;
        case "escape":
        case "stopped":
          taskState = "stopped";
          if (pipActive) applyPipTargetUI(false, 0, "");
          setStatusBadge("Paused", "#8E8E93");
          renderSteps();
          break;
        case "error":
          setStatusBadge("Error", "#FF3B30", ev.message || "Error");
          break;
      }
      schedulePopoverLayoutSync();
    });
  }

  schedulePopoverLayoutSync();
})();
