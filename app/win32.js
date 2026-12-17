"use strict";

/**
 * Freedive — In-Process Native Win32 Interop & Non-Client Caption Shield via Koffi N-API.
 *
 * Eliminates the intermittent 22.5-DIP (45px @ 200% DPI) white Win32 non-client caption bar
 * and cursor/menu flicker on Windows 11 Electron 35+ transparent DirectComposition windows:
 * 1. Converts BrowserWindow GWL_STYLE from Electron's default frameless WS_OVERLAPPED | WS_MINIMIZEBOX
 *    (0x14020000) to pure WS_POPUP (0x80000000) with zero caption/border/frame bits.
 * 2. Keeps DWMWA_NCRENDERING_POLICY at DWMNCRP_USEWINDOWSTYLE (0) — NEVER DWMNCRP_DISABLED (1),
 *    which forces classic win32kfull!xxxDrawCaptionBar GDI white caption blits on focus/Alt+Space —
 *    and keeps SetWindowDisplayAffinity at WDA_NONE (0x0) to avoid Windows 11 udwm.dll swapchain bars.
 * 3. Installs an idempotent native GWLP_WNDPROC (-4) subclass that enforces pure WS_POPUP on
 *    WM_STYLECHANGING and short-circuits WM_NCCALCSIZE, WM_NCPAINT, WM_NCACTIVATE,
 *    WM_NCUAHDRAWCAPTION, WM_NCUAHDRAWFRAME, WM_MOUSEACTIVATE (for noActivate overlay),
 *    and WM_SYSCOMMAND SC_KEYMENU (Alt+Space).
 */

let koffiMod = null;
let user32 = null;
let dwmapi = null;
let kernel32 = null;

let SetWindowDisplayAffinityFn = null;
let GetWindowDisplayAffinityFn = null;
let GetWindowLongPtrWFn = null;
let SetWindowLongPtrWFn = null;
let SetLayeredWindowAttributesFn = null;
let ShowWindowFn = null;
let CallWindowProcWFn = null;
let SetWindowPosFn = null;
let GetWindowRectFn = null;
let GetClientRectFn = null;
let ClientToScreenFn = null;
let DwmSetWindowAttributeFn = null;
let DwmGetWindowAttributeFn = null;
let DwmExtendFrameIntoClientAreaFn = null;
let RtlMoveMemoryReadFn = null;
let RtlMoveMemoryWriteFn = null;
let WndProcProto = null;

const subclassRegistry = new Map();

const WDA_NONE = 0x00000000;
const WDA_EXCLUDEFROMCAPTURE = 0x00000011;

const GWLP_WNDPROC = -4;
const GWL_STYLE = -16;
const GWL_EXSTYLE = -20;

const WS_POPUP = 0x80000000;
const WS_CAPTION = 0x00C00000;
const WS_BORDER = 0x00800000;
const WS_DLGFRAME = 0x00400000;
const WS_SYSMENU = 0x00080000;
const WS_THICKFRAME = 0x00040000;
const WS_MINIMIZEBOX = 0x00020000;
const WS_MAXIMIZEBOX = 0x00010000;

const WS_EX_DLGMODALFRAME = 0x00000001;
const WS_EX_TRANSPARENT = 0x00000020;
const WS_EX_TOOLWINDOW = 0x00000080;
const WS_EX_WINDOWEDGE = 0x00000100;
const WS_EX_CLIENTEDGE = 0x00000200;
const WS_EX_STATICEDGE = 0x00020000;
const WS_EX_APPWINDOW = 0x00040000;
const WS_EX_LAYERED = 0x00080000;
const WS_EX_NOACTIVATE = 0x08000000;

const SWP_NOSIZE = 0x0001;
const SWP_NOMOVE = 0x0002;
const SWP_NOZORDER = 0x0004;
const SWP_NOACTIVATE = 0x0010;
const SWP_FRAMECHANGED = 0x0020;

