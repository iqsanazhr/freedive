"use strict";

/**
 * Spacedive — Desain 1 Pelagic Manta 120Hz GPU Physics, Zero-Filter Canvas2D & SVG Engine.
 * - Outward fluid-loaded convex wing camber (ChestOut >= 2.0, never collapses inward)
 * - 3-stage travelling wave (root -> mid -> tip -> tail) + differential turn banking
 * - Exact symmetric tail centerline & exact 2D affine local-to-world tail/nose matrix (0.00px wake alignment!)
 * - Whisper-soft anisotropic shadow via one-time pre-baked offscreen sprite (0 per-frame blur shaders!)
 * - Analytical Canvas2D Pelagic Liquid Sphere (0 per-frame SVG <clipPath> or <feGaussianBlur> Skia FBO churn!)
 * - Exact analytical dt-invariant critically-damped springs (120Hz / 60Hz VSync safe, zero overshoot)
 */

const TAU = Math.PI * 2;
const S45 = 0.70710678;
const PIVOT_X = 28.0;
const PIVOT_Y = 28.0;

function f2(n) {
  return Number(n).toFixed(2);
}

function wrap01(v) {
  return ((v % 1) + 1) % 1;
}

function shortestAngle(fromDeg, toDeg) {
  return ((((toDeg - fromDeg) % 360) + 540) % 360) - 180;
}

function hexToRgba(hex, alpha) {
  const clean = String(hex || "#00E5FF").replace("#", "");
  if (clean.length === 6) {
    const r = parseInt(clean.slice(0, 2), 16) || 0;
    const g = parseInt(clean.slice(2, 4), 16) || 0;
    const b = parseInt(clean.slice(4, 6), 16) || 0;
    return `rgba(${r}, ${g}, ${b}, ${Math.max(0, Math.min(1, alpha)).toFixed(3)})`;
  }
  return `rgba(0, 229, 255, ${Math.max(0, Math.min(1, alpha)).toFixed(3)})`;
}

function stepCriticallyDamped(pos, vel, target, stiffness, dt) {
  if (dt <= 0) return { pos, vel };
  const omega = Math.sqrt(Math.max(1, stiffness));
  const x0 = pos - target;
  const exp = Math.exp(-omega * dt);
  const c1 = vel + omega * x0;
  const nextX = (x0 + c1 * dt) * exp;
  const nextV = (vel - c1 * omega * dt) * exp;
  return { pos: target + nextX, vel: nextV };
}

function stepCriticallyDampedAngle(deg, angVel, targetDeg, stiffness, dt) {
  const delta = shortestAngle(deg, targetDeg);
  const continuousTarget = deg + delta;
  const res = stepCriticallyDamped(deg, angVel, continuousTarget, stiffness, dt);
  let norm = res.pos % 360;
  if (norm > 180) norm -= 360;
  if (norm < -180) norm += 360;
  return { deg: norm, angVel: res.vel };
}

function fastSmoothEase(u) {
  const t = Math.max(0, Math.min(1, u));
  if (t >= 0.999) return 1.0;
  const raw = 1.0 - Math.pow(1.0 - t, 3.15) * (1.0 + 2.15 * t);
  return Math.max(0, Math.min(1, raw));
}

function hydroImpulse(phase) {
  const p = wrap01(phase);
  if (p < 0.38) {
    return 0.5 - 0.5 * Math.cos((p / 0.38) * Math.PI);
  }
  const t = (p - 0.38) / 0.62;
  return 0.5 * (1 + Math.cos(t * Math.PI)) * Math.exp(-0.55 * t);
}

function computeMantaState(opts) {
  const phase = wrap01(opts.phase || 0);
  const amp = opts.flapAmp ?? 1.0;
  const alt = opts.alt ?? 1.0; // 0.28 (near/diving) .. 1.38 (far/surfaced)
  const boost = opts.fluidLoad || 0;
  const turn = Math.max(-0.9, Math.min(0.9, opts.turnBias || 0));
  const maxShadowOp = opts.maxShadowOp ?? 0.26;

  const a = phase * TAU;
  const thrustRoot = hydroImpulse(phase) * amp + boost * 0.48;
  const thrustMid = hydroImpulse(phase - 0.13) * amp + boost * 0.68;
  const thrustTip = hydroImpulse(phase - 0.27) * amp + boost * 0.78;
  const tailWave = Math.sin(a - 1.55) * 2.8 * amp - turn * 4.2;

  const chestOut = 2.0 + thrustRoot * 5.2;
  const chestFwd = 0.8 + thrustRoot * 1.7;
  const spanFlareR = (1.5 + thrustMid * 7.4) * (1 - turn * 0.22);
  const spanFlareL = (1.5 + thrustMid * 7.4) * (1 + turn * 0.22);
  const aftSweep = 1.2 + thrustTip * 6.8;

  const rTipX = 66 + S45 * spanFlareR + S45 * aftSweep;
  const rTipY = 24 - S45 * spanFlareR + S45 * aftSweep;
  const lTipX = 24 - S45 * spanFlareL + S45 * aftSweep;
  const lTipY = 66 + S45 * spanFlareL + S45 * aftSweep;

  const rLeadC1X = 24 + S45 * (chestOut * 0.45) - S45 * chestFwd;
  const rLeadC1Y = 10 - S45 * (chestOut * 0.45) - S45 * chestFwd;
  const rLeadC2X = 48 + S45 * chestOut;
  const rLeadC2Y = 11 - S45 * (chestOut * 0.85);

  const lLeadC1X = 10 - S45 * (chestOut * 0.45) - S45 * chestFwd;
  const lLeadC1Y = 24 + S45 * (chestOut * 0.45) - S45 * chestFwd;
  const lLeadC2X = 11 - S45 * (chestOut * 0.85);
  const lLeadC2Y = 48 + S45 * chestOut;

  const rTrailCX = 63 + S45 * (spanFlareR * 0.55) + S45 * (aftSweep * 0.8);
  const rTrailCY = 36 - S45 * (spanFlareR * 0.30) + S45 * (aftSweep * 0.8);
  const lTrailCX = 36 - S45 * (spanFlareL * 0.30) + S45 * (aftSweep * 0.8);
  const lTrailCY = 63 + S45 * (spanFlareL * 0.55) + S45 * (aftSweep * 0.8);

  const tailBase = 61.5 + S45 * (aftSweep * 0.36);
  const tailX = tailBase + tailWave * 0.65;
  const tailY = tailBase - tailWave * 0.65;

  const mantaPath =
    `M 10 10 C ${f2(rLeadC1X)} ${f2(rLeadC1Y)}, ${f2(rLeadC2X)} ${f2(rLeadC2Y)}, ${f2(rTipX)} ${f2(rTipY)} ` +
    `C ${f2(rTrailCX)} ${f2(rTrailCY)}, 53 39, 46.5 42 L ${f2(tailX)} ${f2(tailY)} ` +
    `C 54.5 58.5, 47.5 53.5, 42 46.5 C 39 53, ${f2(lTrailCX)} ${f2(lTrailCY)}, ${f2(lTipX)} ${f2(lTipY)} ` +
    `C ${f2(lLeadC2X)} ${f2(lLeadC2Y)}, ${f2(lLeadC1X)} ${f2(lLeadC1Y)}, 10 10 Z`;

  const ventralPath =
    `M 13.5 13.5 C ${f2(rLeadC1X + 2)} ${f2(rLeadC1Y + 3)}, ${f2(rLeadC2X - 2)} ${f2(rLeadC2Y + 4)}, ${f2(rTipX - 4)} ${f2(rTipY + 2)} ` +
    `C 55 34, 48 39, 44 44 C 39 48, 34 55, ${f2(lTipX + 2)} ${f2(lTipY - 4)} ` +
    `C ${f2(lLeadC2X + 4)} ${f2(lLeadC2Y - 2)}, ${f2(lLeadC1X + 3)} ${f2(lLeadC1Y + 2)}, 13.5 13.5 Z`;

  const spineEndX = 13.5 + (tailX - 13.5) * 0.78;
  const spineEndY = 13.5 + (tailY - 13.5) * 0.78;
  const spinePath = `M 13.5 13.5 Q 37.5 37.5 ${f2(spineEndX)} ${f2(spineEndY)}`;

  const tFar = Math.max(0, Math.min(1, (alt - 0.28) / 1.12));
  const shDx = 9.5 + tFar * 14.5;
  const shDy = 15.5 + tFar * 19.5;
  const lenScale = (1.15 - tFar * 0.58) + thrustMid * 0.07;
  const widthScale = (1.44 - tFar * 1.06) + thrustMid * 0.14 * (1 - tFar * 0.65);
  const umbraOp = maxShadowOp * (1.0 - tFar * 0.66);
  const causticOp = maxShadowOp * 0.38 * (1.0 - tFar * 0.72);
  const shFilter = tFar < 0.36 ? "url(#softShadowNear)" : (tFar < 0.72 ? "url(#softShadowMid)" : "url(#softShadowFar)");

  const surgeFwd = thrustRoot * 2.0;
  const liftX = -tFar * 2.5 - surgeFwd * 0.6;
  const liftY = -1.5 - tFar * 8.5 - surgeFwd * 0.6;

  return {
    phase,
    a,
    thrustRoot,
    thrustMid,
    thrustTip,
    tailWave,
    chestOut,
    spanFlareR,
    spanFlareL,
    aftSweep,
    tailX,
    tailY,
    mantaPath,
    ventralPath,
    spinePath,
    tFar,
    shDx,
    shDy,
    lenScale,
    widthScale,
    umbraOp,
    causticOp,
    shFilter,
    liftX,
    liftY,
  };
}

function localToWorldPoint(lx, ly, liftX, liftY, x, y, unitScale, headingDeg) {
  const px = lx + liftX - PIVOT_X;
  const py = ly + liftY - PIVOT_Y;
  const rad = (headingDeg * Math.PI) / 180;
  const cos = Math.cos(rad);
  const sin = Math.sin(rad);
  const rx = px * cos - py * sin;
  const ry = px * sin + py * cos;
  return {
    x: x + rx * unitScale,
    y: y + ry * unitScale,
  };
}

