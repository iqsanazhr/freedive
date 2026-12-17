"use strict";

/**
 * Spacedive — Concept 3: "Aero-Dart & Pilot Chute" (Liquid Gemini)
 * 120Hz Zero-Filter Canvas2D Cursor Mascot Skin — Polished Edition.
 * - 64x64 local coordinate space around PIVOT (28, 28), nose at (10, 10)
 * - Thick beveled liquid-crystal delta aero-dart with stepped stabilizer fins
 * - High-contrast optical crystal facets (sunlit bevel vs cooler refractive flank),
 *   double-rim white + prismatic specular edges, sliding phase-driven glass sheen,
 *   and gently rotating/twinkling 4-point Gemini starlight jewel at nose (10.5, 10.5)
 * - Sleek dual luminous tether filaments + translucent ribbed pilot drogue chute
 *   (weightless pendulum sway & breathing billow in idle, inflates with fluidLoad,
 *   expands prominently as an amber air-brake in mode="hold")
 * - Shoulder slipstream streaks when fluidLoad > 0.28 (intensified in dive),
 *   responsive asymmetric turnBias banking, and crisp two-ring prismatic airburst click ripple
 * - Full 6-mode support: idle, dive, sonar, hold, done, error
 * - ZERO per-frame ctx.filter (one-time offscreen shadow sprite bake only)
 */