const WM_ACTIVATE = 0x0006;
const WM_SETTEXT = 0x000C;
const WM_SHOWWINDOW = 0x0018;
const WM_SETTINGCHANGE = 0x001A;
const WM_MOUSEACTIVATE = 0x0021;
const WM_STYLECHANGING = 0x007C;
const WM_DISPLAYCHANGE = 0x007E;
const WM_SETICON = 0x0080;
const WM_NCDESTROY = 0x0082;
const WM_NCCALCSIZE = 0x0083;
const WM_NCPAINT = 0x0085;
const WM_NCACTIVATE = 0x0086;
const WM_NCUAHDRAWCAPTION = 0x00AE;
const WM_NCUAHDRAWFRAME = 0x00AF;
const WM_SYSCOMMAND = 0x0112;
const WM_DPICHANGED = 0x02E0;
const WM_THEMECHANGED = 0x031A;
const WM_DWMCOMPOSITIONCHANGED = 0x031E;

const SC_KEYMENU = 0xF100;
const SC_MINIMIZE = 0xF020;
const SC_MAXIMIZE = 0xF030;
const MA_NOACTIVATE = 3;

const DWMWA_NCRENDERING_ENABLED = 1;
const DWMWA_NCRENDERING_POLICY = 2;
const DWMNCRP_USEWINDOWSTYLE = 0;
const DWMWA_WINDOW_CORNER_PREFERENCE = 33;
const DWMWCP_DONOTROUND = 1;
const DWMWA_BORDER_COLOR = 34;
const DWMWA_COLOR_NONE = 0xFFFFFFFE;
const DWMWA_SYSTEMBACKDROP_TYPE = 38;
const DWMSBT_NONE = 1;

const STRIP_STYLE_MASK = (
  WS_CAPTION |
  WS_THICKFRAME |
  WS_SYSMENU |
  WS_MINIMIZEBOX |
  WS_MAXIMIZEBOX |
  WS_BORDER |
  WS_DLGFRAME
) >>> 0;

const STRIP_EXSTYLE_MASK = (
  WS_EX_DLGMODALFRAME |
  WS_EX_WINDOWEDGE |
  WS_EX_CLIENTEDGE |
  WS_EX_STATICEDGE |
  WS_EX_APPWINDOW
) >>> 0;

function computePurePopupStyle(rawStyle) {
  const base = (Number(rawStyle) >>> 0) & ~STRIP_STYLE_MASK;
  return (base | WS_POPUP) >>> 0;
}

function computeOverlayExStyle(rawExStyle, clickThrough = true) {
  let ex = (Number(rawExStyle) >>> 0) & ~STRIP_EXSTYLE_MASK;
  ex = (ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) >>> 0;
  if (clickThrough) {
    ex = (ex | WS_EX_LAYERED | WS_EX_TRANSPARENT) >>> 0;
  } else {
    ex = (ex & ~WS_EX_TRANSPARENT) >>> 0;
  }
  return ex >>> 0;
}

function computePopoverExStyle(rawExStyle) {
  let ex = (Number(rawExStyle) >>> 0) & ~STRIP_EXSTYLE_MASK;
  ex = (ex | WS_EX_TOOLWINDOW) >>> 0;
  ex = (ex & ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) >>> 0;
  return ex >>> 0;
}

function u32Buf(val) {
  const b = Buffer.alloc(4);
  b.writeUInt32LE(val >>> 0, 0);
  return b;
}

