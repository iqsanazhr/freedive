"use strict";

/**
 * Freedive — Apple macOS 27 Light Liquid Glass Window Controller (/emil-design-eng).
 * Minimal monochrome palette (#1D1D1F, #6E6E73, alabaster frosted glass, white elevated pill).
 */
(function () {
  const Engine = window.PelagicEngine;
  const bridge = window.freediveBridge;

  function createMeniscusDisplacementUri() {
    const w = 128, h = 128, bevel = 0.16, rCorner = 0.24;
    const cv = document.createElement("canvas");
    cv.width = w;
    cv.height = h;
    const ctx = cv.getContext("2d");
    const img = ctx.createImageData(w, h);
    const d = img.data;
    for (let y = 0; y < h; y++) {
      const ny = (y / (h - 1)) * 2 - 1;
      for (let x = 0; x < w; x++) {
        const nx = (x / (w - 1)) * 2 - 1;
        const ax = Math.abs(nx) - (1 - rCorner);
        const ay = Math.abs(ny) - (1 - rCorner);
        const qx = Math.max(ax, 0);
        const qy = Math.max(ay, 0);
        const outLen = Math.hypot(qx, qy);
        const sdf = Math.min(Math.max(ax, ay), 0) + outLen - rCorner;
        const dIn = Math.max(0, -sdf);
        let rv = 128, gv = 128;
        if (dIn < bevel) {
          const t = 1 - dIn / bevel;
          const curve = t * t * (0.6 + 0.4 * t);
          const gx = (nx >= 0 ? 1 : -1) * (outLen > 1e-4 ? qx / outLen : ax > ay ? 1 : 0);
          const gy = (ny >= 0 ? 1 : -1) * (outLen > 1e-4 ? qy / outLen : ax > ay ? 0 : 1);
          rv = Math.max(0, Math.min(255, Math.round(128 - gx * curve * 105)));
          gv = Math.max(0, Math.min(255, Math.round(128 - gy * curve * 105)));
        }
        const idx = (y * w + x) * 4;
        d[idx] = rv;
        d[idx + 1] = gv;
        d[idx + 2] = 128;
        d[idx + 3] = 255;
      }
    }
    ctx.putImageData(img, 0, 0);
    return cv.toDataURL("image/png");
  }

  const dispUri = createMeniscusDisplacementUri();
  document.getElementById("appleFilterDefs").innerHTML = `
    <filter id="apple-liquid-refract" x="-10%" y="-10%" width="120%" height="120%" color-interpolation-filters="sRGB">
      <feImage href="${dispUri}" result="dispMap" preserveAspectRatio="none"/>
      <feDisplacementMap in="SourceGraphic" in2="dispMap" scale="18" xChannelSelector="R" yChannelSelector="G"/>
    </filter>`;

  document.getElementById("miniDefs").innerHTML = Engine.getPelagicSvgDefsMarkup();
  const miniRig = Engine.createPelagicMantaRig(document.getElementById("miniMantaGroup"), false);

  const macWindow = document.getElementById("macWindow");
  const refractedBackdrop = document.getElementById("refractedBackdrop");
  const dragHeader = document.getElementById("dragHeader");
  const btnTlClose = document.getElementById("btnTlClose");
  const btnTlMin = document.getElementById("btnTlMin");
  const btnTlZoom = document.getElementById("btnTlZoom");

  const beaconDot = document.getElementById("beaconDot");
  const statusBadgeText = document.getElementById("statusBadgeText");
  const promptInput = document.getElementById("promptInput");
  const btnCmdOrb = document.getElementById("btnCmdOrb");
  const btnStopKeycap = document.getElementById("btnStopKeycap");
  const modeSlidingThumb = document.getElementById("modeSlidingThumb");
  const modeHintText = document.getElementById("modeHintText");
  const taskTitleEl = document.getElementById("taskTitleEl");
  const telemetryRows = document.getElementById("telemetryRows");

  const btnGear = document.getElementById("btnGear");
  const gearDrawer = document.getElementById("gearDrawer");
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

  let currentMode = "drive";
  let lastSyncedDefaultMode = null;
  let mascotColor = "cyan";
  let showAliceVoiceOrb = true;
  let lightTheme = true;
  let connected = false;
  let connectedPort = 8765;
  let connectedDecider = "local";
  let liveVoiceActive = false;
  let lastRoutineCandidate = null;
  let compactMode = false;
  let autoHideOnBlur = true;
  let followPointer = true;
  let speedLevel = 3;
  const SPEED_LABELS = { 1: "Level 1 (Smooth)", 2: "Level 2 (Relaxed)", 3: "Level 3 (Normal)", 4: "Level 4 (Fast)", 5: "Level 5 (Instant)" };
  function applySpeedUi(lvl) {
    speedLevel = Math.max(1, Math.min(5, Math.round(lvl || 3)));
    const lbl = document.getElementById("speedLevelLabel");
    if (lbl) lbl.textContent = SPEED_LABELS[speedLevel] || ("Level " + speedLevel);
    document.querySelectorAll("#speedLevelRow .speed-btn").forEach((btn) => {
      const active = Number(btn.dataset.speed) === speedLevel;
      btn.classList.toggle("active", active);
      btn.style.borderColor = active ? "rgba(56,189,248,0.8)" : "rgba(128,128,128,0.28)";
      btn.style.background = active ? "rgba(56,189,248,0.18)" : "transparent";
      btn.style.fontWeight = active ? "600" : "400";
    });
  }
  document.querySelectorAll("#speedLevelRow .speed-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      const lvl = Number(btn.dataset.speed) || 3;
      applySpeedUi(lvl);
      if (bridge) bridge.sendAction("config", { speedLevel: lvl });
    });
  });
  let showEdgeAura = true;
  let excludeFromCapture = true;
  let mouseTakeoverYield = true;
  let shadowPct = 26;

  let taskTitle = "";
  let taskState = "idle";
  let taskStartSec = 0;
  let steps = [];
  let lastStepAt = 0;

  window.addEventListener("focus", () => macWindow.classList.remove("unfocused"));
  window.addEventListener("blur", () => macWindow.classList.add("unfocused"));

  let dragging = false;
  let dragStartScreen = { x: 0, y: 0 };
  dragHeader.addEventListener("pointerdown", (e) => {
    if (e.button !== 0 || e.target.closest("#trafficLights") || e.target.closest("#toolbarRight")) return;
    dragging = true;
    dragStartScreen = { x: e.screenX, y: e.screenY };
    try {
      dragHeader.setPointerCapture(e.pointerId);
    } catch {}
  });
  dragHeader.addEventListener("pointermove", (e) => {
    if (!dragging) return;
    const dx = e.screenX - dragStartScreen.x;
    const dy = e.screenY - dragStartScreen.y;
    if (dx !== 0 || dy !== 0) {
      dragStartScreen = { x: e.screenX, y: e.screenY };
      if (bridge) bridge.sendAction("move_popover_by", { dx, dy });
    }
  });
  dragHeader.addEventListener("pointerup", (e) => {
    if (!dragging) return;
    dragging = false;
    try {
      dragHeader.releasePointerCapture(e.pointerId);
    } catch {}
    if (bridge) bridge.sendAction("refresh_backdrop");
  });

  function setGearOpen(open) {
    gearDrawer.classList.toggle("open", Boolean(open));
    macWindow.classList.toggle("gear-open", Boolean(open));
  }

  function applyMascotColorUI(colorId) {
    const pal = Engine.applyMantaPalette(document, colorId);
    mascotColor = pal.id;
    if (mascotColorLabel) mascotColorLabel.textContent = pal.name;
    colorDotBtns.forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.color === pal.id);
    });
  }
  applyMascotColorUI("cyan");

  colorDotBtns.forEach((btn) => {
    btn.addEventListener("click", (e) => {
      e.stopPropagation();
      const cid = btn.dataset.color || "cyan";
      applyMascotColorUI(cid);
      if (bridge) bridge.sendAction("config", { mascotColor: cid });
    });
  });

  function hideByMouse() {
    setGearOpen(false);
    macWindow.classList.add("mouse-hiding");
    setTimeout(() => {
      if (bridge) bridge.sendAction("hide_popover");
      macWindow.classList.remove("mouse-hiding");
    }, 135);
  }

  function hideInstantByKeyboard() {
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
  });

  function applyModeUI(mode) {
    const idx = Math.max(0, MODES.indexOf(mode));
    currentMode = MODES[idx];
    modeSlidingThumb.style.transform = `translateX(${idx * 100}%)`;
    document.querySelectorAll(".mode-btn").forEach((b) => {
      b.classList.toggle("active", b.dataset.mode === currentMode);
    });
    modeHintText.textContent = MODE_HINTS[currentMode] || MODE_HINTS.drive;
  }
  applyModeUI("drive");

  document.querySelectorAll(".mode-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      const m = btn.dataset.mode;
      lastSyncedDefaultMode = m;
      applyModeUI(m);
      if (bridge) bridge.sendAction("set_mode", { mode: m });
    });
  });

  // Minimal restrained Apple status indicator (only dot subtly reflects state, label stays quiet ink!)
  function setStatusBadge(word, dotColor) {
    statusBadgeText.textContent = word;
    beaconDot.style.background = dotColor;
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
      const deciderLabel = deciderShort === "local" ? "Local safety decider ready" : `Safety gate (${escapeHtml(deciderShort)})`;
      const deciderMetric = deciderShort === "local" ? "0 ms" : "v0.3";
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
          <span class="t-left">${connected ? "✓" : "●"}&nbsp; ${connected ? `Session 127.0.0.1:${connectedPort} connected` : "Linking local session bridge..."}</span>
          <span class="tnum">${connected ? "v0.3" : String(connectedPort)}</span>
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

  function recordStep(summary) {
    const now = performance.now();
    if (steps.length > 0 && !steps[steps.length - 1].done) {
      steps[steps.length - 1].done = true;
      steps[steps.length - 1].ms = Math.max(12, now - lastStepAt);
    }
    steps.push({ summary, done: false, ms: 0 });
    if (steps.length > 8) steps.shift();
    lastStepAt = now;
    renderSteps();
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
      if (gearDrawer.classList.contains("open")) setGearOpen(false);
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
      if (gearDrawer.classList.contains("open")) setGearOpen(false);
      else hideInstantByKeyboard();
    }
  });

  btnStopKeycap.addEventListener("click", () => {
    if (bridge) bridge.sendAction("stop");
  });

  btnGear.addEventListener("click", (e) => {
    e.stopPropagation();
    setGearOpen(!gearDrawer.classList.contains("open"));
  });
  document.addEventListener("click", (e) => {
    if (!e.target.closest("#gearDrawer") && !e.target.closest("#btnGear")) {
      setGearOpen(false);
    }
  });

  document.getElementById("miShowcase").addEventListener("click", () => {
    setGearOpen(false);
    if (bridge) bridge.sendAction("showcase");
  });

  document.getElementById("miAliceOrb").addEventListener("click", () => {
    showAliceVoiceOrb = !showAliceVoiceOrb;
    if (swAliceOrb) swAliceOrb.classList.toggle("on", showAliceVoiceOrb);
    if (bridge) bridge.sendAction("config", { showAliceVoiceOrb });
  });

  document.getElementById("miLightMode").addEventListener("click", () => {
    lightTheme = !lightTheme;
    swLightMode.classList.toggle("on", lightTheme);
    macWindow.classList.toggle("dark-theme", !lightTheme);
    if (bridge) bridge.sendAction("config", { lightTheme });
  });

  document.getElementById("miAutoHide").addEventListener("click", () => {
    autoHideOnBlur = !autoHideOnBlur;
    swAutoHide.classList.toggle("on", autoHideOnBlur);
    if (bridge) bridge.sendAction("config", { autoHideOnBlur });
  });

  document.getElementById("miFollow").addEventListener("click", () => {
    followPointer = !followPointer;
    swFollow.classList.toggle("on", followPointer);
    if (bridge) bridge.sendAction("config", { followPointer });
  });

  document.getElementById("miCapture").addEventListener("click", () => {
    excludeFromCapture = !excludeFromCapture;
    swCapture.classList.toggle("on", excludeFromCapture);
    if (bridge) bridge.sendAction("config", { smartAutoCloak: excludeFromCapture });
  });

  const miTakeoverEl = document.getElementById("miTakeover");
  if (miTakeoverEl) {
    miTakeoverEl.addEventListener("click", () => {
      mouseTakeoverYield = !mouseTakeoverYield;
      if (swTakeover) swTakeover.classList.toggle("on", mouseTakeoverYield);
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
      if (typeof cfg.showAliceVoiceOrb === "boolean") {
        showAliceVoiceOrb = cfg.showAliceVoiceOrb;
        if (swAliceOrb) swAliceOrb.classList.toggle("on", showAliceVoiceOrb);
      }
      if (typeof cfg.lightTheme === "boolean") {
        lightTheme = cfg.lightTheme;
        swLightMode.classList.toggle("on", lightTheme);
        macWindow.classList.toggle("dark-theme", !lightTheme);
      }
      if (typeof cfg.autoHideOnBlur === "boolean") {
        autoHideOnBlur = cfg.autoHideOnBlur;
        swAutoHide.classList.toggle("on", autoHideOnBlur);
      }
      if (typeof cfg.followPointer === "boolean") {
        followPointer = cfg.followPointer;
        swFollow.classList.toggle("on", followPointer);
      }
      if (typeof cfg.speedLevel === "number") {
        applySpeedUi(cfg.speedLevel);
      }
      if (typeof cfg.smartAutoCloak === "boolean") {
        excludeFromCapture = cfg.smartAutoCloak;
        swCapture.classList.toggle("on", excludeFromCapture);
      }
      if (typeof cfg.mouseTakeoverYield === "boolean") {
        mouseTakeoverYield = cfg.mouseTakeoverYield;
        if (swTakeover) swTakeover.classList.toggle("on", mouseTakeoverYield);
      }
    });

    bridge.onBackdrop((dataUrl) => {
      if (dataUrl) {
        refractedBackdrop.style.backgroundImage = `url("${dataUrl}")`;
      }
    });

    bridge.onPopoverVisibility((vis) => {
      macWindow.classList.remove("mouse-hiding");
      if (vis) {
        macWindow.classList.remove("unfocused");
        promptInput.focus();
      }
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
        case "fly":
          setStatusBadge("Diving", "#0071E3");
          break;
        case "task":
          if (ev.title && ev.title !== taskTitle) {
            taskTitle = ev.title;
            taskStartSec = performance.now() / 1000;
            steps = [];
            lastStepAt = performance.now();
          }
          taskState = ev.state || taskState;
          if (ev.routine && typeof ev.routine === "object") {
            lastRoutineCandidate = ev.routine;
          }
          if (ev.state === "done") {
            steps.forEach((s) => {
              if (!s.done) {
                s.done = true;
                s.ms = Math.max(14, performance.now() - lastStepAt);
              }
            });
            setStatusBadge("Surfaced", "#28CD41");
          } else if (ev.state === "stopped") {
            setStatusBadge("Paused", "#8E8E93");
          } else if (ev.state === "active") {
            setStatusBadge("Diving", "#0071E3");
          }
          renderSteps();
          break;
        case "escape":
        case "stopped":
          taskState = "stopped";
          setStatusBadge("Paused", "#8E8E93");
          renderSteps();
          break;
        case "error":
          setStatusBadge("Error", "#FF3B30");
          break;
      }
    });
  }

  let phase = 0;
  let lastTs = performance.now();
  let fpsEst = 120;
  let tickCount = 0;

  function animateHeader(ts) {
    const dt = Math.min(0.033, Math.max(0.001, (ts - lastTs) / 1000));
    lastTs = ts;
    fpsEst += (1 / dt - fpsEst) * 0.06;
    phase = Engine.wrap01(phase + dt * 0.56);

    const miniMode =
      statusBadgeText.textContent === "Scanning"
        ? "sonar"
        : statusBadgeText.textContent === "Surfaced"
          ? "done"
          : "idle";

    Engine.updatePelagicMantaRig(miniRig, {
      x: 28,
      y: 28,
      unitScale: 0.96,
      headingDeg: Math.sin((ts / 1000) * 2.1) * 4.0,
      phase,
      flapAmp: 0.9,
      fluidLoad: 0.15,
      turnBias: 0,
      alt: 0.65,
      mode: miniMode,
    });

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

    requestAnimationFrame(animateHeader);
  }

  requestAnimationFrame(animateHeader);
  setTimeout(() => promptInput.focus(), 60);
})();
