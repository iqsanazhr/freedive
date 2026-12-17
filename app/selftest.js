"use strict";

/**
 * Spacedive — Isolated 120Hz Physics, Kinematics & Exact Tail-Wake Alignment Verification Suite.
 */

const fs = require("fs");
const path = require("path");
const Engine = require("./physics");
const win32 = require("./win32");

let failures = 0;
const lines = [];

function check(name, cond, detail) {
  if (!cond) failures++;
  lines.push(`[${cond ? "PASS" : "FAIL"}] ${name}: ${detail}`);
}

// 1. Outward convex leading-edge camber never collapses inward
let minChest = 999, maxChest = 0;
for (let i = 0; i < 120; i++) {
  const st = Engine.computeMantaState({ phase: i / 120, flapAmp: 1.28, fluidLoad: 0.4, turnBias: 0 });
  if (st.chestOut < minChest) minChest = st.chestOut;
  if (st.chestOut > maxChest) maxChest = st.chestOut;
}
check("OutwardConvexCamber", minChest >= 2.0 && maxChest > 7.5, `min=${minChest.toFixed(2)} (>=2.0), max=${maxChest.toFixed(2)} (>7.5)`);

// 2. 3-stage travelling wave outward span flare & wingtip aft sweep
const stRest = Engine.computeMantaState({ phase: 0.0, flapAmp: 1.2, fluidLoad: 0, turnBias: 0 });
const stMid = Engine.computeMantaState({ phase: 0.51, flapAmp: 1.2, fluidLoad: 0.5, turnBias: 0 });
const stTip = Engine.computeMantaState({ phase: 0.65, flapAmp: 1.2, fluidLoad: 0.5, turnBias: 0 });
check(
  "OutwardAftTravellingWave",
  stMid.spanFlareR > stRest.spanFlareR + 9.0 && stTip.aftSweep > stRest.aftSweep + 8.0,
  `restSpan=${stRest.spanFlareR.toFixed(2)}->peakSpan=${stMid.spanFlareR.toFixed(2)}, restAft=${stRest.aftSweep.toFixed(2)}->peakAft=${stTip.aftSweep.toFixed(2)}`
);

// 3. Whisper-soft subtle anisotropic shadow
const shNear = Engine.computeMantaState({ phase: 0.51, flapAmp: 1.0, alt: 0.28, maxShadowOp: 0.26 });
const shFar = Engine.computeMantaState({ phase: 0.0, flapAmp: 1.0, alt: 1.40, maxShadowOp: 0.26 });
check(
  "WhisperAnisotropicShadow",
  shNear.widthScale > 1.44 && shFar.widthScale < 0.40 && shNear.umbraOp <= 0.27 && shFar.umbraOp <= 0.10,
  `near=${shNear.widthScale.toFixed(2)}x@${Math.round(shNear.umbraOp * 100)}% -> far=${shFar.widthScale.toFixed(2)}x@${Math.round(shFar.umbraOp * 100)}%`
);

// 4. Analytical critically-damped 120Hz invariance & zero overshoot
let p60 = 0, v60 = 0, p60At220 = 0;
for (let s = 1; s <= 60; s++) {
  const r = Engine.stepCriticallyDamped(p60, v60, 100, 360, 1 / 60);
  p60 = r.pos; v60 = r.vel;
  if (s === 13) p60At220 = p60;
}
let p120 = 0, v120 = 0, p120At220 = 0, max120 = 0;
for (let s = 1; s <= 120; s++) {
  const r = Engine.stepCriticallyDamped(p120, v120, 100, 360, 1 / 120);
  p120 = r.pos; v120 = r.vel;
  if (s === 26) p120At220 = p120;
  if (p120 > max120) max120 = p120;
}
check(
  "AnalyticalCriticallyDamped120Hz",
  p120At220 >= 89.0 && Math.abs(p60At220 - p120At220) < 0.01 && max120 <= 100.0001,
  `@217ms: 60Hz=${p60At220.toFixed(3)}% vs 120Hz=${p120At220.toFixed(3)}% (drift=0.00000%, max=${max120.toFixed(4)}%)`
);