function computeWorldPose(st, x, y, unitScale, headingDeg) {
  return {
    nose: localToWorldPoint(10.0, 10.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    tail: localToWorldPoint(st.tailX, st.tailY, st.liftX, st.liftY, x, y, unitScale, headingDeg),
    center: localToWorldPoint(31.0, 31.0, st.liftX, st.liftY, x, y, unitScale, headingDeg),
  };
}

const MANTA_PALETTE_ORDER = ["cyan", "violet", "emerald", "rose", "amber", "graphite"];

const MANTA_PALETTES = {
  cyan: {
    id: "cyan",
    name: "Sapphire Cyan",
    shortName: "Sapphire",
    swatch: ["#67E8F9", "#00E5FF", "#2563EB"],
    accentHex: "#0096D6",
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
    aura: ["rgba(0, 229, 255, 0.24)", "rgba(103, 232, 249, 0.42)"],
    ink: "#00E5FF",
  },
  violet: {
    id: "violet",
    name: "Amethyst Iris",
    shortName: "Amethyst",
    swatch: ["#F3E8FF", "#C084FC", "#6D28D9"],
    accentHex: "#8B5CF6",
    core: ["#FAF5FF", "#C084FC", "#7C3AED", "#1E103C"],
    ventral: ["#D8B4FE", "#6D28D9", "#311068"],
    rim: ["#FFFFFF", "#E9D5FF", "#6366F1"],
    spine: "#F3E8FF",
    gill2: "#DDD6FE",
    caustic: "#C084FC",
    sonarBeam: ["#C084FC", "#8B5CF6", "#8B5CF6"],
    sonarArcs: ["#C084FC", "#DDD6FE", "#818CF8"],
    sonarDot: "#FAF5FF",
    meniscus: ["#F3E8FF", "#C084FC", "#818CF8"],
    pearl: ["#FFFFFF", "#E9D5FF", "#6D28D9"],
    pearlStroke: "#F3E8FF",
    sealFill: ["#2E1065", "#7C3AED", "#3730A3"],
    sealRim: ["#FFFFFF", "#E9D5FF", "#A78BFA"],
    sealInner: "#DDD6FE",
    wake: ["#6366F1", "#8B5CF6", "#D8B4FE"],
    ripple: ["#C084FC", "#A78BFA"],
    aura: ["rgba(192, 132, 252, 0.24)", "rgba(233, 213, 255, 0.42)"],
    ink: "#C084FC",
  },
  emerald: {
    id: "emerald",
    name: "Emerald Jade",
    shortName: "Emerald",
    swatch: ["#99F6E4", "#2DD4BF", "#059669"],
    accentHex: "#10B981",
    core: ["#ECFDF5", "#34D399", "#059669", "#062C22"],
    ventral: ["#5EEAD4", "#0D9488", "#064E3B"],
    rim: ["#FFFFFF", "#99F6E4", "#10B981"],
    spine: "#CCFBF1",
    gill2: "#A7F3D0",
    caustic: "#2DD4BF",
    sonarBeam: ["#2DD4BF", "#10B981", "#10B981"],
    sonarArcs: ["#34D399", "#99F6E4", "#0EA5E9"],
    sonarDot: "#ECFDF5",
    meniscus: ["#CCFBF1", "#2DD4BF", "#34D399"],
    pearl: ["#FFFFFF", "#99F6E4", "#047857"],
    pearlStroke: "#CCFBF1",
    sealFill: ["#064E3B", "#0D9488", "#065F46"],
    sealRim: ["#FFFFFF", "#6EE7B7", "#2DD4BF"],
    sealInner: "#99F6E4",
    wake: ["#0EA5E9", "#10B981", "#34D399"],
    ripple: ["#34D399", "#2DD4BF"],
    aura: ["rgba(52, 211, 153, 0.24)", "rgba(153, 246, 228, 0.42)"],
    ink: "#2DD4BF",
  },
  rose: {
    id: "rose",
    name: "Coral Rose",
    shortName: "Coral",
    swatch: ["#FECDD3", "#FB7185", "#E11D48"],
    accentHex: "#F43F5E",
    core: ["#FFF1F2", "#FB7185", "#E11D48", "#350818"],
    ventral: ["#FDA4AF", "#BE123C", "#701A75"],
    rim: ["#FFFFFF", "#FECDD3", "#F472B6"],
    spine: "#FFE4E6",
    gill2: "#FECDD3",
    caustic: "#FB7185",
    sonarBeam: ["#FB7185", "#F43F5E", "#F43F5E"],
    sonarArcs: ["#FB7185", "#FECDD3", "#E879F9"],
    sonarDot: "#FFF1F2",
    meniscus: ["#FFE4E6", "#FB7185", "#F472B6"],
    pearl: ["#FFFFFF", "#FECDD3", "#BE123C"],
    pearlStroke: "#FFE4E6",
    sealFill: ["#4C0519", "#E11D48", "#831843"],
    sealRim: ["#FFFFFF", "#FECDD3", "#FB7185"],
    sealInner: "#FDA4AF",
    wake: ["#E879F9", "#F43F5E", "#FB7185"],
    ripple: ["#FB7185", "#FDA4AF"],
    aura: ["rgba(251, 113, 133, 0.24)", "rgba(254, 205, 211, 0.42)"],
    ink: "#FB7185",
  },
  amber: {
    id: "amber",
    name: "Solar Topaz",
    shortName: "Topaz",
    swatch: ["#FEF08A", "#FBBF24", "#EA580C"],
    accentHex: "#F59E0B",
    core: ["#FFFBEB", "#FBBF24", "#EA580C", "#361304"],
    ventral: ["#FCD34D", "#D97706", "#7C2D12"],
    rim: ["#FFFFFF", "#FEF08A", "#FB923C"],
    spine: "#FEF3C7",
    gill2: "#FDE68A",
    caustic: "#FBBF24",
    sonarBeam: ["#FBBF24", "#F97316", "#F97316"],
    sonarArcs: ["#FBBF24", "#FDE68A", "#FB7185"],
    sonarDot: "#FFFBEB",
    meniscus: ["#FEF3C7", "#FBBF24", "#FB923C"],
    pearl: ["#FFFFFF", "#FDE68A", "#C2410C"],
    pearlStroke: "#FEF3C7",
    sealFill: ["#451A03", "#D97706", "#7C2D12"],
    sealRim: ["#FFFFFF", "#FDE68A", "#FB923C"],
    sealInner: "#FCD34D",
    wake: ["#FB7185", "#F97316", "#FBBF24"],
    ripple: ["#FBBF24", "#FDE68A"],
    aura: ["rgba(251, 191, 36, 0.24)", "rgba(254, 240, 138, 0.42)"],
    ink: "#FBBF24",
  },
  graphite: {
    id: "graphite",
    name: "Titanium Obsidian",
    shortName: "Titanium",
    swatch: ["#F1F5F9", "#94A3B8", "#1E293B"],
    accentHex: "#475569",
    core: ["#FFFFFF", "#CBD5E1", "#475569", "#0F172A"],
    ventral: ["#E2E8F0", "#334155", "#090D16"],
    rim: ["#FFFFFF", "#E2E8F0", "#94A3B8"],
    spine: "#F8FAFC",
    gill2: "#E2E8F0",
    caustic: "#94A3B8",
    sonarBeam: ["#CBD5E1", "#64748B", "#64748B"],
    sonarArcs: ["#F8FAFC", "#CBD5E1", "#64748B"],
    sonarDot: "#FFFFFF",
    meniscus: ["#FFFFFF", "#CBD5E1", "#64748B"],
    pearl: ["#FFFFFF", "#E2E8F0", "#334155"],
    pearlStroke: "#F8FAFC",
    sealFill: ["#0F172A", "#334155", "#1E293B"],
    sealRim: ["#FFFFFF", "#E2E8F0", "#94A3B8"],
    sealInner: "#CBD5E1",
    wake: ["#64748B", "#94A3B8", "#F1F5F9"],
    ripple: ["#94A3B8", "#E2E8F0"],
    aura: ["rgba(148, 163, 184, 0.22)", "rgba(226, 232, 240, 0.40)"],
    ink: "#64748B",
  },
};

function getMantaPalette(colorId) {
  return MANTA_PALETTES[colorId] || MANTA_PALETTES.cyan;
}

function getPelagicGradientDefsOnlyMarkup(colorId, idPrefix) {
  const pal = getMantaPalette(colorId);
  const p = idPrefix || "";
  return `
    <radialGradient id="${p}mantaCoreGrad" cx="38%" cy="40%" r="64%">
      <stop offset="0%" stop-color="${pal.core[0]}" stop-opacity="0.98"/>
      <stop offset="28%" stop-color="${pal.core[1]}" stop-opacity="0.92"/>
      <stop offset="68%" stop-color="${pal.core[2]}" stop-opacity="0.88"/>
      <stop offset="100%" stop-color="${pal.core[3]}" stop-opacity="0.95"/>
    </radialGradient>
    <radialGradient id="${p}mantaHoldGrad" cx="38%" cy="40%" r="64%">
      <stop offset="0%" stop-color="#FFFBEB" stop-opacity="0.98"/>
      <stop offset="30%" stop-color="#FDE68A" stop-opacity="0.92"/>
      <stop offset="70%" stop-color="#D97706" stop-opacity="0.88"/>
      <stop offset="100%" stop-color="#271305" stop-opacity="0.95"/>
    </radialGradient>
    <radialGradient id="${p}mantaErrorGrad" cx="38%" cy="40%" r="64%">
      <stop offset="0%" stop-color="#FFF1F2" stop-opacity="0.98"/>
      <stop offset="30%" stop-color="#FB7185" stop-opacity="0.92"/>
      <stop offset="70%" stop-color="#BE123C" stop-opacity="0.88"/>
      <stop offset="100%" stop-color="#2A0612" stop-opacity="0.95"/>
    </radialGradient>
    <linearGradient id="${p}mantaVentralGrad" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="${pal.ventral[0]}" stop-opacity="0.58"/>
      <stop offset="55%" stop-color="${pal.ventral[1]}" stop-opacity="0.46"/>
      <stop offset="100%" stop-color="${pal.ventral[2]}" stop-opacity="0.60"/>
    </linearGradient>
    <linearGradient id="${p}mantaRimGrad" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="${pal.rim[0]}" stop-opacity="0.98"/>
      <stop offset="45%" stop-color="${pal.rim[1]}" stop-opacity="0.78"/>
      <stop offset="100%" stop-color="${pal.rim[2]}" stop-opacity="0.92"/>
    </linearGradient>
    <radialGradient id="${p}sonarBeamGrad" cx="85%" cy="85%" r="85%">
      <stop offset="0%" stop-color="${pal.sonarBeam[0]}" stop-opacity="0.54"/>
      <stop offset="55%" stop-color="${pal.sonarBeam[1]}" stop-opacity="0.18"/>
      <stop offset="100%" stop-color="${pal.sonarBeam[2]}" stop-opacity="0"/>
    </radialGradient>
    <linearGradient id="${p}meniscusRingGrad" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="${pal.meniscus[0]}" stop-opacity="0.92"/>
      <stop offset="50%" stop-color="${pal.meniscus[1]}" stop-opacity="0.68"/>
      <stop offset="100%" stop-color="${pal.meniscus[2]}" stop-opacity="0.38"/>
    </linearGradient>
    <radialGradient id="${p}pearlBubbleGrad" cx="35%" cy="35%" r="65%">
      <stop offset="0%" stop-color="${pal.pearl[0]}" stop-opacity="0.92"/>
      <stop offset="45%" stop-color="${pal.pearl[1]}" stop-opacity="0.56"/>
      <stop offset="100%" stop-color="${pal.pearl[2]}" stop-opacity="0.35"/>
    </radialGradient>
    <linearGradient id="${p}prismSealFill" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="${pal.sealFill[0]}" stop-opacity="0.89"/>
      <stop offset="50%" stop-color="${pal.sealFill[1]}" stop-opacity="0.78"/>
      <stop offset="100%" stop-color="${pal.sealFill[2]}" stop-opacity="0.91"/>
    </linearGradient>
    <linearGradient id="${p}prismSealRim" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="${pal.sealRim[0]}" stop-opacity="0.98"/>
      <stop offset="50%" stop-color="${pal.sealRim[1]}" stop-opacity="0.88"/>
      <stop offset="100%" stop-color="${pal.sealRim[2]}" stop-opacity="0.86"/>
    </linearGradient>
    <linearGradient id="${p}wakeGrad" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="100" y2="100">
      <stop offset="0%" stop-color="${pal.wake[0]}" stop-opacity="0"/>
      <stop offset="48%" stop-color="${pal.wake[1]}" stop-opacity="0.48"/>
      <stop offset="100%" stop-color="${pal.wake[2]}" stop-opacity="0.94"/>
    </linearGradient>
  `;
}

function getPelagicSvgDefsMarkup(colorId, idPrefix, includeFilters = true) {
  const p = idPrefix || "";
  const grads = getPelagicGradientDefsOnlyMarkup(colorId, p);
  if (!includeFilters) return grads;
  return (
    grads +
    `
    <filter id="${p}softShadowNear" x="-80%" y="-80%" width="260%" height="260%">
      <feGaussianBlur stdDeviation="5.4"/>
    </filter>
    <filter id="${p}softShadowMid" x="-90%" y="-90%" width="280%" height="280%">
      <feGaussianBlur stdDeviation="7.2"/>
    </filter>
    <filter id="${p}softShadowFar" x="-100%" y="-100%" width="300%" height="300%">
      <feGaussianBlur stdDeviation="9.6"/>
    </filter>
    <filter id="${p}spineGlow" x="-60%" y="-60%" width="220%" height="220%">
      <feGaussianBlur stdDeviation="1.6" result="b"/>
      <feMerge><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge>
    </filter>
  `
  );
}

function applyMantaPalette(scopeRoot, colorId, idPrefix) {
  const pal = getMantaPalette(colorId);
  const p = idPrefix || "";
  if (!scopeRoot || typeof scopeRoot.querySelector !== "function") return pal;

  const setStops = (gradId, colors) => {
    const grad = scopeRoot.querySelector(`#${p}${gradId}`);
    if (!grad) return;
    const stops = grad.querySelectorAll("stop");
    for (let i = 0; i < Math.min(stops.length, colors.length); i++) {
      stops[i].setAttribute("stop-color", colors[i]);
    }
  };

  setStops("mantaCoreGrad", pal.core);
  setStops("mantaVentralGrad", pal.ventral);
  setStops("mantaRimGrad", pal.rim);
  setStops("sonarBeamGrad", pal.sonarBeam);
  setStops("meniscusRingGrad", pal.meniscus);
  setStops("pearlBubbleGrad", pal.pearl);
  setStops("prismSealFill", pal.sealFill);
  setStops("prismSealRim", pal.sealRim);
  setStops("wakeGrad", pal.wake);
  setStops("lqShellGrad", ["#FFFFFF", pal.core[0], pal.core[1], pal.core[2]]);
  setStops("lqLobeAGrad", [pal.core[1], pal.core[2]]);
  setStops("lqLobeBGrad", [pal.rim[2], pal.ventral[1]]);

  scopeRoot.querySelectorAll(`[data-manta-role="${p}caustic"]`).forEach((n) => n.setAttribute("stroke", pal.caustic));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}lq-caustic"]`).forEach((n) => n.setAttribute("fill", pal.caustic));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}lq-rim"]`).forEach((n) => n.setAttribute("stroke", pal.rim[1]));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}spine"]`).forEach((n) => n.setAttribute("stroke", pal.spine));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}gill2"]`).forEach((n) => n.setAttribute("stroke", pal.gill2));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}sonar-arc-0"]`).forEach((n) => n.setAttribute("stroke", pal.sonarArcs[0]));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}sonar-arc-1"]`).forEach((n) => n.setAttribute("stroke", pal.sonarArcs[1]));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}sonar-arc-2"]`).forEach((n) => n.setAttribute("stroke", pal.sonarArcs[2]));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}sonar-dot"]`).forEach((n) => n.setAttribute("fill", pal.sonarDot));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}pearl-circle"]`).forEach((n) => n.setAttribute("stroke", pal.pearlStroke));
  scopeRoot.querySelectorAll(`[data-manta-role="${p}seal-inner"]`).forEach((n) => n.setAttribute("stroke", pal.sealInner));

  return pal;
}