function initWin32() {
  if (SetWindowDisplayAffinityFn) return true;
  if (process.platform !== "win32") return false;
  try {
    koffiMod = require("koffi");
    user32 = koffiMod.load("user32.dll");
    dwmapi = koffiMod.load("dwmapi.dll");
    kernel32 = koffiMod.load("kernel32.dll");

    koffiMod.struct("FREEDIVE_RECT", {
      left: "int32_t",
      top: "int32_t",
      right: "int32_t",
      bottom: "int32_t",
    });
    koffiMod.struct("FREEDIVE_POINT", {
      x: "int32_t",
      y: "int32_t",
    });
    koffiMod.struct("FREEDIVE_MARGINS", {
      cxLeftWidth: "int32_t",
      cxRightWidth: "int32_t",
      cyTopHeight: "int32_t",
      cyBottomHeight: "int32_t",
    });

    WndProcProto = koffiMod.proto(
      "intptr_t __stdcall FreediveWndProc(uint64_t hWnd, uint32_t uMsg, uintptr_t wParam, intptr_t lParam)"
    );

    SetWindowDisplayAffinityFn = user32.func("bool __stdcall SetWindowDisplayAffinity(uint64_t hWnd, uint32_t dwAffinity)");
    GetWindowDisplayAffinityFn = user32.func("bool __stdcall GetWindowDisplayAffinity(uint64_t hWnd, _Out_ uint32_t *pdwAffinity)");
    GetWindowLongPtrWFn = user32.func("intptr_t __stdcall GetWindowLongPtrW(uint64_t hWnd, int32_t nIndex)");
    SetWindowLongPtrWFn = user32.func("intptr_t __stdcall SetWindowLongPtrW(uint64_t hWnd, int32_t nIndex, intptr_t dwNewLong)");
    SetLayeredWindowAttributesFn = user32.func("bool __stdcall SetLayeredWindowAttributes(uint64_t hWnd, uint32_t crKey, uint8_t bAlpha, uint32_t dwFlags)");
    ShowWindowFn = user32.func("bool __stdcall ShowWindow(uint64_t hWnd, int32_t nCmdShow)");
    CallWindowProcWFn = user32.func(
      "intptr_t __stdcall CallWindowProcW(intptr_t lpPrevWndFunc, uint64_t hWnd, uint32_t uMsg, uintptr_t wParam, intptr_t lParam)"
    );
    SetWindowPosFn = user32.func(
      "bool __stdcall SetWindowPos(uint64_t hWnd, uint64_t hWndInsertAfter, int32_t X, int32_t Y, int32_t cx, int32_t cy, uint32_t uFlags)"
    );
    GetWindowRectFn = user32.func("bool __stdcall GetWindowRect(uint64_t hWnd, _Out_ FREEDIVE_RECT *lpRect)");
    GetClientRectFn = user32.func("bool __stdcall GetClientRect(uint64_t hWnd, _Out_ FREEDIVE_RECT *lpRect)");
    ClientToScreenFn = user32.func("bool __stdcall ClientToScreen(uint64_t hWnd, _Inout_ FREEDIVE_POINT *lpPoint)");

    DwmSetWindowAttributeFn = dwmapi.func(
      "int __stdcall DwmSetWindowAttribute(uint64_t hwnd, uint32_t dwAttribute, const void *pvAttribute, uint32_t cbAttribute)"
    );
    DwmGetWindowAttributeFn = dwmapi.func(
      "int __stdcall DwmGetWindowAttribute(uint64_t hwnd, uint32_t dwAttribute, void *pvAttribute, uint32_t cbAttribute)"
    );
    DwmExtendFrameIntoClientAreaFn = dwmapi.func(
      "int __stdcall DwmExtendFrameIntoClientArea(uint64_t hwnd, const FREEDIVE_MARGINS *pMarInset)"
    );

    RtlMoveMemoryReadFn = kernel32.func(
      "void __stdcall RtlMoveMemory(void *Destination, intptr_t Source, uintptr_t Length)"
    );
    RtlMoveMemoryWriteFn = kernel32.func(
      "void __stdcall RtlMoveMemory(intptr_t Destination, const void *Source, uintptr_t Length)"
    );

    return true;
  } catch (err) {
    console.error("[Freedive Win32] Koffi load error:", err.message);
    return false;
  }
}

function readHwnd(browserWindow) {
  if (!browserWindow || typeof browserWindow.isDestroyed !== "function" || browserWindow.isDestroyed()) return 0;
  const buf = browserWindow.getNativeWindowHandle();
  if (!buf || !buf.length) return 0;
  if (buf.length >= 8) {
    return Number(buf.readBigUInt64LE(0));
  }
  return buf.readUInt32LE(0);
}

