"use strict";

/**
 * Freedive PRISM — 120Hz GPU Full-Screen Pelagic Manta Overlay Controller.
 * - Slipstream wake anchored to exact forward-matrix worldTail (0.00px alignment at all angles & wingbeats)
 * - Dynamic userSpaceOnUse wakeGrad (oldest tail fade -> bright #00E5FF right at the live tail vertex)
 */
(function () {
  const Engine = window.PelagicEngine;
  const bridge = window.freediveBridge;

  const svgDefs = document.getElementById("svgDefs");
  svgDefs.innerHTML =
    Engine.getPelagicSvgDefsMarkup() +
    Engine.getLiquidSphereDefsMarkup() +
    `<filter id="wakeGlow" x="-40%" y="-40%" width="180%" height="180%">
       <feGaussianBlur stdDeviation="2.4" result="b"/>
       <feMerge><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge>
     </filter>`;

  const wakeGradEl = document.getElementById("wakeGrad");
  const svgWakeLayer = document.getElementById("svgWakeLayer");
  const svgRippleLayer = document.getElementById("svgRippleLayer");
  const svgInkLayer = document.getElementById("svgInkLayer");
  const svgMantaLayer = document.getElementById("svgMantaLayer");
  const inkDomLayer = document.getElementById("inkDomLayer");

  const edgeAura = document.getElementById("edgeAura");
  const hudPill = document.getElementById("hudPill");
  const hudDot = document.getElementById("hudDot");
  const hudText = document.getElementById("hudText");
  const hudMeta = document.getElementById("hudMeta");
  const btnSurface = document.getElementById("btnSurface");

  const confirmPill = document.getElementById("confirmPill");
  const confirmArc = document.getElementById("confirmArc");
  const confirmSecText = document.getElementById("confirmSecText");
  const confirmSummary = document.getElementById("confirmSummary");
  const btnConfirmCancel = document.getElementById("btnConfirmCancel");
  const btnConfirmApprove = document.getElementById("btnConfirmApprove");
  const speechBubble = document.getElementById("speechBubble");
  const miniDockPill = document.getElementById("miniDockPill");
  const aliceVoiceStage = document.getElementById("aliceVoiceStage");
  const liquidSphereSvg = document.getElementById("liquidSphereSvg");
  const aliceCaptionCard = document.getElementById("aliceCaptionCard");

  const NS = "http://www.w3.org/2000/svg";
  const wakeGlowPath = document.createElementNS(NS, "path");
  wakeGlowPath.setAttribute("fill", "none");
  wakeGlowPath.setAttribute("stroke", "url(#wakeGrad)");
  wakeGlowPath.setAttribute("stroke-width", "5.8");
  wakeGlowPath.setAttribute("stroke-linecap", "round");
  wakeGlowPath.setAttribute("stroke-linejoin", "round");
  wakeGlowPath.setAttribute("stroke-opacity", "0.34");
  wakeGlowPath.setAttribute("filter", "url(#wakeGlow)");

  const wakeCorePath = document.createElementNS(NS, "path");
  wakeCorePath.setAttribute("fill", "none");
  wakeCorePath.setAttribute("stroke", "url(#wakeGrad)");
  wakeCorePath.setAttribute("stroke-width", "2.8");
  wakeCorePath.setAttribute("stroke-linecap", "round");
  wakeCorePath.setAttribute("stroke-linejoin", "round");
  svgWakeLayer.appendChild(wakeGlowPath);
  svgWakeLayer.appendChild(wakeCorePath);

  const rippleOuter = document.createElementNS(NS, "circle");
  rippleOuter.setAttribute("fill", "none");
  rippleOuter.setAttribute("stroke", "#00E5FF");
  rippleOuter.style.display = "none";

  const rippleInner = document.createElementNS(NS, "circle");
  rippleInner.setAttribute("fill", "none");
  rippleInner.setAttribute("stroke", "#5EEAD4");
  rippleInner.style.display = "none";
  svgRippleLayer.appendChild(rippleOuter);
  svgRippleLayer.appendChild(rippleInner);

  const mantaRig = Engine.createPelagicMantaRig(svgMantaLayer, true);
  const liquidSphereRig = Engine.createPelagicLiquidSphereRig(liquidSphereSvg, "cyan");
  let mascotColor = "cyan";
  let speedLevel = 3;
  const SPEED_SCALE = { 1: 1.6, 2: 1.25, 3: 1.0, 4: 0.65, 5: 0.35 };
  let currentPalette = Engine.getMantaPalette("cyan");
  let currentAccentInk = "#00E5FF";

  // Top-Center Pelagic Liquid Sphere + Alice Live Voice Transcript State
  let showAliceVoiceOrb = true;
  let voiceOpen = false;
  let micLevel = 0;
  let aliceLevel = 0;
  let targetBands = [0, 0, 0];
  let smoothBands = [0.24, 0.22, 0.16];
  let lqRadius = 29;
  let lqRadiusVel = 0;
  let lqCy = 54;
  let lqCyVel = 0;
  let lqEnergy = 0.28;

  let voiceWho = "alice";
  let voiceText = "";
  let voicePrevUser = "";
  let voiceLastTextUpdateSec = 0;
  let demoVoiceUntilSec = 0;
  let demoVoiceEnergy = 0;

  function escapeVoiceHtml(s) {
    return String(s || "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;");
  }

  function renderAliceCaptionCard(nowSec) {
    if (!aliceCaptionCard) return;
    const isDemo = nowSec < demoVoiceUntilSec;
    const active = (voiceOpen || isDemo) && Boolean(voiceText && voiceText.trim().length > 0);
    if (!active || !showAliceVoiceOrb) {
      aliceCaptionCard.classList.remove("visible");
      return;
    }

    const pal = currentPalette;
    const isYou = voiceWho === "you";
    const dotColor = isYou ? pal.core[1] : pal.accentHex;
    const nameColor = isYou ? "rgba(60, 60, 67, 0.68)" : pal.accentHex;
    const speakerLabel = isYou ? "YOU" : "ALICE";

    const cleanText = voiceText.trim();
    const words = cleanText.split(/\s+/);
    const recentlyStreaming = nowSec - voiceLastTextUpdateSec < 0.75 && words.length >= 2;
    let bodyHtml;
    if (recentlyStreaming) {
      const head = escapeVoiceHtml(words.slice(0, -1).join(" "));
      const tail = escapeVoiceHtml(words[words.length - 1]);
      bodyHtml = `${head} <span class="alice-trailing-word">${tail}</span>`;
    } else {
      bodyHtml = escapeVoiceHtml(cleanText);
    }

    let prevHtml = "";
    if (!isYou && voicePrevUser && voicePrevUser.trim().length > 0) {
      prevHtml = `
        <div class="alice-prev-user">
          <span class="alice-prev-tag">YOU</span>
          <span class="alice-prev-quote">“${escapeVoiceHtml(voicePrevUser.trim())}”</span>
        </div>`;
    }

    aliceCaptionCard.innerHTML = `
      ${prevHtml}
      <div class="alice-speaker-row">
        <span class="alice-speaker-dot" style="background:${dotColor};box-shadow:0 0 7px ${pal.aura[0]};"></span>
        <span class="alice-speaker-name" style="color:${nameColor};">${speakerLabel}</span>
      </div>
      <div class="alice-main-text">${bodyHtml}</div>
    `;
    aliceCaptionCard.classList.add("visible");
  }

  function applyOverlayMascotColor(colorId) {
    const pal = Engine.applyMantaPalette(document, colorId);
    mascotColor = pal.id;
    currentPalette = pal;
    currentAccentInk = pal.ink;
    rippleOuter.setAttribute("stroke", pal.ripple[0]);
    rippleInner.setAttribute("stroke", pal.ripple[1]);
    document.documentElement.style.setProperty("--aura-outer", pal.aura[0]);
    document.documentElement.style.setProperty("--aura-inner", pal.aura[1]);
    renderAliceCaptionCard(performance.now() / 1000);
  }
  applyOverlayMascotColor("cyan");

  // Center-of-mass offset from cursor so nose (10,10) rests ~16px below-right of cursor
  const REST_OFFSET_X = 28;
  const REST_OFFSET_Y = 26;

  let cursorX = window.innerWidth * 0.45;
  let cursorY = window.innerHeight * 0.45;
  let posX = cursorX + REST_OFFSET_X;
  let posY = cursorY + REST_OFFSET_Y;
  let velX = 0;
  let velY = 0;

  let headingDeg = 0;
  let angVel = 0;
  let desiredHeadingDeg = 0;
  let swimPhase = 0;
  let fluidLoad = 0;
  let altitude = 1.05;

  let followPointer = true;
  let showEdgeAura = true;
  let maxShadowOp = 0.26;
  let overlayVisible = true;

  let buddyMode = "idle";
  let labelText = "";
  let stateResetAt = 0;
  let holdUntil = 0;
  let activeFlight = null;
  let ripple = null;
  let confirmState = null;
  let speechState = null;
  let errorShakeStart = 0;

  const wakeHistory = [];
  const inks = [];
  let overlayInteractive = false;
  let isPopoverOpen = false;
  let lastMantaSpeed = 0;
  let topBleedDip = 0;
  let taskbarInsetDip = 48;

  function checkPillHitBox(cx, cy) {
    // While the popover menu is open, keep overlay 100% click-through so it can never steal focus or flicker cursor
    if (isPopoverOpen && !confirmState) {
      if (overlayInteractive) {
        overlayInteractive = false;
        if (bridge) bridge.setOverlayInteractive(false);
      }
      return;
    }
    // Hysteresis margin prevents 60Hz toggle oscillation on pill borders or CSS :hover scale transforms
    const pad = overlayInteractive ? 12 : 4;
    let hit = false;
    if (!isPopoverOpen && miniDockPill && miniDockPill.classList.contains("visible")) {
      const dr = miniDockPill.getBoundingClientRect();
      if (dr.width > 0 && cx >= dr.left - pad && cx <= dr.right + pad && cy >= dr.top - pad && cy <= dr.bottom + pad) {
        hit = true;
      }
    }
    if (!hit && confirmState && confirmPill.classList.contains("visible")) {
      const r = confirmPill.getBoundingClientRect();
      if (r.width > 0 && cx >= r.left - pad && cx <= r.right + pad && cy >= r.top - pad && cy <= r.bottom + pad) {
        hit = true;
      }
    } else if (!hit && !isPopoverOpen && hudPill.classList.contains("visible") && btnSurface && (overlayInteractive || lastMantaSpeed < 30)) {
      // Only make overlay interactive over the actual Stop/Surface button once manta motion settles,
      // preventing a moving pill from brushing past the cursor and toggling setIgnoreMouseEvents.
      const br = btnSurface.getBoundingClientRect();
      if (br.width > 0 && cx >= br.left - pad && cx <= br.right + pad && cy >= br.top - pad && cy <= br.bottom + pad) {
        hit = true;
      }
    }
    if (hit !== overlayInteractive) {
      overlayInteractive = hit;
      if (bridge) bridge.setOverlayInteractive(hit);
    }
  }

  if (miniDockPill) {
    miniDockPill.addEventListener("click", (e) => {
      e.stopPropagation();
      if (bridge) bridge.sendAction("show_popover");
    });
  }

  btnSurface.addEventListener("click", (e) => {
    e.stopPropagation();
    clearAllInks();
    setBuddyState("hold", "Surfaced (Paused)", 2.2);
    if (bridge) bridge.sendAction("stop");
  });

  btnConfirmCancel.addEventListener("click", (e) => {
    e.stopPropagation();
    if (!confirmState) return;
    const cid = confirmState.id;
    confirmState = null;
    confirmPill.classList.remove("visible");
    setBuddyState("idle", "", 0);
    if (bridge) bridge.sendAction("confirm", { confirm_id: cid, approved: false });
  });

  btnConfirmApprove.addEventListener("click", (e) => {
    e.stopPropagation();
    if (!confirmState) return;
    const cid = confirmState.id;
    confirmState = null;
    confirmPill.classList.remove("visible");
    setBuddyState("dive", "Diving", 0);
    if (bridge) bridge.sendAction("confirm", { confirm_id: cid, approved: true });
  });

  function setBuddyState(mode, text, autoResetSec) {
    buddyMode = mode;
    labelText = text || "";
    const now = performance.now() / 1000;
    stateResetAt = autoResetSec > 0 ? now + autoResetSec : 0;
    if (mode === "error") errorShakeStart = now;

    if (showEdgeAura && (mode === "sonar" || mode === "dive" || mode === "hold")) {
      edgeAura.className = mode === "hold" ? "active hold" : "active";
    } else {
      edgeAura.className = "";
    }

    const dotColors = {
      idle: "#1D1D1F",
      sonar: "#0071E3",
      dive: "#0071E3",
      done: "#28CD41",
      hold: "#8E8E93",
      error: "#FF3B30",
    };
    const dc = dotColors[mode] || "#1D1D1F";
    hudDot.style.background = dc;
    hudDot.style.boxShadow = "none";

    if (mode !== "idle" && labelText && !confirmState) {
      hudText.textContent = labelText;
      hudPill.classList.add("visible");
    } else {
      hudPill.classList.remove("visible");
    }
  }

  /**
   * Plans a curved dive so the Manta's rostral NOSE tip lands cleanly on (targetNoseX, targetNoseY).
   */
  function planFlight(targetNoseX, targetNoseY, rippleOnLand, holdSec, summary) {
    const now = performance.now() / 1000;
    const dxRaw = targetNoseX - posX;
    const dyRaw = targetNoseY - posY;
    const arrivalHeading = Math.abs(dxRaw) + Math.abs(dyRaw) > 4
      ? (Math.atan2(dyRaw, dxRaw) * 180) / Math.PI + 135
      : headingDeg;

    // Offset body pivot (28,28) backward along arrival heading so nose (10,10) lands right on (targetNoseX, targetNoseY)
    const noseDist = 18 * 1.4142 * 0.60; // distance from pivot (28,28) to nose (10,10) at scale 0.60 = 15.27px
    const noseDirRad = ((arrivalHeading - 135) * Math.PI) / 180;
    const endPivotX = targetNoseX - Math.cos(noseDirRad) * noseDist;
    const endPivotY = targetNoseY - Math.sin(noseDirRad) * noseDist;

    const dx = endPivotX - posX;
    const dy = endPivotY - posY;
    const dist = Math.max(1, Math.hypot(dx, dy));
    const midX = (posX + endPivotX) * 0.5;
    const midY = (posY + endPivotY) * 0.5;
    let nx = -dy / dist;
    let ny = dx / dist;
    if (ny > 0 || (ny === 0 && nx > 0)) {
      nx = -nx;
      ny = -ny;
    }
    const lift = Math.min(dist * 0.16, 72);
    const baseDur = Math.min(Math.max(dist / 3100, 0.12), 0.26);
    const dur = baseDur * (SPEED_SCALE[speedLevel] || 1.0);

    activeFlight = {
      sx: posX,
      sy: posY,
      cx: midX + nx * lift,
      cy: midY + ny * lift,
      ex: endPivotX,
      ey: endPivotY,
      rippleX: targetNoseX,
      rippleY: targetNoseY,
      start: now,
      dur,
      ripple: rippleOnLand !== false,
    };
    holdUntil = now + dur + (holdSec ?? 0.9);
    desiredHeadingDeg = arrivalHeading;
    setBuddyState("dive", summary || "Diving", 0);
  }

  function showSpeech(text) {
    if (!text) return;
    const clean = String(text).trim();
    if (!clean) return;
    speechState = {
      full: clean,
      start: performance.now() / 1000,
      holdSec: 3.4 + Math.min(2.5, clean.length * 0.03),
    };
    speechBubble.textContent = "";
    speechBubble.classList.add("visible");
  }

  function clearAllInks() {
    inks.length = 0;
    inkDomLayer.innerHTML = "";
    svgInkLayer.innerHTML = "";
    holdUntil = 0;
  }

  function addInkDraw(verb, args, ttlSec) {
    if (verb === "clear") {
      clearAllInks();
      return;
    }
    const now = performance.now() / 1000;
    const expire = now + (ttlSec || 4.5);

    if (verb === "box" || verb === "highlight" || verb === "rect" || verb === "circle") {
      const box = document.createElement("div");
      box.className = "target-prism-box";
      const x = Number(args.x || 0);
      const y = Number(args.y || 0);
      const r = Number(args.r || 24);
      const w = verb === "circle" ? Math.max(24, r * 2) : Math.max(24, Number(args.w || 120));
      const h = verb === "circle" ? Math.max(24, r * 2) : Math.max(24, Number(args.h || 44));
      const left = verb === "circle" ? x - w * 0.5 : x - 4;
      const top = verb === "circle" ? y - h * 0.5 : y - 4;
      box.style.left = `${left}px`;
      box.style.top = `${top}px`;
      box.style.width = `${w + (verb === "circle" ? 0 : 8)}px`;
      box.style.height = `${h + (verb === "circle" ? 0 : 8)}px`;
      box.style.background = "transparent";
      if (verb === "circle") box.style.borderRadius = "999px";
      inkDomLayer.appendChild(box);

      let badge = null;
      const label = args.text || args.label;
      if (label) {
        badge = document.createElement("div");
        badge.className = "ink-badge prism-capsule";
        badge.textContent = String(label);
        badge.style.left = `${left + (w + 8) * 0.5}px`;
        badge.style.top = `${Math.max(topBleedDip + 10, top - 34)}px`;
        inkDomLayer.appendChild(badge);
      }
      inks.push({ nodes: badge ? [box, badge] : [box], expire, keep: Boolean(args.keep), bottomY: top + h + 8, leftX: left, rightX: left + w + 8 });
    } else if (verb === "arrow" || verb === "line") {
      const g = document.createElementNS(NS, "g");
      const x1 = Number(args.x1 || 0);
      const y1 = Number(args.y1 || 0);
      const x2 = Number(args.x2 || 0);
      const y2 = Number(args.y2 || 0);
      const ln = document.createElementNS(NS, "line");
      ln.setAttribute("x1", String(x1));
      ln.setAttribute("y1", String(y1));
      ln.setAttribute("x2", String(x2));
      ln.setAttribute("y2", String(y2));
      ln.setAttribute("stroke", currentAccentInk);
      ln.setAttribute("stroke-width", "3");
      ln.setAttribute("stroke-linecap", "round");
      ln.setAttribute("filter", "url(#wakeGlow)");
      g.appendChild(ln);
      if (verb === "arrow") {
        const ang = Math.atan2(y2 - y1, x2 - x1);
        const head = 13;
        const p1x = x2 - Math.cos(ang - Math.PI / 7) * head;
        const p1y = y2 - Math.sin(ang - Math.PI / 7) * head;
        const p2x = x2 - Math.cos(ang + Math.PI / 7) * head;
        const p2y = y2 - Math.sin(ang + Math.PI / 7) * head;
        const poly = document.createElementNS(NS, "polygon");
        poly.setAttribute("points", `${x2},${y2} ${p1x},${p1y} ${p2x},${p2y}`);
        poly.setAttribute("fill", currentAccentInk);
        g.appendChild(poly);
      }
      svgInkLayer.appendChild(g);
      inks.push({ nodes: [g], expire, keep: Boolean(args.keep) });
    } else if (verb === "label" || verb === "card" || verb === "text" || verb === "step") {
      const badge = document.createElement("div");
      badge.className = "ink-badge prism-capsule";
      const prefix = verb === "step" ? `${args.n || 1}. ` : "";
      badge.textContent = prefix + String(args.text || args.label || "Step");
      badge.style.left = `${Number(args.x || posX)}px`;
      badge.style.top = `${Number(args.y || posY)}px`;
      inkDomLayer.appendChild(badge);
      inks.push({ nodes: [badge], expire, keep: Boolean(args.keep) });
    }
  }

  function buildSmoothWakePath(pts) {
    if (pts.length < 2) return "";
    if (pts.length === 2) {
      return `M ${pts[0].x.toFixed(2)} ${pts[0].y.toFixed(2)} L ${pts[1].x.toFixed(2)} ${pts[1].y.toFixed(2)}`;
    }
    let d = `M ${pts[0].x.toFixed(2)} ${pts[0].y.toFixed(2)}`;
    for (let i = 1; i < pts.length - 1; i++) {
      const mx = (pts[i].x + pts[i + 1].x) * 0.5;
      const my = (pts[i].y + pts[i + 1].y) * 0.5;
      d += ` Q ${pts[i].x.toFixed(2)} ${pts[i].y.toFixed(2)} ${mx.toFixed(2)} ${my.toFixed(2)}`;
    }
    const last = pts[pts.length - 1];
    d += ` L ${last.x.toFixed(2)} ${last.y.toFixed(2)}`;
    return d;
  }

  if (bridge) {
    bridge.onCursor((pt) => {
      cursorX = pt.x;
      cursorY = pt.y;
      checkPillHitBox(cursorX, cursorY);
    });

    bridge.onState((cfg) => {
      if (typeof cfg.mascotColor === "string" && cfg.mascotColor !== mascotColor) {
        applyOverlayMascotColor(cfg.mascotColor);
      }
      if (typeof cfg.speedLevel === "number" && cfg.speedLevel >= 1 && cfg.speedLevel <= 5) {
        speedLevel = Math.round(cfg.speedLevel);
      }
      if (typeof cfg.lightTheme === "boolean") {
        document.body.classList.toggle("dark-theme", !cfg.lightTheme);
      }
      if (typeof cfg.taskbarInsetDip === "number") {
        taskbarInsetDip = Math.max(0, Math.round(cfg.taskbarInsetDip));
        document.documentElement.style.setProperty("--taskbar-inset", `${taskbarInsetDip}px`);
      }
      if (typeof cfg.topBleedDip === "number") {
        topBleedDip = Math.max(0, Math.round(cfg.topBleedDip));
        document.documentElement.style.setProperty("--top-bleed", `${topBleedDip}px`);
      }
      if (typeof cfg.popoverOpen === "boolean") {
        isPopoverOpen = cfg.popoverOpen;
        if (miniDockPill) {
          miniDockPill.classList.toggle("visible", !cfg.popoverOpen);
        }
        checkPillHitBox(cursorX, cursorY);
      }
      if (typeof cfg.showAliceVoiceOrb === "boolean") {
        showAliceVoiceOrb = cfg.showAliceVoiceOrb;
        if (aliceVoiceStage) aliceVoiceStage.style.display = showAliceVoiceOrb ? "flex" : "none";
      }
      if (typeof cfg.followPointer === "boolean") followPointer = cfg.followPointer;
      if (typeof cfg.showEdgeAura === "boolean") showEdgeAura = cfg.showEdgeAura;
      if (typeof cfg.maxShadowOp === "number") maxShadowOp = cfg.maxShadowOp;
      if (typeof cfg.overlayVisible === "boolean") {
        overlayVisible = cfg.overlayVisible;
        document.body.style.display = overlayVisible ? "" : "none";
      }
    });

    if (bridge.onVoice) {
      bridge.onVoice((v) => {
        if (!v) return;
        const nowSec = performance.now() / 1000;
        if (v.ev === "audio") {
          voiceOpen = Boolean(v.voiceOpen);
          micLevel = Number(v.mic || 0);
          aliceLevel = Number(v.alice || 0);
          if (Array.isArray(v.bands) && v.bands.length >= 3) {
            targetBands[0] = Number(v.bands[0] || 0);
            targetBands[1] = Number(v.bands[1] || 0);
            targetBands[2] = Number(v.bands[2] || 0);
          }
          if (!voiceOpen && nowSec >= demoVoiceUntilSec) {
            aliceCaptionCard.classList.remove("visible");
          }
        } else if (v.ev === "voice_chat") {
          voiceOpen = Boolean(v.active);
          if (voiceOpen) {
            const nextWho = v.who === "you" ? "you" : "alice";
            const nextText = String(v.text || "");
            if (nextText !== voiceText || nextWho !== voiceWho) {
              voiceLastTextUpdateSec = nowSec;
            }
            voiceWho = nextWho;
            voiceText = nextText;
            voicePrevUser = String(v.prevUser || "");
            renderAliceCaptionCard(nowSec);
          } else if (nowSec >= demoVoiceUntilSec) {
            voiceText = "";
            voicePrevUser = "";
            aliceCaptionCard.classList.remove("visible");
          }
        } else if (v.ev === "demo_voice") {
          if (v.active === false) {
            demoVoiceUntilSec = 0;
            demoVoiceEnergy = 0;
            if (!voiceOpen) {
              voiceText = "";
              voicePrevUser = "";
              aliceCaptionCard.classList.remove("visible");
            }
          } else {
            demoVoiceUntilSec = nowSec + Number(v.hold_s || 3.4);
            demoVoiceEnergy = Number(v.energy ?? 0.92);
            voiceWho = v.who === "you" ? "you" : "alice";
            voiceText = String(v.text || "");
            voicePrevUser = String(v.prevUser || "");
            voiceLastTextUpdateSec = nowSec;
            renderAliceCaptionCard(nowSec);
          }
        }
      });
    }

    bridge.onEvent((ev) => {
      if (!ev) return;
      switch (ev.ui) {
        case "connected":
          if (buddyMode === "sonar" && !activeFlight && !confirmState) {
            setBuddyState("idle", "", 0);
          }
          break;
        case "label": {
          const lbl = ev.label || "Idle";
          if (lbl === "Thinking" || lbl === "Listening") {
            if (buddyMode !== "idle" || lbl === "Thinking") setBuddyState("sonar", "3D Sonar • Scanning UIA", 12.0);
          } else if (lbl === "Working") {
            setBuddyState("dive", "Diving", 15.0);
          } else if (lbl === "Paused") {
            setBuddyState("hold", "Paused", 3.5);
          } else if (lbl === "Waiting for you") {
            setBuddyState("hold", "Waiting for you", 0);
          } else {
            if (buddyMode !== "done") setBuddyState("idle", "", 0);
          }
          break;
        }
        case "fly":
          planFlight(ev.x, ev.y, ev.ripple !== false, ev.hold_s ?? 1.1, ev.summary || "Diving");
          break;
        case "draw":
          addInkDraw(ev.verb || "highlight", ev.args || {}, ev.ttl_s || 4.2);
          break;
        case "cloak_capture":
          document.documentElement.style.opacity = ev.hide ? "0" : "1";
          break;
        case "clear_ink":
          clearAllInks();
          break;
        case "task":
          if (ev.state === "done") {
            const note = Array.isArray(ev.notes) && ev.notes.length ? ev.notes[ev.notes.length - 1] : "Surfaced ✓";
            setBuddyState("done", note || "Surfaced ✓", 3.6);
          } else if (ev.state === "stopped") {
            setBuddyState("hold", "Paused", 3.2);
          } else if (ev.state === "active" && ev.title) {
            setBuddyState("sonar", `3D Sonar • ${ev.title}`, 0);
          }
          break;
        case "say":
          showSpeech(ev.text);
          break;
        case "confirm": {
          const now = performance.now() / 1000;
          confirmState = {
            id: ev.confirm_id,
            summary: ev.summary || "Confirm action",
            total: Math.max(5, Number(ev.countdown_s || 45)),
            start: now,
          };
          confirmSummary.textContent = confirmState.summary;
          hudPill.classList.remove("visible");
          confirmPill.classList.add("visible");
          setBuddyState("hold", "Waiting for confirmation", 0);
          break;
        }
        case "escape":
        case "stopped":
          clearAllInks();
          confirmState = null;
          confirmPill.classList.remove("visible");
          setBuddyState("hold", ev.message || "Paused (Esc ×2)", 3.2);
          break;
        case "error":
          setBuddyState("error", ev.message || "Error", 3.8);
          break;
      }
    });
  }

  let lastTs = performance.now();
  let fpsSmooth = 120;

  function frameLoop(ts) {
    const dt = Math.min(0.033, Math.max(0.001, (ts - lastTs) / 1000));
    lastTs = ts;
    const now = ts / 1000;
    fpsSmooth += (1 / dt - fpsSmooth) * 0.08;

    const prevX = posX;
    const prevY = posY;
    let instSpeed = 0;
    let scalePulse = 1.0;

    if (activeFlight) {
      const u = Math.min(1, Math.max(0, (now - activeFlight.start) / activeFlight.dur));
      const e = Engine.fastSmoothEase(u);
      const om = 1 - e;
      posX = om * om * activeFlight.sx + 2 * om * e * activeFlight.cx + e * e * activeFlight.ex;
      posY = om * om * activeFlight.sy + 2 * om * e * activeFlight.cy + e * e * activeFlight.ey;

      const te = Math.min(0.995, e);
      const tx = 2 * (1 - te) * (activeFlight.cx - activeFlight.sx) + 2 * te * (activeFlight.ex - activeFlight.cx);
      const ty = 2 * (1 - te) * (activeFlight.cy - activeFlight.sy) + 2 * te * (activeFlight.ey - activeFlight.cy);
      if (Math.abs(tx) + Math.abs(ty) > 0.4) {
        desiredHeadingDeg = (Math.atan2(ty, tx) * 180) / Math.PI + 135;
      }

      instSpeed = Math.hypot(posX - prevX, posY - prevY) / dt;
      scalePulse = 1.0 + 0.06 * Math.sin(Math.PI * u);

      if (u >= 1) {
        if (activeFlight.ripple) {
          ripple = { x: activeFlight.rippleX, y: activeFlight.rippleY, start: now };
        }
        activeFlight = null;
        velX = 0;
        velY = 0;
      }
    } else if (followPointer && buddyMode !== "hold" && now >= holdUntil) {
      const tx = cursorX + REST_OFFSET_X;
      const ty = cursorY + REST_OFFSET_Y;
      const sx = Engine.stepCriticallyDamped(posX, velX, tx, 360, dt);
      const sy = Engine.stepCriticallyDamped(posY, velY, ty, 360, dt);
      posX = sx.pos;
      velX = sx.vel;
      posY = sy.pos;
      velY = sy.vel;

      instSpeed = Math.hypot(velX, velY);
      if (instSpeed > 18) {
        desiredHeadingDeg = (Math.atan2(velY, velX) * 180) / Math.PI + 135;
      } else if (instSpeed < 5 && buddyMode === "idle") {
        desiredHeadingDeg = 0;
      }
    }

    const angRes = Engine.stepCriticallyDampedAngle(headingDeg, angVel, desiredHeadingDeg, 480, dt);
    headingDeg = angRes.deg;
    angVel = angRes.angVel;
    const turnBias = Math.max(-0.85, Math.min(0.85, angVel / 320));

    const targetLoad = Math.min(0.95, instSpeed / 320);
    lastMantaSpeed = instSpeed;
    fluidLoad += (targetLoad - fluidLoad) * Math.min(1, dt * 14);
    swimPhase = Engine.wrap01(swimPhase + dt * (0.50 + instSpeed * 0.0038));

    const breath = !activeFlight && instSpeed < 14 ? (1 - Math.cos((Engine.TAU * now) / 3.4)) * 0.5 : 0;

    let targetAlt;
    if (buddyMode === "done") targetAlt = 1.34;
    else if (buddyMode === "sonar") targetAlt = 1.16 + 0.12 * breath;
    else if (activeFlight || instSpeed > 32) targetAlt = Math.max(0.28, 1.26 - fluidLoad * 1.10);
    else targetAlt = 0.92 + 0.30 * breath;

    altitude += (targetAlt - altitude) * Math.min(1, dt * 11);

    let shakeX = 0;
    if (errorShakeStart > 0 && now - errorShakeStart < 0.42) {
      const u = (now - errorShakeStart) / 0.42;
      shakeX = 6 * Math.sin(u * 3 * Engine.TAU) * (1 - u);
    }

    // Update Top-Center 120Hz Pelagic Liquid Sphere + Alice Live Voice Transcript
    if (showAliceVoiceOrb) {
      const isDemoVoice = now < demoVoiceUntilSec;
      const liveAudioDrive = Math.max(aliceLevel * 1.35, voiceOpen ? micLevel * 0.95 : 0);
      const demoPulse = isDemoVoice ? demoVoiceEnergy * (0.76 + 0.24 * Math.abs(Math.sin(now * 8.4))) : 0;
      const activeSession = voiceOpen || isDemoVoice || aliceLevel > 0.012;

      const desiredR = activeSession
        ? (aliceLevel > 0.012 || (isDemoVoice && voiceWho === "alice")
            ? 43.0 + Math.min(11.0, Math.max(liveAudioDrive, demoPulse) * 10.5)
            : 36.5 + Math.min(7.5, Math.max(liveAudioDrive, demoPulse) * 7.2))
        : 29.0 + Math.sin(now * 1.65) * 1.2;
      const desiredCy = activeSession ? 68.0 : 54.0;
      const idleBreathEnergy = 0.28 + 0.07 * Math.sin(now * 1.9);
      const desiredEnergy = activeSession
        ? Math.max(0.42, Math.min(1.12, Math.max(liveAudioDrive, demoPulse, voiceWho === "you" ? 0.50 : 0.44)))
        : idleBreathEnergy;

      const sr = Engine.stepCriticallyDamped(lqRadius, lqRadiusVel, desiredR, 260, dt);
      lqRadius = sr.pos;
      lqRadiusVel = sr.vel;

      const scy = Engine.stepCriticallyDamped(lqCy, lqCyVel, desiredCy, 240, dt);
      lqCy = scy.pos;
      lqCyVel = scy.vel;

      lqEnergy += (desiredEnergy - lqEnergy) * Math.min(1, dt * 16);

      const bTarget0 = isDemoVoice
        ? demoPulse * (0.85 + 0.15 * Math.sin(now * 6.2))
        : (activeSession ? targetBands[0] : 0.28 + 0.12 * Math.sin(now * 1.7));
      const bTarget1 = isDemoVoice
        ? demoPulse * (0.85 + 0.15 * Math.cos(now * 7.9))
        : (activeSession ? targetBands[1] : 0.24 + 0.10 * Math.cos(now * 2.1));
      const bTarget2 = isDemoVoice
        ? demoPulse * 0.72
        : (activeSession ? targetBands[2] : 0.18 + 0.08 * Math.sin(now * 2.6));
      smoothBands[0] += (bTarget0 - smoothBands[0]) * Math.min(1, dt * 18);
      smoothBands[1] += (bTarget1 - smoothBands[1]) * Math.min(1, dt * 18);
      smoothBands[2] += (bTarget2 - smoothBands[2]) * Math.min(1, dt * 18);

      Engine.updatePelagicLiquidSphereRig(liquidSphereRig, {
        cx: 122,
        cy: lqCy,
        baseR: lqRadius,
        energy: lqEnergy,
        bandLow: smoothBands[0],
        bandMid: smoothBands[1],
        bandHigh: smoothBands[2],
        time: now,
      });

      if (demoVoiceUntilSec > 0 && now >= demoVoiceUntilSec) {
        demoVoiceUntilSec = 0;
        demoVoiceEnergy = 0;
        if (!voiceOpen) {
          aliceCaptionCard.classList.remove("visible");
        }
      }
    }

    // Update 120 FPS Pelagic Manta SVG Rig & get EXACT world tail/nose/center points!
    const flapAmp = buddyMode === "dive" ? 1.28 : buddyMode === "done" ? 0.62 : 0.88;
    const rigOut = Engine.updatePelagicMantaRig(mantaRig, {
      x: posX + shakeX,
      y: posY - 1.2 * breath,
      unitScale: 0.60 * scalePulse,
      headingDeg,
      phase: swimPhase,
      flapAmp,
      fluidLoad,
      turnBias,
      alt: altitude,
      mode: buddyMode,
      maxShadowOp,
    });

    const tailPt = rigOut.pose.tail;
    const centerPt = rigOut.pose.center;

    // Exact Tail-Locked Bioluminescent Slipstream Wake
    if (activeFlight || instSpeed > 34) {
      const lastW = wakeHistory.length > 0 ? wakeHistory[wakeHistory.length - 1] : null;
      if (!lastW || Math.hypot(tailPt.x - lastW.x, tailPt.y - lastW.y) > 2.2) {
        wakeHistory.push({ x: tailPt.x, y: tailPt.y });
        if (wakeHistory.length > 20) wakeHistory.shift();
      }
    } else if (wakeHistory.length > 0) {
      wakeHistory.shift();
    }

    if (wakeHistory.length >= 2) {
      // Pin final endpoint to exact current-frame tailPt so there is 0.00px gap at the tail tip!
      const livePts = wakeHistory.slice(0, wakeHistory.length - 1);
      livePts.push({ x: tailPt.x, y: tailPt.y });
      const oldest = livePts[0];

      // Update userSpaceOnUse gradient from oldest fade-out -> current bright #00E5FF tail tip!
      if (wakeGradEl) {
        wakeGradEl.setAttribute("x1", oldest.x.toFixed(1));
        wakeGradEl.setAttribute("y1", oldest.y.toFixed(1));
        wakeGradEl.setAttribute("x2", tailPt.x.toFixed(1));
        wakeGradEl.setAttribute("y2", tailPt.y.toFixed(1));
      }

      const d = buildSmoothWakePath(livePts);
      wakeGlowPath.setAttribute("d", d);
      wakeCorePath.setAttribute("d", d);
    } else {
      wakeGlowPath.setAttribute("d", "");
      wakeCorePath.setAttribute("d", "");
    }

    if (ripple) {
      const k = (now - ripple.start) / 0.56;
      if (k < 1) {
        const rad = 8 + k * 28;
        const op = (1 - k) * 0.86;
        rippleOuter.style.display = "";
        rippleOuter.setAttribute("cx", ripple.x.toFixed(1));
        rippleOuter.setAttribute("cy", ripple.y.toFixed(1));
        rippleOuter.setAttribute("r", rad.toFixed(1));
        rippleOuter.setAttribute("stroke-width", (2.2 - k * 1.4).toFixed(2));
        rippleOuter.setAttribute("stroke-opacity", op.toFixed(2));

        rippleInner.style.display = "";
        rippleInner.setAttribute("cx", ripple.x.toFixed(1));
        rippleInner.setAttribute("cy", ripple.y.toFixed(1));
        rippleInner.setAttribute("r", (rad * 0.66).toFixed(1));
        rippleInner.setAttribute("stroke-width", "1.2");
        rippleInner.setAttribute("stroke-opacity", (op * 0.7).toFixed(2));
      } else {
        ripple = null;
        rippleOuter.style.display = "none";
        rippleInner.style.display = "none";
      }
    }

    const bodyAnchorX = centerPt.x;
    const bodyAnchorY = centerPt.y;

    if (hudPill.classList.contains("visible")) {
      // Dock status HUD pill cleanly at bottom-center above taskbar so it never occludes UI buttons near the cursor!
      const pw = hudPill.offsetWidth || 220;
      const ph = 38;
      const left = Math.max(12, Math.min(window.innerWidth - pw - 12, window.innerWidth * 0.5 - pw * 0.5));
      const top = Math.max(topBleedDip + 16, window.innerHeight - Math.max(48, taskbarInsetDip) - ph - 14);
      hudPill.style.left = `${left.toFixed(1)}px`;
      hudPill.style.top = `${top.toFixed(1)}px`;
      hudMeta.textContent = `${Math.round(fpsSmooth)}Hz`;
    }

    if (confirmState) {
      const rem = Math.max(0, confirmState.total - (now - confirmState.start));
      const secs = Math.ceil(rem);
      confirmSecText.textContent = String(secs);
      const frac = Math.max(0, Math.min(1, rem / confirmState.total));
      confirmArc.setAttribute("stroke-dashoffset", (72.26 * (1 - frac)).toFixed(2));

      const cw = confirmPill.offsetWidth || 320;
      const ch = 46;
      const left = Math.max(12, Math.min(window.innerWidth - cw - 12, bodyAnchorX - cw * 0.5));
      const top = Math.min(window.innerHeight - ch - 58, bodyAnchorY + 28);
      confirmPill.style.left = `${left.toFixed(1)}px`;
      confirmPill.style.top = `${top.toFixed(1)}px`;

      if (rem <= 0) {
        const cid = confirmState.id;
        confirmState = null;
        confirmPill.classList.remove("visible");
        setBuddyState("idle", "", 0);
        if (bridge) bridge.sendAction("confirm", { confirm_id: cid, approved: false });
      }
    }

    if (speechState) {
      const elapsed = now - speechState.start;
      const chars = Math.min(speechState.full.length, Math.max(1, Math.floor(elapsed / 0.018)));
      speechBubble.textContent = speechState.full.slice(0, chars);
      const sw = speechBubble.offsetWidth || 180;
      const sh = speechBubble.offsetHeight || 40;
      const flipLeft = bodyAnchorX + 34 + sw > window.innerWidth - 14;
      const bx = flipLeft ? bodyAnchorX - 30 - sw : bodyAnchorX + 32;
      const by = Math.max(topBleedDip + 12, Math.min(window.innerHeight - sh - 58, bodyAnchorY - sh * 0.5));
      speechBubble.style.left = `${bx.toFixed(1)}px`;
      speechBubble.style.top = `${by.toFixed(1)}px`;

      if (elapsed > speechState.holdSec) {
        speechState = null;
        speechBubble.classList.remove("visible");
      }
    }

    if (stateResetAt > 0 && now >= stateResetAt) {
      stateResetAt = 0;
      setBuddyState("idle", "", 0);
    }

    for (let i = inks.length - 1; i >= 0; i--) {
      const item = inks[i];
      if (!item.keep && now >= item.expire) {
        item.nodes.forEach((n) => n.remove());
        inks.splice(i, 1);
      } else if (!item.keep && item.expire - now < 0.45) {
        const op = Math.max(0, (item.expire - now) / 0.45);
        item.nodes.forEach((n) => {
          n.style.opacity = op.toFixed(2);
        });
      }
    }

    requestAnimationFrame(frameLoop);
  }

  requestAnimationFrame(frameLoop);
})();
