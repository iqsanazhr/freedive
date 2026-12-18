"use strict";

/**
 * Spacedive — In-Process Native Win32 Interop, Non-Client Caption Shield,
 * Pill-Scoped SetWindowRgn Lockout Guard, Win32 Job Object & 120Hz DWM Live PiP via Koffi N-API.
 */

let koffiMod = null;
let user32 = null;
let dwmapi = null;
let kernel32 = null;
let gdi32 = null;

let SetWindowDisplayAffinityFn = null;
let GetWindowDisplayAffinityFn = null;
let GetWindowLongPtrWFn = null;
let SetWindowLongPtrWFn = null;
let SetLayeredWindowAttributesFn = null;
let ShowWindowFn = null;
let IsWindowFn = null;
let SetWindowRgnFn = null;
let CallWindowProcWFn = null;
let SetWindowPosFn = null;
let GetWindowRectFn = null;
let GetClientRectFn = null;
let ClientToScreenFn = null;

let CreateRectRgnFn = null;
let DeleteObjectFn = null;

let DwmSetWindowAttributeFn = null;
let DwmGetWindowAttributeFn = null;
let DwmExtendFrameIntoClientAreaFn = null;
let DwmRegisterThumbnailFn = null;
let DwmUnregisterThumbnailFn = null;
let DwmQueryThumbnailSourceSizeFn = null;
let DwmUpdateThumbnailPropertiesFn = null;

let RtlMoveMemoryReadFn = null;
let RtlMoveMemoryWriteFn = null;
let CreateJobObjectWFn = null;
let SetInformationJobObjectFn = null;
let AssignProcessToJobObjectFn = null;
let OpenProcessFn = null;
let CloseHandleFn = null;
let WndProcProto = null;

const subclassRegistry = new Map();
const activeRegionByHwnd = new Map();
const pipThumbRegistry = new Map();
let processJobHandle = 0;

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

const DWM_TNP_RECTDESTINATION = 0x00000001;
const DWM_TNP_RECTSOURCE = 0x00000002;
const DWM_TNP_OPACITY = 0x00000004;
const DWM_TNP_VISIBLE = 0x00000008;
const DWM_TNP_SOURCECLIENTAREAONLY = 0x00000010;

const JOB_OBJECT_EXTENDED_LIMIT_INFO_CLASS = 9;
const JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
const PROCESS_TERMINATE = 0x0001;
const PROCESS_SET_QUOTA = 0x0100;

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
  ex = (ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED) >>> 0;
  if (clickThrough) {
    ex = (ex | WS_EX_TRANSPARENT) >>> 0;
  } else {
    ex = (ex & ~WS_EX_TRANSPARENT) >>> 0;
  }
  return ex >>> 0;
}