function readU32WindowLong(hwnd, index) {
  const raw = GetWindowLongPtrWFn(hwnd, index);
  return Number(BigInt.asUintN(32, BigInt(raw))) >>> 0;
}

function writeU32WindowLong(hwnd, index, u32Val) {
  // Sign-extend 32-bit style value (e.g. 0x80000000 -> -2147483648) as expected by Win32 SetWindowLongPtrW(GWL_STYLE)
  const signed32 = Number(BigInt.asIntN(32, BigInt(u32Val >>> 0)));
  return SetWindowLongPtrWFn(hwnd, index, signed32);
}

function setExcludeFromCapture(browserWindow, exclude) {
  if (!initWin32()) return false;
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return false;
  try {
    return Boolean(SetWindowDisplayAffinityFn(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE));
  } catch {
    return false;
  }
}

function applyCleanDwmAttributes(hwnd) {
  try {
    // CRITICAL: Keep DWMNCRP_USEWINDOWSTYLE (0), NEVER DWMNCRP_DISABLED (1)!
    // DWMNCRP_DISABLED forces win32kfull!xxxDrawCaptionBar legacy white GDI caption bars.
    DwmSetWindowAttributeFn(hwnd, DWMWA_NCRENDERING_POLICY, u32Buf(DWMNCRP_USEWINDOWSTYLE), 4);
    DwmSetWindowAttributeFn(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, u32Buf(DWMWCP_DONOTROUND), 4);
    DwmSetWindowAttributeFn(hwnd, DWMWA_BORDER_COLOR, u32Buf(DWMWA_COLOR_NONE), 4);
    DwmSetWindowAttributeFn(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, u32Buf(DWMSBT_NONE), 4);
    return true;
  } catch {
    return false;
  }
}

function disableDwmShadowBox(browserWindow) {
  if (!initWin32()) return false;
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return false;
  return applyCleanDwmAttributes(hwnd);
}