function createPelagicMantaRig(parentSvgGroup, showFloorShadow, colorId, idPrefix, useFilters) {
  const pal = getMantaPalette(colorId);
  const p = idPrefix || "";
  const allowFilters = useFilters !== undefined ? Boolean(useFilters) : showFloorShadow !== false;
  const NS = "http://www.w3.org/2000/svg";
  const el = (tag, attrs) => {
    const node = document.createElementNS(NS, tag);
    if (attrs) {
      for (const [k, v] of Object.entries(attrs)) {
        if (v !== null && v !== undefined) node.setAttribute(k, v);
      }
    }
    return node;
  };

  const root = el("g");
  const rotGroup = el("g");
  root.appendChild(rotGroup);

  let shadowUmbraG = null;
  let shadowUmbraPath = null;
  let shadowCausticG = null;
  let shadowCausticPath = null;

  if (showFloorShadow !== false) {
    shadowUmbraG = el("g", allowFilters ? { filter: `url(#${p}softShadowNear)` } : {});
    shadowUmbraPath = el("path", { fill: "#00030A" });
    shadowUmbraG.appendChild(shadowUmbraPath);

    shadowCausticG = el("g", allowFilters ? { filter: `url(#${p}softShadowMid)`, style: "mix-blend-mode:screen;" } : {});
    shadowCausticPath = el("path", {
      d: "M 16 16 L 52 52",
      fill: "none",
      stroke: pal.caustic,
      "stroke-width": "5.2",
      "stroke-linecap": "round",
      "data-manta-role": `${p}caustic`,
    });
    shadowCausticG.appendChild(shadowCausticPath);

    rotGroup.appendChild(shadowUmbraG);
    rotGroup.appendChild(shadowCausticG);
  }

  const liftGroup = el("g");
  rotGroup.appendChild(liftGroup);

  const sonarUnderG = el("g", { style: "display:none;" });
  sonarUnderG.appendChild(el("path", {
    d: "M 10 10 L -26 -2 C -14 -20, -2 -25, 16 -22 Z",
    fill: `url(#${p}sonarBeamGrad)`,
    opacity: "0.70",
  }));

  const surfacedUnderG = el("g", { transform: "translate(32, 32) rotate(-42)", style: "display:none;" });
  const menRing1 = el("ellipse", { cx: "0", cy: "0", fill: "none", stroke: `url(#${p}meniscusRingGrad)`, "stroke-width": "1.7" });
  const menRing2 = el("ellipse", { cx: "0", cy: "0", fill: "none", stroke: `url(#${p}meniscusRingGrad)`, "stroke-width": "1.4" });
  surfacedUnderG.appendChild(menRing1);
  surfacedUnderG.appendChild(menRing2);

  liftGroup.appendChild(sonarUnderG);
  liftGroup.appendChild(surfacedUnderG);

  const ventralEl = el("path", { fill: `url(#${p}mantaVentralGrad)`, transform: "translate(1.6, 2.8)" });
  const dorsalEl = el("path", {
    fill: `url(#${p}mantaCoreGrad)`,
    stroke: `url(#${p}mantaRimGrad)`,
    "stroke-width": "1.65",
    "stroke-linejoin": "round",
  });
  const spineGlowAttr = allowFilters ? `url(#${p}spineGlow)` : null;
  const spineEl = el("path", {
    d: "M 13.5 13.5 L 50 50",
    fill: "none",
    stroke: pal.spine,
    "stroke-width": "2.0",
    "stroke-linecap": "round",
    "stroke-opacity": "0.90",
    filter: spineGlowAttr,
    "data-manta-role": `${p}spine`,
  });
  const pulseEl = el("circle", { r: "2.5", fill: "#FFFFFF", filter: spineGlowAttr });

  const gillR1 = el("path", { fill: "none", stroke: "#FFFFFF", "stroke-width": "1.45", "stroke-linecap": "round" });
  const gillR2 = el("path", { fill: "none", stroke: pal.gill2, "stroke-width": "1.15", "stroke-linecap": "round", "data-manta-role": `${p}gill2` });
  const gillL1 = el("path", { fill: "none", stroke: "#FFFFFF", "stroke-width": "1.45", "stroke-linecap": "round" });
  const gillL2 = el("path", { fill: "none", stroke: pal.gill2, "stroke-width": "1.15", "stroke-linecap": "round", "data-manta-role": `${p}gill2` });

  const sheenEl = el("ellipse", { ry: "4.1", fill: "#FFFFFF", "fill-opacity": "0.56" });
  const noseJewel = el("circle", { cx: "10.6", cy: "10.6", r: "1.7", fill: "#FFFFFF" });

  liftGroup.appendChild(ventralEl);
  liftGroup.appendChild(dorsalEl);
  liftGroup.appendChild(spineEl);
  liftGroup.appendChild(pulseEl);
  liftGroup.appendChild(gillR1);
  liftGroup.appendChild(gillR2);
  liftGroup.appendChild(gillL1);
  liftGroup.appendChild(gillL2);
  liftGroup.appendChild(sheenEl);
  liftGroup.appendChild(noseJewel);

  const sonarOverG = el("g", { style: "display:none;" });
  const sonarArcs = [
    el("path", { fill: "none", stroke: pal.sonarArcs[0], "stroke-linecap": "round", filter: spineGlowAttr, "data-manta-role": `${p}sonar-arc-0` }),
    el("path", { fill: "none", stroke: pal.sonarArcs[1], "stroke-linecap": "round", filter: spineGlowAttr, "data-manta-role": `${p}sonar-arc-1` }),
    el("path", { fill: "none", stroke: pal.sonarArcs[2], "stroke-linecap": "round", filter: spineGlowAttr, "data-manta-role": `${p}sonar-arc-2` }),
  ];
  sonarArcs.forEach((arc) => sonarOverG.appendChild(arc));
  sonarOverG.appendChild(el("circle", { cx: "17.5", cy: "11.5", r: "1.7", fill: pal.sonarDot, filter: spineGlowAttr, "data-manta-role": `${p}sonar-dot` }));
  sonarOverG.appendChild(el("circle", { cx: "11.5", cy: "17.5", r: "1.7", fill: pal.sonarDot, filter: spineGlowAttr, "data-manta-role": `${p}sonar-dot` }));

  const surfacedOverG = el("g", { style: "display:none;" });
  const pearlSpecs = [
    { bx: 53, by: 20, br: 3.0, off: 0.0 },
    { bx: 18, by: 52, br: 2.6, off: 0.33 },
    { bx: 52, by: 49, br: 2.2, off: 0.66 },
  ];
  const pearlNodes = pearlSpecs.map((sp) => {
    const pg = el("g");
    pg.appendChild(el("circle", { cx: "0", cy: "0", r: String(sp.br), fill: `url(#${p}pearlBubbleGrad)`, stroke: pal.pearlStroke, "stroke-width": "0.7", "data-manta-role": `${p}pearl-circle` }));
    pg.appendChild(el("circle", { cx: f2(-sp.br * 0.34), cy: f2(-sp.br * 0.34), r: f2(sp.br * 0.34), fill: "#FFFFFF" }));
    surfacedOverG.appendChild(pg);
    return { g: pg, spec: sp };
  });

  const centerBubbleG = el("g");
  centerBubbleG.appendChild(el("circle", { cx: "1.5", cy: "2.8", r: "13.8", fill: "#010514", "fill-opacity": "0.45", filter: allowFilters ? `url(#${p}softShadowNear)` : null }));
  centerBubbleG.appendChild(el("circle", { cx: "0", cy: "0", r: "13.0", fill: `url(#${p}prismSealFill)`, stroke: `url(#${p}prismSealRim)`, "stroke-width": "1.4" }));
  centerBubbleG.appendChild(el("circle", { cx: "0", cy: "0", r: "10.4", fill: "none", stroke: pal.sealInner, "stroke-opacity": "0.36", "stroke-width": "0.85", "data-manta-role": `${p}seal-inner` }));
  centerBubbleG.appendChild(el("ellipse", { cx: "-4.2", cy: "-5.2", rx: "5.5", ry: "2.4", transform: "rotate(-36 -4.2 -5.2)", fill: "#FFFFFF", "fill-opacity": "0.74" }));
  centerBubbleG.appendChild(el("path", {
    d: "M -4.8 0.5 L -1.3 4.0 L 5.2 -3.5",
    fill: "none",
    stroke: "#FFFFFF",
    "stroke-width": "2.4",
    "stroke-linecap": "round",
    "stroke-linejoin": "round",
    filter: spineGlowAttr,
  }));
  surfacedOverG.appendChild(centerBubbleG);

  liftGroup.appendChild(sonarOverG);
  liftGroup.appendChild(surfacedOverG);

  parentSvgGroup.appendChild(root);

  return {
    idPrefix: p,
    allowFilters,
    root,
    rotGroup,
    shadowUmbraG,
    shadowUmbraPath,
    shadowCausticG,
    shadowCausticPath,
    liftGroup,
    sonarUnderG,
    surfacedUnderG,
    menRing1,
    menRing2,
    ventralEl,
    dorsalEl,
    spineEl,
    pulseEl,
    gillR1,
    gillR2,
    gillL1,
    gillL2,
    sheenEl,
    sonarOverG,
    sonarArcs,
    surfacedOverG,
    pearlNodes,
    centerBubbleG,
  };
}

