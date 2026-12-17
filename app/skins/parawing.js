"use strict";

/**
 * Spacedive — Concept 5: Liquid Crystal Delta Para-Wing Glider (Liquid Gemini)
 * 120Hz Zero-Filter Canvas2D Cursor Mascot Skin.
 *
 * - 64x64 local coordinate space around PIVOT (28, 28), nose at (10, 10)
 * - Sculptural folded stealth para-wing / origami glider in beveled liquid-glass facets
 * - Alive thermal-soaring idle hover, gentle gliding roll sway, twinkling 4-point Gemini nose starlight
 * - High-contrast Liquid Gemini facets: bright pearlescent upper-left wing, deeper iridescent right wing,
 *   frosted luminous central keel ridge, double-layer white specular leading edges, translucent under-wing depth
 * - Dynamic aerodynamic banking: delta tuck + elongated braided twin wingtip vortex ribbons (fluidLoad > 0.25),
 *   asymmetric roll banking (turnBias), dual-ring aerodynamic airburst flare on click ripple
 * - Full 6-mode support: idle, dive, sonar, hold, done, error
 * - ZERO per-frame ctx.filter (one-time pre-baked offscreen floor shadow sprite)
 */

(function initParawingSkin() {
  const _eng =
    (typeof window !== "undefined" && window.PelagicEngine) ||
    (typeof require === "function"
      ? (() => {
          try {
            return require("../physics.js");
          } catch {
            return null;
          }
        })()
      : null);

  const TAU = (_eng && _eng.TAU) || Math.PI * 2;
  const S45 = 0.70710678;
  const PIVOT_X = (_eng && _eng.PIVOT_X) ?? 28.0;
  const PIVOT_Y = (_eng && _eng.PIVOT_Y) ?? 28.0;

  function wrap01(v) {
    if (_eng && _eng.wrap01) return _eng.wrap01(v);
    return ((v % 1) + 1) % 1;
  }

  function hexToRgba(hex, alpha) {
    if (_eng && _eng.hexToRgba) return _eng.hexToRgba(hex, alpha);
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

  function localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg) {
    if (_eng && _eng.localToWorldPoint) {
      return _eng.localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg);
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

  function getPalette(colorId) {
    if (_eng && _eng.getMantaPalette) return _eng.getMantaPalette(colorId);
    return {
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
  }

  /**
   * Convert body-frame (aft, lateral) coordinates relative to nose (10, 10)
   * into 64x64 local canvas coordinates.
   * +aft moves diagonally bottom-right (+S45, +S45);
   * +lat moves toward the right wing (+S45, -S45).
   */
  function bodyPt(aft, lat) {
    return {
      x: 10.0 + S45 * (aft + lat),
      y: 10.0 + S45 * (aft - lat),
    };
  }

  function computeParawingState(opts) {
    const o = opts || {};
    const phase = wrap01(o.phase || 0);
    const a = phase * TAU;
    const amp = o.flapAmp ?? 1.0;
    const alt = o.alt ?? 1.0;
    const boost = Math.max(0, Math.min(2.2, o.fluidLoad || 0));
    const turn = Math.max(-0.9, Math.min(0.9, o.turnBias || 0));
    const mode = o.mode || "idle";
    const maxShadowOp = o.maxShadowOp ?? 0.26;

    const isIdle = mode === "idle";
    const isDive = mode === "dive";
    const isHold = mode === "hold";

    // Idle thermal-soaring weight (smoothly fades out as fluidLoad rises)
    const idleWeight = isIdle ? Math.max(0, 1.0 - boost * 1.45) : 0;

    // Aerodynamic trim: sleek swept-back delta tuck in dive / fast flight (>0.25), flare in hold
    const activeBoost = Math.max(0, boost - 0.12);
    const speedTuck = Math.min(1.15, activeBoost * 0.68) + (isDive ? 0.58 : 0);
    const airBrakeFlare = isHold ? 1.0 : 0.0;

    // Graceful thermal-soaring wingtip breathe/flex & gentle gliding roll sway
    const soarWave = Math.sin(a) * amp;
    const tipWave = Math.sin(a - 0.58) * amp;
    const idleGlideSway = Math.sin(a + 0.45) * 0.15 * amp * idleWeight;
    const bankRoll = Math.max(-1.0, Math.min(1.0, turn + idleGlideSway));

    // Wing span & sweep (symmetric breathe in idle, differential roll banking on turns)
    const idleBreatheSpan = soarWave * (1.35 + idleWeight * 0.55);
    const baseSpan = 24.8 - speedTuck * 4.5 + airBrakeFlare * 3.9 + idleBreatheSpan;
    const spanR = baseSpan * (1.0 - bankRoll * 0.22);
    const spanL = baseSpan * (1.0 + bankRoll * 0.22);

    const baseTipAft = 39.2 + speedTuck * 5.6 - airBrakeFlare * 3.4 + tipWave * (1.25 + idleWeight * 0.45);
    const tipAftR = baseTipAft + bankRoll * 2.8;
    const tipAftL = baseTipAft - bankRoll * 2.8;

    // Subtle keel shift under aerodynamic roll banking
    const keelLat = -bankRoll * 2.35;

    // Key sculptural vertices in 64x64 local space
    const nose = { x: 10.0, y: 10.0 };

    // Leading-edge mid shoulders (sleek stealth bevel curvature)
    const rLeadShoulder = bodyPt(21.2 + speedTuck * 2.0 - airBrakeFlare * 1.0, spanR * 0.56);
    const lLeadShoulder = bodyPt(21.2 + speedTuck * 2.0 - airBrakeFlare * 1.0, -spanL * 0.56);

    // Outer beveled wingtips
    const rTip = bodyPt(tipAftR, spanR);
    const lTip = bodyPt(tipAftL, -spanL);

    // Stepped outer trailing bevel corners (gives folded liquid-glass slab thickness)
    const rBevelOut = bodyPt(tipAftR + 4.9, spanR * 0.71);
    const lBevelOut = bodyPt(tipAftL + 4.9, -spanL * 0.71);

    // Inner wing fold creases (separating outer wing facet from frosted inner V-trough)
    const rCreaseMid = bodyPt(25.4 + speedTuck * 1.3, spanR * 0.34 + keelLat * 0.35);
    const lCreaseMid = bodyPt(25.4 + speedTuck * 1.3, -spanL * 0.34 + keelLat * 0.35);

    const rNotch = bodyPt(38.4 + speedTuck * 2.5 - airBrakeFlare * 1.6, spanR * 0.35 + keelLat * 0.42);
    const lNotch = bodyPt(38.4 + speedTuck * 2.5 - airBrakeFlare * 1.6, -spanL * 0.35 + keelLat * 0.42);

    // Central keel spine & trailing origami tail fin
    const keelMid = bodyPt(26.2, keelLat * 0.55);
    const keelTail = bodyPt(47.2 + speedTuck * 2.8 - airBrakeFlare * 2.2, keelLat * 0.95);
    const ventralTail = bodyPt(51.0 + speedTuck * 3.0 - airBrakeFlare * 2.0, keelLat * 1.15);

    // Inner ventral fin roots (under-wing glass depth)
    const rVentralCorner = bodyPt(43.6 + speedTuck * 2.1, spanR * 0.24 + keelLat * 0.5);
    const lVentralCorner = bodyPt(43.6 + speedTuck * 2.1, -spanL * 0.24 + keelLat * 0.5);

    // Wingtip vortex ribbon roots (anchored on trailing edges)
    const rRibbonRoot = bodyPt(tipAftR + 2.5, spanR * 0.58);
    const lRibbonRoot = bodyPt(tipAftL + 2.5, -spanL * 0.58);

    // Altitude & floor shadow projection (matching PelagicEngine physics)
    const thermalLift = Math.sin(a) * 1.65 * amp * idleWeight;
    const tFar = Math.max(0, Math.min(1, (alt - 0.28) / 1.12));
    const shDx = 9.5 + tFar * 14.5 + thermalLift * 0.55;
    const shDy = 15.5 + tFar * 19.5 + thermalLift * 0.85;
    const lenScale = 1.12 - tFar * 0.54 + speedTuck * 0.06;
    const widthScale = 1.32 - tFar * 0.94 + airBrakeFlare * 0.12 - thermalLift * 0.025;
    const umbraOp = maxShadowOp * (1.0 - tFar * 0.66) * (1.0 - thermalLift * 0.04);
    const causticOp = maxShadowOp * 0.44 * (1.0 - tFar * 0.72);

    // Smooth thermal-soaring hover + speed surge lift
    const surgeFwd = (soarWave * 0.5 + speedTuck * 1.15) * (isHold ? -0.35 : 1.0);
    const swayLateral = Math.cos(a) * 0.75 * amp * idleWeight;
    const liftX = -tFar * 2.4 - surgeFwd * 0.55 + swayLateral * S45;
    const liftY = -1.4 - tFar * 8.2 - surgeFwd * 0.55 - thermalLift + (isHold ? 1.2 : 0) - swayLateral * S45;

    return {
      phase,
      a,
      amp,
      boost,
      turn,
      bankRoll,
      idleWeight,
      mode,
      speedTuck,
      airBrakeFlare,
      soarWave,
      tipWave,
      nose,
      rLeadShoulder,
      lLeadShoulder,
      rTip,
      lTip,
      rBevelOut,
      lBevelOut,
      rCreaseMid,
      lCreaseMid,
      rNotch,
      lNotch,
      keelMid,
      keelTail,
      ventralTail,
      rVentralCorner,
      lVentralCorner,
      rRibbonRoot,
      lRibbonRoot,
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

  function computeWorldPose(st, x, y, unitScale, headingDeg) {
    return {
      nose: localToWorldPoint(10.0, 10.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      tail: localToWorldPoint(st.ventralTail.x, st.ventralTail.y, st.liftX, st.liftY, x, y, unitScale, headingDeg),
      center: localToWorldPoint(31.0, 31.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    };
  }

  function computePose(opts) {
    const o = opts || {};
    const st = computeParawingState(o);
    return computeWorldPose(st, o.x ?? 0, o.y ?? 0, o.unitScale ?? 0.60, o.headingDeg ?? 0);
  }

  // One-time offscreen pre-baked soft floor shadow sprite (ZERO per-frame ctx.filter!)
  let _cachedShadowSprite = null;
  let _sonarConePath2D = null;

  function traceGliderSilhouette(c, st) {
    c.beginPath();
    c.moveTo(st.nose.x, st.nose.y);
    c.quadraticCurveTo(st.rLeadShoulder.x, st.rLeadShoulder.y, st.rTip.x, st.rTip.y);
    c.lineTo(st.rBevelOut.x, st.rBevelOut.y);
    c.lineTo(st.rNotch.x, st.rNotch.y);
    c.lineTo(st.ventralTail.x, st.ventralTail.y);
    c.lineTo(st.lNotch.x, st.lNotch.y);
    c.lineTo(st.lBevelOut.x, st.lBevelOut.y);
    c.lineTo(st.lTip.x, st.lTip.y);
    c.quadraticCurveTo(st.lLeadShoulder.x, st.lLeadShoulder.y, st.nose.x, st.nose.y);
    c.closePath();
  }

  function ensureShadowSprite() {
    if (_cachedShadowSprite || typeof document === "undefined") return _cachedShadowSprite;
    try {
      const cv = document.createElement("canvas");
      cv.width = 160;
      cv.height = 160;
      const c = cv.getContext("2d");
      const st = computeParawingState({ phase: 0.25, flapAmp: 0.5, fluidLoad: 0.1, turnBias: 0 });
      c.save();
      c.translate(42, 42);
      // One-time startup bake of soft Gaussian umbra silhouette (never executed per frame!)
      c.filter = "blur(7.5px)";
      c.fillStyle = "#000514";
      traceGliderSilhouette(c, st);
      c.fill();
      c.restore();
      _cachedShadowSprite = cv;
    } catch {}
    return _cachedShadowSprite;
  }

  /**
   * Resolve glass color tokens for active mode (idle/dive/sonar/done vs hold/error).
   */
  function resolveGlassColors(pal, mode) {
    if (mode === "hold") {
      return {
        c0: "#FFFBEB",
        c1: "#FDE68A",
        c2: "#F59E0B",
        c3: "#78350F",
        v0: "#FCD34D",
        v1: "#D97706",
        v2: "#78350F",
        rim0: "#FFFFFF",
        rim1: "#FEF08A",
        rim2: "#F59E0B",
        starGlow: "#FDE68A",
        ribbon0: "#FEF08A",
        ribbon1: "#F59E0B",
        caustic: "#FBBF24",
      };
    }
    if (mode === "error") {
      return {
        c0: "#FFF1F2",
        c1: "#FDA4AF",
        c2: "#E11D48",
        c3: "#4C0519",
        v0: "#FB7185",
        v1: "#BE123C",
        v2: "#4C0519",
        rim0: "#FFFFFF",
        rim1: "#FECDD3",
        rim2: "#F43F5E",
        starGlow: "#FDA4AF",
        ribbon0: "#FECDD3",
        ribbon1: "#F43F5E",
        caustic: "#FB7185",
      };
    }
    return {
      c0: pal.core[0],
      c1: pal.core[1],
      c2: pal.core[2],
      c3: pal.core[3],
      v0: pal.ventral[0],
      v1: pal.ventral[1],
      v2: pal.ventral[2],
      rim0: pal.rim[0],
      rim1: pal.rim[1],
      rim2: pal.rim[2],
      starGlow: pal.spine || pal.core[1],
      ribbon0: pal.rim[1] || pal.core[1],
      ribbon1: pal.rim[2] || pal.wake[0],
      caustic: pal.caustic || pal.core[1],
    };
  }

  /**
   * Draw delicate braided liquid-glass wingtip air-vortex ribbons trailing off both sides.
   * Elongates and intensifies gracefully when fluidLoad > 0.25 or in dive mode.
   */
  function drawWingtipRibbons(ctx, st, col) {
    const isDive = st.mode === "dive";
    const fastEnergy = Math.max(0, Math.min(1.0, (st.boost - 0.25) / 0.85));
    const energy = Math.min(1.0, 0.24 + fastEnergy * 0.56 + (isDive ? 0.45 : 0));
    const len = 13.5 + energy * 18.5;
    const baseAlpha = 0.24 + energy * 0.56;

    const sides = [
      { root: st.rRibbonRoot, sign: 1, phaseOff: 0.0 },
      { root: st.lRibbonRoot, sign: -1, phaseOff: 1.9 },
    ];

    for (let s = 0; s < sides.length; s++) {
      const { root, sign, phaseOff } = sides[s];
      const freq = 1.6 + energy * 0.7;
      const w1 = Math.sin(st.a * freq + phaseOff) * (2.4 + energy * 1.9);
      const w2 = Math.cos(st.a * freq + phaseOff - 0.85) * (3.2 + energy * 2.2);

      // Primary braided glass ribbon flowing aft along (+S45, +S45)
      const p1x = root.x + S45 * (len * 0.35) + S45 * (w1 * sign);
      const p1y = root.y + S45 * (len * 0.35) - S45 * (w1 * sign);
      const p2x = root.x + S45 * (len * 0.72) + S45 * (w2 * -sign);
      const p2y = root.y + S45 * (len * 0.72) - S45 * (w2 * -sign);
      const endX = root.x + S45 * len + S45 * ((w1 * 0.65 - st.bankRoll * 3.4) * sign);
      const endY = root.y + S45 * len - S45 * ((w1 * 0.65 - st.bankRoll * 3.4) * sign);

      const rg = ctx.createLinearGradient(root.x, root.y, endX, endY);
      rg.addColorStop(0, hexToRgba(col.ribbon0, baseAlpha * 0.94));
      rg.addColorStop(0.45, hexToRgba(col.ribbon1, baseAlpha * 0.72));
      rg.addColorStop(1, hexToRgba(col.ribbon1, 0));

      ctx.save();
      ctx.lineCap = "round";

      // Translucent chromatic ribbon wash
      ctx.beginPath();
      ctx.moveTo(root.x, root.y);
      ctx.bezierCurveTo(p1x, p1y, p2x, p2y, endX, endY);
      ctx.strokeStyle = rg;
      ctx.lineWidth = 2.5 + energy * 1.45;
      ctx.stroke();

      // Intertwining pearlescent crystal vortex filament (counter-phase helix)
      const q1x = root.x + S45 * (len * 0.33) - S45 * (w1 * 0.85 * sign);
      const q1y = root.y + S45 * (len * 0.33) + S45 * (w1 * 0.85 * sign);
      const q2x = root.x + S45 * (len * 0.68) + S45 * (w2 * 0.75 * sign);
      const q2y = root.y + S45 * (len * 0.68) - S45 * (w2 * 0.75 * sign);

      const fg = ctx.createLinearGradient(root.x, root.y, endX, endY);
      fg.addColorStop(0, `rgba(255, 255, 255, ${(baseAlpha * 0.90).toFixed(3)})`);
      fg.addColorStop(0.55, hexToRgba(col.ribbon0, baseAlpha * 0.56));
      fg.addColorStop(1, hexToRgba(col.ribbon0, 0));

      ctx.beginPath();
      ctx.moveTo(root.x, root.y);
      ctx.bezierCurveTo(q1x, q1y, q2x, q2y, endX, endY);
      ctx.strokeStyle = fg;
      ctx.lineWidth = 1.05 + energy * 0.25;
      ctx.stroke();

      ctx.restore();
    }
  }

  /**
   * Draw twinkling 4-point Gemini starlight accent at the leading nose apex (11, 11).
   */
  function drawGeminiNoseStar(ctx, st, col) {
    const sx = 11.0;
    const sy = 11.0;
    const isDive = st.mode === "dive";
    // Organic dual-harmonic twinkle so idle starlight feels alive & crystalline
    const twinkle = Math.sin(st.a * 2.0) * 0.14 + Math.cos(st.a * 3.0 + 0.6) * 0.06;
    const pulse = 1.0 + twinkle + Math.min(0.48, st.boost * 0.26) + (isDive ? 0.30 : 0);
    const outerR = 7.6 * pulse;
    const waist = 1.12 * pulse;
    const gentleRot = Math.sin(st.a) * 0.085;

    ctx.save();
    ctx.translate(sx, sy);

    // 1. Soft analytical radial prism halo (zero ctx.filter)
    const halo = ctx.createRadialGradient(0, 0, 0.3, 0, 0, outerR * 1.55);
    halo.addColorStop(0, "rgba(255, 255, 255, 0.98)");
    halo.addColorStop(0.24, hexToRgba(col.starGlow, 0.60));
    halo.addColorStop(0.62, hexToRgba(col.rim2, 0.18));
    halo.addColorStop(1, hexToRgba(col.rim2, 0));
    ctx.fillStyle = halo;
    ctx.beginPath();
    ctx.arc(0, 0, outerR * 1.55, 0, TAU);
    ctx.fill();

    // 2. Primary crisp 4-point Gemini concave star
    ctx.save();
    ctx.rotate(gentleRot);
    ctx.fillStyle = "#FFFFFF";
    ctx.beginPath();
    ctx.moveTo(0, -outerR);
    ctx.quadraticCurveTo(waist * 0.42, -waist * 0.42, outerR, 0);
    ctx.quadraticCurveTo(waist * 0.42, waist * 0.42, 0, outerR);
    ctx.quadraticCurveTo(-waist * 0.42, waist * 0.42, -outerR, 0);
    ctx.quadraticCurveTo(-waist * 0.42, -waist * 0.42, 0, -outerR);
    ctx.closePath();
    ctx.fill();
    ctx.restore();

    // 3. Counter-breathing diagonal secondary micro-flare
    const subPulse = 1.0 - Math.sin(st.a * 2.0) * 0.16;
    const subR = outerR * 0.44 * subPulse;
    ctx.rotate(Math.PI * 0.25 - gentleRot * 1.4);
    ctx.fillStyle = hexToRgba(col.c0, 0.84);
    ctx.beginPath();
    ctx.moveTo(0, -subR);
    ctx.quadraticCurveTo(0.32, -0.32, subR, 0);
    ctx.quadraticCurveTo(0.32, 0.32, 0, subR);
    ctx.quadraticCurveTo(-0.32, 0.32, -subR, 0);
    ctx.quadraticCurveTo(-0.32, -0.32, 0, -subR);
    ctx.closePath();
    ctx.fill();

    ctx.restore();
  }

  /**
   * Custom dual-strand aerodynamic vortex wake + crisp dual-ring aerodynamic airburst flare on click ripple.
   */
  function drawWakeAndRipples(ctx, livePts, ripple, now, colorId) {
    if (!ctx) return;
    const pal = getPalette(colorId);

    // 1. Dual-strand aerodynamic vortex wake
    if (Array.isArray(livePts) && livePts.length >= 2) {
      const oldest = livePts[0];
      const newest = livePts[livePts.length - 1];
      if (Math.hypot(newest.x - oldest.x, newest.y - oldest.y) > 0.5) {
        const n = livePts.length;
        const leftStrand = new Array(n);
        const rightStrand = new Array(n);
        const phaseShift = (now || 0) * 6.0;

        for (let i = 0; i < n; i++) {
          const prev = livePts[Math.max(0, i - 1)];
          const next = livePts[Math.min(n - 1, i + 1)];
          const dx = next.x - prev.x;
          const dy = next.y - prev.y;
          const mag = Math.hypot(dx, dy) || 1;
          const nx = -dy / mag;
          const ny = dx / mag;

          const t = i / (n - 1); // 0 = oldest, 1 = newest (tail)
          const sep = (1.5 + (1 - t) * 4.4) * (0.70 + 0.30 * Math.sin(t * 7.8 - phaseShift));
          leftStrand[i] = { x: livePts[i].x + nx * sep, y: livePts[i].y + ny * sep };
          rightStrand[i] = { x: livePts[i].x - nx * sep, y: livePts[i].y - ny * sep };
        }

        const traceSmooth = (pts) => {
          ctx.beginPath();
          ctx.moveTo(pts[0].x, pts[0].y);
          if (pts.length === 2) {
            ctx.lineTo(pts[1].x, pts[1].y);
          } else {
            for (let i = 1; i < pts.length - 1; i++) {
              const mx = (pts[i].x + pts[i + 1].x) * 0.5;
              const my = (pts[i].y + pts[i + 1].y) * 0.5;
              ctx.quadraticCurveTo(pts[i].x, pts[i].y, mx, my);
            }
            ctx.lineTo(pts[pts.length - 1].x, pts[pts.length - 1].y);
          }
        };

        ctx.save();
        ctx.lineCap = "round";
        ctx.lineJoin = "round";

        const wg1 = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
        wg1.addColorStop(0, hexToRgba(pal.wake[0], 0));
        wg1.addColorStop(0.48, hexToRgba(pal.wake[1], 0.58));
        wg1.addColorStop(1, hexToRgba(pal.wake[2], 0.94));

        const wg2 = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
        wg2.addColorStop(0, hexToRgba(pal.wake[0], 0));
        wg2.addColorStop(0.5, hexToRgba(pal.rim[2] || pal.wake[0], 0.52));
        wg2.addColorStop(1, hexToRgba("#FFFFFF", 0.86));

        // Strand A (soft prismatic glow + crisp crystal filament)
        traceSmooth(leftStrand);
        ctx.strokeStyle = wg1;
        ctx.globalAlpha = 0.22;
        ctx.lineWidth = 5.4;
        ctx.stroke();
        ctx.globalAlpha = 0.90;
        ctx.lineWidth = 1.65;
        ctx.stroke();

        // Strand B (soft prismatic glow + crisp pearlescent filament)
        traceSmooth(rightStrand);
        ctx.strokeStyle = wg2;
        ctx.globalAlpha = 0.18;
        ctx.lineWidth = 4.6;
        ctx.stroke();
        ctx.globalAlpha = 0.84;
        ctx.lineWidth = 1.45;
        ctx.stroke();

        ctx.restore();
      }
    }

    // 2. Crisp dual-ring aerodynamic airburst flare on click ripple
    if (ripple) {
      const k = (now - ripple.start) / 0.50;
      if (k >= 0 && k < 1) {
        const ease = 1 - Math.pow(1 - k, 2.75);
        const rad = 6.5 + ease * 31.0;
        const op = (1 - k) * 0.90;

        ctx.save();
        ctx.translate(ripple.x, ripple.y);

        // Initial crisp airburst flash halo (fades rapidly in first 35%)
        if (k < 0.35) {
          const flashOp = (1 - k / 0.35) * 0.42;
          const fg = ctx.createRadialGradient(0, 0, 0.5, 0, 0, rad * 0.85);
          fg.addColorStop(0, `rgba(255, 255, 255, ${flashOp.toFixed(3)})`);
          fg.addColorStop(0.5, hexToRgba(pal.ripple[0], flashOp * 0.55));
          fg.addColorStop(1, hexToRgba(pal.ripple[0], 0));
          ctx.fillStyle = fg;
          ctx.beginPath();
          ctx.arc(0, 0, rad * 0.85, 0, TAU);
          ctx.fill();
        }

        // Outer primary aerodynamic shock-ring
        ctx.beginPath();
        ctx.arc(0, 0, rad, 0, TAU);
        ctx.strokeStyle = hexToRgba(pal.ripple[0], op * 0.32);
        ctx.lineWidth = Math.max(0.8, 4.0 - k * 2.6);
        ctx.stroke();
        ctx.strokeStyle = hexToRgba(pal.ripple[0], op);
        ctx.lineWidth = Math.max(0.5, 2.0 - k * 1.35);
        ctx.stroke();

        // Inner pearlescent Mach compression ring
        ctx.beginPath();
        ctx.arc(0, 0, rad * 0.64, 0, TAU);
        ctx.strokeStyle = hexToRgba("#FFFFFF", op * 0.82);
        ctx.lineWidth = Math.max(0.45, 1.3 - k * 0.75);
        ctx.stroke();

        // 4 subtle aerodynamic slipstream ticks radiating on the diagonals
        const tickIn = rad * 0.80;
        const tickOut = rad + 5.2 * (1 - k);
        ctx.strokeStyle = hexToRgba(pal.ripple[1] || pal.ripple[0], op * 0.84);
        ctx.lineWidth = 1.2;
        ctx.lineCap = "round";
        ctx.beginPath();
        for (let i = 0; i < 4; i++) {
          const ang = i * (Math.PI * 0.5) + Math.PI * 0.25;
          const ca = Math.cos(ang);
          const sa = Math.sin(ang);
          ctx.moveTo(ca * tickIn, sa * tickIn);
          ctx.lineTo(ca * tickOut, sa * tickOut);
        }
        ctx.stroke();

        ctx.restore();
      }
    }
  }

  const WIND_MOTE_SPECS = [
    { bx: 52, by: 21, br: 2.5, off: 0.0 },
    { bx: 19, by: 51, br: 2.2, off: 0.33 },
    { bx: 49, by: 49, br: 1.9, off: 0.66 },
  ];

  function drawCanvas(ctx, opts, colorId) {
    const o = opts || {};
    const st = computeParawingState(o);
    const x = o.x ?? 0;
    const y = o.y ?? 0;
    const unitScale = o.unitScale ?? 0.60;
    const headingDeg = o.headingDeg ?? 0;
    const mode = st.mode;
    const pose = computeWorldPose(st, x, y, unitScale, headingDeg);

    if (!ctx) {
      return { state: st, pose };
    }

    const pal = getPalette(colorId);
    const col = resolveGlassColors(pal, mode);
    const shadowSprite = o.showFloorShadow === false ? null : ensureShadowSprite();
    if (!_sonarConePath2D && typeof Path2D !== "undefined") {
      _sonarConePath2D = new Path2D("M 10 10 L -26 -2 C -14 -20, -2 -25, 16 -22 Z");
    }

    ctx.save();
    ctx.translate(x, y);
    ctx.scale(unitScale, unitScale);
    ctx.translate(-PIVOT_X, -PIVOT_Y);

    // Rotate glider group around PIVOT (28, 28)
    ctx.translate(PIVOT_X, PIVOT_Y);
    ctx.rotate((headingDeg * Math.PI) / 180);
    ctx.translate(-PIVOT_X, -PIVOT_Y);

    // 1. Pre-baked whisper-soft floor shadow + refractive caustic bloom (ZERO per-frame ctx.filter)
    if (shadowSprite && st.umbraOp > 0.004) {
      ctx.save();
      ctx.translate(32 + st.shDx, 32 + st.shDy);
      ctx.rotate(Math.PI * 0.25);
      ctx.scale(st.lenScale, st.widthScale);
      ctx.rotate(-Math.PI * 0.25);
      ctx.translate(-32, -32);

      ctx.globalAlpha = st.umbraOp;
      ctx.drawImage(shadowSprite, -42, -42, 160, 160);

      if (st.causticOp > 0.004) {
        ctx.globalAlpha = 1;
        const cg = ctx.createRadialGradient(31, 31, 2, 31, 31, 24);
        cg.addColorStop(0, hexToRgba(col.caustic, Math.min(0.46, st.causticOp * 1.35)));
        cg.addColorStop(0.55, hexToRgba(col.rim2, st.causticOp * 0.42));
        cg.addColorStop(1, hexToRgba(col.caustic, 0));
        ctx.fillStyle = cg;
        ctx.beginPath();
        ctx.arc(31, 31, 24, 0, TAU);
        ctx.fill();
      }
      ctx.restore();
    }

    // 2. Lift group (thermal-soaring hover + altitude lift)
    ctx.translate(st.liftX, st.liftY);

    const isSonar = mode === "sonar";
    const isDone = mode === "done";
    const isDive = mode === "dive";

    // 3. Mode underlays: Sonar altimeter radar cone OR Done touchdown air-ring meniscus
    if (isSonar && _sonarConePath2D) {
      ctx.save();
      ctx.translate(10, 10);
      ctx.rotate((Math.sin(st.a) * 16 * Math.PI) / 180);
      ctx.translate(-10, -10);
      const sbg = ctx.createRadialGradient(10, 10, 1, -4, -10, 36);
      sbg.addColorStop(0, hexToRgba(pal.sonarBeam[0], 0.40));
      sbg.addColorStop(0.55, hexToRgba(pal.sonarBeam[1], 0.14));
      sbg.addColorStop(1, hexToRgba(pal.sonarBeam[2], 0));
      ctx.fillStyle = sbg;
      ctx.fill(_sonarConePath2D);
      ctx.restore();
    } else if (isDone) {
      const r1 = 20 + ((st.phase * 24) % 24);
      const r1Op = (1 - ((st.phase * 24) % 24) / 24) * 0.84;
      const r2 = 20 + (((st.phase + 0.5) * 24) % 24);
      const r2Op = (1 - (((st.phase + 0.5) * 24) % 24) / 24) * 0.84;
      ctx.save();
      ctx.translate(31, 31);
      ctx.rotate((-42 * Math.PI) / 180);
      const mg = ctx.createLinearGradient(-30, -18, 30, 18);
      mg.addColorStop(0, hexToRgba(pal.meniscus[0], 0.90));
      mg.addColorStop(0.5, hexToRgba(pal.meniscus[1], 0.65));
      mg.addColorStop(1, hexToRgba(pal.meniscus[2], 0.36));
      ctx.strokeStyle = mg;

      ctx.globalAlpha = r1Op;
      ctx.lineWidth = 1.65;
      ctx.beginPath();
      ctx.ellipse(0, 0, r1 * 1.15, r1 * 0.62, 0, 0, TAU);
      ctx.stroke();

      ctx.globalAlpha = r2Op;
      ctx.lineWidth = 1.3;
      ctx.beginPath();
      ctx.ellipse(0, 0, r2 * 1.15, r2 * 0.62, 0, 0, TAU);
      ctx.stroke();
      ctx.restore();
    }

    // 4. Trailing braided wingtip air-vortex ribbons (behind the glider body)
    drawWingtipRibbons(ctx, st, col);

    // 5. Subtle translucent folded ventral under-wing / keel belly (3D origami glass depth)
    ctx.save();
    ctx.beginPath();
    ctx.moveTo(st.nose.x + 2.2, st.nose.y + 2.2);
    ctx.lineTo(st.rVentralCorner.x, st.rVentralCorner.y);
    ctx.lineTo(st.ventralTail.x, st.ventralTail.y);
    ctx.lineTo(st.lVentralCorner.x, st.lVentralCorner.y);
    ctx.closePath();

    const vg = ctx.createLinearGradient(st.nose.x, st.nose.y, st.ventralTail.x, st.ventralTail.y);
    vg.addColorStop(0, hexToRgba(col.v0, 0.52));
    vg.addColorStop(0.5, hexToRgba(col.v1, 0.64));
    vg.addColorStop(1, hexToRgba(col.v2, 0.78));
    ctx.fillStyle = vg;
    ctx.fill();

    // Under-wing refractive rim edge
    ctx.strokeStyle = hexToRgba(col.rim1, 0.68);
    ctx.lineWidth = 1.0;
    ctx.lineJoin = "round";
    ctx.stroke();

    // Subtle ventral center crease line for origami fold depth
    ctx.strokeStyle = hexToRgba("#FFFFFF", 0.32);
    ctx.lineWidth = 0.75;
    ctx.beginPath();
    ctx.moveTo(st.keelTail.x, st.keelTail.y);
    ctx.lineTo(st.ventralTail.x, st.ventralTail.y);
    ctx.stroke();
    ctx.restore();

    // 6. Sculpted Frosted Luminous Inner V-Trough Facets (distinct left-lit vs right-shaded contrast)
    const drawInnerTrough = (creaseMid, notch, sideSign) => {
      const isLeftLit = sideSign < 0; // upper-left catches brighter pearlescent key light
      ctx.save();
      ctx.beginPath();
      ctx.moveTo(st.nose.x, st.nose.y);
      ctx.quadraticCurveTo(creaseMid.x, creaseMid.y, notch.x, notch.y);
      ctx.lineTo(st.keelTail.x, st.keelTail.y);
      ctx.quadraticCurveTo(st.keelMid.x, st.keelMid.y, st.nose.x, st.nose.y);
      ctx.closePath();

      const ig = ctx.createLinearGradient(
        st.nose.x,
        st.nose.y,
        (notch.x + st.keelTail.x) * 0.5,
        (notch.y + st.keelTail.y) * 0.5
      );
      if (isLeftLit) {
        // Frosted pearlescent-cyan inner wall catching key light
        ig.addColorStop(0, hexToRgba("#FFFFFF", 0.94));
        ig.addColorStop(0.32, hexToRgba(col.c0, 0.90));
        ig.addColorStop(0.70, hexToRgba(col.c1, 0.84));
        ig.addColorStop(1, hexToRgba(col.c2, 0.80));
      } else {
        // Deeper iridescent cobalt-violet inner shadow wall for sharp origami depth
        ig.addColorStop(0, hexToRgba(col.c0, 0.84));
        ig.addColorStop(0.34, hexToRgba(col.c1, 0.78));
        ig.addColorStop(0.72, hexToRgba(col.c2, 0.86));
        ig.addColorStop(1, hexToRgba(col.v2, 0.90));
      }
      ctx.fillStyle = ig;
      ctx.fill();

      // Frosted internal liquid caustic filament along trough
      const shimmer = (isLeftLit ? 0.44 : 0.28) + 0.16 * Math.sin(st.a + sideSign * 0.95);
      ctx.strokeStyle = hexToRgba("#FFFFFF", shimmer);
      ctx.lineWidth = isLeftLit ? 1.2 : 0.95;
      ctx.beginPath();
      ctx.moveTo(st.nose.x + 4.8, st.nose.y + 4.8);
      ctx.quadraticCurveTo(
        (creaseMid.x + st.keelMid.x) * 0.5,
        (creaseMid.y + st.keelMid.y) * 0.5,
        (notch.x + st.keelTail.x) * 0.5,
        (notch.y + st.keelTail.y) * 0.5
      );
      ctx.stroke();

      // Crisp inner fold crease ridge
      ctx.strokeStyle = hexToRgba(isLeftLit ? "#FFFFFF" : col.rim1, isLeftLit ? 0.76 : 0.52);
      ctx.lineWidth = 0.9;
      ctx.beginPath();
      ctx.moveTo(st.nose.x + 2.0, st.nose.y + 2.0);
      ctx.quadraticCurveTo(creaseMid.x, creaseMid.y, notch.x, notch.y);
      ctx.stroke();
      ctx.restore();
    };

    drawInnerTrough(st.rCreaseMid, st.rNotch, 1);
    drawInnerTrough(st.lCreaseMid, st.lNotch, -1);

    // 7. Outer Beveled Liquid-Glass Wing Facets
    // Upper-left facet: bright pearlescent ice-cyan crystal; Right facet: deeper iridescent cobalt-violet
    const drawOuterWing = (leadShoulder, tip, bevelOut, notch, creaseMid, sideSign) => {
      const isLeftLit = sideSign < 0;
      const bankSheen = Math.max(-0.18, Math.min(0.18, -st.bankRoll * sideSign * 0.18));

      ctx.save();
      ctx.beginPath();
      ctx.moveTo(st.nose.x, st.nose.y);
      ctx.quadraticCurveTo(leadShoulder.x, leadShoulder.y, tip.x, tip.y);
      ctx.lineTo(bevelOut.x, bevelOut.y);
      ctx.lineTo(notch.x, notch.y);
      ctx.quadraticCurveTo(creaseMid.x, creaseMid.y, st.nose.x, st.nose.y);
      ctx.closePath();

      const og = ctx.createLinearGradient(st.nose.x, st.nose.y, tip.x, tip.y);
      if (isLeftLit) {
        // Bright pearlescent upper-left beveled wing facet
        og.addColorStop(0, hexToRgba("#FFFFFF", 0.96));
        og.addColorStop(0.26, hexToRgba(col.c0, 0.92));
        og.addColorStop(0.62, hexToRgba(col.c1, 0.80 + bankSheen));
        og.addColorStop(1, hexToRgba(col.rim2, 0.68));
      } else {
        // Deeper iridescent cobalt-violet right facet
        og.addColorStop(0, hexToRgba(col.c0, 0.88));
        og.addColorStop(0.28, hexToRgba(col.c1, 0.76 + bankSheen));
        og.addColorStop(0.66, hexToRgba(col.c2, 0.80));
        og.addColorStop(1, hexToRgba(col.rim2, 0.78));
      }
      ctx.fillStyle = og;
      ctx.fill();

      // Liquid-glass internal refraction wave + specular plane (clipped to facet)
      ctx.save();
      ctx.clip();
      const waveShift = Math.sin(st.a + sideSign * 0.75) * 2.8;
      const cg = ctx.createRadialGradient(
        (leadShoulder.x + creaseMid.x) * 0.5 + waveShift,
        (leadShoulder.y + creaseMid.y) * 0.5 - waveShift,
        1.2,
        (tip.x + notch.x) * 0.5,
        (tip.y + notch.y) * 0.5,
        24
      );
      cg.addColorStop(0, hexToRgba("#FFFFFF", isLeftLit ? 0.62 : 0.36));
      cg.addColorStop(0.45, hexToRgba(isLeftLit ? col.c1 : col.rim2, isLeftLit ? 0.30 : 0.34));
      cg.addColorStop(1, hexToRgba(col.rim2, 0));
      ctx.fillStyle = cg;
      ctx.fillRect(0, 0, 76, 76);

      // Glossy bevel specular ribbon along upper leading face
      ctx.strokeStyle = `rgba(255, 255, 255, ${(isLeftLit ? 0.72 : 0.48).toFixed(2)})`;
      ctx.lineWidth = isLeftLit ? 2.8 : 2.1;
      ctx.lineCap = "round";
      ctx.beginPath();
      ctx.moveTo(st.nose.x + (leadShoulder.x - st.nose.x) * 0.12, st.nose.y + (leadShoulder.y - st.nose.y) * 0.12);
      ctx.quadraticCurveTo(
        leadShoulder.x * 0.90 + creaseMid.x * 0.10,
        leadShoulder.y * 0.90 + creaseMid.y * 0.10,
        tip.x * 0.84 + notch.x * 0.16,
        tip.y * 0.84 + notch.y * 0.16
      );
      ctx.stroke();
      ctx.restore();

      // Outer chromatic rim bevel
      const rimGrad = ctx.createLinearGradient(st.nose.x, st.nose.y, tip.x, tip.y);
      rimGrad.addColorStop(0, hexToRgba(col.rim0, 0.98));
      rimGrad.addColorStop(0.48, hexToRgba(col.rim1, isLeftLit ? 0.92 : 0.82));
      rimGrad.addColorStop(1, hexToRgba(col.rim2, 0.92));
      ctx.strokeStyle = rimGrad;
      ctx.lineWidth = 1.55;
      ctx.lineJoin = "round";
      ctx.stroke();

      // Double-layer crisp white specular leading edge blade
      ctx.lineCap = "round";
      ctx.strokeStyle = `rgba(255, 255, 255, ${(isLeftLit ? 0.96 : 0.84).toFixed(2)})`;
      ctx.lineWidth = 0.95;
      ctx.beginPath();
      ctx.moveTo(st.nose.x, st.nose.y);
      ctx.quadraticCurveTo(leadShoulder.x, leadShoulder.y, tip.x, tip.y);
      ctx.stroke();

      // Stepped bevel edge chamfer highlight along outer trailing corner
      ctx.strokeStyle = `rgba(255, 255, 255, ${(isLeftLit ? 0.82 : 0.64).toFixed(2)})`;
      ctx.lineWidth = 0.85;
      ctx.beginPath();
      ctx.moveTo(tip.x, tip.y);
      ctx.lineTo(bevelOut.x, bevelOut.y);
      ctx.lineTo(notch.x, notch.y);
      ctx.stroke();

      ctx.restore();
    };

    drawOuterWing(st.rLeadShoulder, st.rTip, st.rBevelOut, st.rNotch, st.rCreaseMid, 1);
    drawOuterWing(st.lLeadShoulder, st.lTip, st.lBevelOut, st.lNotch, st.lCreaseMid, -1);

    // 8. Frosted Luminous Central Keel Spine Ridge + Soft Traveling Specular Glint
    ctx.save();
    ctx.lineCap = "round";
    ctx.beginPath();
    ctx.moveTo(st.nose.x + 1.4, st.nose.y + 1.4);
    ctx.quadraticCurveTo(st.keelMid.x, st.keelMid.y, st.keelTail.x, st.keelTail.y);

    // Wide frosted glass keel aura
    ctx.strokeStyle = hexToRgba(col.c0, 0.34);
    ctx.lineWidth = 5.2;
    ctx.stroke();

    // Mid chromatic keel core
    ctx.strokeStyle = hexToRgba(col.c1, 0.52);
    ctx.lineWidth = 2.8;
    ctx.stroke();

    // Razor-sharp pearlescent central fold crest
    ctx.strokeStyle = "rgba(255, 255, 255, 0.96)";
    ctx.lineWidth = 1.45;
    ctx.stroke();

    // Traveling specular crystal glint along the central keel driven by phase
    const pulsePos = (st.phase * 1.25) % 1.0;
    const om = 1 - pulsePos;
    const px = om * om * (st.nose.x + 1.4) + 2 * om * pulsePos * st.keelMid.x + pulsePos * pulsePos * st.keelTail.x;
    const py = om * om * (st.nose.y + 1.4) + 2 * om * pulsePos * st.keelMid.y + pulsePos * pulsePos * st.keelTail.y;
    const pAlpha = Math.sin(pulsePos * Math.PI) * 0.94;

    if (pAlpha > 0.03) {
      const pg = ctx.createRadialGradient(px, py, 0.25, px, py, 5.4);
      pg.addColorStop(0, `rgba(255, 255, 255, ${pAlpha.toFixed(3)})`);
      pg.addColorStop(0.42, hexToRgba(col.starGlow, pAlpha * 0.50));
      pg.addColorStop(1, hexToRgba(col.starGlow, 0));
      ctx.fillStyle = pg;
      ctx.beginPath();
      ctx.arc(px, py, 5.4, 0, TAU);
      ctx.fill();

      // Elongated specular highlight streak aligned along keel diagonal
      ctx.save();
      ctx.translate(px, py);
      ctx.rotate(Math.PI * 0.25);
      ctx.fillStyle = `rgba(255, 255, 255, ${(pAlpha * 0.85).toFixed(3)})`;
      ctx.beginPath();
      ctx.ellipse(0, 0, 3.6, 0.85, 0, 0, TAU);
      ctx.fill();
      ctx.restore();
    }
    ctx.restore();

    // 9. High-Speed / Dive Mode Slipstream Streaks along Leading Edges (fluidLoad > 0.25)
    if (isDive || st.boost > 0.25) {
      const slipEnergy = Math.min(1.0, (isDive ? 0.72 : 0) + Math.max(0, (st.boost - 0.25) * 0.65));
      ctx.save();
      ctx.lineCap = "round";
      ctx.strokeStyle = hexToRgba("#FFFFFF", slipEnergy * 0.78);
      ctx.lineWidth = 1.2;
      ctx.beginPath();
      ctx.moveTo(st.rLeadShoulder.x + 2.2, st.rLeadShoulder.y - 2.2);
      ctx.lineTo(st.rTip.x + 4.2, st.rTip.y + 1.0);
      ctx.moveTo(st.lLeadShoulder.x - 2.2, st.lLeadShoulder.y + 2.2);
      ctx.lineTo(st.lTip.x + 1.0, st.lTip.y + 4.2);
      ctx.stroke();

      ctx.strokeStyle = hexToRgba(col.c1, slipEnergy * 0.48);
      ctx.lineWidth = 2.4;
      ctx.stroke();
      ctx.restore();
    }

    // 10. Twinkling 4-Point Gemini Starlight at Leading Nose Apex (11, 11)
    drawGeminiNoseStar(ctx, st, col);

    // 11. Mode Overlays: Sonar sweeping radar arcs OR Done prismatic touchdown seal + rising wind-motes
    if (isSonar) {
      for (let k = 0; k < 3; k++) {
        const sp = (st.phase + k / 3) % 1.0;
        const dist = 5 + sp * 26;
        const cxA = 10 - dist * 0.60;
        const cyA = 10 - dist * 0.60;
        const span = 11 + sp * 24;
        const fade = Math.sin(sp * Math.PI) * (1 - sp * 0.25);

        ctx.beginPath();
        ctx.moveTo(cxA + span * 0.80, cyA - span * 0.44);
        ctx.quadraticCurveTo(cxA - dist * 0.38, cyA - dist * 0.38, cxA - span * 0.44, cyA + span * 0.80);
        ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.30);
        ctx.lineWidth = (2.2 - sp * 1.0) + 2.2;
        ctx.stroke();
        ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.94);
        ctx.lineWidth = Math.max(0.8, 2.2 - sp * 1.0);
        ctx.stroke();
      }

      ctx.fillStyle = pal.sonarDot;
      ctx.beginPath();
      ctx.arc(18.0, 12.0, 1.6, 0, TAU);
      ctx.arc(12.0, 18.0, 1.6, 0, TAU);
      ctx.fill();
    } else if (isDone) {
      // Rising luminous wind-motes (4-point micro-sparks & crystal motes)
      for (let i = 0; i < WIND_MOTE_SPECS.length; i++) {
        const sp = WIND_MOTE_SPECS[i];
        const bp = (st.phase + sp.off) % 1.0;
        const mx = sp.bx + Math.sin((bp + sp.off) * TAU) * 2.2;
        const my = sp.by - bp * 14.0;
        const pop = Math.sin(bp * Math.PI) * 0.92;
        if (pop > 0.02) {
          ctx.save();
          ctx.translate(mx, my);
          ctx.globalAlpha = pop;
          const mbg = ctx.createRadialGradient(0, 0, 0.2, 0, 0, sp.br * 1.35);
          mbg.addColorStop(0, "#FFFFFF");
          mbg.addColorStop(0.5, hexToRgba(pal.pearl[1], 0.65));
          mbg.addColorStop(1, hexToRgba(pal.pearl[2], 0));
          ctx.fillStyle = mbg;
          ctx.beginPath();
          ctx.arc(0, 0, sp.br * 1.35, 0, TAU);
          ctx.fill();

          ctx.fillStyle = "#FFFFFF";
          ctx.beginPath();
          ctx.moveTo(0, -sp.br);
          ctx.lineTo(sp.br * 0.45, 0);
          ctx.lineTo(0, sp.br);
          ctx.lineTo(-sp.br * 0.45, 0);
          ctx.closePath();
          ctx.fill();
          ctx.restore();
        }
      }

      // Prismatic touchdown seal with checkmark
      const sealScale = 1.0 + Math.sin(st.a) * 0.045;
      ctx.save();
      ctx.translate(31, 31 + Math.sin(st.a) * 1.0);
      ctx.scale(sealScale, sealScale);

      const sDrop = ctx.createRadialGradient(1.4, 2.6, 5.5, 1.4, 2.6, 17.0);
      sDrop.addColorStop(0, "rgba(1, 5, 20, 0.42)");
      sDrop.addColorStop(1, "rgba(1, 5, 20, 0)");
      ctx.fillStyle = sDrop;
      ctx.beginPath();
      ctx.arc(1.4, 2.6, 17.0, 0, TAU);
      ctx.fill();

      const sFill = ctx.createLinearGradient(-13, -13, 13, 13);
      sFill.addColorStop(0, hexToRgba(pal.sealFill[0], 0.89));
      sFill.addColorStop(0.5, hexToRgba(pal.sealFill[1], 0.78));
      sFill.addColorStop(1, hexToRgba(pal.sealFill[2], 0.91));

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
      ctx.translate(-4.0, -5.0);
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

    ctx.restore();
    return { state: st, pose };
  }

  const skin = {
    id: "parawing",
    name: "Para-Wing",
    shortName: "Para-Wing",
    computePose,
    drawWakeAndRipples,
    drawCanvas,
  };

  if (typeof window !== "undefined") {
    window.SpacediveSkins = window.SpacediveSkins || {};
    window.SpacediveSkins.parawing = skin;
  } else if (typeof globalThis !== "undefined") {
    globalThis.SpacediveSkins = globalThis.SpacediveSkins || {};
    globalThis.SpacediveSkins.parawing = skin;
  }
  if (typeof module !== "undefined" && module.exports) {
    module.exports = skin;
  }
})();