function ensureWndProcSubclass(hwnd, options) {
  let entry = subclassRegistry.get(hwnd);
  if (entry) {
    entry.noActivate = Boolean(options.noActivate);
    return true;
  }
  if (!koffiMod || !WndProcProto || !CallWindowProcWFn) return false;

  const state = {
    hwnd,
    origWndProc: 0,
    cbHandle: null,
    noActivate: Boolean(options.noActivate),
  };

  const styleBuf = Buffer.alloc(8);

  const wndProc = (hWnd, uMsg, wParam, lParam) => {
    switch (uMsg >>> 0) {
      case WM_NCCALCSIZE:
        // Client area === 100% of window rect (0px non-client top/border forever)
        return 0;

      case WM_NCPAINT:
      case WM_NCUAHDRAWCAPTION:
      case WM_NCUAHDRAWFRAME:
        // Suppress all Win32 & uxtheme non-client frame/caption drawing
        return 0;

      case WM_NCACTIVATE:
        // Return TRUE (1) directly without calling Chromium OnNCActivate -> DefWindowProcW,
        // preventing the 22.5-DIP white caption blit while allowing normal focus/blur transitions.
        return 1;

      case WM_MOUSEACTIVATE:
        if (state.noActivate) {
          return MA_NOACTIVATE;
        }
        break;

      case WM_SETTEXT:
      case WM_SETICON:
        if (state.noActivate) {
          // DefWindowProcW(WM_SETTEXT / WM_SETICON) invokes win32kfull!xxxRedrawTitle; overlay has no title.
          return 1;
        }
        break;

      case WM_SYSCOMMAND: {
        const sc = Number(BigInt(wParam) & 0xFFF0n);
        if (sc === SC_KEYMENU) {
          // Alt+Space is Freedive's global hotkey; never trigger Win32 system caption menu bar!
          return 0;
        }
        if (state.noActivate && (sc === SC_MINIMIZE || sc === SC_MAXIMIZE)) {
          return 0;
        }
        break;
      }

      case WM_STYLECHANGING: {
        if (lParam) {
          const idx = Number(BigInt.asIntN(32, BigInt(wParam)));
          if (idx === GWL_STYLE) {
            RtlMoveMemoryReadFn(styleBuf, lParam, 8);
            const proposed = styleBuf.readUInt32LE(4);
            const sanitized = computePurePopupStyle(proposed);
            if (sanitized !== proposed) {
              styleBuf.writeUInt32LE(sanitized >>> 0, 4);
              RtlMoveMemoryWriteFn(lParam, styleBuf, 8);
            }
          } else if (idx === GWL_EXSTYLE) {
            RtlMoveMemoryReadFn(styleBuf, lParam, 8);
            const proposedEx = styleBuf.readUInt32LE(4);
            let sanitizedEx = (proposedEx & ~STRIP_EXSTYLE_MASK) | WS_EX_TOOLWINDOW;
            if (state.noActivate) {
              sanitizedEx |= WS_EX_NOACTIVATE;
            }
            sanitizedEx >>>= 0;
            if (sanitizedEx !== proposedEx) {
              styleBuf.writeUInt32LE(sanitizedEx, 4);
              RtlMoveMemoryWriteFn(lParam, styleBuf, 8);
            }
          }
        }
        return 0;
      }

      case WM_NCDESTROY: {
        const prev = state.origWndProc;
        subclassRegistry.delete(hwnd);
        if (prev) {
          try {
            SetWindowLongPtrWFn(hWnd, GWLP_WNDPROC, prev);
          } catch {}
        }
        const res = prev ? CallWindowProcWFn(prev, hWnd, uMsg, wParam, lParam) : 0;
        if (state.cbHandle) {
          const handleToFree = state.cbHandle;
          state.cbHandle = null;
          setImmediate(() => {
            try {
              koffiMod.unregister(handleToFree);
            } catch {}
          });
        }
        return res;
      }

      default:
        break;
    }

    return state.origWndProc ? CallWindowProcWFn(state.origWndProc, hWnd, uMsg, wParam, lParam) : 0;
  };

  try {
    const cbHandle = koffiMod.register(wndProc, koffiMod.pointer(WndProcProto));
    const cbAddr = koffiMod.address(cbHandle);
    const prevProc = SetWindowLongPtrWFn(hwnd, GWLP_WNDPROC, cbAddr);
    if (!prevProc) {
      koffiMod.unregister(cbHandle);
      return false;
    }
    state.cbHandle = cbHandle;
    state.origWndProc = prevProc;
    subclassRegistry.set(hwnd, state);
    return true;
  } catch (err) {
    console.error("[Freedive Win32] WNDPROC subclass error:", err ? err.message : err);
    return false;
  }
}

/**
 * Installs the full pure-WS_POPUP + clean DWM + native GWLP_WNDPROC non-client caption shield
 * on either overlayWin ({ clickThrough: true, noActivate: true }) or popoverWin ({ clickThrough: false, noActivate: false }).
 * Idempotent: avoids redundant SWP_FRAMECHANGED calls so windows and cursors never flicker.
 */