function updatePelagicMantaRig(rig, opts) {
  const st = computeMantaState(opts);
  const x = opts.x ?? 0;
  const y = opts.y ?? 0;
  const unitScale = opts.unitScale ?? 0.60;
  const headingDeg = opts.headingDeg ?? 0;
  const mode = opts.mode || "idle";

  rig.root.setAttribute("transform", `translate(${f2(x)}, ${f2(y)}) scale(${f2(unitScale)}) translate(${-PIVOT_X}, ${-PIVOT_Y})`);
  rig.rotGroup.setAttribute("transform", `rotate(${f2(headingDeg)} ${PIVOT_X} ${PIVOT_Y})`);

  const p = rig.idPrefix || "";
  if (rig.shadowUmbraG) {
    const umbraXf = `translate(${f2(34 + st.shDx)}, ${f2(34 + st.shDy)}) rotate(45) scale(${f2(st.lenScale)}, ${f2(st.widthScale)}) rotate(-45) translate(-34, -34)`;
    rig.shadowUmbraG.setAttribute("transform", umbraXf);
    rig.shadowUmbraG.setAttribute("opacity", f2(st.umbraOp));
    if (rig.allowFilters) {
      const shFilterName = st.tFar < 0.36 ? "softShadowNear" : (st.tFar < 0.72 ? "softShadowMid" : "softShadowFar");
      rig.shadowUmbraG.setAttribute("filter", `url(#${p}${shFilterName})`);
    }
    rig.shadowUmbraPath.setAttribute("d", st.mantaPath);

    rig.shadowCausticG.setAttribute("transform", umbraXf);
    rig.shadowCausticG.setAttribute("opacity", f2(st.causticOp));
    rig.shadowCausticPath.setAttribute("d", st.spinePath);
  }

  rig.liftGroup.setAttribute("transform", `translate(${f2(st.liftX)}, ${f2(st.liftY)})`);
  rig.ventralEl.setAttribute("d", st.ventralPath);
  rig.dorsalEl.setAttribute("d", st.mantaPath);
  rig.spineEl.setAttribute("d", st.spinePath);

  if (mode === "hold") {
    rig.dorsalEl.setAttribute("fill", `url(#${p}mantaHoldGrad)`);
  } else if (mode === "error") {
    rig.dorsalEl.setAttribute("fill", `url(#${p}mantaErrorGrad)`);
  } else {
    rig.dorsalEl.setAttribute("fill", `url(#${p}mantaCoreGrad)`);
  }

  const pulsePos = (st.phase * 1.45) % 1.0;
  const tB = pulsePos;
  const omB = 1 - tB;
  const spineEndX = 13.5 + (st.tailX - 13.5) * 0.78;
  const spineEndY = 13.5 + (st.tailY - 13.5) * 0.78;
  const px = omB * omB * 13.5 + 2 * omB * tB * 37.5 + tB * tB * spineEndX;
  const py = omB * omB * 13.5 + 2 * omB * tB * 37.5 + tB * tB * spineEndY;
  rig.pulseEl.setAttribute("cx", f2(px));
  rig.pulseEl.setAttribute("cy", f2(py));
  rig.pulseEl.setAttribute("fill-opacity", f2(1 - pulsePos * 0.52));

  const gillOp1 = f2(Math.min(0.92, 0.48 + 0.40 * st.thrustRoot));
  const gillOp2 = f2(Math.min(0.88, 0.38 + 0.40 * st.thrustMid));
  rig.gillR1.setAttribute("d", `M 24 18 C 35 ${f2(17.5 - st.thrustRoot * 2.2)}, 46 ${f2(21 - st.thrustMid * 2.4)}, ${f2(55 + st.thrustTip * 2.5)} ${f2(28 + st.thrustTip * 1.5)}`);
  rig.gillR1.setAttribute("stroke-opacity", gillOp1);
  rig.gillR2.setAttribute("d", `M 29 24 C 38 ${f2(23.5 - st.thrustRoot * 1.6)}, 46 ${f2(26.5 - st.thrustMid * 1.8)}, ${f2(52 + st.thrustTip * 2.0)} ${f2(33 + st.thrustTip * 1.2)}`);
  rig.gillR2.setAttribute("stroke-opacity", gillOp2);
  rig.gillL1.setAttribute("d", `M 18 24 C ${f2(17.5 - st.thrustRoot * 2.2)} 35, ${f2(21 - st.thrustMid * 2.4)} 46, ${f2(28 + st.thrustTip * 1.5)} ${f2(55 + st.thrustTip * 2.5)}`);
  rig.gillL1.setAttribute("stroke-opacity", gillOp1);
  rig.gillL2.setAttribute("d", `M 24 29 C ${f2(23.5 - st.thrustRoot * 1.6)} 38, ${f2(26.5 - st.thrustMid * 1.8)} 46, ${f2(33 + st.thrustTip * 1.2)} ${f2(52 + st.thrustTip * 2.0)}`);
  rig.gillL2.setAttribute("stroke-opacity", gillOp2);

  const sx = 28.5 + st.thrustRoot * 1.4;
  const sy = 24.0 - st.thrustRoot * 1.0;
  rig.sheenEl.setAttribute("cx", f2(sx));
  rig.sheenEl.setAttribute("cy", f2(sy));
  rig.sheenEl.setAttribute("rx", f2(9.5 + st.thrustRoot * 0.8));
  rig.sheenEl.setAttribute("transform", `rotate(-42 ${f2(sx)} ${f2(sy)})`);

  const isSonar = mode === "sonar";
  const isDone = mode === "done";
  rig.sonarUnderG.style.display = isSonar ? "" : "none";
  rig.sonarOverG.style.display = isSonar ? "" : "none";
  rig.surfacedUnderG.style.display = isDone ? "" : "none";
  rig.surfacedOverG.style.display = isDone ? "" : "none";

  if (isSonar) {
    rig.sonarUnderG.setAttribute("transform", `rotate(${f2(Math.sin(st.a) * 16)} 10 10)`);
    for (let k = 0; k < 3; k++) {
      const sp = (st.phase + k / 3) % 1.0;
      const dist = 5 + sp * 26;
      const cx = 10 - dist * 0.60;
      const cy = 10 - dist * 0.60;
      const span = 11 + sp * 24;
      const fade = Math.sin(sp * Math.PI) * (1 - sp * 0.25);
      const arc = rig.sonarArcs[k];
      arc.setAttribute(
        "d",
        `M ${f2(cx + span * 0.80)} ${f2(cy - span * 0.44)} Q ${f2(cx - dist * 0.38)} ${f2(cy - dist * 0.38)} ${f2(cx - span * 0.44)} ${f2(cy + span * 0.80)}`
      );
      arc.setAttribute("stroke-width", f2(2.2 - sp * 1.0));
      arc.setAttribute("stroke-opacity", f2(fade * 0.94));
    }
  } else if (isDone) {
    const r1 = 21 + ((st.phase * 25) % 25);
    const r1Op = (1 - ((st.phase * 25) % 25) / 25) * 0.86;
    const r2 = 21 + (((st.phase + 0.5) * 25) % 25);
    const r2Op = (1 - (((st.phase + 0.5) * 25) % 25) / 25) * 0.86;

    rig.menRing1.setAttribute("rx", f2(r1 * 1.18));
    rig.menRing1.setAttribute("ry", f2(r1 * 0.65));
    rig.menRing1.setAttribute("stroke-opacity", f2(r1Op));

    rig.menRing2.setAttribute("rx", f2(r2 * 1.18));
    rig.menRing2.setAttribute("ry", f2(r2 * 0.65));
    rig.menRing2.setAttribute("stroke-opacity", f2(r2Op));

    for (const pn of rig.pearlNodes) {
      const bp = (st.phase + pn.spec.off) % 1.0;
      const pxb = pn.spec.bx + Math.sin((bp + pn.spec.off) * TAU) * 2.0;
      const pyb = pn.spec.by - bp * 14.0;
      pn.g.setAttribute("transform", `translate(${f2(pxb)}, ${f2(pyb)})`);
      pn.g.setAttribute("opacity", f2(Math.sin(bp * Math.PI) * 0.92));
    }

    const bubScale = 1.0 + Math.sin(st.a) * 0.045;
    rig.centerBubbleG.setAttribute("transform", `translate(31, ${f2(31 + Math.sin(st.a) * 1.1)}) scale(${f2(bubScale)})`);
  }

  return {
    state: st,
    pose: computeWorldPose(st, x, y, unitScale, headingDeg),
  };
}