(function initAeroDartSkin(globalScope) {
  const TAU = Math.PI * 2;
  const S45 = Math.SQRT1_2; // 0.70710678...
  const PIVOT_X = 28.0;
  const PIVOT_Y = 28.0;

  const FALLBACK_PALETTE = {
    id: "cyan",
    core: ["#F0FFFF", "#00E5FF", "#2563EB", "#17153B"],
    ventral: ["#38BDF8", "#1D4ED8", "#4C1D95"],
    rim: ["#FFFFFF", "#67E8F9", "#A855F7"],
    spine: "#E0FFFF",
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

  function getEngine() {
    if (typeof window !== "undefined" && window.PelagicEngine) {
      return window.PelagicEngine;
    }
    if (typeof require === "function") {
      try {
        return require("../physics.js");
      } catch {
        return null;
      }
    }
    return null;
  }

  function wrap01(v) {
    const eng = getEngine();
    if (eng && typeof eng.wrap01 === "function") return eng.wrap01(v);
    return ((v % 1) + 1) % 1;
  }

  function hexToRgba(hex, alpha) {
    const eng = getEngine();
    if (eng && typeof eng.hexToRgba === "function") return eng.hexToRgba(hex, alpha);
    const clean = String(hex || "#00E5FF").replace("#", "");
    const a = Math.max(0, Math.min(1, alpha)).toFixed(3);
    if (clean.length === 6) {
      const r = parseInt(clean.slice(0, 2), 16) || 0;
      const g = parseInt(clean.slice(2, 4), 16) || 0;
      const b = parseInt(clean.slice(4, 6), 16) || 0;
      return `rgba(${r}, ${g}, ${b}, ${a})`;
    }
    return `rgba(0, 229, 255, ${a})`;
  }

  function getPalette(colorId) {
    const eng = getEngine();
    if (eng && typeof eng.getMantaPalette === "function") {
      return eng.getMantaPalette(colorId);
    }
    return FALLBACK_PALETTE;
  }

  function localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg) {
    const eng = getEngine();
    if (eng && typeof eng.localToWorldPoint === "function") {
      return eng.localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg);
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

  // Convert nose-relative dart coordinates (s = aft along centerline, w = lateral right+) to 64x64 local coords
  function dartPt(s, w) {
    return {
      x: 10.0 + S45 * (s + w),
      y: 10.0 + S45 * (s - w),
    };
  }

  function computeAeroDartState(opts) {
    const o = opts || {};
    const phase = wrap01(o.phase || 0);
    const amp = o.flapAmp ?? 1.0;
    const alt = o.alt ?? 1.0;
    const fluidLoad = Math.max(0, Math.min(2.2, o.fluidLoad || 0));
    const turn = Math.max(-0.9, Math.min(0.9, o.turnBias || 0));
    const maxShadowOp = o.maxShadowOp ?? 0.26;
    const mode = o.mode || "idle";

    const a = phase * TAU;
    const isIdle = mode === "idle";
    const isDive = mode === "dive";
    const isHold = mode === "hold";

    // Calm weightless idle factor (1.0 when low-speed idle, smoothly fades to 0 under speed)
    const idleFactor = isIdle ? Math.max(0, 1.0 - fluidLoad * 1.45) : 0;

    // Subtle breathing / aero-tuck dynamics
    const breath = Math.sin(a) * (0.65 + idleFactor * 0.35) * amp;
    const tuck = Math.min(1.3, (isDive ? 0.88 : 0.0) + fluidLoad * 0.48 - (isHold ? 0.26 : 0.0));
    const wingSpanScale = 1.0 - tuck * 0.12 + (isHold ? 0.065 : 0.0);
    const wingSweep = tuck * 3.8;

    // Tighter, more tactile asymmetric roll banking on turnBias + gentle idle micro-bank
    const idleMicroRoll = Math.sin(a - 0.6) * 0.035 * idleFactor * amp;
    const effectiveTurn = turn + idleMicroRoll;
    const bankR = 1.0 - effectiveTurn * 0.16;
    const bankL = 1.0 + effectiveTurn * 0.16;
    const keelShiftW = -effectiveTurn * 1.65;

    // Primary delta wingtips, inner notches, rear stabilizer fins, rear tether socket
    const wingS = 40.5 + wingSweep + breath * 0.5;
    const wingWR = 21.8 * wingSpanScale * bankR;
    const wingWL = 21.8 * wingSpanScale * bankL;

    const notchS = 37.8 + wingSweep * 0.55;
    const notchWR = 8.4 * wingSpanScale * bankR;
    const notchWL = 8.4 * wingSpanScale * bankL;

    const finS = 49.4 + wingSweep * 0.45;
    const finWR = 11.5 * wingSpanScale * bankR;
    const finWL = 11.5 * wingSpanScale * bankL;

    const tailSocketS = 46.8 + wingSweep * 0.35;

    const nose = dartPt(0, 0);
    const rTip = dartPt(wingS, wingWR);
    const lTip = dartPt(wingS, -wingWL);
    const rNotch = dartPt(notchS, notchWR);
    const lNotch = dartPt(notchS, -notchWL);
    const rFin = dartPt(finS, finWR);
    const lFin = dartPt(finS, -finWL);
    const tailSocket = dartPt(tailSocketS, keelShiftW * 0.35);

    // Control points for slightly convex sculpted leading edges & beveled corners
    const rLeadC = dartPt(wingS * 0.46, wingWR * 0.57 + 0.95);
    const lLeadC = dartPt(wingS * 0.46, -(wingWL * 0.57 + 0.95));

    // Pilot drogue chute physics: gentle sinusoidal pendulum sway in idle + responsive turn swing
    const idlePendulum = (Math.sin(a - 0.85) * 3.4 + Math.sin(a * 2.0 - 1.7) * 0.75) * idleFactor * amp;
    const activeFlutter = Math.sin(a * (isDive ? 2.2 : 1.1) - 1.35) * (isDive ? 1.4 : 2.1) * (1 - idleFactor * 0.6) * amp;
    const chuteSway = -turn * 10.2 + idlePendulum + activeFlutter;

    const tetherBreath = Math.sin(a - 0.5) * 0.85 * idleFactor * amp;
    const tetherLen = isHold
      ? 16.0
      : isDive
        ? 15.5 + fluidLoad * 2.2
        : 12.8 + fluidLoad * 2.4 + tetherBreath;

    const shroudJunctionS = tailSocketS + tetherLen * 0.46;
    const shroudJunctionW = chuteSway * 0.38;
    const shroudJunction = dartPt(shroudJunctionS, shroudJunctionW);

    const mouthCenterS = tailSocketS + tetherLen;
    const mouthCenterW = chuteSway;
    const mouthCenter = dartPt(mouthCenterS, mouthCenterW);

    // Drogue chute radius: soft breathing billow in idle, inflates with fluidLoad, expands prominently in hold
    const idleBillow = Math.sin(a - 1.1) * 0.68 * idleFactor * amp;
    const chutePulse = Math.sin(a * 2.0 - 0.8) * (isHold ? 0.56 : 0.32);
    const chuteRadius = isHold
      ? 9.4 + chutePulse
      : isDive
        ? 4.3 + Math.min(1.4, fluidLoad * 0.9) + chutePulse * 0.65
        : 5.2 + Math.min(2.2, fluidLoad * 1.6) + idleBillow + chutePulse * 0.55;

    const chuteDepth = chuteRadius * (isHold ? 0.94 : (isDive ? 1.18 : 0.96 + Math.sin(a - 1.1) * 0.06 * idleFactor));

    // Local direction vector from shroudJunction to mouthCenter for aligned canopy orientation
    const dirDx = mouthCenter.x - shroudJunction.x;
    const dirDy = mouthCenter.y - shroudJunction.y;
    const dirLen = Math.hypot(dirDx, dirDy) || 1;
    const ux = dirDx / dirLen;
    const uy = dirDy / dirLen;
    const px = -uy;
    const py = ux;

    // Canopy trailing apex (where the wake wind-stream ribbon attaches!)
    const chuteApexX = mouthCenter.x + ux * chuteDepth;
    const chuteApexY = mouthCenter.y + uy * chuteDepth;

    // Altitude & anisotropic floor shadow metrics (matching PelagicEngine conventions)
    const tFar = Math.max(0, Math.min(1, (alt - 0.28) / 1.12));
    const shDx = 9.0 + tFar * 14.0;
    const shDy = 14.8 + tFar * 19.0;
    const lenScale = (1.12 - tFar * 0.54) + fluidLoad * 0.04;
    const widthScale = (1.28 - tFar * 0.88) + (isHold ? 0.14 : 0.0);
    const umbraOp = maxShadowOp * (1.0 - tFar * 0.66);
    const causticOp = maxShadowOp * 0.44 * (1.0 - tFar * 0.68);

    // Graceful weightless micro-hover (figure-8 drift + vertical levitation) in idle
    const hoverBobY = Math.sin(a) * (isHold ? 0.55 : (0.95 + idleFactor * 0.75)) * amp;
    const hoverDriftX = Math.sin(a * 0.5 + 0.4) * 0.65 * idleFactor * amp;
    const liftX = -tFar * 2.2 - tuck * 1.1 + hoverDriftX;
    const liftY = -1.4 - tFar * 8.0 + hoverBobY - tuck * 0.7;

    // Slipstream streak intensity: appears smoothly when fluidLoad > 0.28, amplified in dive
    const slipstreamIntensity = isDive
      ? Math.min(1.0, 0.78 + fluidLoad * 0.25)
      : fluidLoad > 0.28
        ? Math.min(0.82, ((fluidLoad - 0.28) / 0.72) * 0.78)
        : 0;

    return {
      phase,
      a,
      amp,
      fluidLoad,
      turn,
      effectiveTurn,
      keelShiftW,
      idleFactor,
      mode,
      tuck,
      slipstreamIntensity,
      nose,
      rTip,
      lTip,
      rNotch,
      lNotch,
      rFin,
      lFin,
      tailSocket,
      rLeadC,
      lLeadC,
      shroudJunction,
      mouthCenter,
      chuteRadius,
      chuteDepth,
      chuteUx: ux,
      chuteUy: uy,
      chutePx: px,
      chutePy: py,
      tailX: chuteApexX,
      tailY: chuteApexY,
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

  function traceDartBody(ctx, st) {
    ctx.beginPath();
    // Rounded sculpted nose apex at (10, 10)
    ctx.moveTo(st.nose.x + 1.4, st.nose.y + 0.1);
    // Right leading edge to right primary delta wingtip
    ctx.quadraticCurveTo(st.rLeadC.x, st.rLeadC.y, st.rTip.x, st.rTip.y);
    // Rounded wingtip to right inner notch
    ctx.quadraticCurveTo(
      st.rTip.x + 1.1,
      st.rTip.y + 2.4,
      st.rNotch.x + 1.8,
      st.rNotch.y - 0.8
    );
    ctx.quadraticCurveTo(st.rNotch.x - 0.4, st.rNotch.y + 0.6, st.rNotch.x + 0.7, st.rNotch.y + 2.0);
    // Right tail stabilizer fin
    ctx.lineTo(st.rFin.x, st.rFin.y);
    ctx.quadraticCurveTo(
      st.rFin.x + 0.6,
      st.rFin.y + 2.2,
      st.tailSocket.x + 2.6,
      st.tailSocket.y - 0.6
    );
    // Center rear tether socket curve
    ctx.quadraticCurveTo(
      st.tailSocket.x + 0.4,
      st.tailSocket.y + 0.4,
      st.tailSocket.x - 0.6,
      st.tailSocket.y + 2.6
    );
    // Left tail stabilizer fin
    ctx.quadraticCurveTo(
      st.lFin.x + 2.2,
      st.lFin.y + 0.6,
      st.lFin.x,
      st.lFin.y
    );
    ctx.lineTo(st.lNotch.x + 2.0, st.lNotch.y + 0.7);
    ctx.quadraticCurveTo(st.lNotch.x + 0.6, st.lNotch.y - 0.4, st.lNotch.x - 0.8, st.lNotch.y + 1.8);
    // Left primary delta wingtip
    ctx.quadraticCurveTo(st.lTip.x + 2.4, st.lTip.y + 1.1, st.lTip.x, st.lTip.y);
    // Left leading edge back to nose
    ctx.quadraticCurveTo(st.lLeadC.x, st.lLeadC.y, st.nose.x + 0.1, st.nose.y + 1.4);
    ctx.quadraticCurveTo(st.nose.x - 0.9, st.nose.y - 0.9, st.nose.x + 1.4, st.nose.y + 0.1);
    ctx.closePath();
  }

  function traceFourPointStar(ctx, cx, cy, outerR, innerR) {
    ctx.beginPath();
    ctx.moveTo(cx, cy - outerR);
    ctx.quadraticCurveTo(cx + innerR * 0.42, cy - innerR * 0.42, cx + outerR, cy);
    ctx.quadraticCurveTo(cx + innerR * 0.42, cy + innerR * 0.42, cx, cy + outerR);
    ctx.quadraticCurveTo(cx - innerR * 0.42, cy + innerR * 0.42, cx - outerR, cy);
    ctx.quadraticCurveTo(cx - innerR * 0.42, cy - innerR * 0.42, cx, cy - outerR);
    ctx.closePath();
  }

  // One-time pre-baked offscreen Gaussian shadow sprite (ZERO per-frame ctx.filter!)
  let _cachedShadowSprite = null;

  function ensureShadowSprite() {
    if (_cachedShadowSprite || typeof document === "undefined") return _cachedShadowSprite;
    try {
      const cv = document.createElement("canvas");
      cv.width = 160;
      cv.height = 160;
      const c = cv.getContext("2d");
      if (!c) return null;
      const st = computeAeroDartState({ phase: 0.15, flapAmp: 0.8, fluidLoad: 0.1, turnBias: 0, mode: "idle" });
      c.save();
      c.translate(42, 42);
      // One-time startup bake of soft Gaussian umbra silhouette (never called per frame!)
      c.filter = "blur(7.2px)";
      c.fillStyle = "#00030A";
      traceDartBody(c, st);
      c.fill();
      c.beginPath();
      c.arc(
        st.mouthCenter.x + st.chuteUx * (st.chuteDepth * 0.45),
        st.mouthCenter.y + st.chuteUy * (st.chuteDepth * 0.45),
        st.chuteRadius * 0.85,
        0,
        TAU
      );
      c.fill();
      c.restore();
      _cachedShadowSprite = cv;
    } catch {
      _cachedShadowSprite = null;
    }
    return _cachedShadowSprite;
  }

  function resolveModeTints(mode, pal) {
    if (mode === "hold") {
      return {
        core0: "#FFFBEB",
        core1: "#FDE68A",
        core2: "#F59E0B",
        core3: "#78350F",
        ventral0: "#FCD34D",
        ventral1: "#D97706",
        ventral2: "#78350F",
        rim0: "#FFFFFF",
        rim1: "#FEF08A",
        rim2: "#F59E0B",
        spine: "#FFFBEB",
        caustic: "#F59E0B",
      };
    }
    if (mode === "error") {
      return {
        core0: "#FFF1F2",
        core1: "#FB7185",
        core2: "#E11D48",
        core3: "#4C0519",
        ventral0: "#FDA4AF",
        ventral1: "#BE123C",
        ventral2: "#4C0519",
        rim0: "#FFFFFF",
        rim1: "#FDA4AF",
        rim2: "#F43F5E",
        spine: "#FFE4E6",
        caustic: "#F43F5E",
      };
    }
    return {
      core0: pal.core[0],
      core1: pal.core[1],
      core2: pal.core[2],
      core3: pal.core[3],
      ventral0: pal.ventral[0],
      ventral1: pal.ventral[1],
      ventral2: pal.ventral[2],
      rim0: pal.rim[0],
      rim1: pal.rim[1],
      rim2: pal.rim[2],
      spine: pal.spine,
      caustic: pal.caustic,
    };
  }

  function drawPilotDrogueChute(ctx, st, tints, pal) {
    const isHold = st.mode === "hold";
    const isDive = st.mode === "dive";
    const ux = st.chuteUx;
    const uy = st.chuteUy;
    const px = st.chutePx;
    const py = st.chutePy;
    const r = st.chuteRadius;
    const d = st.chuteDepth;

    const mx = st.mouthCenter.x;
    const my = st.mouthCenter.y;
    const sx = st.shroudJunction.x;
    const sy = st.shroudJunction.y;

    // 1. Sleek dual luminous tether filaments meeting the dart tail notch
    const baseMidX = (st.tailSocket.x + sx) * 0.5 + px * (st.turn * 2.2);
    const baseMidY = (st.tailSocket.y + sy) * 0.5 + py * (st.turn * 2.2);
    const waveOff = Math.sin(st.a * 1.5 - 0.4) * (0.65 + st.idleFactor * 0.45);

    const fil1MidX = baseMidX + px * (1.05 + waveOff * 0.45);
    const fil1MidY = baseMidY + py * (1.05 + waveOff * 0.45);
    const fil2MidX = baseMidX - px * (1.05 - waveOff * 0.45);
    const fil2MidY = baseMidY - py * (1.05 - waveOff * 0.45);

    ctx.save();
    ctx.lineCap = "round";

    // Soft shared luminous aura behind dual filaments
    ctx.beginPath();
    ctx.moveTo(st.tailSocket.x, st.tailSocket.y);
    ctx.quadraticCurveTo(baseMidX, baseMidY, sx, sy);
    ctx.strokeStyle = hexToRgba(tints.caustic, isHold ? 0.42 : 0.26);
    ctx.lineWidth = isHold ? 3.8 : 2.8;
    ctx.stroke();

    // Primary luminous filament (bright pearlescent white-cyan)
    ctx.beginPath();
    ctx.moveTo(st.tailSocket.x + px * 0.55, st.tailSocket.y + py * 0.55);
    ctx.quadraticCurveTo(fil1MidX, fil1MidY, sx, sy);
    ctx.strokeStyle = hexToRgba(tints.rim0, 0.94);
    ctx.lineWidth = isHold ? 1.05 : 0.85;
    ctx.stroke();

    // Secondary prismatic filament (iridescent rim tint)
    ctx.beginPath();
    ctx.moveTo(st.tailSocket.x - px * 0.55, st.tailSocket.y - py * 0.55);
    ctx.quadraticCurveTo(fil2MidX, fil2MidY, sx, sy);
    ctx.strokeStyle = hexToRgba(tints.rim1, isHold ? 0.88 : 0.74);
    ctx.lineWidth = isHold ? 0.9 : 0.7;
    ctx.stroke();

    // Luminous micro-clasp node at the shroud junction
    ctx.fillStyle = hexToRgba(tints.rim0, 0.92);
    ctx.beginPath();
    ctx.arc(sx, sy, isHold ? 1.15 : 0.85, 0, TAU);
    ctx.fill();

    // 2. Four delicate translucent shroud lines fanning to canopy mouth rim
    const rimFracs = [-0.96, -0.35, 0.35, 0.96];
    ctx.lineWidth = isHold ? 0.85 : 0.65;
    ctx.strokeStyle = hexToRgba(tints.rim1, isHold ? 0.88 : 0.74);
    ctx.beginPath();
    for (let i = 0; i < rimFracs.length; i++) {
      const f = rimFracs[i];
      const bow = (1 - f * f) * (r * 0.24);
      const rx = mx + px * (r * f) - ux * bow;
      const ry = my + py * (r * f) - uy * bow;
      ctx.moveTo(sx, sy);
      ctx.lineTo(rx, ry);
    }
    ctx.stroke();

    // 3. Hold-mode glowing amber air-brake pressure halo behind expanded canopy
    if (isHold) {
      const haloX = mx + ux * (d * 0.75);
      const haloY = my + uy * (d * 0.75);
      const hg = ctx.createRadialGradient(haloX, haloY, 1.5, haloX, haloY, r * 1.8);
      hg.addColorStop(0, "rgba(253, 224, 71, 0.36)");
      hg.addColorStop(0.55, "rgba(245, 158, 11, 0.18)");
      hg.addColorStop(1, "rgba(245, 158, 11, 0)");
      ctx.fillStyle = hg;
      ctx.beginPath();
      ctx.arc(haloX, haloY, r * 1.8, 0, TAU);
      ctx.fill();
    }

    // 4. Translucent Liquid-Glass Pilot Drogue Canopy Dome with alternating gore panels
    const leftRimX = mx - px * r;
    const leftRimY = my - py * r;
    const rightRimX = mx + px * r;
    const rightRimY = my + py * r;
    const apexX = st.tailX;
    const apexY = st.tailY;

    const traceCanopy = () => {
      ctx.beginPath();
      ctx.moveTo(leftRimX, leftRimY);
      ctx.bezierCurveTo(
        leftRimX + ux * (d * 1.2) - px * (r * 0.15),
        leftRimY + uy * (d * 1.2) - py * (r * 0.15),
        rightRimX + ux * (d * 1.2) + px * (r * 0.15),
        rightRimY + uy * (d * 1.2) + py * (r * 0.15),
        rightRimX,
        rightRimY
      );
      ctx.quadraticCurveTo(
        mx - ux * (r * 0.28),
        my - uy * (r * 0.28),
        leftRimX,
        leftRimY
      );
      ctx.closePath();
    };

    // Base prismatic glass fill across canopy
    traceCanopy();
    const cg = ctx.createLinearGradient(leftRimX, leftRimY, rightRimX + ux * d, rightRimY + uy * d);
    cg.addColorStop(0, hexToRgba(tints.core0, isHold ? 0.90 : 0.78));
    cg.addColorStop(0.42, hexToRgba(tints.core1, isHold ? 0.80 : 0.66));
    cg.addColorStop(0.82, hexToRgba(tints.rim2, isHold ? 0.84 : 0.74));
    cg.addColorStop(1, hexToRgba(tints.ventral2, 0.78));
    ctx.fillStyle = cg;
    ctx.fill();

    // Inner gore panel contrast & mouth depth (clipped inside canopy)
    ctx.save();
    traceCanopy();
    ctx.clip();

    // Sunlit left gore panel highlight
    ctx.beginPath();
    ctx.moveTo(leftRimX, leftRimY);
    ctx.quadraticCurveTo(
      mx - px * (r * 0.45) + ux * (d * 0.75),
      my - py * (r * 0.45) + uy * (d * 0.75),
      apexX,
      apexY
    );
    ctx.quadraticCurveTo(
      mx - px * (r * 0.1) + ux * (d * 0.55),
      my - py * (r * 0.1) + uy * (d * 0.55),
      mx - px * (r * 0.35) - ux * (r * 0.2),
      my - py * (r * 0.35) - uy * (r * 0.2)
    );
    ctx.closePath();
    ctx.fillStyle = "rgba(255, 255, 255, 0.26)";
    ctx.fill();

    // Cooler shaded right gore panel
    ctx.beginPath();
    ctx.moveTo(rightRimX, rightRimY);
    ctx.quadraticCurveTo(
      mx + px * (r * 0.45) + ux * (d * 0.75),
      my + py * (r * 0.45) + uy * (d * 0.75),
      apexX,
      apexY
    );
    ctx.quadraticCurveTo(
      mx + px * (r * 0.12) + ux * (d * 0.55),
      my + py * (r * 0.12) + uy * (d * 0.55),
      mx + px * (r * 0.35) - ux * (r * 0.2),
      my + py * (r * 0.35) - uy * (r * 0.2)
    );
    ctx.closePath();
    ctx.fillStyle = hexToRgba(tints.core3, 0.24);
    ctx.fill();

    // Subtle inner hollow mouth rim crescent
    ctx.beginPath();
    ctx.moveTo(leftRimX, leftRimY);
    ctx.quadraticCurveTo(mx + ux * (r * 0.16), my + uy * (r * 0.16), rightRimX, rightRimY);
    ctx.strokeStyle = hexToRgba(tints.ventral2, 0.42);
    ctx.lineWidth = 1.0;
    ctx.stroke();

    ctx.restore(); // end canopy clip

    // Crisp outer glass rim on canopy
    traceCanopy();
    ctx.strokeStyle = hexToRgba(tints.rim0, isHold ? 0.96 : 0.88);
    ctx.lineWidth = isHold ? 1.15 : 0.9;
    ctx.lineJoin = "round";
    ctx.stroke();

    // Inner parachute gore ribs (4 curved translucent ribs converging at apex)
    ctx.strokeStyle = hexToRgba(tints.rim0, isHold ? 0.68 : 0.52);
    ctx.lineWidth = 0.65;
    const ribFracs = [-0.56, -0.18, 0.18, 0.56];
    ctx.beginPath();
    for (let i = 0; i < ribFracs.length; i++) {
      const f = ribFracs[i];
      const bow = (1 - f * f) * (r * 0.20);
      const rStartX = mx + px * (r * f) - ux * bow;
      const rStartY = my + py * (r * f) - uy * bow;
      const rCtrlX = mx + px * (r * f * 0.74) + ux * (d * 0.74);
      const rCtrlY = my + py * (r * f * 0.74) + uy * (d * 0.74);
      ctx.moveTo(rStartX, rStartY);
      ctx.quadraticCurveTo(rCtrlX, rCtrlY, apexX, apexY);
    }
    ctx.stroke();

    // Glossy specular crescent highlight on the canopy dome
    const specX = mx + ux * (d * 0.56) - px * (r * 0.26);
    const specY = my + uy * (d * 0.56) - py * (r * 0.26);
    const domeAngle = Math.atan2(uy, ux) + Math.PI * 0.5;
    ctx.save();
    ctx.translate(specX, specY);
    ctx.rotate(domeAngle);
    ctx.fillStyle = `rgba(255, 255, 255, ${isHold ? "0.66" : "0.56"})`;
    ctx.beginPath();
    ctx.ellipse(0, 0, r * 0.44, Math.max(0.95, r * 0.17), 0, 0, TAU);
    ctx.fill();
    ctx.restore();

    // Subtle trailing vortex tip glint when diving
    if (isDive) {
      ctx.fillStyle = hexToRgba(pal.core[0], 0.88);
      ctx.beginPath();
      ctx.arc(apexX, apexY, 1.2, 0, TAU);
      ctx.fill();
    }

    ctx.restore();
  }

  function drawShoulderSlipstreamStreaks(ctx, st, tints) {
    const intensity = st.slipstreamIntensity;
    if (intensity <= 0.02) return;

    ctx.save();
    ctx.lineCap = "round";
    const streaks = [
      { lat: 14.2, sBase: 4, len: 17.5, off: 0.0, w: 1.3 },
      { lat: -14.2, sBase: 8, len: 16.5, off: 0.36, w: 1.3 },
      { lat: 24.0, sBase: 21, len: 14.0, off: 0.68, w: 1.05 },
      { lat: -24.0, sBase: 23, len: 14.0, off: 0.18, w: 1.05 },
    ];
    for (let i = 0; i < streaks.length; i++) {
      const sk = streaks[i];
      const p = wrap01(st.phase * 1.85 + sk.off);
      const alpha = Math.sin(p * Math.PI) * 0.76 * intensity;
      if (alpha <= 0.03) continue;
      const sStart = sk.sBase + p * 28.0;
      const sEnd = sStart + sk.len * (0.75 + intensity * 0.35);
      const p0 = dartPt(sStart, sk.lat);
      const p1 = dartPt(sEnd, sk.lat);
      const wg = ctx.createLinearGradient(p0.x, p0.y, p1.x, p1.y);
      wg.addColorStop(0, hexToRgba(tints.rim0, 0));
      wg.addColorStop(0.32, hexToRgba(tints.rim0, alpha));
      wg.addColorStop(0.74, hexToRgba(tints.caustic, alpha * 0.65));
      wg.addColorStop(1, hexToRgba(tints.caustic, 0));
      ctx.strokeStyle = wg;
      ctx.lineWidth = sk.w;
      ctx.beginPath();
      ctx.moveTo(p0.x, p0.y);
      ctx.lineTo(p1.x, p1.y);
      ctx.stroke();
    }
    ctx.restore();
  }

  function drawSonarCone(ctx, st, pal) {
    ctx.save();
    ctx.translate(10, 10);
    ctx.rotate((Math.sin(st.a) * 16 * Math.PI) / 180);
    ctx.translate(-10, -10);

    const sbg = ctx.createRadialGradient(10, 10, 1, -5, -11, 38);
    sbg.addColorStop(0, hexToRgba(pal.sonarBeam[0], 0.40));
    sbg.addColorStop(0.55, hexToRgba(pal.sonarBeam[1], 0.15));
    sbg.addColorStop(1, hexToRgba(pal.sonarBeam[2], 0));

    ctx.beginPath();
    ctx.moveTo(10, 10);
    ctx.lineTo(-26, -2);
    ctx.bezierCurveTo(-14, -20, -2, -25, 16, -22);
    ctx.closePath();
    ctx.fillStyle = sbg;
    ctx.fill();

    // Subtle altimeter range tick arcs inside the radar cone
    ctx.strokeStyle = hexToRgba(pal.sonarArcs[0], 0.24);
    ctx.lineWidth = 0.8;
    for (let r = 12; r <= 28; r += 8) {
      ctx.beginPath();
      ctx.arc(10, 10, r, Math.PI * 1.07, Math.PI * 1.43);
      ctx.stroke();
    }
    ctx.restore();
  }

  function drawSonarOverArcs(ctx, st, pal) {
    ctx.save();
    ctx.lineCap = "round";
    for (let k = 0; k < 3; k++) {
      const sp = wrap01(st.phase + k / 3);
      const dist = 5 + sp * 26;
      const cxA = 10 - dist * 0.60;
      const cyA = 10 - dist * 0.60;
      const span = 11 + sp * 24;
      const fade = Math.sin(sp * Math.PI) * (1 - sp * 0.25);

      ctx.beginPath();
      ctx.moveTo(cxA + span * 0.80, cyA - span * 0.44);
      ctx.quadraticCurveTo(cxA - dist * 0.38, cyA - dist * 0.38, cxA - span * 0.44, cyA + span * 0.80);

      // Analytical double-pass glow (zero ctx.filter)
      ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.30);
      ctx.lineWidth = (2.1 - sp * 0.95) + 2.4;
      ctx.stroke();

      ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.95);
      ctx.lineWidth = Math.max(0.8, 2.1 - sp * 0.95);
      ctx.stroke();
    }

    // Twin altimeter sensor pips flanking the nose
    ctx.fillStyle = pal.sonarDot;
    ctx.beginPath();
    ctx.arc(17.5, 11.5, 1.55, 0, TAU);
    ctx.arc(11.5, 17.5, 1.55, 0, TAU);
    ctx.fill();
    ctx.restore();
  }

  const SPARKLE_SPECS = [
    { bx: 52, by: 19, br: 3.6, off: 0.0 },
    { bx: 17, by: 51, br: 3.1, off: 0.28 },
    { bx: 53, by: 48, br: 2.8, off: 0.56 },
    { bx: 34, by: 14, br: 2.5, off: 0.78 },
  ];

  function drawDoneBackRings(ctx, st, pal) {
    const r1 = 21 + ((st.phase * 25) % 25);
    const r1Op = (1 - ((st.phase * 25) % 25) / 25) * 0.84;
    const r2 = 21 + (((st.phase + 0.5) * 25) % 25);
    const r2Op = (1 - (((st.phase + 0.5) * 25) % 25) / 25) * 0.84;

    ctx.save();
    ctx.translate(31, 31);
    ctx.rotate((-42 * Math.PI) / 180);
    const mg = ctx.createLinearGradient(-32, -20, 32, 20);
    mg.addColorStop(0, hexToRgba(pal.meniscus[0], 0.92));
    mg.addColorStop(0.5, hexToRgba(pal.meniscus[1], 0.68));
    mg.addColorStop(1, hexToRgba(pal.meniscus[2], 0.38));
    ctx.strokeStyle = mg;

    ctx.globalAlpha = r1Op;
    ctx.lineWidth = 1.65;
    ctx.beginPath();
    ctx.ellipse(0, 0, r1 * 1.18, r1 * 0.65, 0, 0, TAU);
    ctx.stroke();

    ctx.globalAlpha = r2Op;
    ctx.lineWidth = 1.35;
    ctx.beginPath();
    ctx.ellipse(0, 0, r2 * 1.18, r2 * 0.65, 0, 0, TAU);
    ctx.stroke();
    ctx.restore();
  }

  function drawDoneSealAndSparkles(ctx, st, pal) {
    // Rising 4-point prismatic Gemini sparkle particles
    for (let i = 0; i < SPARKLE_SPECS.length; i++) {
      const sp = SPARKLE_SPECS[i];
      const bp = wrap01(st.phase + sp.off);
      const pxb = sp.bx + Math.sin((bp + sp.off) * TAU) * 2.2;
      const pyb = sp.by - bp * 14.5;
      const pop = Math.sin(bp * Math.PI) * 0.94;
      if (pop > 0.03) {
        ctx.save();
        ctx.translate(pxb, pyb);
        ctx.globalAlpha = pop;
        const sg = ctx.createRadialGradient(0, 0, 0.2, 0, 0, sp.br * 1.45);
        sg.addColorStop(0, "rgba(255, 255, 255, 0.95)");
        sg.addColorStop(0.5, hexToRgba(pal.pearl[1], 0.45));
        sg.addColorStop(1, hexToRgba(pal.pearl[2], 0));
        ctx.fillStyle = sg;
        ctx.beginPath();
        ctx.arc(0, 0, sp.br * 1.45, 0, TAU);
        ctx.fill();

        traceFourPointStar(ctx, 0, 0, sp.br, sp.br * 0.28);
        ctx.fillStyle = "#FFFFFF";
        ctx.fill();
        ctx.restore();
      }
    }

    // Prismatic touchdown seal with crisp checkmark
    const bubScale = 1.0 + Math.sin(st.a) * 0.045;
    ctx.save();
    ctx.translate(31, 31 + Math.sin(st.a) * 1.0);
    ctx.scale(bubScale, bubScale);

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
    sRim.addColorStop(1, hexToRgba(pal.sealRim[2], 0.86));

    ctx.fillStyle = sFill;
    ctx.strokeStyle = sRim;
    ctx.lineWidth = 1.4;
    ctx.beginPath();
    ctx.arc(0, 0, 12.8, 0, TAU);
    ctx.fill();
    ctx.stroke();

    ctx.strokeStyle = hexToRgba(pal.sealInner, 0.38);
    ctx.lineWidth = 0.85;
    ctx.beginPath();
    ctx.arc(0, 0, 10.2, 0, TAU);
    ctx.stroke();

    ctx.save();
    ctx.translate(-4.1, -5.0);
    ctx.rotate((-36 * Math.PI) / 180);
    ctx.fillStyle = "rgba(255, 255, 255, 0.74)";
    ctx.beginPath();
    ctx.ellipse(0, 0, 5.4, 2.3, 0, 0, TAU);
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

  function computePose(opts) {
    const o = opts || {};
    const st = computeAeroDartState(o);
    const x = o.x ?? 0;
    const y = o.y ?? 0;
    const unitScale = o.unitScale ?? 0.60;
    const headingDeg = o.headingDeg ?? 0;
    return {
      nose: localToWorldPoint(10.0, 10.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      tail: localToWorldPoint(st.tailX, st.tailY, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      center: localToWorldPoint(30.0, 30.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    };
  }

  function drawWakeAndRipples(ctx, livePts, ripple, now, colorId) {
    if (!ctx) return;
    const pal = getPalette(colorId);

    // 1. Silky luminous wind-stream ribbon trailing from the pilot drogue chute (zero ctx.filter!)
    if (Array.isArray(livePts) && livePts.length >= 2) {
      const oldest = livePts[0];
      const newest = livePts[livePts.length - 1];
      if (Math.hypot(newest.x - oldest.x, newest.y - oldest.y) > 0.5) {
        ctx.save();
        const wg = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
        wg.addColorStop(0, hexToRgba(pal.wake[0], 0));
        wg.addColorStop(0.38, hexToRgba(pal.wake[0], 0.44));
        wg.addColorStop(0.74, hexToRgba(pal.wake[1], 0.74));
        wg.addColorStop(1, hexToRgba(pal.wake[2], 0.96));

        ctx.beginPath();
        ctx.moveTo(livePts[0].x, livePts[0].y);
        if (livePts.length === 2) {
          ctx.lineTo(livePts[1].x, livePts[1].y);
        } else {
          for (let i = 1; i < livePts.length - 1; i++) {
            const mx = (livePts[i].x + livePts[i + 1].x) * 0.5;
            const my = (livePts[i].y + livePts[i + 1].y) * 0.5;
            ctx.quadraticCurveTo(livePts[i].x, livePts[i].y, mx, my);
          }
          ctx.lineTo(newest.x, newest.y);
        }
        ctx.lineCap = "round";
        ctx.lineJoin = "round";
        ctx.strokeStyle = wg;

        // Soft outer luminous slipstream haze
        ctx.globalAlpha = 0.14;
        ctx.lineWidth = 7.6;
        ctx.stroke();

        // Silky translucent ribbon body
        ctx.globalAlpha = 0.36;
        ctx.lineWidth = 4.2;
        ctx.stroke();

        // Crisp luminous inner ribbon core
        ctx.globalAlpha = 0.90;
        ctx.lineWidth = 1.9;
        ctx.stroke();

        // Pearlescent white silk highlight thread along the fresh half of the ribbon
        const sg = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
        sg.addColorStop(0, "rgba(255, 255, 255, 0)");
        sg.addColorStop(0.52, "rgba(255, 255, 255, 0.22)");
        sg.addColorStop(1, "rgba(255, 255, 255, 0.86)");
        ctx.globalAlpha = 1.0;
        ctx.strokeStyle = sg;
        ctx.lineWidth = 0.95;
        ctx.stroke();
        ctx.restore();
      }
    }

    // 2. Crisp two-ring prismatic airburst flare on click ripple
    if (ripple) {
      const k = (now - ripple.start) / 0.52;
      if (k >= 0 && k < 1) {
        const easeOuter = 1 - Math.pow(1 - k, 2.6);
        const easeInner = 1 - Math.pow(1 - k, 1.9);
        const radOuter = 6 + easeOuter * 31;
        const radInner = 4 + easeInner * 21;
        const op = (1 - k) * 0.94;

        ctx.save();

        // Brief prismatic airburst core flash at t < 0.28
        if (k < 0.28) {
          const flashOp = (1 - k / 0.28) * 0.55;
          const fg = ctx.createRadialGradient(ripple.x, ripple.y, 0.5, ripple.x, ripple.y, 12 + k * 20);
          fg.addColorStop(0, `rgba(255, 255, 255, ${flashOp.toFixed(3)})`);
          fg.addColorStop(0.45, hexToRgba(pal.ripple[0], flashOp * 0.52));
          fg.addColorStop(1, hexToRgba(pal.ripple[1], 0));
          ctx.fillStyle = fg;
          ctx.beginPath();
          ctx.arc(ripple.x, ripple.y, 12 + k * 20, 0, TAU);
          ctx.fill();
        }

        // Outer prismatic shock-ring (analytical halo + crisp specular ring)
        const ringGrad = ctx.createLinearGradient(
          ripple.x - radOuter,
          ripple.y - radOuter,
          ripple.x + radOuter,
          ripple.y + radOuter
        );
        ringGrad.addColorStop(0, `rgba(255, 255, 255, ${(op * 0.95).toFixed(3)})`);
        ringGrad.addColorStop(0.5, hexToRgba(pal.ripple[0], op));
        ringGrad.addColorStop(1, hexToRgba(pal.ripple[1], op * 0.88));

        ctx.beginPath();
        ctx.arc(ripple.x, ripple.y, radOuter, 0, TAU);
        ctx.strokeStyle = hexToRgba(pal.ripple[0], op * 0.26);
        ctx.lineWidth = Math.max(1.2, 4.8 - k * 3.2);
        ctx.stroke();

        ctx.strokeStyle = ringGrad;
        ctx.lineWidth = Math.max(0.65, 2.1 - k * 1.25);
        ctx.stroke();

        // Inner harmonic prismatic ring
        ctx.beginPath();
        ctx.arc(ripple.x, ripple.y, radInner, 0, TAU);
        ctx.strokeStyle = hexToRgba(pal.ripple[1], op * 0.78);
        ctx.lineWidth = Math.max(0.55, 1.4 - k * 0.7);
        ctx.stroke();

        // 4 crisp diagonal Gemini airburst flare ticks + 4 micro cardinal glints
        if (k < 0.64) {
          const tickOp = (1 - k / 0.64) * 0.92;
          const rIn = radOuter * 0.80;
          const rOut = radOuter * 1.16;
          ctx.strokeStyle = `rgba(255, 255, 255, ${tickOp.toFixed(3)})`;
          ctx.lineWidth = 1.2;
          ctx.lineCap = "round";
          ctx.beginPath();
          for (let i = 0; i < 4; i++) {
            const ang = Math.PI * 0.25 + i * Math.PI * 0.5;
            const c = Math.cos(ang);
            const s = Math.sin(ang);
            ctx.moveTo(ripple.x + c * rIn, ripple.y + s * rIn);
            ctx.lineTo(ripple.x + c * rOut, ripple.y + s * rOut);
          }
          ctx.stroke();

          if (k < 0.46) {
            const microOp = (1 - k / 0.46) * 0.75;
            ctx.strokeStyle = hexToRgba(pal.ripple[0], microOp);
            ctx.lineWidth = 0.95;
            ctx.beginPath();
            for (let i = 0; i < 4; i++) {
              const ang = i * Math.PI * 0.5;
              const c = Math.cos(ang);
              const s = Math.sin(ang);
              ctx.moveTo(ripple.x + c * (radInner * 0.86), ripple.y + s * (radInner * 0.86));
              ctx.lineTo(ripple.x + c * (radInner * 1.12), ripple.y + s * (radInner * 1.12));
            }
            ctx.stroke();
          }
        }
        ctx.restore();
      }
    }
  }

  function drawCanvas(ctx, opts, colorId) {
    const o = opts || {};
    const st = computeAeroDartState(o);
    const x = o.x ?? 0;
    const y = o.y ?? 0;
    const unitScale = o.unitScale ?? 0.60;
    const headingDeg = o.headingDeg ?? 0;
    const mode = st.mode;

    const pose = {
      nose: localToWorldPoint(10.0, 10.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      tail: localToWorldPoint(st.tailX, st.tailY, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      center: localToWorldPoint(30.0, 30.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    };

    if (!ctx) {
      return { state: st, pose };
    }

    const pal = getPalette(colorId);
    const tints = resolveModeTints(mode, pal);
    const shadowSprite = o.showFloorShadow === false ? null : ensureShadowSprite();

    ctx.save();
    ctx.translate(x, y);
    ctx.scale(unitScale, unitScale);
    ctx.translate(-PIVOT_X, -PIVOT_Y);

    // Rotate around PIVOT (28, 28)
    ctx.translate(PIVOT_X, PIVOT_Y);
    ctx.rotate((headingDeg * Math.PI) / 180);
    ctx.translate(-PIVOT_X, -PIVOT_Y);

    // 1. Whisper-soft pre-baked floor shadow + caustic refraction glow (ZERO per-frame ctx.filter!)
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
        const cg = ctx.createRadialGradient(31, 31, 2, 31, 31, 25);
        cg.addColorStop(0, hexToRgba(tints.caustic, Math.min(0.48, st.causticOp * 1.38)));
        cg.addColorStop(0.55, hexToRgba(tints.caustic, st.causticOp * 0.46));
        cg.addColorStop(1, hexToRgba(tints.caustic, 0));
        ctx.fillStyle = cg;
        ctx.beginPath();
        ctx.arc(31, 31, 25, 0, TAU);
        ctx.fill();
      }
      ctx.restore();
    }

    // 2. Lift transform group
    ctx.translate(st.liftX, st.liftY);

    // 3. Mode Back-FX & Shoulder Slipstream Streaks (when fluidLoad > 0.28 or dive)
    if (mode === "sonar") {
      drawSonarCone(ctx, st, pal);
    } else if (mode === "done") {
      drawDoneBackRings(ctx, st, pal);
    }
    if (st.slipstreamIntensity > 0.02 && mode !== "hold") {
      drawShoulderSlipstreamStreaks(ctx, st, tints);
    }

    // 4. Trailing Pilot Drogue Chute + Dual Luminous Tether Filaments
    drawPilotDrogueChute(ctx, st, tints, pal);

    // 5. Extruded 3D Beveled Glass Under-Slab (optical thickness depth)
    ctx.save();
    ctx.translate(1.55, 2.35);
    traceDartBody(ctx, st);
    const ug = ctx.createLinearGradient(10, 10, 54, 54);
    ug.addColorStop(0, hexToRgba(tints.ventral0, 0.60));
    ug.addColorStop(0.5, hexToRgba(tints.ventral1, 0.58));
    ug.addColorStop(1, hexToRgba(tints.ventral2, 0.74));
    ctx.fillStyle = ug;
    ctx.fill();
    ctx.strokeStyle = hexToRgba(tints.rim2, 0.48);
    ctx.lineWidth = 1.05;
    ctx.lineJoin = "round";
    ctx.stroke();
    ctx.restore();

    // 6. Main Translucent Liquid-Crystal Aero-Dart Body
    traceDartBody(ctx, st);
    const bodyGrad = ctx.createLinearGradient(10, 10, 52, 52);
    bodyGrad.addColorStop(0.0, hexToRgba(tints.core0, 0.94));
    bodyGrad.addColorStop(0.26, hexToRgba(tints.core1, 0.86));
    bodyGrad.addColorStop(0.66, hexToRgba(tints.core2, 0.86));
    bodyGrad.addColorStop(1.0, hexToRgba(tints.rim2, 0.92));
    ctx.fillStyle = bodyGrad;
    ctx.fill();

    // 7. Rich Internal Prismatic Fluid Refraction Facets (clipped cleanly inside dart body)
    ctx.save();
    traceDartBody(ctx, st);
    ctx.clip();

    const midSpine = dartPt(25.2, st.keelShiftW);
    const aftSpine = dartPt(41.2, st.keelShiftW * 0.5);

    // Light-catching left/upper-left sunlit bevel facet vs cooler right refractive flank
    // (responds subtly to turnBias so banking tilts the light across the crystal!)
    const lightBias = Math.max(-0.22, Math.min(0.22, st.effectiveTurn * 0.18));

    // Left sunlit crystal facet (nose -> lTip -> lNotch -> midSpine)
    ctx.beginPath();
    ctx.moveTo(st.nose.x, st.nose.y);
    ctx.lineTo(st.lTip.x, st.lTip.y);
    ctx.lineTo(st.lNotch.x, st.lNotch.y);
    ctx.lineTo(midSpine.x, midSpine.y);
    ctx.closePath();
    const lfGrad = ctx.createLinearGradient(st.nose.x, st.nose.y, st.lTip.x, st.lTip.y);
    lfGrad.addColorStop(0, `rgba(255, 255, 255, ${(0.44 + lightBias * 0.5).toFixed(3)})`);
    lfGrad.addColorStop(0.48, hexToRgba(tints.core0, 0.24));
    lfGrad.addColorStop(1, hexToRgba(tints.core1, 0.16));
    ctx.fillStyle = lfGrad;
    ctx.fill();

    // Cooler right refractive facet (nose -> rTip -> rNotch -> midSpine)
    ctx.beginPath();
    ctx.moveTo(st.nose.x, st.nose.y);
    ctx.lineTo(st.rTip.x, st.rTip.y);
    ctx.lineTo(st.rNotch.x, st.rNotch.y);
    ctx.lineTo(midSpine.x, midSpine.y);
    ctx.closePath();
    const rfGrad = ctx.createLinearGradient(st.nose.x, st.nose.y, st.rTip.x, st.rTip.y);
    rfGrad.addColorStop(0, hexToRgba(tints.core1, 0.18 - lightBias * 0.3));
    rfGrad.addColorStop(0.52, hexToRgba(tints.core2, 0.34));
    rfGrad.addColorStop(1, hexToRgba(tints.core3, 0.42));
    ctx.fillStyle = rfGrad;
    ctx.fill();

    // Inner prism chevron facet converging into the tail stabilizers
    ctx.beginPath();
    ctx.moveTo(midSpine.x, midSpine.y);
    ctx.lineTo(st.rFin.x, st.rFin.y);
    ctx.lineTo(aftSpine.x, aftSpine.y);
    ctx.lineTo(st.lFin.x, st.lFin.y);
    ctx.closePath();
    const cfGrad = ctx.createLinearGradient(midSpine.x, midSpine.y, st.tailSocket.x, st.tailSocket.y);
    cfGrad.addColorStop(0, "rgba(255, 255, 255, 0.26)");
    cfGrad.addColorStop(0.6, hexToRgba(tints.rim2, 0.32));
    cfGrad.addColorStop(1, hexToRgba(tints.ventral2, 0.42));
    ctx.fillStyle = cfGrad;
    ctx.fill();

    // Crisp internal crystal facet crease lines
    ctx.strokeStyle = "rgba(255, 255, 255, 0.42)";
    ctx.lineWidth = 0.85;
    ctx.lineCap = "round";
    ctx.beginPath();
    ctx.moveTo(midSpine.x, midSpine.y);
    ctx.lineTo(st.rTip.x - 1.8, st.rTip.y + 1.0);
    ctx.moveTo(midSpine.x, midSpine.y);
    ctx.lineTo(st.lTip.x + 1.0, st.lTip.y - 1.8);
    ctx.moveTo(midSpine.x, midSpine.y);
    ctx.lineTo(st.rNotch.x, st.rNotch.y);
    ctx.moveTo(midSpine.x, midSpine.y);
    ctx.lineTo(st.lNotch.x, st.lNotch.y);
    ctx.moveTo(aftSpine.x, aftSpine.y);
    ctx.lineTo(st.rFin.x - 1.2, st.rFin.y + 0.6);
    ctx.moveTo(aftSpine.x, aftSpine.y);
    ctx.lineTo(st.lFin.x + 0.6, st.lFin.y - 1.2);
    ctx.stroke();

    // Sliding phase-driven specular sheen gliding across the beveled crystal dart facets
    const slideT = wrap01(st.phase * 0.85);
    const slidePos = dartPt(8.0 + slideT * 38.0, -3.5 + st.effectiveTurn * 2.5);
    const slideAlpha = Math.sin(slideT * Math.PI) * 0.42;
    if (slideAlpha > 0.02) {
      ctx.save();
      ctx.translate(slidePos.x, slidePos.y);
      ctx.rotate((-45 * Math.PI) / 180);
      const sg = ctx.createLinearGradient(-22, -4, 22, 4);
      sg.addColorStop(0, "rgba(255, 255, 255, 0)");
      sg.addColorStop(0.5, `rgba(255, 255, 255, ${slideAlpha.toFixed(3)})`);
      sg.addColorStop(1, "rgba(255, 255, 255, 0)");
      ctx.fillStyle = sg;
      ctx.fillRect(-24, -3.2, 48, 6.4);
      ctx.restore();
    }

    // Persistent glossy upper-left leading edge meniscus highlight
    const sheenX = 21.5 + st.effectiveTurn * 1.4;
    const sheenY = 24.5 - st.effectiveTurn * 1.2;
    ctx.save();
    ctx.translate(sheenX, sheenY);
    ctx.rotate((-58 * Math.PI) / 180);
    ctx.fillStyle = "rgba(255, 255, 255, 0.38)";
    ctx.beginPath();
    ctx.ellipse(0, 0, 10.6, 2.5, 0, 0, TAU);
    ctx.fill();
    ctx.restore();

    ctx.restore(); // end dart clip

    // 8. Crisp Double-Rim White + Prismatic Specular Edge
    // Pass A: Prismatic outer rim
    traceDartBody(ctx, st);
    const rimGrad = ctx.createLinearGradient(10, 10, 54, 54);
    rimGrad.addColorStop(0, hexToRgba(tints.rim0, 0.98));
    rimGrad.addColorStop(0.45, hexToRgba(tints.rim1, 0.88));
    rimGrad.addColorStop(1, hexToRgba(tints.rim2, 0.96));
    ctx.strokeStyle = rimGrad;
    ctx.lineWidth = 1.75;
    ctx.lineJoin = "round";
    ctx.stroke();

    // Pass B: Razor-sharp crisp white specular leading-edge bevel highlight
    ctx.save();
    ctx.lineCap = "round";
    ctx.lineJoin = "round";
    ctx.beginPath();
    ctx.moveTo(st.lTip.x, st.lTip.y);
    ctx.quadraticCurveTo(st.lLeadC.x, st.lLeadC.y, st.nose.x + 0.1, st.nose.y + 1.4);
    ctx.quadraticCurveTo(st.nose.x - 0.9, st.nose.y - 0.9, st.nose.x + 1.4, st.nose.y + 0.1);
    ctx.quadraticCurveTo(st.rLeadC.x, st.rLeadC.y, st.rTip.x, st.rTip.y);
    ctx.strokeStyle = "rgba(255, 255, 255, 0.82)";
    ctx.lineWidth = 0.78;
    ctx.stroke();
    ctx.restore();

    // Luminous central keel ridge + traveling energy pulse
    ctx.save();
    ctx.lineCap = "round";
    ctx.beginPath();
    ctx.moveTo(13.5, 13.5);
    ctx.quadraticCurveTo(midSpine.x, midSpine.y, st.tailSocket.x - 1.0, st.tailSocket.y - 1.0);
    ctx.strokeStyle = hexToRgba(tints.spine, 0.30);
    ctx.lineWidth = 3.6;
    ctx.stroke();
    ctx.strokeStyle = hexToRgba(tints.spine, 0.92);
    ctx.lineWidth = 1.45;
    ctx.stroke();

    const pulseT = wrap01(st.phase * 1.55);
    const omT = 1 - pulseT;
    const pEndX = st.tailSocket.x - 1.0;
    const pEndY = st.tailSocket.y - 1.0;
    const px = omT * omT * 13.5 + 2 * omT * pulseT * midSpine.x + pulseT * pulseT * pEndX;
    const py = omT * omT * 13.5 + 2 * omT * pulseT * midSpine.y + pulseT * pulseT * pEndY;
    const pAlpha = (1 - pulseT * 0.55) * 0.92;
    const pg = ctx.createRadialGradient(px, py, 0.3, px, py, 4.6);
    pg.addColorStop(0, `rgba(255, 255, 255, ${pAlpha.toFixed(3)})`);
    pg.addColorStop(0.45, hexToRgba(tints.spine, pAlpha * 0.44));
    pg.addColorStop(1, hexToRgba(tints.spine, 0));
    ctx.fillStyle = pg;
    ctx.beginPath();
    ctx.arc(px, py, 4.6, 0, TAU);
    ctx.fill();
    ctx.restore();

    // 9. Gently Rotating & Twinkling 4-Point Gemini Starlight Jewel at the Nose (10.5, 10.5)
    const twinkle = 0.5 + 0.5 * Math.sin(st.a * 2.0);
    const starPulse = 0.96 + twinkle * 0.20 + (mode === "dive" ? 0.16 : 0.0);
    const starRot = Math.sin(st.a * 0.5) * 0.22; // gentle ~12.6 deg sinusoidal rotation
    const starOuter = 5.0 * starPulse;
    const starInner = 1.2 * starPulse;

    const halo = ctx.createRadialGradient(10.5, 10.5, 0.4, 10.5, 10.5, 8.0 * starPulse);
    halo.addColorStop(0, "rgba(255, 255, 255, 0.95)");
    halo.addColorStop(0.36, hexToRgba(tints.caustic, 0.50));
    halo.addColorStop(1, hexToRgba(tints.caustic, 0));
    ctx.fillStyle = halo;
    ctx.beginPath();
    ctx.arc(10.5, 10.5, 8.0 * starPulse, 0, TAU);
    ctx.fill();

    ctx.save();
    ctx.translate(10.5, 10.5);
    ctx.rotate(starRot);
    // Secondary diagonal diamond cross-glint twinkling out of phase
    const diagScale = 0.58 + (1 - twinkle) * 0.35;
    ctx.save();
    ctx.rotate(Math.PI * 0.25);
    traceFourPointStar(ctx, 0, 0, 2.7 * diagScale, 0.55 * diagScale);
    ctx.fillStyle = hexToRgba(tints.rim1, 0.72);
    ctx.fill();
    ctx.restore();

    // Primary crisp 4-point Gemini starlight jewel
    traceFourPointStar(ctx, 0, 0, starOuter, starInner);
    ctx.fillStyle = "#FFFFFF";
    ctx.fill();
    ctx.strokeStyle = hexToRgba(tints.rim1, 0.80);
    ctx.lineWidth = 0.6;
    ctx.stroke();
    ctx.restore();

    // Secondary crisp crystal glint nested inside the nose facet (twinkling softly)
    const glintPulse = 0.82 + (1 - twinkle) * 0.28;
    traceFourPointStar(ctx, 17.0, 17.0, 2.3 * glintPulse, 0.62 * glintPulse);
    ctx.fillStyle = `rgba(255, 255, 255, ${(0.68 + (1 - twinkle) * 0.26).toFixed(3)})`;
    ctx.fill();

    // 10. Mode Over-FX
    if (mode === "sonar") {
      drawSonarOverArcs(ctx, st, pal);
    } else if (mode === "done") {
      drawDoneSealAndSparkles(ctx, st, pal);
    }

    ctx.restore();
    return { state: st, pose };
  }

  const skin = {
    id: "aero_dart",
    name: "Aero-Dart",
    shortName: "Aero-Dart",
    computePose,
    drawWakeAndRipples,
    drawCanvas,
  };

  if (typeof window !== "undefined") {
    window.SpacediveSkins = window.SpacediveSkins || {};
    window.SpacediveSkins.aero_dart = skin;
  } else if (globalScope && typeof globalScope === "object") {
    globalScope.SpacediveSkins = globalScope.SpacediveSkins || {};
    globalScope.SpacediveSkins.aero_dart = skin;
  }

  if (typeof module !== "undefined" && module.exports) {
    module.exports = skin;
  }
})(typeof globalThis !== "undefined" ? globalThis : this);
