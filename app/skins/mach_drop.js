"use strict";

/**
 * Spacedive — Concept 4: Mach Drop / Supersonic Shock-Cone (Liquid Gemini Skin)
 * 120Hz Zero-Filter Canvas2D cursor mascot skin (Polished Liquid Glass Edition).
 *
 * Design highlights:
 * - 64x64 local coordinate space around PIVOT (28, 28), nose pointing top-left at (10, 10)
 * - Finless liquid-crystal teardrop skydiving capsule with Apple-grade meniscus speculars,
 *   sapphire-cyan -> cobalt -> amethyst refractive core, and razor-clean double-rim light
 * - Suspended pulsing & gently rotating 4-point Gemini starlight core with 2 orbiting micro-glints
 * - Multi-layered iridescent Mach vapor shock-cone with phase-driven iridescent shimmer,
 *   dynamic fluidLoad compression, and responsive turnBias aerodynamic banking
 * - Full 6-mode support: idle, dive, sonar, hold, done, error
 * - Zero per-frame ctx.filter (one-time pre-baked offscreen shadow sprite, respects opts.showFloorShadow === false)
 */

(function (global) {
  const PE =
    (typeof window !== "undefined" && window.PelagicEngine) ||
    (global && global.PelagicEngine) ||
    (typeof require === "function"
      ? (function () {
          try {
            return require("../physics.js");
          } catch {
            return null;
          }
        })()
      : null);

  const TAU = PE ? PE.TAU : Math.PI * 2;
  const S45 = 0.70710678;
  const PIVOT_X = PE ? PE.PIVOT_X : 28.0;
  const PIVOT_Y = PE ? PE.PIVOT_Y : 28.0;

  function wrap01(v) {
    if (PE && PE.wrap01) return PE.wrap01(v);
    return ((v % 1) + 1) % 1;
  }

  function hexToRgba(hex, alpha) {
    if (PE && PE.hexToRgba) return PE.hexToRgba(hex, alpha);
    const clean = String(hex || "#00E5FF").replace("#", "");
    if (clean.length === 6) {
      const r = parseInt(clean.slice(0, 2), 16) || 0;
      const g = parseInt(clean.slice(2, 4), 16) || 0;
      const b = parseInt(clean.slice(4, 6), 16) || 0;
      return `rgba(${r}, ${g}, ${b}, ${Math.max(0, Math.min(1, alpha)).toFixed(3)})`;
    }
    return `rgba(0, 229, 255, ${Math.max(0, Math.min(1, alpha)).toFixed(3)})`;
  }

  function localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg) {
    if (PE && PE.localToWorldPoint) {
      return PE.localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg);
    }
    const px = lx + liftX - PIVOT_X;
    const py = ly + liftY - PIVOT_Y;
    const rad = (headingDeg * Math.PI) / 180;
    const cos = Math.cos(rad);
    const sin = Math.sin(rad);
    return {
      x: x + (px * cos - py * sin) * unitScale,
      y: y + (px * sin + py * cos) * unitScale,
    };
  }

  const FALLBACK_PALETTE = {
    id: "cyan",
    core: ["#F0FFFF", "#00E5FF", "#2563EB", "#17153B"],
    ventral: ["#38BDF8", "#1D4ED8", "#4C1D95"],
    rim: ["#FFFFFF", "#67E8F9", "#A855F7"],
    spine: "#E0FFFF",
    gill2: "#A5F3FC",
    caustic: "#00E5FF",
    sonarBeam: ["#00E5FF", "#3B82F6", "#3B82F6"],
    sonarArcs: ["#00E5FF", "#7DD3FC", "#A855F7"],
    sonarDot: "#F0FFFF",
    meniscus: ["#E0FFFF", "#00E5FF", "#818CF8"],
    pearl: ["#FFFFFF", "#67E8F9", "#1D4ED8"],
    pearlStroke: "#E0FFFF",
    sealFill: ["#0D3B56", "#0891B2", "#1E3A8A"],
    sealRim: ["#FFFFFF", "#5EEAD4", "#38BDF8"],
    sealInner: "#67E8F9",
    wake: ["#A855F7", "#3B82F6", "#00E5FF"],
    ripple: ["#00E5FF", "#5EEAD4"],
  };

  function getPalette(colorId) {
    if (PE && PE.getMantaPalette) {
      return PE.getMantaPalette(colorId);
    }
    return FALLBACK_PALETTE;
  }

  function clamp(v, lo, hi) {
    return v < lo ? lo : v > hi ? hi : v;
  }

  /**
   * Compute aerodynamic Mach Drop state in 64x64 local space.
   */
  function computeMachState(opts) {
    const o = opts || {};
    const phase = wrap01(o.phase || 0);
    const amp = o.flapAmp ?? 1.0;
    const alt = o.alt ?? 1.0;
    const boost = Math.max(0, o.fluidLoad || 0);
    const turn = clamp(o.turnBias || 0, -0.9, 0.9);
    const maxShadowOp = o.maxShadowOp ?? 0.26;
    const mode = o.mode || "idle";

    const a = phase * TAU;
    const isIdle = mode === "idle";
    const isDive = mode === "dive";
    const isHold = mode === "hold";

    // Idle calmness factor (1.0 when calm & hovering, fades smoothly as fluidLoad rises)
    const idleCalm = isIdle ? clamp(1.0 - boost * 1.6, 0, 1) : 0;

    // Mach compression: tightens & brightens shock-cone as fluidLoad rises (and during dive)
    const machLoad = clamp(boost + (isDive ? 0.56 : 0) - (isHold ? 0.18 : 0), 0, 1.6);
    const breathe = Math.sin(a) * 0.5 + 0.5;
    const starPulse = isDive
      ? 0.5 + 0.5 * Math.sin(a * 2.0)
      : 0.5 + 0.5 * Math.sin(a);

    // Gentle star rocking/rotation + phase-driven iridescent shimmer
    const starRot = Math.sin(a) * (0.18 * idleCalm + 0.07) + turn * 0.14;
    const shimmerPhase = wrap01(phase * (isDive ? 1.6 : 1.0));

    // Shock-cone geometry parameters in nose-aligned (u, v) space
    // u = 0 is bow apex at (10, 10); +u goes diagonally down-right toward tail
    const coneHalfW =
      19.7 -
      machLoad * 2.95 +
      Math.sin(a) * (0.55 * amp + 0.35 * idleCalm);
    const coneTailU = 54.5 + machLoad * 6.0 + Math.sin(a - 0.6) * 0.8 * idleCalm;
    const turnShift = turn * 3.4;
    const bankTilt = turn * 0.085 + Math.sin(a * 0.5) * 0.018 * idleCalm;

    // Tail wake anchor at aft center of shock-cone slipstream
    const tailU = 46.5 + machLoad * 2.5;
    const tailV = turnShift * 0.38;
    const tailX = 10.0 + tailU * S45 - tailV * S45;
    const tailY = 10.0 + tailU * S45 + tailV * S45;

    // Altitude-coupled floor shadow parameters (matches PelagicEngine conventions)
    const tFar = clamp((alt - 0.28) / 1.12, 0, 1);
    const idleHoverWave = Math.sin(a) * 1.45 * idleCalm;
    const shDx = 9.0 + tFar * 14.0 - idleHoverWave * 0.35;
    const shDy = 15.0 + tFar * 19.0 - idleHoverWave * 0.55;
    const lenScale = 1.12 - tFar * 0.54 + machLoad * 0.06 - idleHoverWave * 0.018;
    const widthScale = 1.16 - tFar * 0.72 - machLoad * 0.05 - idleHoverWave * 0.018;
    const umbraOp = maxShadowOp * (1.0 - tFar * 0.66);
    const causticOp = maxShadowOp * (0.46 + breathe * 0.08 * idleCalm) * (1.0 - tFar * 0.70);

    // Serene levitation float in idle + aerodynamic forward surge on dive/load
    const surgeFwd = machLoad * 1.55 + breathe * 0.42 * amp;
    const liftX =
      -tFar * 2.2 -
      surgeFwd * 0.55 +
      Math.cos(a) * 0.55 * idleCalm;
    const liftY =
      -1.4 -
      tFar * 8.0 -
      surgeFwd * 0.55 -
      idleHoverWave;

    return {
      phase,
      a,
      amp,
      boost,
      turn,
      mode,
      idleCalm,
      machLoad,
      breathe,
      starPulse,
      starRot,
      shimmerPhase,
      coneHalfW,
      coneTailU,
      turnShift,
      bankTilt,
      tailX,
      tailY,
      tFar,
      shDx,
      shDy,
      lenScale,
      widthScale,
      umbraOp,
      causticOp,
      liftX,
      liftY,
    };
  }

  function computePose(opts) {
    const o = opts || {};
    const st = computeMachState(o);
    const x = o.x ?? 0;
    const y = o.y ?? 0;
    const unitScale = o.unitScale ?? 0.60;
    const headingDeg = o.headingDeg ?? 0;
    return {
      nose: localToWorldPoint(10.0, 10.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      tail: localToWorldPoint(st.tailX, st.tailY, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      center: localToWorldPoint(31.0, 31.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    };
  }

  // --- Path Builders in nose-aligned (u, v) space ---
  function traceTeardropCapsule(ctx, tipU, bulbU, bulbR) {
    ctx.beginPath();
    ctx.moveTo(tipU, 0);
    // Upper/right flank (-v)
    ctx.bezierCurveTo(
      tipU + 7.5,
      -bulbR * 0.36,
      bulbU - bulbR * 0.65,
      -bulbR * 1.06,
      bulbU,
      -bulbR
    );
    // Aft spherical dome
    ctx.bezierCurveTo(
      bulbU + bulbR * 0.72,
      -bulbR * 0.96,
      bulbU + bulbR * 1.04,
      -bulbR * 0.52,
      bulbU + bulbR * 1.02,
      0
    );
    ctx.bezierCurveTo(
      bulbU + bulbR * 1.04,
      bulbR * 0.52,
      bulbU + bulbR * 0.72,
      bulbR * 0.96,
      bulbU,
      bulbR
    );
    // Lower/left flank (+v) back to nose tip
    ctx.bezierCurveTo(
      bulbU - bulbR * 0.65,
      bulbR * 1.06,
      tipU + 7.5,
      bulbR * 0.36,
      tipU,
      0
    );
    ctx.closePath();
  }

  function traceMachShockShell(ctx, halfW, tailU, turnShift) {
    const wR = halfW * (1 - turnShift * 0.034);
    const wL = halfW * (1 + turnShift * 0.034);
    const tipR_V = -(wR * 0.56) + turnShift * 0.58;
    const tipL_V = wL * 0.56 + turnShift * 0.58;

    ctx.beginPath();
    ctx.moveTo(-0.7, 0);
    // Outer bow curve (-v side)
    ctx.bezierCurveTo(
      2.2,
      -wR * 0.52,
      14.5,
      -wR * 1.07,
      30.5,
      -wR * 0.98
    );
    ctx.bezierCurveTo(
      42.0,
      -wR * 0.90,
      tailU - 5.5,
      tipR_V - 2.6,
      tailU,
      tipR_V
    );
    // Sweep inward to aft vapor wake hollow
    ctx.quadraticCurveTo(
      tailU - 11.5,
      tipR_V * 0.42,
      43.0,
      turnShift * 0.25
    );
    ctx.quadraticCurveTo(
      tailU - 11.5,
      tipL_V * 0.42,
      tailU,
      tipL_V
    );
    // Outer bow curve (+v side) returning to apex
    ctx.bezierCurveTo(
      tailU - 5.5,
      tipL_V + 2.6,
      42.0,
      wL * 0.90,
      30.5,
      wL * 0.98
    );
    ctx.bezierCurveTo(
      14.5,
      wL * 1.07,
      2.2,
      wL * 0.52,
      -0.7,
      0
    );
    ctx.closePath();
  }

  function traceGeminiStar(ctx, cx, cy, outerR, innerR) {
    ctx.beginPath();
    ctx.moveTo(cx, cy - outerR);
    ctx.quadraticCurveTo(cx + innerR * 0.45, cy - innerR * 0.45, cx + outerR, cy);
    ctx.quadraticCurveTo(cx + innerR * 0.45, cy + innerR * 0.45, cx, cy + outerR);
    ctx.quadraticCurveTo(cx - innerR * 0.45, cy + innerR * 0.45, cx - outerR, cy);
    ctx.quadraticCurveTo(cx - innerR * 0.45, cy - innerR * 0.45, cx, cy - outerR);
    ctx.closePath();
  }

  // --- One-time Pre-Baked Offscreen Shadow Sprite (ZERO per-frame ctx.filter!) ---
  let _cachedMachShadowSprite = null;
  let _sonarConePath2D = null;

  function ensureMachShadowSprite() {
    if (_cachedMachShadowSprite || typeof document === "undefined") {
      return _cachedMachShadowSprite;
    }
    try {
      const cv = document.createElement("canvas");
      cv.width = 160;
      cv.height = 160;
      const c = cv.getContext("2d");
      c.save();
      c.translate(42, 42);
      // One-time startup bake of Gaussian shadow silhouette
      c.filter = "blur(7.5px)";
      c.translate(10, 10);
      c.rotate(Math.PI * 0.25);
      c.fillStyle = "#00030A";
      traceMachShockShell(c, 19.0, 54.0, 0);
      c.fill();
      traceTeardropCapsule(c, 3.2, 30.5, 13.8);
      c.fill();
      c.restore();
      _cachedMachShadowSprite = cv;
    } catch {
      _cachedMachShadowSprite = null;
    }
    return _cachedMachShadowSprite;
  }

  // --- Custom Shimmering Twin-Edge Slipstream Wake & Supersonic Double-Ring Airburst Ripple ---
  function drawWakeAndRipples(ctx, livePts, ripple, now, colorId) {
    if (!ctx) return;
    const pal = getPalette(colorId);

    // 1. Shimmering iridescent twin-edge slipstream wake
    if (Array.isArray(livePts) && livePts.length >= 2) {
      const n = livePts.length;
      const oldest = livePts[0];
      const newest = livePts[n - 1];
      const spanDist = Math.hypot(newest.x - oldest.x, newest.y - oldest.y);

      if (spanDist > 0.5) {
        ctx.save();
        ctx.lineCap = "round";
        ctx.lineJoin = "round";

        // Base gradient from oldest (transparent) to newest (bright iridescent)
        const wg = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
        wg.addColorStop(0, hexToRgba(pal.wake[0], 0));
        wg.addColorStop(0.45, hexToRgba(pal.wake[1], 0.44));
        wg.addColorStop(0.82, hexToRgba(pal.wake[2], 0.84));
        wg.addColorStop(1, hexToRgba(pal.rim[0], 0.96));

        // Soft analytical vapor core (zero ctx.filter)
        ctx.beginPath();
        ctx.moveTo(oldest.x, oldest.y);
        for (let i = 1; i < n - 1; i++) {
          const mx = (livePts[i].x + livePts[i + 1].x) * 0.5;
          const my = (livePts[i].y + livePts[i + 1].y) * 0.5;
          ctx.quadraticCurveTo(livePts[i].x, livePts[i].y, mx, my);
        }
        ctx.lineTo(newest.x, newest.y);

        ctx.strokeStyle = wg;
        ctx.globalAlpha = 0.14;
        ctx.lineWidth = 10.8;
        ctx.stroke();

        ctx.globalAlpha = 0.25;
        ctx.lineWidth = 5.6;
        ctx.stroke();

        // Compute twin slipstream edges offset perpendicular to path tangent
        const leftEdge = new Array(n);
        const rightEdge = new Array(n);
        for (let i = 0; i < n; i++) {
          const prev = livePts[i > 0 ? i - 1 : i];
          const next = livePts[i < n - 1 ? i + 1 : i];
          const dx = next.x - prev.x;
          const dy = next.y - prev.y;
          const len = Math.hypot(dx, dy) || 1;
          const nx = -dy / len;
          const ny = dx / len;
          const t = i / (n - 1); // 0 = oldest, 1 = newest (tail)
          const spread = 1.5 + Math.sin(t * Math.PI) * 3.9 + t * 1.15;
          leftEdge[i] = { x: livePts[i].x + nx * spread, y: livePts[i].y + ny * spread };
          rightEdge[i] = { x: livePts[i].x - nx * spread, y: livePts[i].y - ny * spread };
        }

        const edgeGrad = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
        edgeGrad.addColorStop(0, hexToRgba(pal.rim[2], 0));
        edgeGrad.addColorStop(0.48, hexToRgba(pal.rim[1], 0.66));
        edgeGrad.addColorStop(0.86, hexToRgba(pal.rim[0], 0.95));
        edgeGrad.addColorStop(1, hexToRgba(pal.rim[0], 0.28));

        const traceEdge = function (pts) {
          ctx.beginPath();
          ctx.moveTo(pts[0].x, pts[0].y);
          for (let i = 1; i < pts.length - 1; i++) {
            const mx = (pts[i].x + pts[i + 1].x) * 0.5;
            const my = (pts[i].y + pts[i + 1].y) * 0.5;
            ctx.quadraticCurveTo(pts[i].x, pts[i].y, mx, my);
          }
          ctx.lineTo(pts[pts.length - 1].x, pts[pts.length - 1].y);
        };

        // Twin glowing plasma-wind slipstream rails
        ctx.strokeStyle = edgeGrad;
        ctx.globalAlpha = 0.30;
        ctx.lineWidth = 3.2;
        traceEdge(leftEdge);
        ctx.stroke();
        traceEdge(rightEdge);
        ctx.stroke();

        ctx.globalAlpha = 0.94;
        ctx.lineWidth = 1.25;
        traceEdge(leftEdge);
        ctx.stroke();
        traceEdge(rightEdge);
        ctx.stroke();

        // Crisp central supersonic filament
        ctx.beginPath();
        ctx.moveTo(oldest.x, oldest.y);
        for (let i = 1; i < n - 1; i++) {
          const mx = (livePts[i].x + livePts[i + 1].x) * 0.5;
          const my = (livePts[i].y + livePts[i + 1].y) * 0.5;
          ctx.quadraticCurveTo(livePts[i].x, livePts[i].y, mx, my);
        }
        ctx.lineTo(newest.x, newest.y);
        ctx.strokeStyle = wg;
        ctx.globalAlpha = 0.70;
        ctx.lineWidth = 1.5;
        ctx.stroke();

        ctx.restore();
      }
    }

    // 2. Crisp supersonic double-ring airburst flare on click ripple
    if (ripple) {
      const k = (now - ripple.start) / 0.56;
      if (k >= 0 && k < 1) {
        const easeOuter = 1 - Math.pow(1 - k, 2.75);
        const easeInner = 1 - Math.pow(1 - k, 2.05);
        const radOuter = 7 + easeOuter * 33;
        const radInner = 4.5 + easeInner * 22.5;
        const op = (1 - k) * 0.95;

        ctx.save();

        // Early supersonic flash bloom at impact center (k < 0.32)
        if (k < 0.32) {
          const flashOp = (1 - k / 0.32) * 0.52;
          const flashR = 6 + k * 28;
          const fg = ctx.createRadialGradient(ripple.x, ripple.y, 0.5, ripple.x, ripple.y, flashR);
          fg.addColorStop(0, hexToRgba(pal.rim[0], flashOp));
          fg.addColorStop(0.5, hexToRgba(pal.ripple[0], flashOp * 0.45));
          fg.addColorStop(1, hexToRgba(pal.ripple[0], 0));
          ctx.fillStyle = fg;
          ctx.beginPath();
          ctx.arc(ripple.x, ripple.y, flashR, 0, TAU);
          ctx.fill();
        }

        // Outer soft prismatic shock halo (analytical, zero ctx.filter)
        ctx.beginPath();
        ctx.arc(ripple.x, ripple.y, radOuter, 0, TAU);
        ctx.strokeStyle = hexToRgba(pal.ripple[0], op * 0.30);
        ctx.lineWidth = Math.max(1.2, 5.4 - k * 3.8);
        ctx.stroke();

        // Primary razor-crisp outer supersonic shock-ring
        const ringGrad = ctx.createLinearGradient(
          ripple.x - radOuter,
          ripple.y - radOuter,
          ripple.x + radOuter,
          ripple.y + radOuter
        );
        ringGrad.addColorStop(0, hexToRgba(pal.rim[0], op * 0.98));
        ringGrad.addColorStop(0.5, hexToRgba(pal.ripple[0], op * 0.92));
        ringGrad.addColorStop(1, hexToRgba(pal.rim[2], op * 0.84));
        ctx.beginPath();
        ctx.arc(ripple.x, ripple.y, radOuter, 0, TAU);
        ctx.strokeStyle = ringGrad;
        ctx.lineWidth = Math.max(0.65, 2.2 - k * 1.35);
        ctx.stroke();

        // Secondary harmonic inner pressure ring
        ctx.beginPath();
        ctx.arc(ripple.x, ripple.y, radInner, 0, TAU);
        ctx.strokeStyle = hexToRgba(pal.ripple[1], op * 0.82);
        ctx.lineWidth = Math.max(0.5, 1.45 - k * 0.8);
        ctx.stroke();

        // Cardinal + subtle diagonal Gemini starburst glints on the airburst perimeter
        if (op > 0.12) {
          const tickLen = (1 - k) * 5.8;
          ctx.lineCap = "round";
          for (let i = 0; i < 8; i++) {
            const isCardinal = i % 2 === 0;
            const ang = (i * Math.PI) / 4;
            const ca = Math.cos(ang);
            const sa = Math.sin(ang);
            const len = isCardinal ? tickLen : tickLen * 0.55;
            const rBase = isCardinal ? radOuter : radInner;
            ctx.strokeStyle = hexToRgba(
              isCardinal ? pal.rim[0] : pal.ripple[1],
              op * (isCardinal ? 0.90 : 0.60)
            );
            ctx.lineWidth = isCardinal ? 1.15 : 0.85;
            ctx.beginPath();
            ctx.moveTo(ripple.x + ca * (rBase - len * 0.42), ripple.y + sa * (rBase - len * 0.42));
            ctx.lineTo(ripple.x + ca * (rBase + len), ripple.y + sa * (rBase + len));
            ctx.stroke();
          }
        }

        ctx.restore();
      }
    }
  }

  // Rising starlight motes for "done" mode
  const STARLIGHT_MOTES = [
    { bx: 53, by: 20, br: 3.1, off: 0.0 },
    { bx: 18, by: 52, br: 2.7, off: 0.33 },
    { bx: 51, by: 49, br: 2.3, off: 0.66 },
  ];

  /**
   * Main 120Hz Zero-Filter Canvas2D renderer for Mach Drop skin.
   */
  function drawCanvas(ctx, opts, colorId) {
    const o = opts || {};
    const st = computeMachState(o);
    const x = o.x ?? 0;
    const y = o.y ?? 0;
    const unitScale = o.unitScale ?? 0.60;
    const headingDeg = o.headingDeg ?? 0;
    const mode = st.mode;

    const pose = {
      nose: localToWorldPoint(10.0, 10.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      tail: localToWorldPoint(st.tailX, st.tailY, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      center: localToWorldPoint(31.0, 31.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    };

    if (!ctx) {
      return { state: st, pose };
    }

    const pal = getPalette(colorId);
    const isDive = mode === "dive";
    const isSonar = mode === "sonar";
    const isHold = mode === "hold";
    const isDone = mode === "done";
    const isError = mode === "error";

    // Mode-adapted tint helpers
    const rimHi = isHold ? "#FFFBEB" : isError ? "#FFF1F2" : pal.rim[0];
    const rimMid = isHold ? "#FCD34D" : isError ? "#FB7185" : pal.rim[1];
    const rimLo = isHold ? "#D97706" : isError ? "#BE123C" : pal.rim[2];

    const shadowSprite = o.showFloorShadow === false ? null : ensureMachShadowSprite();
    if (!_sonarConePath2D && typeof Path2D !== "undefined") {
      _sonarConePath2D = new Path2D("M 10 10 L -26 -2 C -14 -20, -2 -25, 16 -22 Z");
    }

    ctx.save();
    ctx.translate(x, y);
    ctx.scale(unitScale, unitScale);
    ctx.translate(-PIVOT_X, -PIVOT_Y);

    // Rotate around PIVOT (28, 28)
    ctx.translate(PIVOT_X, PIVOT_Y);
    ctx.rotate((headingDeg * Math.PI) / 180);
    ctx.translate(-PIVOT_X, -PIVOT_Y);

    // 1. Pre-baked anisotropic floor shadow + prismatic caustic glow (ZERO per-frame ctx.filter!)
    if (shadowSprite && st.umbraOp > 0.004) {
      ctx.save();
      ctx.translate(33 + st.shDx, 33 + st.shDy);
      ctx.rotate(Math.PI * 0.25);
      ctx.scale(st.lenScale, st.widthScale);
      ctx.rotate(-Math.PI * 0.25);
      ctx.translate(-33, -33);

      ctx.globalAlpha = st.umbraOp;
      ctx.drawImage(shadowSprite, -42, -42, 160, 160);

      if (st.causticOp > 0.004) {
        ctx.globalAlpha = 1;
        const cg = ctx.createRadialGradient(32, 32, 1.5, 32, 32, 24);
        const causticHex = isHold ? "#F59E0B" : isError ? "#F43F5E" : pal.caustic;
        cg.addColorStop(0, hexToRgba(causticHex, Math.min(0.48, st.causticOp * 1.40)));
        cg.addColorStop(0.55, hexToRgba(rimLo, st.causticOp * 0.44));
        cg.addColorStop(1, hexToRgba(causticHex, 0));
        ctx.fillStyle = cg;
        ctx.beginPath();
        ctx.arc(32, 32, 24, 0, TAU);
        ctx.fill();
      }
      ctx.restore();
    }

    // 2. Lift Group (serene levitation float + surge)
    ctx.translate(st.liftX, st.liftY);

    // 3. Background Mode Effects (Sonar beam / Done touchdown rings)
    if (isSonar) {
      ctx.save();
      ctx.translate(10, 10);
      ctx.rotate((Math.sin(st.a) * 16 * Math.PI) / 180);
      ctx.translate(-10, -10);
      const sbg = ctx.createRadialGradient(10, 10, 1, -4, -10, 36);
      sbg.addColorStop(0, hexToRgba(pal.sonarBeam[0], 0.40));
      sbg.addColorStop(0.55, hexToRgba(pal.sonarBeam[1], 0.14));
      sbg.addColorStop(1, hexToRgba(pal.sonarBeam[2], 0));
      ctx.fillStyle = sbg;
      if (_sonarConePath2D) {
        ctx.fill(_sonarConePath2D);
      } else {
        ctx.beginPath();
        ctx.moveTo(10, 10);
        ctx.lineTo(-26, -2);
        ctx.bezierCurveTo(-14, -20, -2, -25, 16, -22);
        ctx.closePath();
        ctx.fill();
      }
      ctx.restore();
    } else if (isDone) {
      const r1 = 20 + ((st.phase * 24) % 24);
      const r1Op = (1 - ((st.phase * 24) % 24) / 24) * 0.85;
      const r2 = 20 + (((st.phase + 0.5) * 24) % 24);
      const r2Op = (1 - (((st.phase + 0.5) * 24) % 24) / 24) * 0.85;
      ctx.save();
      ctx.translate(31, 31);
      ctx.rotate((-42 * Math.PI) / 180);
      const mg = ctx.createLinearGradient(-30, -18, 30, 18);
      mg.addColorStop(0, hexToRgba(pal.meniscus[0], 0.94));
      mg.addColorStop(0.5, hexToRgba(pal.meniscus[1], 0.68));
      mg.addColorStop(1, hexToRgba(pal.meniscus[2], 0.40));
      ctx.strokeStyle = mg;

      ctx.globalAlpha = r1Op;
      ctx.lineWidth = 1.65;
      ctx.beginPath();
      ctx.ellipse(0, 0, r1 * 1.15, r1 * 0.66, 0, 0, TAU);
      ctx.stroke();

      ctx.globalAlpha = r2Op;
      ctx.lineWidth = 1.3;
      ctx.beginPath();
      ctx.ellipse(0, 0, r2 * 1.15, r2 * 0.66, 0, 0, TAU);
      ctx.stroke();
      ctx.restore();
    }

    // 4. Nose-aligned (u, v) coordinate frame: origin at (10, 10), +u toward tail
    ctx.save();
    ctx.translate(10.0, 10.0);
    ctx.rotate(Math.PI * 0.25);

    const coneW = st.coneHalfW;
    const coneTailU = st.coneTailU;
    const turnShift = st.turnShift;
    const machGlow = clamp(0.45 + st.machLoad * 0.36 + (isDive ? 0.16 : 0), 0.38, 1.0);

    // 4A. Outer Iridescent Mach Vapor Shock-Cone (with responsive turnBias bank tilt)
    ctx.save();
    ctx.rotate(st.bankTilt);

    traceMachShockShell(ctx, coneW, coneTailU, turnShift);
    const shellFill = ctx.createLinearGradient(0, -coneW, coneTailU, coneW);
    shellFill.addColorStop(0, hexToRgba(rimHi, 0.34 + st.machLoad * 0.10));
    shellFill.addColorStop(0.32, hexToRgba(rimMid, 0.18 + st.machLoad * 0.08));
    shellFill.addColorStop(0.72, hexToRgba(rimLo, 0.19 + st.machLoad * 0.06));
    shellFill.addColorStop(1, hexToRgba(rimLo, 0.02));
    ctx.fillStyle = shellFill;
    ctx.fill();

    // Iridescent glass rim with phase-driven traveling specular shimmer
    const shimU = -2 + st.shimmerPhase * (coneTailU + 14);
    const shellRim = ctx.createLinearGradient(-1, -coneW, coneTailU, coneW);
    shellRim.addColorStop(0, hexToRgba(rimHi, Math.min(1, 0.90 + st.machLoad * 0.10)));
    shellRim.addColorStop(0.36, hexToRgba(rimMid, 0.76 * machGlow + 0.18));
    shellRim.addColorStop(0.76, hexToRgba(rimLo, 0.74));
    shellRim.addColorStop(1, hexToRgba(rimMid, 0.14));
    ctx.strokeStyle = shellRim;
    ctx.lineWidth = 1.5 + st.machLoad * 0.35;
    ctx.lineJoin = "round";
    ctx.stroke();

    // Phase-driven traveling iridescent shimmer glints along the outer shock halo
    const shimmerGrad = ctx.createRadialGradient(shimU, -coneW * 0.65, 1.0, shimU, -coneW * 0.65, 16.0);
    shimmerGrad.addColorStop(0, hexToRgba(rimHi, 0.82 * (0.65 + 0.35 * st.breathe)));
    shimmerGrad.addColorStop(0.45, hexToRgba(rimMid, 0.32));
    shimmerGrad.addColorStop(1, hexToRgba(rimMid, 0));
    ctx.strokeStyle = shimmerGrad;
    ctx.lineWidth = 2.0;
    ctx.stroke();

    // Dive / High-load: Tapered twin-edge plasma-wind slipstream ribbons flanking the shock-cone
    if (isDive || st.machLoad > 0.38) {
      const diveInt = isDive ? 0.95 : clamp((st.machLoad - 0.38) * 1.05, 0, 0.80);
      const streakOff = (st.phase * 20) % 20;
      ctx.save();
      ctx.lineCap = "round";
      for (const side of [-1, 1]) {
        const wSide = coneW * (1 - side * turnShift * 0.034) + 2.2;
        const arcGrad = ctx.createLinearGradient(7, side * wSide, coneTailU + 7, side * (wSide * 0.62));
        arcGrad.addColorStop(0, hexToRgba(rimHi, 0));
        arcGrad.addColorStop(0.24, hexToRgba(rimHi, 0.88 * diveInt));
        arcGrad.addColorStop(0.58, hexToRgba(rimMid, 0.72 * diveInt));
        arcGrad.addColorStop(0.86, hexToRgba(rimLo, 0.38 * diveInt));
        arcGrad.addColorStop(1, hexToRgba(rimLo, 0));

        // Outer soft ribbon glow
        ctx.strokeStyle = arcGrad;
        ctx.lineWidth = 3.0;
        ctx.globalAlpha = 0.28 * diveInt;
        ctx.beginPath();
        ctx.moveTo(8 + streakOff * 0.22, side * (wSide * 0.52));
        ctx.bezierCurveTo(
          21,
          side * (wSide * 1.18),
          38,
          side * (wSide * 1.06),
          coneTailU + 5.5,
          side * (wSide * 0.62) + turnShift * 0.55
        );
        ctx.stroke();

        // Razor-crisp inner plasma-wind filament
        ctx.globalAlpha = 0.94 * diveInt;
        ctx.lineWidth = 1.25;
        ctx.stroke();
      }
      ctx.restore();
    }

    ctx.restore(); // end outer shock-cone bankTilt

    // 4B. Liquid-Crystal Teardrop Skydiving Capsule Nosecone (Apple-grade Liquid Glass)
    const tipU = 3.2;
    const bulbU = 30.2;
    const bulbR = 13.7;

    traceTeardropCapsule(ctx, tipU, bulbU, bulbR);

    // Deep sapphire-cyan -> cobalt -> amethyst refractive core gradient
    const capGrad = ctx.createRadialGradient(
      bulbU - 9.2,
      -4.6,
      1.8,
      bulbU - 1.2,
      1.2,
      28.0
    );
    if (isHold) {
      capGrad.addColorStop(0, "rgba(255, 251, 235, 0.97)");
      capGrad.addColorStop(0.26, "rgba(253, 224, 71, 0.88)");
      capGrad.addColorStop(0.66, "rgba(217, 119, 6, 0.85)");
      capGrad.addColorStop(1, "rgba(56, 22, 5, 0.93)");
    } else if (isError) {
      capGrad.addColorStop(0, "rgba(255, 241, 242, 0.97)");
      capGrad.addColorStop(0.26, "rgba(251, 113, 133, 0.88)");
      capGrad.addColorStop(0.66, "rgba(190, 18, 60, 0.85)");
      capGrad.addColorStop(1, "rgba(48, 6, 18, 0.93)");
    } else {
      capGrad.addColorStop(0, hexToRgba(pal.core[0], 0.96));
      capGrad.addColorStop(0.24, hexToRgba(pal.core[1], 0.86));
      capGrad.addColorStop(0.62, hexToRgba(pal.core[2], 0.84));
      capGrad.addColorStop(1, hexToRgba(pal.core[3], 0.92));
    }
    ctx.fillStyle = capGrad;
    ctx.fill();

    // Internal Liquid Gemini optics (clipped analytically to capsule)
    ctx.save();
    ctx.clip();

    // Rich amethyst/iris refractive bloom pooling in the lower-aft hemisphere
    const irisBloom = ctx.createRadialGradient(bulbU + 4.8, 6.2, 1.0, bulbU + 2.5, 4.5, 17.5);
    irisBloom.addColorStop(0, hexToRgba(rimLo, 0.62));
    irisBloom.addColorStop(0.50, hexToRgba(rimMid, 0.28));
    irisBloom.addColorStop(1, hexToRgba(rimLo, 0));
    ctx.fillStyle = irisBloom;
    ctx.beginPath();
    ctx.arc(bulbU + 2.5, 4.5, 17.5, 0, TAU);
    ctx.fill();

    // Forward cyan-aqua caustic stream refracting from nosecone toward core
    const noseCaustic = ctx.createLinearGradient(tipU, -4.5, bulbU - 1, 4.5);
    noseCaustic.addColorStop(0, hexToRgba(rimHi, 0.78));
    noseCaustic.addColorStop(0.42, hexToRgba(rimMid, 0.36));
    noseCaustic.addColorStop(1, hexToRgba(rimMid, 0));
    ctx.fillStyle = noseCaustic;
    ctx.beginPath();
    ctx.ellipse(15.2, -3.4, 12.2, 4.4, -0.18, 0, TAU);
    ctx.fill();

    // Curved glossy meniscus highlight along the upper-left flank (-v)
    const meniscusShift = Math.sin(st.a) * 0.9 * st.idleCalm;
    const meniscusGrad = ctx.createLinearGradient(tipU + 2, -12, bulbU + 4, -8);
    meniscusGrad.addColorStop(0, "rgba(255, 255, 255, 0.82)");
    meniscusGrad.addColorStop(0.55, "rgba(255, 255, 255, 0.56)");
    meniscusGrad.addColorStop(1, "rgba(255, 255, 255, 0.08)");
    ctx.fillStyle = meniscusGrad;
    ctx.beginPath();
    ctx.moveTo(tipU + 2.6, -1.3);
    ctx.bezierCurveTo(12.6, -7.8, 24.5, -12.4, 33.4 + meniscusShift, -10.9);
    ctx.bezierCurveTo(25.8, -8.5, 14.8, -4.9, tipU + 2.6, -1.3);
    ctx.closePath();
    ctx.fill();

    // Inner glass refraction arc along the aft dome + lower flank
    ctx.strokeStyle = hexToRgba(rimHi, 0.58);
    ctx.lineWidth = 1.75;
    ctx.lineCap = "round";
    ctx.beginPath();
    ctx.arc(bulbU, 0, bulbR - 2.1, -0.45, 1.05);
    ctx.stroke();

    // Subtle secondary lower-flank refractive rim bounce
    ctx.strokeStyle = hexToRgba(rimMid, 0.44);
    ctx.lineWidth = 1.2;
    ctx.beginPath();
    ctx.moveTo(tipU + 8.5, 4.6);
    ctx.quadraticCurveTo(bulbU - 8.5, bulbR - 2.4, bulbU + 2.0, bulbR - 2.1);
    ctx.stroke();

    ctx.restore(); // end capsule clip

    // Razor-clean double-rim light on capsule contour
    traceTeardropCapsule(ctx, tipU, bulbU, bulbR);
    const capRim = ctx.createLinearGradient(tipU, -bulbR, bulbU + bulbR, bulbR);
    capRim.addColorStop(0, hexToRgba(rimHi, 1.0));
    capRim.addColorStop(0.45, hexToRgba(rimMid, 0.88));
    capRim.addColorStop(1, hexToRgba(rimLo, 0.94));
    ctx.strokeStyle = capRim;
    ctx.lineWidth = 1.6;
    ctx.stroke();

    // Ultra-crisp white specular edge highlight on leading upper flank
    ctx.save();
    ctx.lineCap = "round";
    ctx.strokeStyle = "rgba(255, 255, 255, 0.88)";
    ctx.lineWidth = 0.85;
    ctx.beginPath();
    ctx.moveTo(tipU + 0.5, -0.3);
    ctx.bezierCurveTo(
      tipU + 7.5,
      -bulbR * 0.36,
      bulbU - bulbR * 0.65,
      -bulbR * 1.06,
      bulbU,
      -bulbR
    );
    ctx.stroke();
    ctx.restore();

    // 4C. Luminous Pulsing & Gently Rotating 4-Point Gemini Star Core + 2 Orbiting Micro-Glints
    const starScale = 1.0 + st.starPulse * 0.13 + st.machLoad * 0.08;
    const starOuterR = 8.5 * starScale;
    const starInnerR = 2.1 * starScale;

    ctx.save();
    ctx.translate(bulbU - 0.8, 0);
    // Counter-rotate 45deg (+ gentle breathing rock) so star sits upright like the concept art
    ctx.rotate(-Math.PI * 0.25 + st.starRot);

    // Soft glowing inner star aura (zero ctx.filter)
    const starGlow = ctx.createRadialGradient(0, 0, 0.6, 0, 0, starOuterR * 1.55);
    starGlow.addColorStop(0, hexToRgba(rimHi, 0.78 + st.starPulse * 0.20));
    starGlow.addColorStop(0.42, hexToRgba(rimMid, 0.38 + st.starPulse * 0.14));
    starGlow.addColorStop(1, hexToRgba(rimLo, 0));
    ctx.fillStyle = starGlow;
    ctx.beginPath();
    ctx.arc(0, 0, starOuterR * 1.55, 0, TAU);
    ctx.fill();

    // Iridescent 4-point Gemini star body
    traceGeminiStar(ctx, 0, 0, starOuterR, starInnerR);
    const starFill = ctx.createRadialGradient(0, 0, 0.3, 0, 0, starOuterR);
    starFill.addColorStop(0, "rgba(255, 255, 255, 0.99)");
    starFill.addColorStop(0.44, hexToRgba(rimHi, 0.90));
    starFill.addColorStop(0.80, hexToRgba(rimMid, 0.78));
    starFill.addColorStop(1, hexToRgba(rimLo, 0.84));
    ctx.fillStyle = starFill;
    ctx.fill();

    ctx.strokeStyle = "rgba(255, 255, 255, 0.98)";
    ctx.lineWidth = 0.95;
    ctx.lineJoin = "round";
    ctx.stroke();

    // Brilliant center diamond spark
    ctx.fillStyle = "#FFFFFF";
    ctx.beginPath();
    ctx.arc(0, 0, 1.6 + st.starPulse * 0.42, 0, TAU);
    ctx.fill();

    // 2 tiny orbiting prismatic micro-glints suspended inside the teardrop bulb
    for (let g = 0; g < 2; g++) {
      const orbitAngle = st.a * (g === 0 ? 1.0 : -1.0) + g * Math.PI + 0.65;
      const rx = g === 0 ? 8.6 : 6.8;
      const ry = g === 0 ? 4.4 : 8.2;
      const gx = Math.cos(orbitAngle) * rx;
      const gy = Math.sin(orbitAngle) * ry;
      const depthAlpha = 0.42 + 0.56 * (0.5 + 0.5 * Math.sin(orbitAngle + 0.9));
      const gr = g === 0 ? 1.45 : 1.15;

      const glintHalo = ctx.createRadialGradient(gx, gy, 0.1, gx, gy, gr * 2.4);
      glintHalo.addColorStop(0, hexToRgba(rimHi, depthAlpha));
      glintHalo.addColorStop(0.55, hexToRgba(g === 0 ? rimMid : rimLo, depthAlpha * 0.45));
      glintHalo.addColorStop(1, hexToRgba(rimMid, 0));
      ctx.fillStyle = glintHalo;
      ctx.beginPath();
      ctx.arc(gx, gy, gr * 2.4, 0, TAU);
      ctx.fill();

      ctx.fillStyle = `rgba(255, 255, 255, ${depthAlpha.toFixed(3)})`;
      traceGeminiStar(ctx, gx, gy, gr * 1.15, gr * 0.32);
      ctx.fill();
    }

    ctx.restore();

    // 4D. Layered Sculpted Inner Mach Vapor Crescent Rings (hugging the capsule shoulders)
    const ringTight = 1.0 - st.machLoad * 0.11;
    ctx.save();
    ctx.rotate(st.bankTilt * 0.7);
    ctx.lineCap = "round";
    for (const side of [-1, 1]) {
      const sideScale = 1 - side * turnShift * 0.032;
      const wMid = 15.2 * ringTight * sideScale;

      // Translucent folded glass crescent fill
      ctx.beginPath();
      ctx.moveTo(1.1, side * 1.1);
      ctx.bezierCurveTo(
        8.5,
        side * (wMid * 0.93),
        21.5,
        side * (wMid * 1.19),
        32.8,
        side * (wMid * 0.78)
      );
      ctx.quadraticCurveTo(
        26.5,
        side * (wMid * 0.96),
        29.2,
        side * (bulbR * 0.72)
      );
      ctx.bezierCurveTo(
        20.0,
        side * (wMid * 0.85),
        9.0,
        side * (wMid * 0.62),
        1.1,
        side * 1.1
      );
      ctx.closePath();

      const foldGrad = ctx.createLinearGradient(2, 0, 33, side * wMid);
      foldGrad.addColorStop(0, hexToRgba(rimHi, 0.38 + st.machLoad * 0.14));
      foldGrad.addColorStop(0.58, hexToRgba(rimMid, 0.25 + st.machLoad * 0.12));
      foldGrad.addColorStop(1, hexToRgba(rimLo, 0.09));
      ctx.fillStyle = foldGrad;
      ctx.fill();

      // Razor-crisp specular ridge along the crescent fold
      ctx.beginPath();
      ctx.moveTo(1.6, side * 1.4);
      ctx.bezierCurveTo(
        9.5,
        side * (wMid * 0.95),
        22.0,
        side * (wMid * 1.17),
        32.5,
        side * (wMid * 0.78)
      );
      ctx.strokeStyle = hexToRgba(rimHi, 0.72 + st.machLoad * 0.22);
      ctx.lineWidth = 1.2 + st.machLoad * 0.28;
      ctx.stroke();
    }

    // Supersonic bow-wave compression crescents at nosecone stand-off gap
    if (st.machLoad > 0.08 || isDive) {
      const bowOp = clamp(0.30 + st.machLoad * 0.48, 0, 0.95);
      ctx.strokeStyle = hexToRgba(rimHi, bowOp);
      ctx.lineWidth = 1.25 + st.machLoad * 0.45;
      ctx.beginPath();
      ctx.moveTo(8.2, -9.2 * ringTight);
      ctx.quadraticCurveTo(-1.4, 0, 8.2, 9.2 * ringTight);
      ctx.stroke();

      if (st.machLoad > 0.42 || isDive) {
        const bow2Op = clamp((st.machLoad - 0.35) * 0.72, 0, 0.68);
        ctx.strokeStyle = hexToRgba(rimMid, bow2Op);
        ctx.lineWidth = 1.0;
        ctx.beginPath();
        ctx.moveTo(13.5, -13.4 * ringTight);
        ctx.quadraticCurveTo(2.4, 0, 13.5, 13.4 * ringTight);
        ctx.stroke();
      }
    }
    ctx.restore();

    // Nosecone pinpoint specular jewel
    ctx.fillStyle = "#FFFFFF";
    ctx.beginPath();
    ctx.arc(tipU + 0.9, 0, 1.6, 0, TAU);
    ctx.fill();

    // 4E. Hold Mode: Amber Brake-Ring / Retro-Halo stabilizing the capsule
    if (isHold) {
      const haloPulse = 0.5 + 0.5 * Math.sin(st.a * 1.5);
      ctx.save();
      ctx.translate(bulbU - 1.0, 0);

      // Soft retro-brake aura ring
      ctx.strokeStyle = `rgba(251, 191, 36, ${(0.24 + haloPulse * 0.15).toFixed(3)})`;
      ctx.lineWidth = 4.6;
      ctx.beginPath();
      ctx.ellipse(0, 0, 12.2, 18.8, 0, 0, TAU);
      ctx.stroke();

      // 4 segmented precision amber brake-ring arcs
      ctx.strokeStyle = `rgba(254, 243, 199, ${(0.84 + haloPulse * 0.15).toFixed(3)})`;
      ctx.lineWidth = 1.65;
      ctx.lineCap = "round";
      const segPhase = st.phase * TAU * 0.25;
      for (let i = 0; i < 4; i++) {
        const startA = segPhase + (i * Math.PI) / 2 + 0.22;
        const endA = startA + Math.PI / 2 - 0.44;
        ctx.beginPath();
        ctx.ellipse(0, 0, 12.2, 18.8, 0, startA, endA);
        ctx.stroke();
      }
      ctx.restore();
    }

    ctx.restore(); // exit nose-aligned (u, v) frame

    // 5. Foreground Mode Overlays in 64x64 local space (Sonar arcs / Done prismatic seal)
    if (isSonar) {
      ctx.save();
      ctx.lineCap = "round";
      for (let k = 0; k < 3; k++) {
        const sp = (st.phase + k / 3) % 1.0;
        const dist = 5 + sp * 26;
        const cxA = 10 - dist * 0.60;
        const cyA = 10 - dist * 0.60;
        const span = 11 + sp * 24;
        const fade = Math.sin(sp * Math.PI) * (1 - sp * 0.25);
        ctx.beginPath();
        ctx.moveTo(cxA + span * 0.80, cyA - span * 0.44);
        ctx.quadraticCurveTo(
          cxA - dist * 0.38,
          cyA - dist * 0.38,
          cxA - span * 0.44,
          cyA + span * 0.80
        );
        ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.32);
        ctx.lineWidth = 2.2 - sp * 1.0 + 2.4;
        ctx.stroke();
        ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.94);
        ctx.lineWidth = Math.max(0.8, 2.2 - sp * 1.0);
        ctx.stroke();
      }
      ctx.fillStyle = pal.sonarDot;
      ctx.beginPath();
      ctx.arc(17.5, 11.5, 1.65, 0, TAU);
      ctx.arc(11.5, 17.5, 1.65, 0, TAU);
      ctx.fill();
      ctx.restore();
    } else if (isDone) {
      // Rising starlight motes (miniature 4-point Gemini glints)
      for (let i = 0; i < STARLIGHT_MOTES.length; i++) {
        const sp = STARLIGHT_MOTES[i];
        const bp = (st.phase + sp.off) % 1.0;
        const pxb = sp.bx + Math.sin((bp + sp.off) * TAU) * 2.1;
        const pyb = sp.by - bp * 14.5;
        const pop = Math.sin(bp * Math.PI) * 0.94;
        if (pop > 0.02) {
          ctx.save();
          ctx.translate(pxb, pyb);
          ctx.globalAlpha = pop;

          const glow = ctx.createRadialGradient(0, 0, 0.2, 0, 0, sp.br * 1.8);
          glow.addColorStop(0, hexToRgba(pal.pearl[0], 0.95));
          glow.addColorStop(0.5, hexToRgba(pal.pearl[1], 0.48));
          glow.addColorStop(1, hexToRgba(pal.pearl[2], 0));
          ctx.fillStyle = glow;
          ctx.beginPath();
          ctx.arc(0, 0, sp.br * 1.8, 0, TAU);
          ctx.fill();

          traceGeminiStar(ctx, 0, 0, sp.br * 1.35, sp.br * 0.38);
          ctx.fillStyle = "#FFFFFF";
          ctx.fill();
          ctx.restore();
        }
      }

      // Prismatic touchdown seal with checkmark
      const sealScale = 1.0 + Math.sin(st.a) * 0.045;
      ctx.save();
      ctx.translate(31, 31 + Math.sin(st.a) * 1.0);
      ctx.scale(sealScale, sealScale);

      const sDrop = ctx.createRadialGradient(1.5, 2.8, 6, 1.5, 2.8, 17.5);
      sDrop.addColorStop(0, "rgba(1, 5, 20, 0.44)");
      sDrop.addColorStop(1, "rgba(1, 5, 20, 0)");
      ctx.fillStyle = sDrop;
      ctx.beginPath();
      ctx.arc(1.5, 2.8, 17.5, 0, TAU);
      ctx.fill();

      const sFill = ctx.createLinearGradient(-13, -13, 13, 13);
      sFill.addColorStop(0, hexToRgba(pal.sealFill[0], 0.90));
      sFill.addColorStop(0.5, hexToRgba(pal.sealFill[1], 0.80));
      sFill.addColorStop(1, hexToRgba(pal.sealFill[2], 0.92));

      const sRim = ctx.createLinearGradient(-13, -13, 13, 13);
      sRim.addColorStop(0, hexToRgba(pal.sealRim[0], 0.98));
      sRim.addColorStop(0.5, hexToRgba(pal.sealRim[1], 0.88));
      sRim.addColorStop(1, hexToRgba(pal.sealRim[2], 0.88));

      ctx.fillStyle = sFill;
      ctx.strokeStyle = sRim;
      ctx.lineWidth = 1.45;
      ctx.beginPath();
      ctx.arc(0, 0, 13.0, 0, TAU);
      ctx.fill();
      ctx.stroke();

      ctx.strokeStyle = hexToRgba(pal.sealInner, 0.38);
      ctx.lineWidth = 0.85;
      ctx.beginPath();
      ctx.arc(0, 0, 10.4, 0, TAU);
      ctx.stroke();

      ctx.save();
      ctx.translate(-4.2, -5.2);
      ctx.rotate((-36 * Math.PI) / 180);
      ctx.fillStyle = "rgba(255, 255, 255, 0.74)";
      ctx.beginPath();
      ctx.ellipse(0, 0, 5.5, 2.4, 0, 0, TAU);
      ctx.fill();
      ctx.restore();

      ctx.strokeStyle = "#FFFFFF";
      ctx.lineWidth = 2.4;
      ctx.lineCap = "round";
      ctx.lineJoin = "round";
      ctx.beginPath();
      ctx.moveTo(-4.8, 0.5);
      ctx.lineTo(-1.3, 4.0);
      ctx.lineTo(5.2, -3.5);
      ctx.stroke();

      ctx.restore();
    }

    ctx.restore();
    return { state: st, pose };
  }

  const skin = {
    id: "mach_drop",
    name: "Mach Drop",
    shortName: "Mach Drop",
    computePose,
    drawWakeAndRipples,
    drawCanvas,
  };

  if (typeof window !== "undefined") {
    window.SpacediveSkins = window.SpacediveSkins || {};
    window.SpacediveSkins.mach_drop = skin;
  } else if (global && typeof global === "object") {
    global.SpacediveSkins = global.SpacediveSkins || {};
    global.SpacediveSkins.mach_drop = skin;
  }
  if (typeof module !== "undefined" && module.exports) {
    module.exports = skin;
  }
})(typeof window !== "undefined" ? window : globalThis);