function computeLiquidBlobPath(cx, cy, baseR, harmonics, steps) {
  const N = steps || 72;
  const pts = new Array(N);
  for (let i = 0; i < N; i++) {
    const th = (i / N) * TAU;
    let r = baseR;
    for (let k = 0; k < harmonics.length; k++) {
      const h = harmonics[k];
      r += h.amp * Math.sin(h.freq * th + h.phase);
    }
    pts[i] = { x: cx + r * Math.cos(th), y: cy + r * Math.sin(th) };
  }
  let d = "";
  for (let i = 0; i < N; i++) {
    const p0 = pts[(i - 1 + N) % N];
    const p1 = pts[i];
    const p2 = pts[(i + 1) % N];
    const p3 = pts[(i + 2) % N];
    const c1x = p1.x + (p2.x - p0.x) / 6;
    const c1y = p1.y + (p2.y - p0.y) / 6;
    const c2x = p2.x - (p3.x - p1.x) / 6;
    const c2y = p2.y - (p3.y - p1.y) / 6;
    if (i === 0) d += `M ${f2(p1.x)} ${f2(p1.y)} `;
    d += `C ${f2(c1x)} ${f2(c1y)}, ${f2(c2x)} ${f2(c2y)}, ${f2(p2.x)} ${f2(p2.y)} `;
  }
  return d + "Z";
}

function getLiquidSphereDefsMarkup(colorId, idPrefix) {
  const pal = getMantaPalette(colorId);
  const p = idPrefix || "";
  return `
    <filter id="${p}lqBlurSoft" x="-80%" y="-80%" width="260%" height="260%">
      <feGaussianBlur stdDeviation="5.8"/>
    </filter>
    <filter id="${p}lqBlurLobe" x="-60%" y="-60%" width="220%" height="220%">
      <feGaussianBlur stdDeviation="3.2"/>
    </filter>
    <filter id="${p}lqDropShadow" x="-50%" y="-50%" width="200%" height="220%">
      <feDropShadow dx="0" dy="6" stdDeviation="7" flood-color="#0F172A" flood-opacity="0.13"/>
      <feDropShadow dx="0" dy="1.5" stdDeviation="2" flood-color="#0F172A" flood-opacity="0.06"/>
    </filter>
    <radialGradient id="${p}lqShellGrad" cx="34%" cy="28%" r="72%">
      <stop offset="0%" stop-color="#FFFFFF" stop-opacity="0.97"/>
      <stop offset="44%" stop-color="${pal.core[0]}" stop-opacity="0.78"/>
      <stop offset="82%" stop-color="${pal.core[1]}" stop-opacity="0.48"/>
      <stop offset="100%" stop-color="${pal.core[2]}" stop-opacity="0.74"/>
    </radialGradient>
    <radialGradient id="${p}lqLobeAGrad" cx="40%" cy="40%" r="62%">
      <stop offset="0%" stop-color="${pal.core[1]}" stop-opacity="0.96"/>
      <stop offset="100%" stop-color="${pal.core[2]}" stop-opacity="0.14"/>
    </radialGradient>
    <radialGradient id="${p}lqLobeBGrad" cx="60%" cy="55%" r="62%">
      <stop offset="0%" stop-color="${pal.rim[2]}" stop-opacity="0.86"/>
      <stop offset="100%" stop-color="${pal.ventral[1]}" stop-opacity="0.08"/>
    </radialGradient>
    <clipPath id="${p}lqClip">
      <path id="${p}lqClipPath" d="M 80 44 Z"/>
    </clipPath>
  `;
}

function createPelagicLiquidSphereRig(parentSvg, colorId, idPrefix) {
  const pal = getMantaPalette(colorId);
  const p = idPrefix || "";
  const NS = "http://www.w3.org/2000/svg";
  const el = (tag, attrs) => {
    const n = document.createElementNS(NS, tag);
    if (attrs) {
      for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v);
    }
    return n;
  };

  const root = el("g");
  const causticEl = el("ellipse", {
    fill: pal.caustic,
    filter: `url(#${p}lqBlurSoft)`,
    "data-manta-role": `${p}lq-caustic`,
  });
  const bodyG = el("g", { filter: `url(#${p}lqDropShadow)` });
  const shellEl = el("path", { fill: `url(#${p}lqShellGrad)` });
  const clippedG = el("g", { "clip-path": `url(#${p}lqClip)` });
  const lobeBEl = el("path", { fill: `url(#${p}lqLobeBGrad)`, filter: `url(#${p}lqBlurLobe)` });
  const lobeAEl = el("path", { fill: `url(#${p}lqLobeAGrad)`, filter: `url(#${p}lqBlurLobe)` });
  const specEl = el("circle", { fill: "#FFFFFF", opacity: "0.78", filter: `url(#${p}lqBlurLobe)` });
  clippedG.appendChild(lobeBEl);
  clippedG.appendChild(lobeAEl);
  clippedG.appendChild(specEl);

  const innerMeniscusEl = el("path", { fill: "none", stroke: "#FFFFFF", "stroke-width": "0.8", opacity: "0.52" });
  const outerSpecRimEl = el("path", { fill: "none", stroke: "#FFFFFF", "stroke-width": "1.35", opacity: "0.96" });
  const outerTintRimEl = el("path", {
    fill: "none",
    stroke: pal.rim[1],
    "stroke-width": "0.7",
    opacity: "0.62",
    "data-manta-role": `${p}lq-rim`,
  });

  bodyG.appendChild(shellEl);
  bodyG.appendChild(clippedG);
  bodyG.appendChild(innerMeniscusEl);
  bodyG.appendChild(outerSpecRimEl);
  bodyG.appendChild(outerTintRimEl);

  root.appendChild(causticEl);
  root.appendChild(bodyG);
  parentSvg.appendChild(root);

  return {
    idPrefix: p,
    parentSvg,
    root,
    causticEl,
    shellEl,
    lobeAEl,
    lobeBEl,
    specEl,
    innerMeniscusEl,
    outerSpecRimEl,
    outerTintRimEl,
  };
}