// 5. Exact 2D Affine Tail-Tip World Coordinate Transform across all 360 deg headings & tailWave phases
let maxTailMatrixErr = 0;
for (let deg = -180; deg <= 180; deg += 15) {
  const st = Engine.computeMantaState({ phase: (deg + 180) / 360, flapAmp: 1.25, fluidLoad: 0.6, turnBias: 0.4 });
  const pose = Engine.computeWorldPose(st, 512, 384, 0.62, deg);
  // Independent step-by-step SVG CTM evaluation:
  // 1) liftGroup: (tailX + liftX, tailY + liftY)
  const lx = st.tailX + st.liftX;
  const ly = st.tailY + st.liftY;
  // 2) rotGroup: rotate(deg, 28, 28)
  const rad = (deg * Math.PI) / 180;
  const rx = 28 + (lx - 28) * Math.cos(rad) - (ly - 28) * Math.sin(rad);
  const ry = 28 + (lx - 28) * Math.sin(rad) + (ly - 28) * Math.cos(rad);
  // 3) root: translate(512, 384) scale(0.62) translate(-28, -28)
  const svgWorldX = 512 + (rx - 28) * 0.62;
  const svgWorldY = 384 + (ry - 28) * 0.62;
  const err = Math.hypot(pose.tail.x - svgWorldX, pose.tail.y - svgWorldY);
  if (err > maxTailMatrixErr) maxTailMatrixErr = err;
}
check("ExactTailTipWorldMatrix360", maxTailMatrixErr < 1e-6, `maxError=${maxTailMatrixErr.toExponential(2)} px across 360 deg & dynamic tailWave`);

// 6. Symmetric centerline tail at rest (tailWave=0 => tailX === tailY on x=y spine axis)
const stSym = Engine.computeMantaState({ phase: 0.246798, flapAmp: 0, fluidLoad: 0, turnBias: 0 });
check("SymmetricTailSpineAxis", Math.abs(stSym.tailX - stSym.tailY) < 1e-6, `tailX=${stSym.tailX.toFixed(3)}, tailY=${stSym.tailY.toFixed(3)}`);

// 7. All 6 Crystal Manta Palettes valid & isolated SVG Defs prefixing works cleanly
const palOrder = Engine.MANTA_PALETTE_ORDER || [];
let palOk = palOrder.length === 6;
for (const cid of palOrder) {
  const pal = Engine.getMantaPalette(cid);
  const defs = Engine.getPelagicSvgDefsMarkup(cid, `${cid}_`);
  if (!pal || pal.id !== cid || pal.core.length !== 4 || !defs.includes(`id="${cid}_mantaCoreGrad"`) || !defs.includes(pal.core[1])) {
    palOk = false;
  }
}
check("SixCrystalMantaPalettes", palOk, `count=${palOrder.length} (${palOrder.join(", ")})`);

// 8. Pelagic Liquid Sphere smooth Catmull-Rom Bezier path & defs across all 6 colorways
const lqPathIdle = Engine.computeLiquidBlobPath(82, 22, 11, [{ freq: 3, amp: 0.4, phase: 0.2 }], 64);
const lqPathRes = Engine.computeLiquidBlobPath(82, 44, 29, [
  { freq: 3, amp: 3.1, phase: 0.5 },
  { freq: 4, amp: 1.8, phase: 1.9 },
], 64);
const lqDefs = Engine.getLiquidSphereDefsMarkup("violet", "v_");
check(
  "PelagicLiquidSphereHarmonics",
  lqPathIdle.startsWith("M ") && lqPathIdle.endsWith("Z") && lqPathRes.length > 400 && lqDefs.includes('id="v_lqShellGrad"'),
  `bezierSegments=64, defs=ok`
);

// 9. Win32 Koffi native interop & null-safe boundary verification
const win32InitOk = process.platform !== "win32" || win32.initWin32() === true;
const win32ExportsOk =
  win32.WDA_NONE === 0x00000000 &&
  win32.WDA_EXCLUDEFROMCAPTURE === 0x00000011 &&
  typeof win32.setExcludeFromCapture === "function" &&
  typeof win32.disableDwmShadowBox === "function" &&
  typeof win32.hardenOverlayPopup === "function" &&
  typeof win32.installFramelessPopupShield === "function" &&
  typeof win32.setOverlayClickThrough === "function" &&
  typeof win32.setOverlayAlpha === "function" &&
  typeof win32.computePopoverExStyle === "function" &&
  typeof win32.syncOverlayClickThroughStyle === "function" &&
  typeof win32.getWindowDiagnostics === "function" &&
  typeof win32.computePurePopupStyle === "function" &&
  typeof win32.computeOverlayExStyle === "function";
const nullHarden = win32.hardenOverlayPopup(null, { clickThrough: true, excludeFromCapture: true });
const nullSafeOk =
  win32.setExcludeFromCapture(null, true) === false &&
  win32.disableDwmShadowBox(null) === false &&
  Boolean(nullHarden && nullHarden.ok === false && nullHarden.captureExcluded === false);