function computePopoverExStyle(rawExStyle) {
  let ex = (Number(rawExStyle) >>> 0) & ~STRIP_EXSTYLE_MASK;
  // Include WS_EX_LAYERED so SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE = 0x11) succeeds on popoverWin
  ex = (ex | WS_EX_TOOLWINDOW | WS_EX_LAYERED) >>> 0;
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
    gdi32 = koffiMod.load("gdi32.dll");

    const RectStruct = koffiMod.struct("SPACEDIVE_RECT", {
      left: "int32_t",
      top: "int32_t",
      right: "int32_t",
      bottom: "int32_t",
    });
    koffiMod.struct("SPACEDIVE_POINT", {
      x: "int32_t",
      y: "int32_t",
    });
    koffiMod.struct("SPACEDIVE_SIZE", {
      cx: "int32_t",
      cy: "int32_t",
    });
    koffiMod.struct("SPACEDIVE_MARGINS", {
      cxLeftWidth: "int32_t",
      cxRightWidth: "int32_t",
      cyTopHeight: "int32_t",
      cyBottomHeight: "int32_t",
    });
    // dwmapi.h uses #include <pshpack1.h> (1-byte packing -> 45 bytes!)
    koffiMod.pack("SPACEDIVE_DWM_THUMBNAIL_PROPERTIES", {
      dwFlags: "uint32_t",
      rcDestination: RectStruct,
      rcSource: RectStruct,
      opacity: "uint8_t",
      fVisible: "int32_t",
      fSourceClientAreaOnly: "int32_t",
    }, 1);

    WndProcProto = koffiMod.proto(
      "intptr_t __stdcall SpacediveWndProc(uint64_t hWnd, uint32_t uMsg, uintptr_t wParam, intptr_t lParam)"
    );

    SetWindowDisplayAffinityFn = user32.func("bool __stdcall SetWindowDisplayAffinity(uint64_t hWnd, uint32_t dwAffinity)");
    GetWindowDisplayAffinityFn = user32.func("bool __stdcall GetWindowDisplayAffinity(uint64_t hWnd, _Out_ uint32_t *pdwAffinity)");
    GetWindowLongPtrWFn = user32.func("intptr_t __stdcall GetWindowLongPtrW(uint64_t hWnd, int32_t nIndex)");
    SetWindowLongPtrWFn = user32.func("intptr_t __stdcall SetWindowLongPtrW(uint64_t hWnd, int32_t nIndex, intptr_t dwNewLong)");
    SetLayeredWindowAttributesFn = user32.func("bool __stdcall SetLayeredWindowAttributes(uint64_t hWnd, uint32_t crKey, uint8_t bAlpha, uint32_t dwFlags)");
    ShowWindowFn = user32.func("bool __stdcall ShowWindow(uint64_t hWnd, int32_t nCmdShow)");
    IsWindowFn = user32.func("bool __stdcall IsWindow(uint64_t hWnd)");
    SetWindowRgnFn = user32.func("int32_t __stdcall SetWindowRgn(uint64_t hWnd, uint64_t hRgn, bool bRedraw)");
    CallWindowProcWFn = user32.func(
      "intptr_t __stdcall CallWindowProcW(intptr_t lpPrevWndFunc, uint64_t hWnd, uint32_t uMsg, uintptr_t wParam, intptr_t lParam)"
    );
    SetWindowPosFn = user32.func(
      "bool __stdcall SetWindowPos(uint64_t hWnd, uint64_t hWndInsertAfter, int32_t X, int32_t Y, int32_t cx, int32_t cy, uint32_t uFlags)"
    );
    GetWindowRectFn = user32.func("bool __stdcall GetWindowRect(uint64_t hWnd, _Out_ SPACEDIVE_RECT *lpRect)");
    GetClientRectFn = user32.func("bool __stdcall GetClientRect(uint64_t hWnd, _Out_ SPACEDIVE_RECT *lpRect)");
    ClientToScreenFn = user32.func("bool __stdcall ClientToScreen(uint64_t hWnd, _Inout_ SPACEDIVE_POINT *lpPoint)");

    CreateRectRgnFn = gdi32.func("uint64_t __stdcall CreateRectRgn(int32_t x1, int32_t y1, int32_t x2, int32_t y2)");
    DeleteObjectFn = gdi32.func("bool __stdcall DeleteObject(uint64_t ho)");

    DwmSetWindowAttributeFn = dwmapi.func(
      "int __stdcall DwmSetWindowAttribute(uint64_t hwnd, uint32_t dwAttribute, const void *pvAttribute, uint32_t cbAttribute)"
    );
    DwmGetWindowAttributeFn = dwmapi.func(
      "int __stdcall DwmGetWindowAttribute(uint64_t hwnd, uint32_t dwAttribute, void *pvAttribute, uint32_t cbAttribute)"
    );
    DwmExtendFrameIntoClientAreaFn = dwmapi.func(
      "int __stdcall DwmExtendFrameIntoClientArea(uint64_t hwnd, const SPACEDIVE_MARGINS *pMarInset)"
    );
    DwmRegisterThumbnailFn = dwmapi.func(
      "int __stdcall DwmRegisterThumbnail(uint64_t hwndDestination, uint64_t hwndSource, _Out_ uintptr_t *phThumbnailId)"
    );
    DwmUnregisterThumbnailFn = dwmapi.func(
      "int __stdcall DwmUnregisterThumbnail(uintptr_t hThumbnailId)"
    );
    DwmQueryThumbnailSourceSizeFn = dwmapi.func(
      "int __stdcall DwmQueryThumbnailSourceSize(uintptr_t hThumbnailId, _Out_ SPACEDIVE_SIZE *pSize)"
    );
    DwmUpdateThumbnailPropertiesFn = dwmapi.func(
      "int __stdcall DwmUpdateThumbnailProperties(uintptr_t hThumbnailId, const SPACEDIVE_DWM_THUMBNAIL_PROPERTIES *ptnProperties)"
    );

    RtlMoveMemoryReadFn = kernel32.func(
      "void __stdcall RtlMoveMemory(void *Destination, intptr_t Source, uintptr_t Length)"
    );
    RtlMoveMemoryWriteFn = kernel32.func(
      "void __stdcall RtlMoveMemory(intptr_t Destination, const void *Source, uintptr_t Length)"
    );
    CreateJobObjectWFn = kernel32.func(
      "uint64_t __stdcall CreateJobObjectW(void *lpJobAttributes, const uint16_t *lpName)"
    );
    SetInformationJobObjectFn = kernel32.func(
      "bool __stdcall SetInformationJobObject(uint64_t hJob, int32_t JobObjectInfoClass, const void *lpJobObjectInfo, uint32_t cbJobObjectInfoLength)"
    );
    AssignProcessToJobObjectFn = kernel32.func(
      "bool __stdcall AssignProcessToJobObject(uint64_t hJob, uint64_t hProcess)"
    );
    OpenProcessFn = kernel32.func(
      "uint64_t __stdcall OpenProcess(uint32_t dwDesiredAccess, bool bInheritHandle, uint32_t dwProcessId)"
    );
    CloseHandleFn = kernel32.func(
      "bool __stdcall CloseHandle(uint64_t hObject)"
    );

    return true;
  } catch (err) {
    console.error("[Spacedive Win32] Koffi load error:", err.message);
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
  const signed32 = Number(BigInt.asIntN(32, BigInt(u32Val >>> 0)));
  return SetWindowLongPtrWFn(hwnd, index, signed32);
}

