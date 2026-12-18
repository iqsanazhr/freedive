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
  const titlebarRecBtn = document.getElementById("titlebarRecBtn");
  const miRecord = document.getElementById("miRecord");
  const miRecordLabel = document.getElementById("miRecordLabel");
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

  const popoverConfirmBar = document.getElementById("popoverConfirmBar");
  const popoverConfirmSec = document.getElementById("popoverConfirmSec");
  const popoverConfirmSummary = document.getElementById("popoverConfirmSummary");
  const btnPopoverConfirmCancel = document.getElementById("btnPopoverConfirmCancel");
  const btnPopoverConfirmApprove = document.getElementById("btnPopoverConfirmApprove");

  const btnGear = document.getElementById("btnGear");
  const gearDrawer = document.getElementById("gearDrawer");
  const btnLocalMic = document.getElementById("btnLocalMic");
  const modelSelect = document.getElementById("modelSelect");
  const modelTierBadge = document.getElementById("modelTierBadge");
  const modelPickerTrigger = document.getElementById("modelPickerTrigger");
  const modelPickerDot = document.getElementById("modelPickerDot");
  const modelPickerLabel = document.getElementById("modelPickerLabel");
  const modelMenuPopover = document.getElementById("modelMenuPopover");
  const voiceSelect = document.getElementById("voiceSelect");
  const voicePresetLabel = document.getElementById("voicePresetLabel");
  const voicePickerTrigger = document.getElementById("voicePickerTrigger");
  const voicePickerLabel = document.getElementById("voicePickerLabel");
  const voiceMenuPopover = document.getElementById("voiceMenuPopover");
  const thinkingBarBlock = document.getElementById("thinkingBarBlock");
  const thinkingStatusLabel = document.getElementById("thinkingStatusLabel");
  const thinkingSliderShell = document.getElementById("thinkingSliderShell");
  const thinkingPlasmaFill = document.getElementById("thinkingPlasmaFill");
  const thinkingOrbThumb = document.getElementById("thinkingOrbThumb");
  const thinkingStopsRow = document.getElementById("thinkingStopsRow");
  const mascotSkinLabel = document.getElementById("mascotSkinLabel");
  const skinPillBtns = Array.from(document.querySelectorAll(".skin-pill-btn"));
  const skinPreviewCanvases = Array.from(document.querySelectorAll(".skin-preview-canvas"));
  const mascotColorLabel = document.getElementById("mascotColorLabel");
  const colorDotBtns = Array.from(document.querySelectorAll(".color-dot-btn"));
  const swAliceOrb = document.getElementById("swAliceOrb");
  const swVoiceTts = document.getElementById("swVoiceTts");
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
  let modelProvider = "google-oauth:gemini-helium-low";
  let customModelsList = [];
  let modelMenuOpen = false;
  let voiceMenuOpen = false;
  let mascotColor = "cyan";
  let mascotSkin = "mach_drop";
  let phase = 0.18;
  let showAliceVoiceOrb = true;
  let voiceReplyTts = true;
  let voicePreset = "gemini:Zephyr";
  let currentTtsAudio = null;
  let ttsPendingOrPlaying = false;
  let ttsPendingTimerId = null;
  let ttsPlaySeq = 0;
  let lastTtsFallbackText = "";
  let lastTaskWasSpoken = false;
  let continuousVoiceMode = false;
  let localVoiceResumeTimerId = null;
  let localVoiceState = "idle"; // "idle" | "listening" | "transcribing"
  let localVoiceStream = null;
  let localVoiceCtx = null;
  let localVoiceProc = null;
  let localVoiceChunks = [];
  let localVoiceSampleRate = 48000;
  let localVoiceHeardSpeech = false;
  let localVoiceLastSpeechMs = 0;
  let localVoiceStartedMs = 0;
  let localVoiceLastPartialMs = 0;
  let localVoicePartialInFlight = false;
  let localVoiceSttTimerId = null;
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

  let activeConfirmId = "";
  let confirmRemSec = 0;
  let confirmCountdownTimer = null;

  let isScreenRecording = false;

  function applyScreenRecordingState(active) {
    isScreenRecording = Boolean(active);
    if (miRecord) {
      miRecord.classList.toggle("recording", isScreenRecording);
      miRecord.setAttribute("aria-pressed", isScreenRecording ? "true" : "false");
      miRecord.title = isScreenRecording
        ? "Stop Recording (Ctrl+Shift+R)"
        : "Record Screen with Spacedive Overlay (Ctrl+Shift+R)";
    }
    if (miRecordLabel) {
      miRecordLabel.textContent = isScreenRecording ? "Stop" : "Record";
    }
    if (titlebarRecBtn) {
      titlebarRecBtn.classList.toggle("visible", isScreenRecording);
    }
  }

  function dismissPopoverConfirmBar() {
    if (confirmCountdownTimer) {
      clearInterval(confirmCountdownTimer);
      confirmCountdownTimer = null;
    }
    activeConfirmId = "";
    confirmRemSec = 0;
    if (popoverConfirmBar) {
      popoverConfirmBar.classList.remove("visible");
    }
    schedulePopoverLayoutSync();
  }

  function replyPopoverConfirm(approved) {
    if (!activeConfirmId) return;
    const cid = activeConfirmId;
    dismissPopoverConfirmBar();
    const readyDot = lightTheme ? "#1D1D1F" : "#F5F5F7";
    setStatusBadge(approved ? "Diving" : "Ready", approved ? "#0071E3" : readyDot);
    if (bridge) bridge.sendAction("confirm", { confirm_id: cid, approved: Boolean(approved) });
  }

  if (btnPopoverConfirmCancel) {
    btnPopoverConfirmCancel.addEventListener("click", (e) => {
      e.stopPropagation();
      replyPopoverConfirm(false);
    });
  }
  if (btnPopoverConfirmApprove) {
    btnPopoverConfirmApprove.addEventListener("click", (e) => {
      e.stopPropagation();
      replyPopoverConfirm(true);
    });
  }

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
      const drawerBottom = Math.ceil((gearDrawer.offsetTop || 58) + (gearDrawer.offsetHeight || 280) + 24);
      if (drawerBottom > neededH) neededH = drawerBottom;
      if (modelMenuOpen && modelMenuPopover) {
        const mr = modelMenuPopover.getBoundingClientRect();
        if (mr && mr.bottom > 0) {
          const mb = Math.ceil(mr.bottom + 20);
          if (mb > neededH) neededH = mb;
        }
      }
      if (voiceMenuOpen && voiceMenuPopover) {
        const vr = voiceMenuPopover.getBoundingClientRect();
        if (vr && vr.bottom > 0) {
          const vb = Math.ceil(vr.bottom + 20);
          if (vb > neededH) neededH = vb;
        }
      }
    }
    const clampedH = Math.max(184, Math.min(640, neededH));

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
    if (gearDrawer) ro.observe(gearDrawer);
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
    if (!gearOpen) {
      setModelMenuOpen(false);
      setVoiceMenuOpen(false);
    } else {
      renderSkinPreviews();
      requestAnimationFrame(() => syncThinkingSliderVisual());
    }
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
      const deciderMetric = deciderShort === "local" ? "0 ms" : "v0.6";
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
          <span class="tnum">${connected ? "v0.6" : String(connectedPort)}</span>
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
      lastTaskWasSpoken = false;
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
    if (activeConfirmId && (e.key === "Enter" || e.key === "Escape")) {
      e.preventDefault();
      replyPopoverConfirm(e.key === "Enter");
      return;
    }
    if (e.key === "Enter") {
      e.preventDefault();
      submitOrShowcase();
    } else if (e.key === "Escape") {
      e.preventDefault();
      if (continuousVoiceMode || localVoiceState !== "idle" || ttsPendingOrPlaying || taskState === "active") {
        cancelLocalVoiceCompletely();
        if (bridge) bridge.sendAction("stop");
      } else if (modelMenuOpen || voiceMenuOpen) {
        setModelMenuOpen(false);
        setVoiceMenuOpen(false);
      } else if (gearOpen) {
        setGearOpen(false);
      } else {
        hideInstantByKeyboard();
      }
    }
  });

  window.addEventListener("keydown", (e) => {
    if (activeConfirmId && (e.key === "Enter" || e.key === "Escape")) {
      e.preventDefault();
      replyPopoverConfirm(e.key === "Enter");
      return;
    }
    if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === "r") {
      e.preventDefault();
      if (bridge) bridge.sendAction("showcase");
    } else if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === "q") {
      e.preventDefault();
      if (bridge) bridge.sendAction("quit");
    } else if (e.key === "Escape" && document.activeElement !== promptInput) {
      if (continuousVoiceMode || localVoiceState !== "idle" || ttsPendingOrPlaying || taskState === "active") {
        cancelLocalVoiceCompletely();
        if (bridge) bridge.sendAction("stop");
      } else if (modelMenuOpen || voiceMenuOpen) {
        setModelMenuOpen(false);
        setVoiceMenuOpen(false);
      } else if (gearOpen) {
        setGearOpen(false);
      } else {
        hideInstantByKeyboard();
      }
    }
  });

  btnStopKeycap.addEventListener("click", () => {
    cancelLocalVoiceCompletely();
    if (bridge) bridge.sendAction("stop");
  });

  btnGear.addEventListener("click", (e) => {
    e.stopPropagation();
    setGearOpen(!gearOpen);
  });
  document.addEventListener("click", (e) => {
    if (modelMenuOpen && !e.target.closest("#modelMenuPopover") && !e.target.closest("#modelPickerTrigger")) {
      setModelMenuOpen(false);
    }
    if (voiceMenuOpen && !e.target.closest("#voiceMenuPopover") && !e.target.closest("#voicePickerTrigger")) {
      setVoiceMenuOpen(false);
    }
    if (gearOpen && !e.target.closest("#gearDrawer") && !e.target.closest("#btnGear")) {
      setGearOpen(false);
    }
  });

  let lastSpokenText = "";
  let lastSpokenAtMs = 0;
  let currentTaskSpokeSay = false;
  let lastOrbAudioEmitMs = 0;
  let aliceOrbPulseTimerId = null;

  function emitLocalVoiceOrb(payload) {
    if (bridge) bridge.sendAction("local_voice_orb", { payload });
  }

  function stopAliceOrbPulse() {
    if (aliceOrbPulseTimerId) {
      clearInterval(aliceOrbPulseTimerId);
      aliceOrbPulseTimerId = null;
    }
  }

  function startAliceOrbPulse() {
    stopAliceOrbPulse();
    const t0 = performance.now();
    aliceOrbPulseTimerId = setInterval(() => {
      if (!ttsPendingOrPlaying) {
        stopAliceOrbPulse();
        emitLocalVoiceOrb({ ev: "audio", voiceOpen: continuousVoiceMode, mic: 0, alice: 0, bands: [0, 0, 0] });
        return;
      }
      const s = (performance.now() - t0) / 1000;
      const lvl = 0.24 + 0.16 * Math.abs(Math.sin(s * 7.2)) + 0.08 * Math.abs(Math.cos(s * 13.4));
      emitLocalVoiceOrb({
        ev: "audio",
        voiceOpen: true,
        mic: 0,
        alice: Number(lvl.toFixed(3)),
        bands: [Number((lvl * 0.95).toFixed(3)), Number((lvl * 1.1).toFixed(3)), Number((lvl * 0.78).toFixed(3))],
      });
    }, 55);
  }

  function clearLocalVoiceResumeTimer() {
    if (localVoiceResumeTimerId) {
      clearTimeout(localVoiceResumeTimerId);
      localVoiceResumeTimerId = null;
    }
  }

  function scheduleContinuousVoiceResume(delayMs = 650) {
    if (!continuousVoiceMode || ttsPendingOrPlaying) return;
    clearLocalVoiceResumeTimer();
    localVoiceResumeTimerId = setTimeout(() => {
      localVoiceResumeTimerId = null;
      if (continuousVoiceMode && !ttsPendingOrPlaying && localVoiceState === "idle" && taskState !== "active") {
        startLocalVoiceCapture();
      }
    }, delayMs);
  }

  function speakViaSystemSynthesis(clean) {
    if (!clean || !("speechSynthesis" in window)) {
      if (continuousVoiceMode) scheduleContinuousVoiceResume(350);
      return;
    }
    try {
      window.speechSynthesis.cancel();
      const utt = new SpeechSynthesisUtterance(clean.slice(0, 320));
      const voices = window.speechSynthesis.getVoices() || [];
      const idVoice = voices.find((v) => /^id[-_]/i.test(v.lang)) || voices.find((v) => /indonesi/i.test(v.name));
      if (idVoice) {
        utt.voice = idVoice;
        utt.lang = idVoice.lang;
      } else {
        utt.lang = "id-ID";
      }
      utt.rate = 1.08;
      utt.onend = () => {
        ttsPendingOrPlaying = false;
        stopAliceOrbPulse();
        emitLocalVoiceOrb({ ev: "audio", voiceOpen: continuousVoiceMode, mic: 0, alice: 0, bands: [0, 0, 0] });
        if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
      };
      utt.onerror = () => {
        ttsPendingOrPlaying = false;
        stopAliceOrbPulse();
        emitLocalVoiceOrb({ ev: "audio", voiceOpen: continuousVoiceMode, mic: 0, alice: 0, bands: [0, 0, 0] });
        if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
      };
      window.speechSynthesis.speak(utt);
    } catch {
      if (continuousVoiceMode) scheduleContinuousVoiceResume(350);
    }
  }

  function speakReplyInstant(text, force = false) {
    // Typed commands in Alt+Space stay 100% silent; only Voice Mode (Alt+V) speaks + drives Alice Orb
    if (!force && !lastTaskWasSpoken && !continuousVoiceMode) return;
    if (!voiceReplyTts) {
      if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
      return;
    }
    const clean = String(text || "").replace(/[`*_#]/g, "").trim();
    if (!clean || /^os:[a-z0-9_.-]+/i.test(clean)) {
      if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
      return;
    }
    const now = performance.now();
    if (clean === lastSpokenText && now - lastSpokenAtMs < 3500) return;
    lastSpokenText = clean;
    lastSpokenAtMs = now;
    cancelSpeechInstant();

    // Display AI response text in the Top-Center Alice Voice Orb capsule
    emitLocalVoiceOrb({ ev: "voice_chat", active: true, who: "alice", text: clean });

    if (voicePreset === "system" || !bridge) {
      ttsPendingOrPlaying = true;
      startAliceOrbPulse();
      speakViaSystemSynthesis(clean);
      return;
    }
    const seq = ++ttsPlaySeq;
    lastTtsFallbackText = clean;
    ttsPendingOrPlaying = true;
    clearLocalVoiceResumeTimer();
    if (localVoiceState === "listening") stopLocalVoiceCapture(false);
    if (ttsPendingTimerId) clearTimeout(ttsPendingTimerId);
    ttsPendingTimerId = setTimeout(() => {
      ttsPendingTimerId = null;
      if (ttsPendingOrPlaying && !currentTtsAudio) {
        ttsPendingOrPlaying = false;
        stopAliceOrbPulse();
        if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
      }
    }, 15000);
    bridge.sendAction("speak_tts", { seq, text: clean.slice(0, 400), voice: voicePreset });
  }

  function cancelSpeechInstant() {
    ttsPlaySeq++;
    ttsPendingOrPlaying = false;
    stopAliceOrbPulse();
    if (ttsPendingTimerId) {
      clearTimeout(ttsPendingTimerId);
      ttsPendingTimerId = null;
    }
    if (currentTtsAudio) {
      try {
        currentTtsAudio.pause();
        currentTtsAudio.src = "";
      } catch {}
      currentTtsAudio = null;
    }
    try {
      if ("speechSynthesis" in window) window.speechSynthesis.cancel();
    } catch {}
  }

  const VOICE_GROUPS = [
    {
      label: "Gemini TTS · Natural",
      items: [
        { id: "gemini:Zephyr", name: "Zephyr", hint: "Natural" },
        { id: "gemini:Aoede", name: "Aoede", hint: "Warm" },
        { id: "gemini:Puck", name: "Puck", hint: "Bright" },
        { id: "gemini:Kore", name: "Kore", hint: "Crisp" },
      ],
    },
    {
      label: "Neural Fast · Free",
      items: [
        { id: "edge:en-US-AvaMultilingualNeural", name: "Ava", hint: "Multi" },
        { id: "edge:id-ID-GadisNeural", name: "Gadis", hint: "ID" },
        { id: "edge:id-ID-ArdiNeural", name: "Ardi", hint: "ID" },
        { id: "edge:en-US-BrianMultilingualNeural", name: "Brian", hint: "EN" },
        { id: "edge:en-US-EmmaMultilingualNeural", name: "Emma", hint: "EN" },
      ],
    },
    {
      label: "Offline",
      items: [{ id: "system", name: "System", hint: "Instant" }],
    },
  ];

  function getVoiceShortName(spec) {
    const next = String(spec || "gemini:Zephyr").trim();
    if (next.startsWith("gemini:")) return next.slice(7);
    if (next.includes("Ava")) return "Ava";
    if (next.includes("Gadis")) return "Gadis";
    if (next.includes("Ardi")) return "Ardi";
    if (next.includes("Brian")) return "Brian";
    if (next.includes("Emma")) return "Emma";
    return "System";
  }

  function renderVoiceMenu() {
    if (!voiceMenuPopover) return;
    voiceMenuPopover.innerHTML = "";
    VOICE_GROUPS.forEach((grp, gIdx) => {
      if (gIdx > 0) {
        const sep = document.createElement("div");
        sep.className = "mac-menu-sep";
        voiceMenuPopover.appendChild(sep);
      }
      const lbl = document.createElement("div");
      lbl.className = "mac-menu-group-label";
      lbl.textContent = grp.label;
      voiceMenuPopover.appendChild(lbl);
      grp.items.forEach((item) => {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "mac-menu-item" + (voicePreset === item.id ? " selected" : "");
        btn.setAttribute("role", "option");
        btn.setAttribute("aria-selected", voicePreset === item.id ? "true" : "false");
        btn.innerHTML =
          `<span class="mac-menu-item-left">` +
          `<span class="mac-menu-check" aria-hidden="true">✓</span>` +
          `<span class="mac-menu-item-name">${item.name}</span>` +
          `</span>` +
          `<span class="mac-menu-item-hint">${item.hint}</span>`;
        btn.addEventListener("click", (e) => {
          e.stopPropagation();
          applyVoicePresetUI(item.id);
          setVoiceMenuOpen(false);
          if (bridge) bridge.sendAction("config", { voicePreset: item.id });
        });
        voiceMenuPopover.appendChild(btn);
      });
    });
  }

  function setVoiceMenuOpen(open) {
    voiceMenuOpen = Boolean(open);
    if (voiceMenuOpen) {
      setModelMenuOpen(false);
      renderVoiceMenu();
    }
    if (voiceMenuPopover) voiceMenuPopover.classList.toggle("open", voiceMenuOpen);
    if (voicePickerTrigger) voicePickerTrigger.setAttribute("aria-expanded", voiceMenuOpen ? "true" : "false");
    schedulePopoverLayoutSync();
  }

  function applyVoicePresetUI(spec) {
    const next = typeof spec === "string" && spec.trim() ? spec.trim() : "gemini:Zephyr";
    voicePreset = next;
    if (voiceSelect) voiceSelect.value = next;
    const shortName = getVoiceShortName(next);
    if (voicePresetLabel) voicePresetLabel.textContent = shortName;
    if (voicePickerLabel) voicePickerLabel.textContent = shortName;
    if (voiceMenuOpen) renderVoiceMenu();
  }

  if (voicePickerTrigger) {
    voicePickerTrigger.addEventListener("click", (e) => {
      e.stopPropagation();
      setVoiceMenuOpen(!voiceMenuOpen);
    });
  }

  if (voiceSelect) {
    voiceSelect.addEventListener("change", () => {
      const next = voiceSelect.value;
      applyVoicePresetUI(next);
      if (bridge) bridge.sendAction("config", { voicePreset: next });
    });
  }

  function setLocalVoiceUI(state) {
    localVoiceState = state;
    if (!btnLocalMic) return;
    btnLocalMic.classList.toggle("listening", state === "listening");
    btnLocalMic.classList.toggle("transcribing", state === "transcribing");
    btnLocalMic.setAttribute("aria-pressed", state !== "idle" ? "true" : "false");
    const readyDot = lightTheme ? "#1D1D1F" : "#F5F5F7";
    if (state === "listening") {
      setStatusBadge("Listening", "#FF3B30");
      if (promptInput) promptInput.placeholder = "Listening... (speak now, auto-stops on silence)";
    } else if (state === "transcribing") {
      setStatusBadge("STT", "#0071E3");
      if (promptInput) promptInput.placeholder = "Transcribing locally...";
    } else {
      if (promptInput) promptInput.placeholder = "Ask Spacedive or press Alt+V to speak...";
      if (taskState !== "active") setStatusBadge(liveVoiceActive ? "Live" : "Ready", liveVoiceActive ? "#28CD41" : readyDot);
    }
  }

  function encodePcm16WavBase64(chunks, srcRate, targetRate = 16000) {
    let totalLen = 0;
    for (const c of chunks) totalLen += c.length;
    if (totalLen === 0) return "";
    const merged = new Float32Array(totalLen);
    let off = 0;
    for (const c of chunks) {
      merged.set(c, off);
      off += c.length;
    }
    const ratio = srcRate / targetRate;
    const outLen = Math.max(1, Math.floor(merged.length / ratio));
    const pcm = new Int16Array(outLen);
    for (let i = 0; i < outLen; i++) {
      const idx = Math.min(merged.length - 1, Math.floor(i * ratio));
      const s = Math.max(-1, Math.min(1, merged[idx]));
      pcm[i] = s < 0 ? s * 0x8000 : s * 0x7fff;
    }
    const buf = new ArrayBuffer(44 + pcm.byteLength);
    const view = new DataView(buf);
    const writeStr = (pos, str) => {
      for (let i = 0; i < str.length; i++) view.setUint8(pos + i, str.charCodeAt(i));
    };
    writeStr(0, "RIFF");
    view.setUint32(4, 36 + pcm.byteLength, true);
    writeStr(8, "WAVE");
    writeStr(12, "fmt ");
    view.setUint32(16, 16, true);
    view.setUint16(20, 1, true);
    view.setUint16(22, 1, true);
    view.setUint32(24, targetRate, true);
    view.setUint32(28, targetRate * 2, true);
    view.setUint16(32, 2, true);
    view.setUint16(34, 16, true);
    writeStr(36, "data");
    view.setUint32(40, pcm.byteLength, true);
    new Int16Array(buf, 44).set(pcm);
    const bytes = new Uint8Array(buf);
    let bin = "";
    const step = 0x8000;
    for (let i = 0; i < bytes.length; i += step) {
      bin += String.fromCharCode.apply(null, bytes.subarray(i, i + step));
    }
    return btoa(bin);
  }

  function cleanupLocalVoiceAudio() {
    if (localVoiceProc) {
      try {
        localVoiceProc.disconnect();
        localVoiceProc.onaudioprocess = null;
      } catch {}
      localVoiceProc = null;
    }
    if (localVoiceCtx) {
      try {
        localVoiceCtx.close();
      } catch {}
      localVoiceCtx = null;
    }
    if (localVoiceStream) {
      try {
        localVoiceStream.getTracks().forEach((t) => t.stop());
      } catch {}
      localVoiceStream = null;
    }
  }

  function clearLocalVoiceSttTimer() {
    if (localVoiceSttTimerId) {
      clearTimeout(localVoiceSttTimerId);
      localVoiceSttTimerId = null;
    }
  }

  function cancelLocalVoiceCompletely() {
    continuousVoiceMode = false;
    lastTaskWasSpoken = false;
    clearLocalVoiceResumeTimer();
    clearLocalVoiceSttTimer();
    localVoicePartialInFlight = false;
    localVoiceChunks = [];
    cleanupLocalVoiceAudio();
    cancelSpeechInstant();
    setLocalVoiceUI("idle");
    emitLocalVoiceOrb({ ev: "voice_chat", active: false, who: "alice", text: "" });
    emitLocalVoiceOrb({ ev: "audio", voiceOpen: false, mic: 0, alice: 0, bands: [0, 0, 0] });
  }

  function stopLocalVoiceCapture(submit = true) {
    if (localVoiceState !== "listening") {
      if (!submit && localVoiceState !== "idle") cancelLocalVoiceCompletely();
      return;
    }
    const chunks = localVoiceChunks;
    const rate = localVoiceSampleRate;
    localVoiceChunks = [];
    cleanupLocalVoiceAudio();
    if (!submit || chunks.length === 0) {
      clearLocalVoiceSttTimer();
      localVoicePartialInFlight = false;
      setLocalVoiceUI("idle");
      return;
    }
    const wavBase64 = encodePcm16WavBase64(chunks, rate, 16000);
    if (!wavBase64) {
      clearLocalVoiceSttTimer();
      localVoicePartialInFlight = false;
      setLocalVoiceUI("idle");
      return;
    }
    lastTaskWasSpoken = true;
    setLocalVoiceUI("transcribing");
    clearLocalVoiceSttTimer();
    localVoiceSttTimerId = setTimeout(() => {
      localVoiceSttTimerId = null;
      if (localVoiceState === "transcribing") {
        localVoicePartialInFlight = false;
        setLocalVoiceUI("idle");
      }
    }, 10000);
    if (bridge) bridge.sendAction("voice_wav", { wavBase64 });
  }

  async function startLocalVoiceCapture() {
    if (localVoiceState !== "idle") return;
    cancelSpeechInstant();
    if (bridge) bridge.sendAction("voice_prewarm");
    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true, autoGainControl: true },
      });
      const AudioCtx = window.AudioContext || window.webkitAudioContext;
      const ctx = new AudioCtx();
      const source = ctx.createMediaStreamSource(stream);
      const proc = ctx.createScriptProcessor(2048, 1, 1);
      localVoiceStream = stream;
      localVoiceCtx = ctx;
      localVoiceProc = proc;
      localVoiceSampleRate = ctx.sampleRate || 48000;
      localVoiceChunks = [];
      localVoiceHeardSpeech = false;
      localVoiceStartedMs = performance.now();
      localVoiceLastSpeechMs = localVoiceStartedMs;
      localVoiceLastPartialMs = localVoiceStartedMs;
      localVoicePartialInFlight = false;
      if (promptInput) promptInput.value = "";

      let speechFrames = 0;
      proc.onaudioprocess = (ev) => {
        if (localVoiceState !== "listening" || ttsPendingOrPlaying) return;
        const ch = ev.inputBuffer.getChannelData(0);
        const copy = new Float32Array(ch.length);
        copy.set(ch);
        localVoiceChunks.push(copy);

        let sumSq = 0;
        for (let i = 0; i < copy.length; i++) sumSq += copy[i] * copy[i];
        const rms = Math.sqrt(sumSq / Math.max(1, copy.length));
        const now = performance.now();
        if (now - lastOrbAudioEmitMs >= 50) {
          lastOrbAudioEmitMs = now;
          const normMic = Math.min(1.0, rms * 8.5);
          emitLocalVoiceOrb({
            ev: "audio",
            voiceOpen: true,
            mic: Number(normMic.toFixed(3)),
            alice: 0,
            bands: [
              Number((normMic * 0.9).toFixed(3)),
              Number((normMic * 1.05).toFixed(3)),
              Number((normMic * 0.72).toFixed(3)),
            ],
          });
        }
        if (rms > 0.024) {
          speechFrames++;
          if (speechFrames >= 2) {
            localVoiceHeardSpeech = true;
            localVoiceLastSpeechMs = now;
          }
        }
        const elapsed = now - localVoiceStartedMs;
        if (
          localVoiceHeardSpeech &&
          !localVoicePartialInFlight &&
          now - localVoiceLastPartialMs >= 550 &&
          elapsed >= 450 &&
          now - localVoiceLastSpeechMs < 750
        ) {
          localVoicePartialInFlight = true;
          localVoiceLastPartialMs = now;
          const partialWav = encodePcm16WavBase64(localVoiceChunks, localVoiceSampleRate, 16000);
          if (partialWav && bridge) {
            bridge.sendAction("voice_wav_partial", { wavBase64: partialWav });
          } else {
            localVoicePartialInFlight = false;
          }
        }
        if (localVoiceHeardSpeech && now - localVoiceLastSpeechMs >= 850 && elapsed >= 550) {
          stopLocalVoiceCapture(true);
        } else if (elapsed >= 15000) {
          stopLocalVoiceCapture(true);
        }
      };

      source.connect(proc);
      proc.connect(ctx.destination);
      setLocalVoiceUI("listening");
      emitLocalVoiceOrb({ ev: "audio", voiceOpen: true, mic: 0.08, alice: 0, bands: [0.06, 0.08, 0.05] });
    } catch (err) {
      cleanupLocalVoiceAudio();
      setLocalVoiceUI("idle");
      setStatusBadge("Mic Err", "#FF3B30", String(err && err.message ? err.message : "Microphone unavailable"));
    }
  }

  function toggleLocalVoiceCapture() {
    if (continuousVoiceMode || localVoiceState !== "idle") {
      // Turning Voice Mode OFF explicitly
      cancelLocalVoiceCompletely();
    } else {
      // Turning Continuous Voice Mode ON until explicitly turned off
      continuousVoiceMode = true;
      startLocalVoiceCapture();
    }
  }

  if (btnLocalMic) {
    btnLocalMic.addEventListener("click", (e) => {
      e.stopPropagation();
      if (!continuousVoiceMode && localVoiceState === "idle" && bridge) {
        // Hide the Alt+Space text box so Voice Mode runs cleanly in the Top-Center Alice Orb
        bridge.sendAction("hide_popover");
      }
      toggleLocalVoiceCapture();
    });
  }

  const EFFORT_META = {
    minimal: { short: "Minimal", desc: "Minimal · Instant", bars: 1, max: false },
    low: { short: "Low", desc: "Low · Fast", bars: 2, max: false },
    medium: { short: "Med", desc: "Medium · Balanced", bars: 3, max: false },
    high: { short: "High", desc: "High · Deep", bars: 4, max: false },
    xhigh: { short: "XHigh", desc: "XHigh · Max", bars: 4, max: true },
    carbon: { short: "Carbon", desc: "Carbon · Balanced", bars: 3, max: false },
    neon: { short: "Neon", desc: "Neon · Deep", bars: 4, max: true },
  };

  const MODEL_GROUPS = [
    {
      label: "Google OAuth · Ultra Plan",
      items: [
        {
          id: "helium",
          name: "Gemini Helium",
          hint: "Ultra-fast",
          dot: "gemini",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          prefix: "gemini-helium-",
          efforts: ["minimal", "low", "medium", "high", "xhigh"],
          defaultEffort: "low",
        },
        {
          id: "hydrogen",
          name: "Gemini 4 Hydrogen",
          hint: "Everyday",
          dot: "gemini",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          prefix: "gemini-4-hydrogen-",
          efforts: ["low", "medium", "high", "xhigh"],
          defaultEffort: "low",
        },
        {
          id: "carbon",
          name: "Gemini 4 Carbon",
          hint: "Balanced",
          dot: "gemini",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          prefix: "gemini-4-carbon-",
          efforts: ["low", "medium", "high"],
          defaultEffort: "medium",
        },
        {
          id: "neon",
          name: "Gemini 4 Neon",
          hint: "Reasoning",
          dot: "neon",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          prefix: "gemini-4-neon-",
          efforts: ["low", "medium", "high", "xhigh"],
          defaultEffort: "medium",
        },
        {
          id: "orchestrator",
          name: "Orchestrator",
          hint: "Multi-step",
          dot: "neon",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          efforts: ["carbon", "neon"],
          effortMap: {
            carbon: "google-oauth:gemini-pro-orchestrator",
            neon: "google-oauth:gemini-pro-orchestrator-neon",
          },
          defaultEffort: "neon",
        },
        {
          id: "claude-sonnet",
          name: "Claude Sonnet 5.5",
          hint: "Precision",
          dot: "claude",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          prefix: "claude-sonnet-5-5-",
          efforts: ["low", "medium", "high"],
          defaultEffort: "low",
        },
        {
          id: "claude-opus",
          name: "Claude Opus 5.5",
          hint: "Flagship",
          dot: "claude",
          tier: "ultra",
          badge: "Ultra",
          vendor: "google-oauth",
          prefix: "claude-opus-5-5-",
          efforts: ["low", "medium", "high"],
          defaultEffort: "low",
        },
      ],
    },
    {
      label: "Smart Routing",
      items: [
        {
          id: "auto",
          name: "Auto Smart",
          hint: "Helium + Neon",
          dot: "auto",
          tier: "smart",
          badge: "Smart",
          exactSpec: "auto",
          efforts: [],
          staticNote: "Auto · Helium Fast → Neon Deep",
        },
      ],
    },
    {
      label: "API Key Fallback",
      items: [
        {
          id: "gemini-flash-lite",
          name: "Gemini 3.5 Flash Lite",
          hint: "API",
          dot: "api",
          tier: "api",
          badge: "API",
          exactSpec: "gemini:gemini-3.5-flash-lite",
          efforts: [],
          staticNote: "Direct Gemini API · Fast",
        },
        {
          id: "gemini-25-flash",
          name: "Gemini 2.5 Flash",
          hint: "API",
          dot: "api",
          tier: "api",
          badge: "API",
          exactSpec: "gemini:gemini-2.5-flash",
          efforts: [],
          staticNote: "Direct Gemini API · Standard",
        },
        {
          id: "gpt-61-sol",
          name: "GPT 6.1 Sol",
          hint: "OmniAI",
          dot: "api",
          tier: "api",
          badge: "OmniAI",
          exactSpec: "openai:gpt-6.1-sol",
          efforts: [],
          staticNote: "OmniAI Direct API · Vision",
        },
      ],
    },
  ];

  const ALL_MODEL_FAMILIES = MODEL_GROUPS.flatMap((g) => g.items);

  function buildModelSpec(family, effort) {
    if (!family) return "google-oauth:gemini-helium-low";
    if (family.exactSpec) return family.exactSpec;
    if (family.effortMap) {
      const key = family.efforts.includes(effort) ? effort : family.defaultEffort;
      return family.effortMap[key];
    }
    const eff = family.efforts.includes(effort) ? effort : family.defaultEffort;
    return `${family.vendor}:${family.prefix}${eff}`;
  }

  function parseModelSpec(spec) {
    const raw = String(spec || "google-oauth:gemini-helium-low").trim();
    const low = raw.toLowerCase();
    for (const fam of ALL_MODEL_FAMILIES) {
      if (fam.exactSpec && fam.exactSpec.toLowerCase() === low) {
        return { family: fam, effort: "" };
      }
      if (fam.effortMap) {
        for (const [k, v] of Object.entries(fam.effortMap)) {
          if (v.toLowerCase() === low) return { family: fam, effort: k };
        }
      }
      if (fam.prefix) {
        const bare = low.includes(":") ? low.slice(low.indexOf(":") + 1) : low;
        if (bare.startsWith(fam.prefix)) {
          const eff = bare.slice(fam.prefix.length);
          if (fam.efforts.includes(eff)) return { family: fam, effort: eff };
          return { family: fam, effort: fam.defaultEffort };
        }
      }
    }
    for (const cm of customModelsList) {
      if (cm && cm.spec && cm.spec.toLowerCase() === low) {
        return {
          family: {
            id: `custom:${cm.spec}`,
            name: cm.name || cm.spec,
            hint: cm.vendor || "Custom",
            dot: "api",
            tier: cm.vendor === "google-oauth" ? "ultra" : "api",
            badge: cm.vendor === "google-oauth" ? "Ultra" : "Custom",
            exactSpec: cm.spec,
            efforts: [],
            staticNote: `Custom · ${cm.spec}`,
          },
          effort: "",
        };
      }
    }
    return {
      family: {
        id: "custom",
        name: raw.includes(":") ? raw.slice(raw.indexOf(":") + 1) : raw,
        hint: "Custom",
        dot: "api",
        tier: "api",
        badge: formatModelBadge(raw),
        exactSpec: raw,
        efforts: [],
        staticNote: "Custom provider override",
      },
      effort: "",
    };
  }

  function clampEffortForFamily(family, desiredEffort) {
    if (!family || !family.efforts || !family.efforts.length) return "";
    if (family.efforts.includes(desiredEffort)) return desiredEffort;
    const ladder = ["minimal", "low", "medium", "high", "xhigh"];
    const idx = ladder.indexOf(desiredEffort);
    if (idx >= 0) {
      // Nearest supported effort
      let best = family.defaultEffort;
      let bestDist = 99;
      for (const cand of family.efforts) {
        const ci = ladder.indexOf(cand);
        if (ci >= 0 && Math.abs(ci - idx) < bestDist) {
          bestDist = Math.abs(ci - idx);
          best = cand;
        }
      }
      return best;
    }
    return family.defaultEffort;
  }

  function formatModelBadge(spec) {
    const s = String(spec || "").trim().toLowerCase();
    if (s === "auto") return "Smart";
    if (s.startsWith("google-oauth:") || s.startsWith("agy:") || s.startsWith("gemini-ultra:")) {
      return "Ultra";
    }
    if (s.startsWith("gemini:")) return "API";
    if (s.startsWith("openai:")) return "OmniAI";
    return "Custom";
  }

  let activeThinkingFamily = null;
  let activeThinkingEffort = "";
  let thinkingDragging = false;

  const EFFORT_SLIDER_LABEL = {
    minimal: { label: "Minimal", tier: "minimal" },
    low:     { label: "Low",     tier: "low" },
    medium:  { label: "Medium",  tier: "medium" },
    high:    { label: "High",    tier: "high" },
    xhigh:   { label: "Extra",   tier: "xhigh" },
    carbon:  { label: "Carbon",  tier: "medium" },
    neon:    { label: "Neon",    tier: "xhigh" },
  };

  function getEffortProgress(family, effort) {
    if (!family || !family.efforts || family.efforts.length <= 1) return 1.0;
    const idx = Math.max(0, family.efforts.indexOf(effort));
    const n = family.efforts.length;
    // Keep visual tube nicely filled even at step 0 (e.g., 14%..100%)
    return 0.14 + (idx / (n - 1)) * 0.86;
  }

  function syncThinkingSliderVisual(overridePct) {
    if (!thinkingSliderShell || !thinkingPlasmaFill || !thinkingOrbThumb) return;
    const fam = activeThinkingFamily;
    const eff = activeThinkingEffort;
    const isAuto = !fam || !fam.efforts || !fam.efforts.length;

    if (thinkingSliderShell.classList) thinkingSliderShell.classList.toggle("is-auto", isAuto);

    if (isAuto) {
      if (thinkingPlasmaFill.dataset) thinkingPlasmaFill.dataset.tier = "auto";
      thinkingPlasmaFill.style.width = "100%";
      if (thinkingStatusLabel) {
        thinkingStatusLabel.textContent = fam && fam.id === "auto" ? "Auto" : "Fixed";
        if (thinkingStatusLabel.dataset) thinkingStatusLabel.dataset.tier = "auto";
      }
      return;
    }

    const meta = EFFORT_SLIDER_LABEL[eff] || { label: eff || "Low", tier: "low" };
    if (thinkingPlasmaFill.dataset) thinkingPlasmaFill.dataset.tier = meta.tier;
    if (thinkingOrbThumb.dataset) thinkingOrbThumb.dataset.tier = meta.tier;
    if (thinkingStatusLabel) {
      thinkingStatusLabel.textContent = meta.label;
      if (thinkingStatusLabel.dataset) thinkingStatusLabel.dataset.tier = meta.tier;
    }

    const pct = typeof overridePct === "number" ? Math.max(0.08, Math.min(1.0, overridePct)) : getEffortProgress(fam, eff);
    const trackW = thinkingSliderShell.clientWidth || 344;
    const minLeft = 11;
    const maxLeft = Math.max(minLeft, trackW - 11);
    const orbX = Math.round(minLeft + (pct - 0.14) / 0.86 * (maxLeft - minLeft));
    const clampedX = Math.max(minLeft, Math.min(maxLeft, orbX));
    const fillW = Math.min(trackW, clampedX + 11);

    thinkingPlasmaFill.style.width = `${fillW}px`;
    thinkingOrbThumb.style.left = `${clampedX}px`;
  }

  function triggerOrbBurst() {
    if (!thinkingOrbThumb || !thinkingOrbThumb.classList) return;
    thinkingOrbThumb.classList.remove("burst");
    // Restart CSS keyframe cleanly without layout thrash on next frame
    requestAnimationFrame(() => {
      if (thinkingOrbThumb && thinkingOrbThumb.classList) {
        thinkingOrbThumb.classList.add("burst");
      }
    });
  }

  function selectThinkingIndex(idx) {
    const fam = activeThinkingFamily;
    if (!fam || !fam.efforts || !fam.efforts.length) return;
    const clamped = Math.max(0, Math.min(fam.efforts.length - 1, idx));
    const eff = fam.efforts[clamped];
    if (eff === activeThinkingEffort) {
      syncThinkingSliderVisual();
      return;
    }
    const nextSpec = buildModelSpec(fam, eff);
    applyModelProviderUI(nextSpec);
    triggerOrbBurst();
    if (bridge) bridge.sendAction("config", { modelProvider: nextSpec });
  }

  function clientXToEffortIndex(clientX) {
    const fam = activeThinkingFamily;
    if (!fam || !fam.efforts || !fam.efforts.length || !thinkingSliderShell) return 0;
    const r = thinkingSliderShell.getBoundingClientRect();
    const frac = Math.max(0, Math.min(1, (clientX - r.left) / Math.max(1, r.width)));
    const idx = Math.round(frac * (fam.efforts.length - 1));
    return idx;
  }

  if (thinkingSliderShell) {
    thinkingSliderShell.addEventListener("pointerdown", (e) => {
      if (!activeThinkingFamily || !activeThinkingFamily.efforts || !activeThinkingFamily.efforts.length) return;
      e.stopPropagation();
      thinkingDragging = true;
      if (thinkingSliderShell.classList) thinkingSliderShell.classList.add("dragging");
      try { thinkingSliderShell.setPointerCapture(e.pointerId); } catch {}
      selectThinkingIndex(clientXToEffortIndex(e.clientX));
    });
    thinkingSliderShell.addEventListener("pointermove", (e) => {
      if (!thinkingDragging) return;
      selectThinkingIndex(clientXToEffortIndex(e.clientX));
    });
    const endDrag = (e) => {
      if (!thinkingDragging) return;
      thinkingDragging = false;
      if (thinkingSliderShell.classList) thinkingSliderShell.classList.remove("dragging");
      try { thinkingSliderShell.releasePointerCapture(e.pointerId); } catch {}
      syncThinkingSliderVisual();
    };
    thinkingSliderShell.addEventListener("pointerup", endDrag);
    thinkingSliderShell.addEventListener("pointercancel", endDrag);
    thinkingSliderShell.addEventListener("keydown", (e) => {
      if (!activeThinkingFamily || !activeThinkingFamily.efforts || !activeThinkingFamily.efforts.length) return;
      const curIdx = Math.max(0, activeThinkingFamily.efforts.indexOf(activeThinkingEffort));
      if (e.key === "ArrowRight" || e.key === "ArrowUp") {
        e.preventDefault();
        selectThinkingIndex(curIdx + 1);
      } else if (e.key === "ArrowLeft" || e.key === "ArrowDown") {
        e.preventDefault();
        selectThinkingIndex(curIdx - 1);
      }
    });
  }

  function updateThinkingBarUI(family, effort) {
    activeThinkingFamily = family;
    activeThinkingEffort = effort;

    if (thinkingSliderShell) {
      const n = family && family.efforts ? family.efforts.length : 0;
      const curIdx = n > 0 ? Math.max(0, family.efforts.indexOf(effort)) : 0;
      thinkingSliderShell.setAttribute("aria-valuemax", String(Math.max(0, n - 1)));
      thinkingSliderShell.setAttribute("aria-valuenow", String(curIdx));
    }

    if (thinkingStopsRow) {
      if (thinkingStopsRow.children) {
        Array.from(thinkingStopsRow.children).forEach((ch) => {
          if (typeof ch.remove === "function") ch.remove();
        });
      }
      if (!family || !family.efforts || !family.efforts.length) {
        if (typeof document.createElement === "function" && typeof thinkingStopsRow.appendChild === "function") {
          const note = document.createElement("div");
          note.className = "thinking-auto-note";
          note.textContent = (family && family.staticNote) || "Auto · Adaptive effort";
          thinkingStopsRow.appendChild(note);
        }
      } else if (typeof document.createElement === "function" && typeof thinkingStopsRow.appendChild === "function") {
        family.efforts.forEach((eff, idx) => {
          const em = EFFORT_META[eff] || { short: eff };
          const btn = document.createElement("button");
          btn.type = "button";
          const isActive = eff === effort;
          btn.className = "thinking-stop-btn" + (isActive ? " active" : "");
          btn.textContent = eff === "xhigh" ? "Extra" : em.short;
          btn.addEventListener("click", (e) => {
            e.stopPropagation();
            selectThinkingIndex(idx);
          });
          thinkingStopsRow.appendChild(btn);
        });
      }
    }

    syncThinkingSliderVisual();
    requestAnimationFrame(() => syncThinkingSliderVisual());
  }

  function renderModelMenu() {
    if (!modelMenuPopover) return;
    const { family: activeFam, effort: activeEff } = parseModelSpec(modelProvider);
    modelMenuPopover.innerHTML = "";
    MODEL_GROUPS.forEach((grp, gIdx) => {
      if (gIdx > 0) {
        const sep = document.createElement("div");
        sep.className = "mac-menu-sep";
        modelMenuPopover.appendChild(sep);
      }
      const lbl = document.createElement("div");
      lbl.className = "mac-menu-group-label";
      lbl.textContent = grp.label;
      modelMenuPopover.appendChild(lbl);

      grp.items.forEach((fam) => {
        const isSel = activeFam && activeFam.id === fam.id;
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "mac-menu-item" + (isSel ? " selected" : "");
        btn.setAttribute("role", "option");
        btn.setAttribute("aria-selected", isSel ? "true" : "false");
        btn.innerHTML =
          `<span class="mac-menu-item-left">` +
          `<span class="mac-menu-check" aria-hidden="true">✓</span>` +
          `<span class="mac-menu-item-name">${fam.name}</span>` +
          `</span>` +
          `<span class="mac-menu-item-hint">${fam.hint}</span>`;
        btn.addEventListener("click", (e) => {
          e.stopPropagation();
          const nextEff = clampEffortForFamily(fam, activeEff);
          const nextSpec = buildModelSpec(fam, nextEff);
          applyModelProviderUI(nextSpec);
          setModelMenuOpen(false);
          if (bridge) bridge.sendAction("config", { modelProvider: nextSpec });
        });
        modelMenuPopover.appendChild(btn);
      });
    });

    if (customModelsList.length > 0) {
      const sepC = document.createElement("div");
      sepC.className = "mac-menu-sep";
      modelMenuPopover.appendChild(sepC);
      const lblC = document.createElement("div");
      lblC.className = "mac-menu-group-label";
      lblC.textContent = "Custom Models";
      modelMenuPopover.appendChild(lblC);
      customModelsList.forEach((cm) => {
        const isSel = modelProvider.toLowerCase() === String(cm.spec || "").toLowerCase();
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "mac-menu-item" + (isSel ? " selected" : "");
        btn.setAttribute("role", "option");
        btn.setAttribute("aria-selected", isSel ? "true" : "false");
        btn.innerHTML =
          `<span class="mac-menu-item-left">` +
          `<span class="mac-menu-check" aria-hidden="true">✓</span>` +
          `<span class="mac-menu-item-name"></span>` +
          `</span>` +
          `<span class="mac-menu-item-hint"></span>`;
        btn.querySelector(".mac-menu-item-name").textContent = cm.name || cm.spec;
        btn.querySelector(".mac-menu-item-hint").textContent = cm.vendor || "Custom";
        btn.addEventListener("click", (e) => {
          e.stopPropagation();
          applyModelProviderUI(cm.spec);
          setModelMenuOpen(false);
          if (bridge) bridge.sendAction("config", { modelProvider: cm.spec });
        });
        modelMenuPopover.appendChild(btn);
      });
    }

    // Bottom macOS Preferences link -> opens dedicated Providers & API Keys window
    const sepP = document.createElement("div");
    sepP.className = "mac-menu-sep";
    modelMenuPopover.appendChild(sepP);
    const manageBtn = document.createElement("button");
    manageBtn.type = "button";
    manageBtn.className = "mac-menu-item";
    manageBtn.setAttribute("role", "option");
    manageBtn.setAttribute("aria-selected", "false");
    manageBtn.innerHTML =
      `<span class="mac-menu-item-left">` +
      `<span class="mac-menu-check" aria-hidden="true" style="opacity:0.78">⚙</span>` +
      `<span class="mac-menu-item-name">Providers &amp; API Keys…</span>` +
      `</span>` +
      `<span class="mac-menu-item-hint">Setup</span>`;
    manageBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      setModelMenuOpen(false);
      setGearOpen(false);
      if (bridge) bridge.sendAction("open_providers");
    });
    modelMenuPopover.appendChild(manageBtn);
  }

  function setModelMenuOpen(open) {
    modelMenuOpen = Boolean(open);
    if (modelMenuOpen) {
      setVoiceMenuOpen(false);
      renderModelMenu();
    }
    if (modelMenuPopover) modelMenuPopover.classList.toggle("open", modelMenuOpen);
    if (modelPickerTrigger) modelPickerTrigger.setAttribute("aria-expanded", modelMenuOpen ? "true" : "false");
    schedulePopoverLayoutSync();
  }

  function applyModelProviderUI(spec) {
    const next = typeof spec === "string" && spec.trim() ? spec.trim() : "google-oauth:gemini-helium-low";
    modelProvider = next;
    if (modelSelect && modelSelect.options) {
      let exists = false;
      for (const opt of Array.from(modelSelect.options)) {
        if (opt.value === next) {
          exists = true;
          break;
        }
      }
      if (!exists && typeof document.createElement === "function" && typeof modelSelect.appendChild === "function") {
        const customOpt = document.createElement("option");
        customOpt.value = next;
        customOpt.textContent = next;
        modelSelect.appendChild(customOpt);
      }
      modelSelect.value = next;
    } else if (modelSelect) {
      modelSelect.value = next;
    }

    const { family, effort } = parseModelSpec(next);
    if (modelPickerLabel) modelPickerLabel.textContent = family.name;
    if (modelPickerDot && modelPickerDot.dataset) modelPickerDot.dataset.family = family.dot || "gemini";
    if (modelTierBadge) {
      modelTierBadge.textContent = family.badge || formatModelBadge(next);
      if (modelTierBadge.dataset) modelTierBadge.dataset.tier = family.tier || "ultra";
    }
    updateThinkingBarUI(family, effort);
    if (modelMenuOpen) renderModelMenu();
  }

  if (modelPickerTrigger) {
    modelPickerTrigger.addEventListener("click", (e) => {
      e.stopPropagation();
      setModelMenuOpen(!modelMenuOpen);
    });
  }

  if (modelSelect) {
    modelSelect.addEventListener("change", () => {
      const next = modelSelect.value;
      applyModelProviderUI(next);
      if (bridge) bridge.sendAction("config", { modelProvider: next });
    });
  }

  function syncSwitchAria(btnId, switchEl, onVal) {
    if (switchEl) switchEl.classList.toggle("on", Boolean(onVal));
    const btn = document.getElementById(btnId);
    if (btn) btn.setAttribute("aria-checked", onVal ? "true" : "false");
  }

  document.getElementById("miShowcase").addEventListener("click", (e) => {
    e.stopPropagation();
    setGearOpen(false);
    if (bridge) bridge.sendAction("showcase");
  });

  document.getElementById("miAliceOrb").addEventListener("click", () => {
    showAliceVoiceOrb = !showAliceVoiceOrb;
    syncSwitchAria("miAliceOrb", swAliceOrb, showAliceVoiceOrb);
    if (bridge) bridge.sendAction("config", { showAliceVoiceOrb });
  });

  const miVoiceTtsEl = document.getElementById("miVoiceTts");
  if (miVoiceTtsEl) {
    miVoiceTtsEl.addEventListener("click", () => {
      voiceReplyTts = !voiceReplyTts;
      syncSwitchAria("miVoiceTts", swVoiceTts, voiceReplyTts);
      if (!voiceReplyTts) cancelSpeechInstant();
      if (bridge) bridge.sendAction("config", { voiceReplyTts });
    });
  }

  document.getElementById("miLightMode").addEventListener("click", () => {
    lightTheme = !lightTheme;
    syncSwitchAria("miLightMode", swLightMode, lightTheme);
    macWindow.classList.toggle("dark-theme", !lightTheme);
    document.body.classList.toggle("dark-drawer", !lightTheme);
    if (statusBadgeText && statusBadgeText.textContent === "Ready" && beaconDot) {
      beaconDot.style.background = lightTheme ? "#1D1D1F" : "#F5F5F7";
    }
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

  if (miRecord) {
    miRecord.addEventListener("click", (e) => {
      e.stopPropagation();
      setGearOpen(false);
      if (isScreenRecording) {
        if (bridge) bridge.sendAction("stop_record");
      } else {
        applyScreenRecordingState(true);
        if (bridge) bridge.sendAction("start_record", { autoHidePopover: true });
      }
    });
  }

  if (titlebarRecBtn) {
    titlebarRecBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      if (bridge) bridge.sendAction("stop_record");
    });
  }

  document.getElementById("miQuit").addEventListener("click", (e) => {
    e.stopPropagation();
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
      if (modelMenuOpen) setModelMenuOpen(false);
      if (voiceMenuOpen) setVoiceMenuOpen(false);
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
      if (typeof cfg.modelProvider === "string" && cfg.modelProvider.trim() && cfg.modelProvider !== modelProvider) {
        applyModelProviderUI(cfg.modelProvider);
      }
      if (typeof cfg.showAliceVoiceOrb === "boolean") {
        showAliceVoiceOrb = cfg.showAliceVoiceOrb;
        syncSwitchAria("miAliceOrb", swAliceOrb, showAliceVoiceOrb);
      }
      if (typeof cfg.voiceReplyTts === "boolean") {
        voiceReplyTts = cfg.voiceReplyTts;
        syncSwitchAria("miVoiceTts", swVoiceTts, voiceReplyTts);
      }
      if (typeof cfg.voicePreset === "string" && cfg.voicePreset.trim() && cfg.voicePreset !== voicePreset) {
        applyVoicePresetUI(cfg.voicePreset);
      }
      if (typeof cfg.lightTheme === "boolean") {
        lightTheme = cfg.lightTheme;
        syncSwitchAria("miLightMode", swLightMode, lightTheme);
        macWindow.classList.toggle("dark-theme", !lightTheme);
        document.body.classList.toggle("dark-drawer", !lightTheme);
        if (statusBadgeText && statusBadgeText.textContent === "Ready" && beaconDot) {
          beaconDot.style.background = lightTheme ? "#1D1D1F" : "#F5F5F7";
        }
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
      if (Array.isArray(cfg.customModels)) {
        customModelsList = cfg.customModels;
        if (modelMenuOpen) renderModelMenu();
      }
      if (typeof cfg.screenRecording === "boolean") {
        applyScreenRecordingState(cfg.screenRecording);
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
          dismissPopoverConfirmBar();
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
              taskTitle = "OS Symbiosis • v0.6";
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
        case "confirm": {
          dismissPopoverConfirmBar();
          activeConfirmId = String(ev.confirm_id || "");
          confirmRemSec = Math.max(1, Math.ceil(Number(ev.countdown_s || 45)));
          if (popoverConfirmSummary) {
            popoverConfirmSummary.textContent = String(ev.summary || "Confirm action").trim();
          }
          if (popoverConfirmSec) {
            popoverConfirmSec.textContent = `${confirmRemSec}s`;
          }
          if (popoverConfirmBar) {
            popoverConfirmBar.classList.add("visible");
          }
          setStatusBadge("Confirm", "#F59E0B");
          confirmCountdownTimer = setInterval(() => {
            confirmRemSec = Math.max(0, confirmRemSec - 1);
            if (popoverConfirmSec) popoverConfirmSec.textContent = `${confirmRemSec}s`;
            if (confirmRemSec <= 0) {
              replyPopoverConfirm(false);
            }
          }, 1000);
          break;
        }
        case "confirm_resolved":
        case "confirm_done":
          if (!ev.confirm_id || !activeConfirmId || ev.confirm_id === activeConfirmId) {
            dismissPopoverConfirmBar();
            setStatusBadge(
              ev.approved || taskState === "active" ? "Diving" : "Ready",
              ev.approved || taskState === "active" ? "#0071E3" : readyDot
            );
          }
          break;
        case "uipi_paused":
          dismissPopoverConfirmBar();
          setStatusBadge("Admin UIPI", "#F59E0B", ev.message || "Paused: Elevated Admin Window Active");
          recordStep(ev.message || "Paused: Admin Window Active (UIPI)");
          break;
        case "toggle_local_voice":
          toggleLocalVoiceCapture();
          break;
        case "local_voice_partial": {
          localVoicePartialInFlight = false;
          const partialTxt = typeof ev.text === "string" ? ev.text.trim() : "";
          if (partialTxt && promptInput && localVoiceState === "listening") {
            promptInput.value = partialTxt;
            promptInput.scrollLeft = promptInput.scrollWidth;
          }
          break;
        }
        case "local_voice_result": {
          clearLocalVoiceSttTimer();
          localVoicePartialInFlight = false;
          if (localVoiceState === "idle") break;
          setLocalVoiceUI("idle");
          const txt = typeof ev.text === "string" ? ev.text.trim() : "";
          const ms = typeof ev.ms === "number" && ev.ms > 0 ? Math.round(ev.ms) : 0;
          if (txt) {
            if (promptInput) {
              promptInput.value = txt;
              promptInput.scrollLeft = promptInput.scrollWidth;
            }
            taskTitle = txt;
            taskState = "active";
            taskStartSec = performance.now() / 1000;
            steps = [];
            lastStepAt = performance.now();
            recordStep(`Voice STT (${ms || 120} ms): "${txt}"`, ms || 120);
            setStatusBadge("Scanning", "#0071E3");
            renderSteps();
          } else if (ev.error) {
            setStatusBadge("STT Err", "#FF3B30", ev.error);
            if (continuousVoiceMode) scheduleContinuousVoiceResume(600);
          } else if (continuousVoiceMode) {
            // Silence / empty utterance in continuous mode -> immediately keep listening
            scheduleContinuousVoiceResume(250);
          }
          break;
        }
        case "tts_audio": {
          if (Number(ev.seq || 0) !== ttsPlaySeq) break;
          if (ttsPendingTimerId) {
            clearTimeout(ttsPendingTimerId);
            ttsPendingTimerId = null;
          }
          if (ev.b64 && typeof ev.b64 === "string") {
            try {
              const mime = ev.mime || "audio/wav";
              const audio = new Audio(`data:${mime};base64,${ev.b64}`);
              currentTtsAudio = audio;
              ttsPendingOrPlaying = true;
              if (localVoiceState === "listening") stopLocalVoiceCapture(false);
              audio.onended = () => {
                if (currentTtsAudio === audio) currentTtsAudio = null;
                ttsPendingOrPlaying = false;
                stopAliceOrbPulse();
                emitLocalVoiceOrb({ ev: "audio", voiceOpen: continuousVoiceMode, mic: 0, alice: 0, bands: [0, 0, 0] });
                if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
              };
              audio.onerror = () => {
                if (currentTtsAudio === audio) currentTtsAudio = null;
                ttsPendingOrPlaying = false;
                stopAliceOrbPulse();
                emitLocalVoiceOrb({ ev: "audio", voiceOpen: continuousVoiceMode, mic: 0, alice: 0, bands: [0, 0, 0] });
                if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
              };
              startAliceOrbPulse();
              audio.play().catch(() => {
                if (currentTtsAudio === audio) currentTtsAudio = null;
                ttsPendingOrPlaying = false;
                stopAliceOrbPulse();
                speakViaSystemSynthesis(lastTtsFallbackText);
              });
            } catch {
              ttsPendingOrPlaying = false;
              speakViaSystemSynthesis(lastTtsFallbackText);
            }
          } else {
            ttsPendingOrPlaying = false;
            if (lastTtsFallbackText) speakViaSystemSynthesis(lastTtsFallbackText);
            else if (continuousVoiceMode) scheduleContinuousVoiceResume(650);
          }
          break;
        }
        case "say":
          if (typeof ev.text === "string" && ev.text.trim()) {
            currentTaskSpokeSay = true;
            speakReplyInstant(ev.text.trim(), false);
          }
          break;
        case "task":
          if (ev.title && ev.title !== taskTitle) {
            currentTaskSpokeSay = false;
            taskTitle = ev.title;
            taskStartSec = performance.now() / 1000;
            steps = [];
            lastStepAt = performance.now();
          }
          taskState = ev.state || taskState;
          if (ev.state === "done") {
            dismissPopoverConfirmBar();
            steps.forEach((s) => {
              if (!s.done) {
                s.done = true;
                s.ms = Math.max(14, performance.now() - lastStepAt);
              }
            });
            setStatusBadge("Surfaced", "#28CD41");
            const doneNote =
              (typeof ev.note === "string" && ev.note.trim()) ||
              (Array.isArray(ev.notes) && ev.notes.length > 0 ? String(ev.notes[ev.notes.length - 1] || "").trim() : "");
            if (!currentTaskSpokeSay && doneNote && doneNote.toLowerCase() !== "done") {
              speakReplyInstant(doneNote, false);
            } else if (
              continuousVoiceMode &&
              !ttsPendingOrPlaying &&
              !("speechSynthesis" in window && window.speechSynthesis.speaking)
            ) {
              scheduleContinuousVoiceResume(650);
            }
            currentTaskSpokeSay = false;
            if (pipActive) applyPipTargetUI(false, 0, "");
          } else if (ev.state === "stopped") {
            cancelSpeechInstant();
            dismissPopoverConfirmBar();
            setStatusBadge("Paused", "#8E8E93");
            if (pipActive) applyPipTargetUI(false, 0, "");
          } else if (ev.state === "active") {
            setStatusBadge("Diving", "#0071E3");
          }
          renderSteps();
          break;
        case "cancel_all_now":
        case "escape":
        case "stopped":
          cancelLocalVoiceCompletely();
          dismissPopoverConfirmBar();
          taskState = "stopped";
          if (pipActive) applyPipTargetUI(false, 0, "");
          setStatusBadge("Paused", "#8E8E93");
          renderSteps();
          break;
        case "recording_state":
          applyScreenRecordingState(Boolean(ev.active));
          break;
        case "error":
          setStatusBadge("Error", "#FF3B30", ev.message || "Error");
          break;
      }
      schedulePopoverLayoutSync();
    });
  }

  applyModelProviderUI(modelProvider);
  applyVoicePresetUI(voicePreset);
  schedulePopoverLayoutSync();
})();