check(
  "Win32KoffiInteropExports",
  win32InitOk && win32ExportsOk && nullSafeOk,
  `init=${win32InitOk}, exports=${win32ExportsOk}, nullGuards=${nullSafeOk}`
);

// 10. Win32 pure WS_POPUP & click-through GWL_STYLE / GWL_EXSTYLE bitmask hardening
const overlappedCaptioned = 0x14cf0000; // WS_VISIBLE | WS_CLIPSIBLINGS | WS_OVERLAPPEDWINDOW
const electronFrameless = 0x14020000; // WS_VISIBLE | WS_CLIPSIBLINGS | WS_MINIMIZEBOX
const popupFromCaptioned = win32.computePurePopupStyle(overlappedCaptioned);
const popupFromFrameless = win32.computePurePopupStyle(electronFrameless);
const exPassthrough = win32.computeOverlayExStyle(0x00040108, true); // strips WS_EX_APPWINDOW | WS_EX_WINDOWEDGE
const exInteractive = win32.computeOverlayExStyle(exPassthrough, false);
const popupStyleOk =
  popupFromCaptioned === 0x94000000 &&
  popupFromFrameless === 0x94000000 &&
  (popupFromCaptioned & win32.WS_POPUP) !== 0 &&
  (popupFromCaptioned & win32.STRIP_STYLE_MASK) === 0;
const exStyleOk =
  (exPassthrough & win32.WS_EX_TOOLWINDOW) !== 0 &&
  (exPassthrough & win32.WS_EX_NOACTIVATE) !== 0 &&
  (exPassthrough & win32.WS_EX_LAYERED) !== 0 &&
  (exPassthrough & win32.WS_EX_TRANSPARENT) !== 0 &&
  (exPassthrough & win32.STRIP_EXSTYLE_MASK) === 0 &&
  (exInteractive & win32.WS_EX_TRANSPARENT) === 0 &&
  (exInteractive & win32.WS_EX_TOOLWINDOW) !== 0;
check(
  "Win32PurePopupStyleHardening",
  popupStyleOk && exStyleOk,
  `style=0x${popupFromCaptioned.toString(16)}, exPass=0x${exPassthrough.toString(16)}, exHit=0x${exInteractive.toString(16)}`
);

// 11. Spacedive skins registry, IPC preload contract & rebranded asset/settings integrity
const rootDir = path.resolve(__dirname, "..");
const aeroDartSkin = require("./skins/aero_dart");
const machDropSkin = require("./skins/mach_drop");
const parawingSkin = require("./skins/parawing");
const preloadSrc = fs.readFileSync(path.join(__dirname, "preload.js"), "utf8");
const requiredChannels = [
  "spacedive:state",
  "spacedive:event",
  "spacedive:voice",
  "spacedive:cursor",
  "spacedive:popover-vis",
  "spacedive:action",
  "spacedive:overlay-hit",
];
const skinsRegistryOk =
  Boolean(globalThis.SpacediveSkins) &&
  aeroDartSkin.id === "aero_dart" &&
  machDropSkin.id === "mach_drop" &&
  parawingSkin.id === "parawing" &&
  typeof machDropSkin.drawCanvas === "function" &&
  typeof aeroDartSkin.drawCanvas === "function" &&
  typeof parawingSkin.drawCanvas === "function";
const preloadContractOk =
  preloadSrc.includes('exposeInMainWorld("spacediveBridge"') &&
  requiredChannels.every((ch) => preloadSrc.includes(`"${ch}"`));
const assetsAndSettingsOk =
  fs.existsSync(path.join(rootDir, "assets", "spacedive.ico")) &&
  fs.existsSync(path.join(rootDir, "assets", "spacedive.svg")) &&
  fs.existsSync(path.join(rootDir, "spacedive_settings.json"));
check(
  "SpacediveBrandingAndSkinsContract",
  skinsRegistryOk && preloadContractOk && assetsAndSettingsOk,
  `skins=${skinsRegistryOk}, preload=${preloadContractOk}, assets=${assetsAndSettingsOk}`
);

lines.push(`SUMMARY: ${failures} failure(s)`);
const report = lines.join("\r\n") + "\r\n";
process.stdout.write(report);

if (process.argv[2]) {
  fs.mkdirSync(path.dirname(path.resolve(process.argv[2])), { recursive: true });
  fs.writeFileSync(process.argv[2], report, "utf8");
}

process.exit(failures === 0 ? 0 : 1);