function setExcludeFromCapture(browserWindow, exclude) {
  if (!initWin32()) return false;
  const hwnd = readHwnd(browserWindow);
  if (!hwnd) return false;
  try {
    const curEx = readU32WindowLong(hwnd, GWL_EXSTYLE);
    if (exclude && (curEx & WS_EX_LAYERED) === 0) {
      writeU32WindowLong(hwnd, GWL_EXSTYLE, (curEx | WS_EX_LAYERED) >>> 0);
    }
    return Boolean(SetWindowDisplayAffinityFn(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE));
  } catch {
    return false;
  }
}

function applyCleanDwmAttributes(hwnd) {
  try {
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
        return 0;

      case WM_NCPAINT:
      case WM_NCUAHDRAWCAPTION:
      case WM_NCUAHDRAWFRAME:
        return 0;

      case WM_NCACTIVATE:
        return 1;

      case WM_MOUSEACTIVATE:
        if (state.noActivate) {
          return MA_NOACTIVATE;
        }
        break;

      case WM_SETTEXT:
      case WM_SETICON:
        if (state.noActivate) {
          return 1;
        }
        break;

      case WM_SYSCOMMAND: {
        const sc = Number(BigInt(wParam) & 0xFFF0n);
        if (sc === SC_KEYMENU) {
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
            let sanitizedEx = (proposedEx & ~STRIP_EXSTYLE_MASK) | WS_EX_TOOLWINDOW | WS_EX_LAYERED;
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
        activeRegionByHwnd.delete(hwnd);
        const pipEntry = pipThumbRegistry.get(hwnd);
        if (pipEntry && pipEntry.thumbId) {
          try {
            DwmUnregisterThumbnailFn(pipEntry.thumbId);
          } catch {}
          pipThumbRegistry.delete(hwnd);
        }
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
    console.error("[Spacedive Win32] WNDPROC subclass error:", err ? err.message : err);
    return false;
  }
}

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

function applyOverlayRegionInternal(hwnd, hitRect, scaleFactor = 1) {
  if (!SetWindowRgnFn || !CreateRectRgnFn || !DeleteObjectFn) return false;
  if (!hitRect || !(Number(hitRect.w) > 0) || !(Number(hitRect.h) > 0)) {
    if (activeRegionByHwnd.has(hwnd)) {
      SetWindowRgnFn(hwnd, 0, true);
      activeRegionByHwnd.delete(hwnd);
    }
    return true;
  }
  const sf = hitRect.isPhysical ? 1 : Math.max(1, Number(scaleFactor) || 1);
  const left = Math.max(0, Math.floor(Number(hitRect.x || 0) * sf));
  const top = Math.max(0, Math.floor(Number(hitRect.y || 0) * sf));
  const right = Math.max(left + 1, Math.ceil((Number(hitRect.x || 0) + Number(hitRect.w)) * sf));
  const bottom = Math.max(top + 1, Math.ceil((Number(hitRect.y || 0) + Number(hitRect.h)) * sf));
  const key = `${left},${top},${right},${bottom}`;
  if (activeRegionByHwnd.get(hwnd) === key) {
    return true;
  }
  const hrgn = CreateRectRgnFn(left, top, right, bottom);
  if (!hrgn) return false;
  const ok = SetWindowRgnFn(hwnd, hrgn, true);
  if (ok) {
    // Win32 owns hrgn after a successful SetWindowRgn call; never call DeleteObject(hrgn) here!
    activeRegionByHwnd.set(hwnd, key);
    return true;
  }
  DeleteObjectFn(hrgn);
  return false;
}

/**
 * Pure Win32 click-through toggle + Pill-Scoped SetWindowRgn Desktop-Lockout Guard.
 * When clickThrough === false and hitRect is supplied, SetWindowRgn restricts hit-testing strictly
 * to the interactive pill rectangle so the rest of the desktop can NEVER be click-locked.
 * When clickThrough === true, immediately restores SetWindowRgn(hwnd, 0, true) + WS_EX_TRANSPARENT.
 */
function setOverlayClickThrough(browserWindow, clickThrough = true, hitRect = null, scaleFactor = 1) {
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

    const passthrough = Boolean(clickThrough);
    if (passthrough) {
      if (activeRegionByHwnd.has(hwnd)) {
        SetWindowRgnFn(hwnd, 0, true);
        activeRegionByHwnd.delete(hwnd);
      }
      const curEx = readU32WindowLong(hwnd, GWL_EXSTYLE);
      const targetEx = computeOverlayExStyle(curEx, true) | WS_EX_LAYERED;
      if ((curEx >>> 0) !== (targetEx >>> 0)) {
        writeU32WindowLong(hwnd, GWL_EXSTYLE, targetEx >>> 0);
      }
    } else {
      applyOverlayRegionInternal(hwnd, hitRect, scaleFactor);
      const curEx = readU32WindowLong(hwnd, GWL_EXSTYLE);
      const targetEx = computeOverlayExStyle(curEx, false) | WS_EX_LAYERED;
      if ((curEx >>> 0) !== (targetEx >>> 0)) {
        writeU32WindowLong(hwnd, GWL_EXSTYLE, targetEx >>> 0);
      }
    }
    return true;
  } catch {
    return false;
  }
}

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
 * Ensures a kernel Win32 Job Object with JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE exists for this Electron
 * main process and assigns child processes (bridgeProc, voiceSyncProc) so they never orphan on crash.
 */
function ensureKillOnCloseJob() {
  if (processJobHandle) return processJobHandle;
  if (!initWin32() || !CreateJobObjectWFn || !SetInformationJobObjectFn) return 0;
  try {
    const hJob = CreateJobObjectWFn(null, null);
    if (!hJob) return 0;
    const infoSize = process.arch === "ia32" ? 112 : 144;
    const jobBuf = Buffer.alloc(infoSize, 0);
    // BasicLimitInformation.LimitFlags sits at byte offset 16 (after two 8-byte LARGE_INTEGERs)
    jobBuf.writeUInt32LE(JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, 16);
    const ok = SetInformationJobObjectFn(hJob, JOB_OBJECT_EXTENDED_LIMIT_INFO_CLASS, jobBuf, infoSize);
    if (!ok) {
      CloseHandleFn(hJob);
      return 0;
    }
    processJobHandle = hJob;
    return processJobHandle;
  } catch {
    return 0;
  }
}

function assignPidToJob(pid) {
  const numPid = Number(pid) >>> 0;
  if (!numPid) return false;
  const hJob = ensureKillOnCloseJob();
  if (!hJob || !OpenProcessFn || !AssignProcessToJobObjectFn || !CloseHandleFn) return false;
  let hProc = 0;
  try {
    hProc = OpenProcessFn(PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, numPid);
    if (!hProc) return false;
    return Boolean(AssignProcessToJobObjectFn(hJob, hProc));
  } catch {
    return false;
  } finally {
    if (hProc) {
      try {
        CloseHandleFn(hProc);
      } catch {}
    }
  }
}

function assignProcessToJob(childProc) {
  if (!childProc || !childProc.pid) return false;
  return assignPidToJob(childProc.pid);
}

/**
 * 0% CPU 120Hz Live DWM Thumbnail PiP compositor for occluded/background target windows inside popoverWin.
 */
function unregisterPipThumbnail(destBrowserWindow) {
  if (!initWin32()) return false;
  const destHwnd = typeof destBrowserWindow === "number" ? destBrowserWindow : readHwnd(destBrowserWindow);
  if (!destHwnd) return false;
  const entry = pipThumbRegistry.get(destHwnd);
  if (!entry) return true;
  pipThumbRegistry.delete(destHwnd);
  if (entry.thumbId && DwmUnregisterThumbnailFn) {
    try {
      DwmUnregisterThumbnailFn(entry.thumbId);
    } catch {}
  }
  return true;
}

function updatePipThumbnail(destBrowserWindow, sourceHwnd, destDipRect, options = {}) {
  if (!initWin32() || !DwmRegisterThumbnailFn || !DwmUpdateThumbnailPropertiesFn) return false;
  const destHwnd = readHwnd(destBrowserWindow);
  if (!destHwnd) return false;

  const srcHwnd = Number(sourceHwnd) || 0;
  const wantVisible = Boolean(options.visible) && Boolean(destDipRect) && Number(destDipRect.w) > 8 && Number(destDipRect.h) > 8;

  if (!srcHwnd || options.unregister || (IsWindowFn && !IsWindowFn(srcHwnd)) || srcHwnd === destHwnd) {
    unregisterPipThumbnail(destHwnd);
    return false;
  }

  let entry = pipThumbRegistry.get(destHwnd);
  if (entry && entry.srcHwnd !== srcHwnd) {
    unregisterPipThumbnail(destHwnd);
    entry = null;
  }

  if (!wantVisible) {
    if (entry && entry.thumbId) {
      try {
        DwmUpdateThumbnailPropertiesFn(entry.thumbId, {
          dwFlags: DWM_TNP_VISIBLE,
          rcDestination: { left: 0, top: 0, right: 0, bottom: 0 },
          rcSource: { left: 0, top: 0, right: 0, bottom: 0 },
          opacity: 255,
          fVisible: 0,
          fSourceClientAreaOnly: 1,
        });
      } catch {}
    }
    return true;
  }

  try {
    if (!entry || !entry.thumbId) {
      const outThumb = [0];
      const hr = DwmRegisterThumbnailFn(destHwnd, srcHwnd, outThumb);
      if (hr !== 0 || !outThumb[0]) return false;
      entry = { thumbId: outThumb[0], srcHwnd };
      pipThumbRegistry.set(destHwnd, entry);
    }

    const sf = Math.max(1, Number(options.scaleFactor) || 1);
    const padPx = Math.round(3 * sf);
    const slotLeft = Math.round(Number(destDipRect.x || 0) * sf) + padPx;
    const slotTop = Math.round(Number(destDipRect.y || 0) * sf) + padPx;
    const slotW = Math.max(16, Math.round(Number(destDipRect.w || 0) * sf) - padPx * 2);
    const slotH = Math.max(16, Math.round(Number(destDipRect.h || 0) * sf) - padPx * 2);

    let dstLeft = slotLeft;
    let dstTop = slotTop;
    let dstRight = slotLeft + slotW;
    let dstBottom = slotTop + slotH;

    if (DwmQueryThumbnailSourceSizeFn) {
      const srcSize = { cx: 0, cy: 0 };
      const qhr = DwmQueryThumbnailSourceSizeFn(entry.thumbId, srcSize);
      if (qhr === 0 && srcSize.cx > 0 && srcSize.cy > 0) {
        const scale = Math.min(slotW / srcSize.cx, slotH / srcSize.cy);
        const fitW = Math.max(16, Math.round(srcSize.cx * scale));
        const fitH = Math.max(16, Math.round(srcSize.cy * scale));
        dstLeft = slotLeft + Math.round((slotW - fitW) * 0.5);
        dstTop = slotTop + Math.round((slotH - fitH) * 0.5);
        dstRight = dstLeft + fitW;
        dstBottom = dstTop + fitH;
      }
    }

    const hrUpd = DwmUpdateThumbnailPropertiesFn(entry.thumbId, {
      dwFlags:
        DWM_TNP_RECTDESTINATION |
        DWM_TNP_OPACITY |
        DWM_TNP_VISIBLE |
        DWM_TNP_SOURCECLIENTAREAONLY,
      rcDestination: {
        left: dstLeft,
        top: dstTop,
        right: dstRight,
        bottom: dstBottom,
      },
      rcSource: { left: 0, top: 0, right: 0, bottom: 0 },
      opacity: 255,
      fVisible: 1,
      fSourceClientAreaOnly: options.clientAreaOnly === false ? 0 : 1,
    });
    return hrUpd === 0;
  } catch {
    return false;
  }
}

function restoreParkedExternalWindow(hwndNum, origExStyle, reMinimize = true) {
  if (!initWin32()) return false;
  const hwnd = Number(hwndNum) || 0;
  if (!hwnd) return false;
  try {
    SetLayeredWindowAttributesFn(hwnd, 0, 255, 0x2);
    writeU32WindowLong(hwnd, GWL_EXSTYLE, (Number(origExStyle) >>> 0) & ~(WS_EX_TRANSPARENT | WS_EX_LAYERED));
    SetWindowPosFn(
      hwnd,
      0,
      0,
      0,
      0,
      0,
      SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED
    );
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
  setWindowCaptureExcluded: setExcludeFromCapture,
  disableDwmShadowBox,
  installFramelessPopupShield,
  setOverlayClickThrough,
  setOverlayAlpha,
  ensureKillOnCloseJob,
  assignPidToJob,
  assignProcessToJob,
  updatePipThumbnail,
  unregisterPipThumbnail,
  restoreParkedExternalWindow,
  getWindowDiagnostics,
  syncOverlayClickThroughStyle,
  hardenOverlayPopup,
};