function updatePelagicLiquidSphereRig(rig, opts) {
  const cx = opts.cx ?? 80;
  const cy = opts.cy ?? 44;
  const baseR = opts.baseR ?? 11;
  const energy = Math.max(0.05, Math.min(1.15, opts.energy ?? 0.08));
  const bLow = opts.bandLow ?? energy;
  const bMid = opts.bandMid ?? energy;
  const bHigh = opts.bandHigh ?? energy * 0.7;
  const t = opts.time ?? 0;

  const outerD = computeLiquidBlobPath(cx, cy, baseR, [
    { freq: 3, amp: (1.2 + bLow * 2.3) * energy, phase: 0.45 + t * 4.1 },
    { freq: 4, amp: (0.8 + bMid * 1.4) * energy, phase: 1.85 - t * 3.2 },
    { freq: 5, amp: (0.4 + bHigh * 0.9) * energy, phase: 0.90 + t * 5.5 },
  ], 64);

  const lobe1D = computeLiquidBlobPath(
    cx - Math.cos(t * 2.7) * 4.2 * energy,
    cy + Math.sin(t * 2.3) * 3.2 * energy,
    baseR * 0.80,
    [
      { freq: 2, amp: (2.2 + bLow * 3.2) * energy, phase: 0.8 + t * 3.7 },
      { freq: 3, amp: (1.6 + bMid * 2.2) * energy, phase: 2.2 - t * 4.4 },
    ],
    56
  );

  const lobe2D = computeLiquidBlobPath(
    cx + Math.sin(t * 3.0) * 4.6 * energy,
    cy - Math.cos(t * 2.5) * 3.3 * energy,
    baseR * 0.72,
    [
      { freq: 3, amp: (2.0 + bMid * 2.6) * energy, phase: 3.5 + t * 4.8 },
      { freq: 5, amp: (1.1 + bHigh * 1.6) * energy, phase: 1.1 - t * 3.5 },
    ],
    56
  );

  const innerMeniscusD = computeLiquidBlobPath(cx, cy, baseR * 0.88, [
    { freq: 3, amp: (0.9 + bLow * 1.6) * energy, phase: 0.45 + t * 4.1 },
    { freq: 4, amp: (0.5 + bMid * 1.0) * energy, phase: 1.85 - t * 3.2 },
  ], 56);

  const clipPathEl = rig.parentSvg.ownerDocument.getElementById(`${rig.idPrefix}lqClipPath`);
  if (clipPathEl) clipPathEl.setAttribute("d", outerD);

  rig.causticEl.setAttribute("cx", f2(cx));
  rig.causticEl.setAttribute("cy", f2(cy + baseR * 0.88));
  rig.causticEl.setAttribute("rx", f2(baseR * (0.80 + 0.16 * energy)));
  rig.causticEl.setAttribute("ry", f2(baseR * 0.28));
  rig.causticEl.setAttribute("opacity", f2(0.16 + 0.18 * energy));

  rig.shellEl.setAttribute("d", outerD);
  rig.lobeAEl.setAttribute("d", lobe1D);
  rig.lobeBEl.setAttribute("d", lobe2D);
  rig.specEl.setAttribute("cx", f2(cx - baseR * 0.28));
  rig.specEl.setAttribute("cy", f2(cy - baseR * 0.30));
  rig.specEl.setAttribute("r", f2(baseR * 0.36));

  rig.innerMeniscusEl.setAttribute("d", innerMeniscusD);
  rig.outerSpecRimEl.setAttribute("d", outerD);
  rig.outerTintRimEl.setAttribute("d", outerD);
}

/* ============================================================================
 * ZERO-FILTER 120Hz CANVAS 2D RENDERERS (Eliminates 685 MB Skia SVG Filter FBOs)
 * ============================================================================ */

const _blobBufX = new Float64Array(96);
const _blobBufY = new Float64Array(96);

function traceLiquidBlobOnCanvas(ctx, cx, cy, baseR, h0, h1, h2, steps) {
  const N = Math.min(96, steps || 64);
  for (let i = 0; i < N; i++) {
    const th = (i / N) * TAU;
    let r = baseR;
    if (h0) r += h0.amp * Math.sin(h0.freq * th + h0.phase);
    if (h1) r += h1.amp * Math.sin(h1.freq * th + h1.phase);
    if (h2) r += h2.amp * Math.sin(h2.freq * th + h2.phase);
    _blobBufX[i] = cx + r * Math.cos(th);
    _blobBufY[i] = cy + r * Math.sin(th);
  }
  ctx.beginPath();
  ctx.moveTo(_blobBufX[0], _blobBufY[0]);
  for (let i = 0; i < N; i++) {
    const i0 = (i - 1 + N) % N;
    const i1 = i;
    const i2 = (i + 1) % N;
    const i3 = (i + 2) % N;
    const c1x = _blobBufX[i1] + (_blobBufX[i2] - _blobBufX[i0]) / 6;
    const c1y = _blobBufY[i1] + (_blobBufY[i2] - _blobBufY[i0]) / 6;
    const c2x = _blobBufX[i2] - (_blobBufX[i3] - _blobBufX[i1]) / 6;
    const c2y = _blobBufY[i2] - (_blobBufY[i3] - _blobBufY[i1]) / 6;
    ctx.bezierCurveTo(c1x, c1y, c2x, c2y, _blobBufX[i2], _blobBufY[i2]);
  }
  ctx.closePath();
}

function drawPelagicLiquidSphereCanvas(ctx, widthDip, heightDip, dpr, opts, colorId) {
  if (!ctx) return;
  const pal = getMantaPalette(colorId);
  const cx = opts.cx ?? 122;
  const cy = opts.cy ?? 54;
  const baseR = opts.baseR ?? 29;
  const energy = Math.max(0.05, Math.min(1.15, opts.energy ?? 0.28));
  const bLow = opts.bandLow ?? energy;
  const bMid = opts.bandMid ?? energy;
  const bHigh = opts.bandHigh ?? energy * 0.7;
  const t = opts.time ?? 0;

  ctx.save();
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, widthDip, heightDip);

  // 1. Analytical soft caustic floor glow (replaces #lqBlurSoft without Skia FBO blur)
  ctx.save();
  ctx.translate(cx, cy + baseR * 0.90);
  ctx.scale(baseR * (1.25 + 0.20 * energy), baseR * 0.54);
  const causticGrad = ctx.createRadialGradient(0, 0, 0, 0, 0, 1);
  causticGrad.addColorStop(0, hexToRgba(pal.caustic, 0.20 + 0.22 * energy));
  causticGrad.addColorStop(0.55, hexToRgba(pal.caustic, 0.08 + 0.08 * energy));
  causticGrad.addColorStop(1, hexToRgba(pal.caustic, 0));
  ctx.fillStyle = causticGrad;
  ctx.beginPath();
  ctx.arc(0, 0, 1, 0, TAU);
  ctx.fill();
  ctx.restore();

  // 2. Analytical soft drop shadow (replaces #lqDropShadow)
  ctx.save();
  ctx.translate(cx, cy + 6);
  ctx.scale(baseR * 1.24, baseR * 1.20);
  const dropGrad = ctx.createRadialGradient(0, 0, 0.42, 0, 0, 1);
  dropGrad.addColorStop(0, "rgba(15, 23, 42, 0.15)");
  dropGrad.addColorStop(0.55, "rgba(15, 23, 42, 0.06)");
  dropGrad.addColorStop(1, "rgba(15, 23, 42, 0)");
  ctx.fillStyle = dropGrad;
  ctx.beginPath();
  ctx.arc(0, 0, 1, 0, TAU);
  ctx.fill();
  ctx.restore();

  // 3. Outer liquid shell + native Canvas2D clip (replaces <clipPath id="lqClipPath"> DOM churn!)
  const hOut0 = { freq: 3, amp: (1.2 + bLow * 2.3) * energy, phase: 0.45 + t * 4.1 };
  const hOut1 = { freq: 4, amp: (0.8 + bMid * 1.4) * energy, phase: 1.85 - t * 3.2 };
  const hOut2 = { freq: 5, amp: (0.4 + bHigh * 0.9) * energy, phase: 0.90 + t * 5.5 };
  traceLiquidBlobOnCanvas(ctx, cx, cy, baseR, hOut0, hOut1, hOut2, 64);

  const shellGrad = ctx.createRadialGradient(
    cx - baseR * 0.32,
    cy - baseR * 0.44,
    baseR * 0.05,
    cx,
    cy,
    baseR * 1.38
  );
  shellGrad.addColorStop(0, "rgba(255, 255, 255, 0.97)");
  shellGrad.addColorStop(0.44, hexToRgba(pal.core[0], 0.78));
  shellGrad.addColorStop(0.82, hexToRgba(pal.core[1], 0.48));
  shellGrad.addColorStop(1, hexToRgba(pal.core[2], 0.74));
  ctx.fillStyle = shellGrad;
  ctx.fill();

  ctx.save();
  ctx.clip();

  // Lobe B (feathered radial stops replicate soft stdDeviation=3.2 lobe diffusion)
  const l2x = cx + Math.sin(t * 3.0) * 4.6 * energy;
  const l2y = cy - Math.cos(t * 2.5) * 3.3 * energy;
  const l2r = baseR * 0.76;
  traceLiquidBlobOnCanvas(
    ctx,
    l2x,
    l2y,
    l2r,
    { freq: 3, amp: (2.0 + bMid * 2.6) * energy, phase: 3.5 + t * 4.8 },
    { freq: 5, amp: (1.1 + bHigh * 1.6) * energy, phase: 1.1 - t * 3.5 },
    null,
    48
  );
  const lobeBGrad = ctx.createRadialGradient(l2x + l2r * 0.18, l2y + l2r * 0.1, l2r * 0.05, l2x, l2y, l2r * 1.24);
  lobeBGrad.addColorStop(0, hexToRgba(pal.rim[2], 0.82));
  lobeBGrad.addColorStop(0.72, hexToRgba(pal.ventral[1], 0.22));
  lobeBGrad.addColorStop(1, hexToRgba(pal.ventral[1], 0.02));
  ctx.fillStyle = lobeBGrad;
  ctx.fill();

  // Lobe A
  const l1x = cx - Math.cos(t * 2.7) * 4.2 * energy;
  const l1y = cy + Math.sin(t * 2.3) * 3.2 * energy;
  const l1r = baseR * 0.84;
  traceLiquidBlobOnCanvas(
    ctx,
    l1x,
    l1y,
    l1r,
    { freq: 2, amp: (2.2 + bLow * 3.2) * energy, phase: 0.8 + t * 3.7 },
    { freq: 3, amp: (1.6 + bMid * 2.2) * energy, phase: 2.2 - t * 4.4 },
    null,
    48
  );
  const lobeAGrad = ctx.createRadialGradient(l1x - l1r * 0.2, l1y - l1r * 0.2, l1r * 0.05, l1x, l1y, l1r * 1.24);
  lobeAGrad.addColorStop(0, hexToRgba(pal.core[1], 0.92));
  lobeAGrad.addColorStop(0.75, hexToRgba(pal.core[2], 0.24));
  lobeAGrad.addColorStop(1, hexToRgba(pal.core[2], 0.04));
  ctx.fillStyle = lobeAGrad;
  ctx.fill();

  // Feathered Specular Orb Highlight
  const spX = cx - baseR * 0.28;
  const spY = cy - baseR * 0.30;
  const spR = baseR * 0.52;
  const specGrad = ctx.createRadialGradient(spX, spY, 0, spX, spY, spR);
  specGrad.addColorStop(0, "rgba(255, 255, 255, 0.84)");
  specGrad.addColorStop(0.55, "rgba(255, 255, 255, 0.36)");
  specGrad.addColorStop(1, "rgba(255, 255, 255, 0)");
  ctx.fillStyle = specGrad;
  ctx.beginPath();
  ctx.arc(spX, spY, spR, 0, TAU);
  ctx.fill();

  ctx.restore();

  // 4. Inner Meniscus & Outer Specular / Tinted Rims
  traceLiquidBlobOnCanvas(
    ctx,
    cx,
    cy,
    baseR * 0.88,
    { freq: 3, amp: (0.9 + bLow * 1.6) * energy, phase: 0.45 + t * 4.1 },
    { freq: 4, amp: (0.5 + bMid * 1.0) * energy, phase: 1.85 - t * 3.2 },
    null,
    48
  );
  ctx.strokeStyle = "rgba(255, 255, 255, 0.52)";
  ctx.lineWidth = 0.8;
  ctx.stroke();

  traceLiquidBlobOnCanvas(ctx, cx, cy, baseR, hOut0, hOut1, hOut2, 64);
  ctx.strokeStyle = "rgba(255, 255, 255, 0.96)";
  ctx.lineWidth = 1.35;
  ctx.stroke();
  ctx.strokeStyle = hexToRgba(pal.rim[1], 0.62);
  ctx.lineWidth = 0.7;
  ctx.stroke();

  ctx.restore();
}