function installFramelessPopupShield(browserWindow, options = {}) {
  if (!initWin32()) return { ok: false, reason: "win32_unavailable" };
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return { ok: false, reason: "invalid_hwnd" };

  const clickThrough = Boolean(options.clickThrough);
  const noActivate = options.noActivate !== undefined ? Boolean(options.noActivate) : clickThrough;
  const excludeFromCapture = Boolean(options.excludeFromCapture);
  const desiredAffinity = excludeFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE;

  try {
    const hadSubclass = subclassRegistry.has(hwnd);
    const subclassed = ensureWndProcSubclass(hwnd, { noActivate });

    const curStyle = readU32WindowLong(hwnd, GWL_STYLE);
    const targetStyle = computePurePopupStyle(curStyle);

    const curEx = readU32WindowLong(hwnd, GWL_EXSTYLE);
    const targetEx = noActivate
      ? computeOverlayExStyle(curEx, clickThrough)
      : computePopoverExStyle(curEx);

    let frameMutated = false;
    if (curStyle !== targetStyle) {
      writeU32WindowLong(hwnd, GWL_STYLE, targetStyle);
      frameMutated = true;
    }
    if (curEx !== targetEx) {
      writeU32WindowLong(hwnd, GWL_EXSTYLE, targetEx);
      frameMutated = true;
    }

    const curAffBuf = [0];
    GetWindowDisplayAffinityFn(hwnd, curAffBuf);
    const curAff = curAffBuf[0] >>> 0;

    if (!hadSubclass || frameMutated) {
      applyCleanDwmAttributes(hwnd);
      SetWindowDisplayAffinityFn(hwnd, desiredAffinity);
      SetWindowPosFn(
        hwnd,
        0,
        0,
        0,
        0,
        0,
        SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED
      );
    } else if (curAff !== desiredAffinity) {
      SetWindowDisplayAffinityFn(hwnd, desiredAffinity);
    }

    return {
      ...getWindowDiagnostics(browserWindow),
      subclassed,
      frameMutated,
    };
  } catch (err) {
    return {
      ok: false,
      reason: err ? err.message : "shield_failed",
    };
  }
}

function getWindowDiagnostics(browserWindow) {
  if (!initWin32()) return { ok: false, reason: "win32_unavailable" };
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return { ok: false, reason: "invalid_hwnd" };
  try {
    const style = readU32WindowLong(hwnd, GWL_STYLE);
    const exStyle = readU32WindowLong(hwnd, GWL_EXSTYLE);
    const wr = {};
    const cr = {};
    const pt = { x: 0, y: 0 };
    const aff = [0];
    const ncBuf = Buffer.alloc(4);

    GetWindowRectFn(hwnd, wr);
    GetClientRectFn(hwnd, cr);
    ClientToScreenFn(hwnd, pt);
    DwmGetWindowAttributeFn(hwnd, DWMWA_NCRENDERING_ENABLED, ncBuf, 4);
    GetWindowDisplayAffinityFn(hwnd, aff);

    const isPopup = (style & WS_POPUP) !== 0;
    const hasCaptionOrFrame = (style & STRIP_STYLE_MASK) !== 0;
    const nonClientTopPx = typeof wr.top === "number" ? pt.y - wr.top : 0;
    const dwmNcEnabled = ncBuf.readInt32LE(0);

    return {
      ok: true,
      hwnd,
      style,
      exStyle,
      isPopup,
      hasCaptionOrFrame,
      nonClientTopPx,
      subclassed: subclassRegistry.has(hwnd),
      clientSize: { width: cr.right || 0, height: cr.bottom || 0 },
      winRect: wr,
      dwmNcEnabled,
      affinity: aff[0] >>> 0,
    };
  } catch (err) {
    return { ok: false, reason: err ? err.message : "inspect_failed" };
  }
}

/**
 * Pure Win32 click-through toggle that replaces Electron's BrowserWindow.setIgnoreMouseEvents().
 * Electron's C++ NativeWindowViews::SetIgnoreMouseEvents() calls DwmExtendFrameIntoClientArea({-1})
 * on every toggle, which re-arms the Windows 11 udwm.dll 45px white top caption bar!
 */
function setOverlayClickThrough(browserWindow, clickThrough = true) {
  if (!initWin32()) return false;
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return false;
  try {
    ensureWndProcSubclass(hwnd, { noActivate: true });
    const curStyle = readU32WindowLong(hwnd, GWL_STYLE);
    const targetStyle = computePurePopupStyle(curStyle);
    if (curStyle !== targetStyle) {
      writeU32WindowLong(hwnd, GWL_STYLE, targetStyle);
    }
    const curEx = readU32WindowLong(hwnd, GWL_EXSTYLE);
    const targetEx = computeOverlayExStyle(curEx, Boolean(clickThrough)) | WS_EX_LAYERED;
    if ((curEx >>> 0) !== (targetEx >>> 0)) {
      writeU32WindowLong(hwnd, GWL_EXSTYLE, targetEx >>> 0);
    }
    return true;
  } catch {
    return false;
  }
}