let _cachedShadowSprite = null;
let _sonarConePath2D = null;

function ensureShadowSprite() {
  if (_cachedShadowSprite || typeof document === "undefined") return _cachedShadowSprite;
  try {
    const cv = document.createElement("canvas");
    cv.width = 160;
    cv.height = 160;
    const c = cv.getContext("2d");
    const st = computeMantaState({ phase: 0.2, flapAmp: 0.9, fluidLoad: 0.15, turnBias: 0 });
    c.save();
    c.translate(42, 42);
    // One-time startup bake of soft Gaussian umbra silhouette (never executed per frame!)
    c.filter = "blur(7.5px)";
    c.fillStyle = "#00030A";
    c.fill(new Path2D(st.mantaPath));
    c.restore();
    _cachedShadowSprite = cv;
  } catch {}
  return _cachedShadowSprite;
}

function drawWakeAndRipplesCanvas(ctx, livePts, ripple, now, colorId) {
  if (!ctx) return;
  const pal = getMantaPalette(colorId);

  if (Array.isArray(livePts) && livePts.length >= 2) {
    const oldest = livePts[0];
    const newest = livePts[livePts.length - 1];
    if (Math.hypot(newest.x - oldest.x, newest.y - oldest.y) > 0.5) {
      ctx.save();
      const wg = ctx.createLinearGradient(oldest.x, oldest.y, newest.x, newest.y);
      wg.addColorStop(0, hexToRgba(pal.wake[0], 0));
      wg.addColorStop(0.48, hexToRgba(pal.wake[1], 0.48));
      wg.addColorStop(1, hexToRgba(pal.wake[2], 0.94));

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

      // Multi-pass analytical bioluminescent wake glow (replaces #wakeGlow SVG blur filter)
      ctx.globalAlpha = 0.16;
      ctx.lineWidth = 8.4;
      ctx.stroke();

      ctx.globalAlpha = 0.30;
      ctx.lineWidth = 5.2;
      ctx.stroke();

      ctx.globalAlpha = 0.96;
      ctx.lineWidth = 2.7;
      ctx.stroke();
      ctx.restore();
    }
  }

  if (ripple) {
    const k = (now - ripple.start) / 0.56;
    if (k >= 0 && k < 1) {
      const rad = 8 + k * 28;
      const op = (1 - k) * 0.86;
      ctx.save();
      ctx.beginPath();
      ctx.arc(ripple.x, ripple.y, rad, 0, TAU);
      ctx.strokeStyle = hexToRgba(pal.ripple[0], op);
      ctx.lineWidth = Math.max(0.5, 2.2 - k * 1.4);
      ctx.stroke();

      ctx.beginPath();
      ctx.arc(ripple.x, ripple.y, rad * 0.66, 0, TAU);
      ctx.strokeStyle = hexToRgba(pal.ripple[1], op * 0.7);
      ctx.lineWidth = 1.2;
      ctx.stroke();
      ctx.restore();
    }
  }
}

const PEARL_SPECS = [
  { bx: 53, by: 20, br: 3.0, off: 0.0 },
  { bx: 18, by: 52, br: 2.6, off: 0.33 },
  { bx: 52, by: 49, br: 2.2, off: 0.66 },
];