/**
 * Pure Win32 layered alpha setter replacing BrowserWindow.setOpacity() during screenshot cloaking,
 * so Chromium never strips WS_EX_LAYERED or resets DWM non-client margins when returning to alpha=255.
 */
function setOverlayAlpha(browserWindow, alphaByte) {
  if (!initWin32()) return false;
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return false;
  try {
    const a = Math.max(0, Math.min(255, Math.round(Number(alphaByte) || 0)));
    const curEx = readU32WindowLong(hwnd, GWL_EXSTYLE);
    if ((curEx & WS_EX_LAYERED) === 0) {
      writeU32WindowLong(hwnd, GWL_EXSTYLE, (curEx | WS_EX_LAYERED) >>> 0);
    }
    SetLayeredWindowAttributesFn(hwnd, 0, a, 0x2);
    return true;
  } catch {
    return false;
  }
}

function syncOverlayClickThroughStyle(browserWindow, clickThrough = true) {
  return setOverlayClickThrough(browserWindow, clickThrough);
}

/**
 * Fail-safe guardian used by main.js if FreediveVoiceSync.exe exits while an Antigravity
 * window was in Smart Background Park during a minimized Voice Mode call.
 */
function restoreParkedExternalWindow(hwndNum, origExStyle, reMinimize = true) {
  if (!initWin32()) return false;
  const hwnd = Number(hwndNum) || 0;
  if (!hwnd) return false;
  try {
    SetLayeredWindowAttributesFn(hwnd, 0, 255, 0x2);
    writeU32WindowLong(hwnd, GWL_EXSTYLE, (Number(origExStyle) >>> 0) & ~(WS_EX_TRANSPARENT | WS_EX_LAYERED));
    if (reMinimize) {
      ShowWindowFn(hwnd, 6); // SW_MINIMIZE
    }
    return true;
  } catch {
    return false;
  }
}

function hardenOverlayPopup(browserWindow, options = {}) {
  const clickThrough = options.clickThrough !== false;
  const excludeFromCapture = Boolean(options.excludeFromCapture);
  const res = installFramelessPopupShield(browserWindow, {
    clickThrough,
    noActivate: true,
  });
  if (!res || !res.ok) {
    return {
      ok: false,
      captureExcluded: false,
      fallbackCloak: excludeFromCapture,
      reason: (res && res.reason) || "invalid_hwnd",
    };
  }
  // Keep WDA_NONE on Windows 11 transparent DirectComposition surfaces and use opacity auto-cloak during screenshots
  return {
    ...res,
    captureExcluded: false,
    fallbackCloak: excludeFromCapture,
  };
}

module.exports = {
  WDA_NONE,
  WDA_EXCLUDEFROMCAPTURE,
  GWLP_WNDPROC,
  GWL_STYLE,
  GWL_EXSTYLE,
  WS_POPUP,
  WS_CAPTION,
  WS_THICKFRAME,
  WS_SYSMENU,
  WS_MINIMIZEBOX,
  WS_MAXIMIZEBOX,
  WS_BORDER,
  WS_DLGFRAME,
  WS_EX_TRANSPARENT,
  WS_EX_TOOLWINDOW,
  WS_EX_APPWINDOW,
  WS_EX_WINDOWEDGE,
  WS_EX_LAYERED,
  WS_EX_NOACTIVATE,
  STRIP_STYLE_MASK,
  STRIP_EXSTYLE_MASK,
  initWin32,
  readHwnd,
  computePurePopupStyle,
  computeOverlayExStyle,
  computePopoverExStyle,
  setExcludeFromCapture,
  disableDwmShadowBox,
  installFramelessPopupShield,
  setOverlayClickThrough,
  setOverlayAlpha,
  restoreParkedExternalWindow,
  getWindowDiagnostics,
  syncOverlayClickThroughStyle,
  hardenOverlayPopup,
};