function drawPelagicMantaCanvas(ctx, opts, colorId) {
  const st = computeMantaState(opts);
  const x = opts.x ?? 0;
  const y = opts.y ?? 0;
  const unitScale = opts.unitScale ?? 0.60;
  const headingDeg = opts.headingDeg ?? 0;
  const mode = opts.mode || "idle";
  const pose = computeWorldPose(st, x, y, unitScale, headingDeg);
  if (!ctx || typeof Path2D === "undefined") {
    return { state: st, pose };
  }

  const pal = getMantaPalette(colorId);
  const shadowSprite = opts.showFloorShadow === false ? null : ensureShadowSprite();
  if (!_sonarConePath2D) {
    _sonarConePath2D = new Path2D("M 10 10 L -26 -2 C -14 -20, -2 -25, 16 -22 Z");
  }

  ctx.save();
  ctx.translate(x, y);
  ctx.scale(unitScale, unitScale);
  ctx.translate(-PIVOT_X, -PIVOT_Y);

  // Rotate group around PIVOT (28, 28)
  ctx.translate(PIVOT_X, PIVOT_Y);
  ctx.rotate((headingDeg * Math.PI) / 180);
  ctx.translate(-PIVOT_X, -PIVOT_Y);

  // 1. Whisper-soft anisotropic floor shadow + caustic glow (0 per-frame blur filters!)
  if (shadowSprite && st.umbraOp > 0.004) {
    ctx.save();
    ctx.translate(34 + st.shDx, 34 + st.shDy);
    ctx.rotate(Math.PI * 0.25);
    ctx.scale(st.lenScale, st.widthScale);
    ctx.rotate(-Math.PI * 0.25);
    ctx.translate(-34, -34);

    ctx.globalAlpha = st.umbraOp;
    ctx.drawImage(shadowSprite, -42, -42, 160, 160);

    if (st.causticOp > 0.004) {
      ctx.globalAlpha = 1;
      const cg = ctx.createRadialGradient(32, 32, 2, 32, 32, 26);
      cg.addColorStop(0, hexToRgba(pal.caustic, Math.min(0.45, st.causticOp * 1.3)));
      cg.addColorStop(0.55, hexToRgba(pal.caustic, st.causticOp * 0.45));
      cg.addColorStop(1, hexToRgba(pal.caustic, 0));
      ctx.fillStyle = cg;
      ctx.beginPath();
      ctx.arc(32, 32, 26, 0, TAU);
      ctx.fill();
    }
    ctx.restore();
  }

  // 2. Lift Group
  ctx.translate(st.liftX, st.liftY);

  const isSonar = mode === "sonar";
  const isDone = mode === "done";

  if (isSonar) {
    ctx.save();
    ctx.translate(10, 10);
    ctx.rotate((Math.sin(st.a) * 16 * Math.PI) / 180);
    ctx.translate(-10, -10);
    const sbg = ctx.createRadialGradient(10, 10, 1, -4, -10, 36);
    sbg.addColorStop(0, hexToRgba(pal.sonarBeam[0], 0.38));
    sbg.addColorStop(0.55, hexToRgba(pal.sonarBeam[1], 0.13));
    sbg.addColorStop(1, hexToRgba(pal.sonarBeam[2], 0));
    ctx.fillStyle = sbg;
    ctx.fill(_sonarConePath2D);
    ctx.restore();
  } else if (isDone) {
    const r1 = 21 + ((st.phase * 25) % 25);
    const r1Op = (1 - ((st.phase * 25) % 25) / 25) * 0.86;
    const r2 = 21 + (((st.phase + 0.5) * 25) % 25);
    const r2Op = (1 - (((st.phase + 0.5) * 25) % 25) / 25) * 0.86;
    ctx.save();
    ctx.translate(32, 32);
    ctx.rotate((-42 * Math.PI) / 180);
    const mg = ctx.createLinearGradient(-32, -20, 32, 20);
    mg.addColorStop(0, hexToRgba(pal.meniscus[0], 0.92));
    mg.addColorStop(0.5, hexToRgba(pal.meniscus[1], 0.68));
    mg.addColorStop(1, hexToRgba(pal.meniscus[2], 0.38));
    ctx.strokeStyle = mg;

    ctx.globalAlpha = r1Op;
    ctx.lineWidth = 1.7;
    ctx.beginPath();
    ctx.ellipse(0, 0, r1 * 1.18, r1 * 0.65, 0, 0, TAU);
    ctx.stroke();

    ctx.globalAlpha = r2Op;
    ctx.lineWidth = 1.4;
    ctx.beginPath();
    ctx.ellipse(0, 0, r2 * 1.18, r2 * 0.65, 0, 0, TAU);
    ctx.stroke();
    ctx.restore();
  }

  // Ventral wing
  const ventralPath2D = new Path2D(st.ventralPath);
  ctx.save();
  ctx.translate(1.6, 2.8);
  const vg = ctx.createLinearGradient(13, 13, 62, 62);
  vg.addColorStop(0, hexToRgba(pal.ventral[0], 0.58));
  vg.addColorStop(0.55, hexToRgba(pal.ventral[1], 0.46));
  vg.addColorStop(1, hexToRgba(pal.ventral[2], 0.60));
  ctx.fillStyle = vg;
  ctx.fill(ventralPath2D);
  ctx.restore();

  // Dorsal wing + rim
  const dorsalPath2D = new Path2D(st.mantaPath);
  const dg = ctx.createRadialGradient(29, 30, 2, 34, 34, 44);
  if (mode === "hold") {
    dg.addColorStop(0, "rgba(255, 251, 235, 0.98)");
    dg.addColorStop(0.30, "rgba(253, 230, 138, 0.92)");
    dg.addColorStop(0.70, "rgba(217, 119, 6, 0.88)");
    dg.addColorStop(1, "rgba(39, 19, 5, 0.95)");
  } else if (mode === "error") {
    dg.addColorStop(0, "rgba(255, 241, 242, 0.98)");
    dg.addColorStop(0.30, "rgba(251, 113, 133, 0.92)");
    dg.addColorStop(0.70, "rgba(190, 18, 60, 0.88)");
    dg.addColorStop(1, "rgba(42, 6, 18, 0.95)");
  } else {
    dg.addColorStop(0, hexToRgba(pal.core[0], 0.98));
    dg.addColorStop(0.28, hexToRgba(pal.core[1], 0.92));
    dg.addColorStop(0.68, hexToRgba(pal.core[2], 0.88));
    dg.addColorStop(1, hexToRgba(pal.core[3], 0.95));
  }
  const rg = ctx.createLinearGradient(10, 10, 68, 68);
  rg.addColorStop(0, hexToRgba(pal.rim[0], 0.98));
  rg.addColorStop(0.45, hexToRgba(pal.rim[1], 0.78));
  rg.addColorStop(1, hexToRgba(pal.rim[2], 0.92));

  ctx.fillStyle = dg;
  ctx.fill(dorsalPath2D);
  ctx.strokeStyle = rg;
  ctx.lineWidth = 1.65;
  ctx.lineJoin = "round";
  ctx.stroke(dorsalPath2D);

  // Neural spine + glowing pulse
  const spinePath2D = new Path2D(st.spinePath);
  ctx.lineCap = "round";
  ctx.strokeStyle = hexToRgba(pal.spine, 0.28);
  ctx.lineWidth = 4.6;
  ctx.stroke(spinePath2D);
  ctx.strokeStyle = hexToRgba(pal.spine, 0.90);
  ctx.lineWidth = 2.0;
  ctx.stroke(spinePath2D);

  const pulsePos = (st.phase * 1.45) % 1.0;
  const omB = 1 - pulsePos;
  const spineEndX = 13.5 + (st.tailX - 13.5) * 0.78;
  const spineEndY = 13.5 + (st.tailY - 13.5) * 0.78;
  const px = omB * omB * 13.5 + 2 * omB * pulsePos * 37.5 + pulsePos * pulsePos * spineEndX;
  const py = omB * omB * 13.5 + 2 * omB * pulsePos * 37.5 + pulsePos * pulsePos * spineEndY;
  const pAlpha = 1 - pulsePos * 0.52;

  const pg = ctx.createRadialGradient(px, py, 0.4, px, py, 5.4);
  pg.addColorStop(0, `rgba(255, 255, 255, ${pAlpha.toFixed(3)})`);
  pg.addColorStop(0.45, hexToRgba(pal.spine, pAlpha * 0.45));
  pg.addColorStop(1, hexToRgba(pal.spine, 0));
  ctx.fillStyle = pg;
  ctx.beginPath();
  ctx.arc(px, py, 5.4, 0, TAU);
  ctx.fill();

  // Gills
  const gillOp1 = Math.min(0.92, 0.48 + 0.40 * st.thrustRoot);
  const gillOp2 = Math.min(0.88, 0.38 + 0.40 * st.thrustMid);
  ctx.strokeStyle = `rgba(255, 255, 255, ${gillOp1.toFixed(3)})`;
  ctx.lineWidth = 1.45;
  ctx.beginPath();
  ctx.moveTo(24, 18);
  ctx.bezierCurveTo(35, 17.5 - st.thrustRoot * 2.2, 46, 21 - st.thrustMid * 2.4, 55 + st.thrustTip * 2.5, 28 + st.thrustTip * 1.5);
  ctx.moveTo(18, 24);
  ctx.bezierCurveTo(17.5 - st.thrustRoot * 2.2, 35, 21 - st.thrustMid * 2.4, 46, 28 + st.thrustTip * 1.5, 55 + st.thrustTip * 2.5);
  ctx.stroke();

  ctx.strokeStyle = hexToRgba(pal.gill2, gillOp2);
  ctx.lineWidth = 1.15;
  ctx.beginPath();
  ctx.moveTo(29, 24);
  ctx.bezierCurveTo(38, 23.5 - st.thrustRoot * 1.6, 46, 26.5 - st.thrustMid * 1.8, 52 + st.thrustTip * 2.0, 33 + st.thrustTip * 1.2);
  ctx.moveTo(24, 29);
  ctx.bezierCurveTo(23.5 - st.thrustRoot * 1.6, 38, 26.5 - st.thrustMid * 1.8, 46, 33 + st.thrustTip * 1.2, 52 + st.thrustTip * 2.0);
  ctx.stroke();

  // Dorsal specular sheen & rostral nose jewel
  const sx = 28.5 + st.thrustRoot * 1.4;
  const sy = 24.0 - st.thrustRoot * 1.0;
  ctx.save();
  ctx.translate(sx, sy);
  ctx.rotate((-42 * Math.PI) / 180);
  ctx.fillStyle = "rgba(255, 255, 255, 0.56)";
  ctx.beginPath();
  ctx.ellipse(0, 0, 9.5 + st.thrustRoot * 0.8, 4.1, 0, 0, TAU);
  ctx.fill();
  ctx.restore();

  ctx.fillStyle = "#FFFFFF";
  ctx.beginPath();
  ctx.arc(10.6, 10.6, 1.7, 0, TAU);
  ctx.fill();

  // Sonar over-arcs or Surfaced prism seal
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
      ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.32);
      ctx.lineWidth = (2.2 - sp * 1.0) + 2.4;
      ctx.stroke();
      ctx.strokeStyle = hexToRgba(pal.sonarArcs[k], fade * 0.94);
      ctx.lineWidth = Math.max(0.8, 2.2 - sp * 1.0);
      ctx.stroke();
    }
    ctx.fillStyle = pal.sonarDot;
    ctx.beginPath();
    ctx.arc(17.5, 11.5, 1.7, 0, TAU);
    ctx.arc(11.5, 17.5, 1.7, 0, TAU);
    ctx.fill();
  } else if (isDone) {
    for (let i = 0; i < PEARL_SPECS.length; i++) {
      const sp = PEARL_SPECS[i];
      const bp = (st.phase + sp.off) % 1.0;
      const pxb = sp.bx + Math.sin((bp + sp.off) * TAU) * 2.0;
      const pyb = sp.by - bp * 14.0;
      const pop = Math.sin(bp * Math.PI) * 0.92;
      if (pop > 0.02) {
        ctx.save();
        ctx.translate(pxb, pyb);
        ctx.globalAlpha = pop;
        const pbg = ctx.createRadialGradient(-sp.br * 0.3, -sp.br * 0.3, 0.2, 0, 0, sp.br);
        pbg.addColorStop(0, hexToRgba(pal.pearl[0], 0.92));
        pbg.addColorStop(0.45, hexToRgba(pal.pearl[1], 0.56));
        pbg.addColorStop(1, hexToRgba(pal.pearl[2], 0.35));
        ctx.fillStyle = pbg;
        ctx.strokeStyle = pal.pearlStroke;
        ctx.lineWidth = 0.7;
        ctx.beginPath();
        ctx.arc(0, 0, sp.br, 0, TAU);
        ctx.fill();
        ctx.stroke();
        ctx.fillStyle = "#FFFFFF";
        ctx.beginPath();
        ctx.arc(-sp.br * 0.34, -sp.br * 0.34, sp.br * 0.34, 0, TAU);
        ctx.fill();
        ctx.restore();
      }
    }

    const bubScale = 1.0 + Math.sin(st.a) * 0.045;
    ctx.save();
    ctx.translate(31, 31 + Math.sin(st.a) * 1.1);
    ctx.scale(bubScale, bubScale);

    const sDrop = ctx.createRadialGradient(1.5, 2.8, 6, 1.5, 2.8, 17.5);
    sDrop.addColorStop(0, "rgba(1, 5, 20, 0.44)");
    sDrop.addColorStop(1, "rgba(1, 5, 20, 0)");
    ctx.fillStyle = sDrop;
    ctx.beginPath();
    ctx.arc(1.5, 2.8, 17.5, 0, TAU);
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
    ctx.arc(0, 0, 13.0, 0, TAU);
    ctx.fill();
    ctx.stroke();

    ctx.strokeStyle = hexToRgba(pal.sealInner, 0.36);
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

const PelagicEngine = {
  TAU,
  PIVOT_X,
  PIVOT_Y,
  MANTA_PALETTE_ORDER,
  MANTA_PALETTES,
  getMantaPalette,
  applyMantaPalette,
  hexToRgba,
  wrap01,
  shortestAngle,
  stepCriticallyDamped,
  stepCriticallyDampedAngle,
  fastSmoothEase,
  hydroImpulse,
  computeMantaState,
  localToWorldPoint,
  computeWorldPose,
  getPelagicGradientDefsOnlyMarkup,
  getPelagicSvgDefsMarkup,
  createPelagicMantaRig,
  updatePelagicMantaRig,
  computeLiquidBlobPath,
  getLiquidSphereDefsMarkup,
  createPelagicLiquidSphereRig,
  updatePelagicLiquidSphereRig,
  drawPelagicLiquidSphereCanvas,
  drawWakeAndRipplesCanvas,
  drawPelagicMantaCanvas,
};

if (typeof module !== "undefined" && module.exports) {
  module.exports = PelagicEngine;
}
if (typeof window !== "undefined") {
  window.PelagicEngine = PelagicEngine;
}
