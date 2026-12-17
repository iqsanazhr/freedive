"""User-space Windows 11 runtime patches for Freefall (v0.2.x & v0.3.x).

`C:\\Program Files\\Freefall` is read-only under Windows Program Files ACLs.
When an upstream checkout exists at `D:\\freefall\\src` (or `FREEFALL_UPSTREAM_SRC`),
`ensure_upstream_freefall_on_path()` prepends it to `sys.path` so Freedive runs
Freefall v0.3.0+ directly in user-space with automatic fallback to Program Files.

This module applies idempotent in-memory patches before `freefall` serves
sessions or exposes MCP tools:

1. `freefall.server.dispatch.stale`: bounds-clamped 17x17 RGB crop comparison
   using mean absolute byte difference (`mean_diff >= 24.0`), eliminating false
   `stale_target` aborts from hover glow, caret blink, or JPEG LSB noise while
   still catching real window/dialog popups over the target.
2. `freefall.act.ax.element_chain` & `is_trusted`: fast Win32 `ctypes`
   `WindowFromPoint` hierarchy inspection on `win32` that returns `AXElement`
   chains softly without importing macOS `ApplicationServices`.
3. `freefall.brain.prompt.system_prompt`: teaches Windows `app_client=True`
   sessions `open "Name"` and `copy X Y W H` with `press ctrl+v` (not `cmd+v`),
   and injects a Windows background-mode hint on `Session.brain`.
"""

from __future__ import annotations

import ctypes
from ctypes import wintypes
from io import BytesIO
import math
import os
from pathlib import Path
import re
import sys
import time
from typing import Any


def ensure_upstream_freefall_on_path() -> str | None:
    """Prepend `D:\\freefall\\src` (or `FREEFALL_UPSTREAM_SRC`) if available."""
    candidates: list[Path] = []
    env_src = os.environ.get("FREEFALL_UPSTREAM_SRC", "").strip()
    if env_src:
        candidates.append(Path(env_src))
    candidates.append(Path(r"D:\freefall\src"))

    for cand in candidates:
        try:
            init_py = cand / "freefall" / "__init__.py"
            if init_py.is_file():
                resolved = str(cand.resolve())
                if resolved not in sys.path:
                    sys.path.insert(0, resolved)
                elif sys.path[0] != resolved:
                    sys.path.remove(resolved)
                    sys.path.insert(0, resolved)
                return resolved
        except OSError:
            continue
    return None


UPSTREAM_FREEFALL_SRC = ensure_upstream_freefall_on_path()

from PIL import Image

import freefall.act.ax as _ax_mod
import freefall.act.executor as _exec_mod
import freefall.audio.stt as _stt_mod
import freefall.brain as _brain_pkg
import freefall.brain.loop as _loop_mod
import freefall.brain.prompt as _prompt_mod
import freefall.cli as _cli_mod
import freefall.instant as _instant_mod
import freefall.live.resolve as _resolve_mod
from freefall.act.mapping import Mapping
from freefall.commands import ELEMENT_REF_VERBS, Command, element_role, quote
from freefall.decide.local import LocalDecider
from freefall.elements import ElementTable, parse_table
from freefall.platforms import resolve_platform
from freefall.point.dexter import PointResult
from freefall.types import Frame
import freefall.server.dispatch as _dispatch_mod
import freefall.server.session as _session_mod

STALE_MEAN_DIFF_THRESHOLD = 24.0

WINDOWS_OPEN_COMMAND_LINE = (
    'open "Name"               (open an app or folder, or switch to an app: open "Notepad", open "Chrome", open "Downloads")\n'
    "copy X Y W H              (copy that part of the screenshot to the clipboard as a picture; paste it with press ctrl+v)\n"
)

_WINDOWS_START_LINE = (
    "- Press win to open Start, ctrl+l for the browser address bar, ctrl+t for a new tab and alt+tab to switch apps."
)

_WINDOWS_OPEN_LINES = (
    '- To open an app or a folder, or to switch to an app, write open "Name" '
    '(open "Notepad", open "Calculator", open "Downloads"). Never use win (Start) or alt+tab '
    'for that when open "Name" can switch or launch directly.\n'
    "- Prefer keyboard shortcuts inside an app: ctrl+l focuses a browser address bar, "
    "ctrl+t opens a new tab, ctrl+n a new window or document.\n"
    "- In media or file list apps (such as Spotify or File Explorer), a single click on a track title or row "
    "often only selects it: use `double X Y` on the track row (or click the Play icon button directly) to start playback."
)

WINDOWS_BACKGROUND_HINT = (
    "Mode: background. You act inside app windows while the user keeps their own pointer and keyboard focus. "
    "System-wide shortcuts (win/Start, alt+tab) do not work here: open or switch apps with "
    'open "Name", and click inside a window before typing or pressing keys there.'
)

_APPLIED = False
_ORIG_STALE = _dispatch_mod.stale
_ORIG_SYSTEM_PROMPT = _prompt_mod.system_prompt
_ORIG_SESSION_BRAIN = _session_mod.Session.brain
_ORIG_EXIT_WITH_APP = _cli_mod.exit_with_app
_ORIG_CLIENT_FOCUS = _dispatch_mod.SessionBrain.client_focus
_ORIG_BRAIN_FOCUSED = _loop_mod.Brain._focused
_ORIG_BRAIN_PLAN = _loop_mod.Brain._plan
_ORIG_BRAIN_NOT_RUN = _loop_mod.Brain._not_run
_ORIG_SESSION_NOTE_FOCUS_MOVED = _dispatch_mod.SessionBrain._note_focus_moved
_ORIG_SESSION_BRAIN_TURN = _dispatch_mod.SessionBrain._turn
_ORIG_BRAIN_HIT = _loop_mod.Brain._hit
_ORIG_WINDOWS_POST: Any = None
_ORIG_EXEC_POST_EVENTS = _exec_mod.Executor._post_events
_ORIG_SESSION_POINTER = _session_mod.Session.pointer
_ORIG_SESSION_RECEIVE = _session_mod.Session.receive
_ORIG_INSTANT_MATCH = _instant_mod.match
_WIN_UIA_HINT_PREFIX = "Foreground window UIA controls ("
_WIN_AX_QUERY_SEQ = 0
_WIN_CROP_REQ_SEQ = 0

_WIN_MODIFIER_KEYS = frozenset(
    {"cmd", "shift", "option", "control", "rightcmd", "rightshift", "rightoption", "rightcontrol"}
)


def _patched_stale(cmd: Any, frame: Any, latest: Any, now: float) -> bool:
    """Tolerant stale-target check for 17x17 target neighborhoods."""
    if cmd.verb in ELEMENT_REF_VERBS:
        return False
    point = _dispatch_mod.target(cmd, frame)
    if not point or latest is frame or now - frame.t <= 1.5:
        return False
    if (frame.width, frame.height, frame.meta.get("display")) != (
        latest.width,
        latest.height,
        latest.meta.get("display"),
    ):
        return True
    if frame.jpeg == latest.jpeg:
        return False

    x, y = int(point["x"]), int(point["y"])
    u = int(cmd.args.get("x2", x))
    v = int(cmd.args.get("y2", y))
    raw_box = (min(x, u) - 8, min(y, v) - 8, max(x, u) + 9, max(y, v) + 9)

    def crop_rgb_bytes(f: Any) -> tuple[tuple[int, int], bytes]:
        with Image.open(BytesIO(f.jpeg)) as im:
            clamped = (
                max(0, raw_box[0]),
                max(0, raw_box[1]),
                min(im.width, raw_box[2]),
                min(im.height, raw_box[3]),
            )
            if clamped[2] <= clamped[0] or clamped[3] <= clamped[1]:
                return (0, 0), b""
            cropped = im.crop(clamped).convert("RGB")
            return cropped.size, cropped.tobytes()

    try:
        size1, b1 = crop_rgb_bytes(frame)
        size2, b2 = crop_rgb_bytes(latest)
    except Exception:
        return True

    if size1 != size2 or len(b1) != len(b2):
        return True
    if not b1 or b1 == b2:
        return False

    mean_diff = sum(abs(a - b) for a, b in zip(b1, b2)) / len(b1)
    return mean_diff >= STALE_MEAN_DIFF_THRESHOLD


_WIN32_USER32 = None
_GA_PARENT = 1

_CLASS_ROLE_MAP = {
    "button": "AXButton",
    "edit": "AXTextField",
    "richedit": "AXTextArea",
    "richedit20a": "AXTextArea",
    "richedit20w": "AXTextArea",
    "richedit50w": "AXTextArea",
    "richeditd2dpt": "AXTextArea",
    "notepadtextbox": "AXTextArea",
    "scintilla": "AXTextArea",
    "combobox": "AXComboBox",
    "comboboxex32": "AXComboBox",
    "static": "AXStaticText",
    "listbox": "AXList",
    "syslistview32": "AXList",
    "systreeview32": "AXOutline",
    "systabcontrol32": "AXTabGroup",
    "scrollbar": "AXScrollBar",
    "toolbarwindow32": "AXToolbar",
    "msctls_trackbar32": "AXSlider",
    "msctls_progress32": "AXProgressIndicator",
    "syslink": "AXLink",
    "#32768": "AXMenu",
    "#32770": "AXDialog",
}

_CONCRETE_HIT_ROLES = frozenset(
    {
        "AXButton",
        "AXTextField",
        "AXTextArea",
        "AXSearchField",
        "AXComboBox",
        "AXCheckBox",
        "AXRadioButton",
        "AXLink",
        "AXMenuItem",
        "AXTab",
    }
)


def _get_user32() -> Any:
    global _WIN32_USER32
    if _WIN32_USER32 is not None:
        return _WIN32_USER32
    from freefall._win32 import ensure_dpi_aware

    ensure_dpi_aware()
    u32 = ctypes.WinDLL("user32", use_last_error=True)
    u32.WindowFromPoint.argtypes = [wintypes.POINT]
    u32.WindowFromPoint.restype = wintypes.HWND
    u32.ChildWindowFromPointEx.argtypes = [wintypes.HWND, wintypes.POINT, wintypes.UINT]
    u32.ChildWindowFromPointEx.restype = wintypes.HWND
    u32.ScreenToClient.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.POINT)]
    u32.ScreenToClient.restype = wintypes.BOOL
    u32.IsWindowVisible.argtypes = [wintypes.HWND]
    u32.IsWindowVisible.restype = wintypes.BOOL
    u32.IsWindowEnabled.argtypes = [wintypes.HWND]
    u32.IsWindowEnabled.restype = wintypes.BOOL
    u32.EnumChildWindows.argtypes = [
        wintypes.HWND,
        ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM),
        wintypes.LPARAM,
    ]
    u32.EnumChildWindows.restype = wintypes.BOOL
    u32.GetAncestor.argtypes = [wintypes.HWND, wintypes.UINT]
    u32.GetAncestor.restype = wintypes.HWND
    u32.GetDesktopWindow.argtypes = []
    u32.GetDesktopWindow.restype = wintypes.HWND
    u32.GetWindowTextLengthW.argtypes = [wintypes.HWND]
    u32.GetWindowTextLengthW.restype = ctypes.c_int
    u32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
    u32.GetWindowTextW.restype = ctypes.c_int
    u32.RealGetWindowClassW.argtypes = [wintypes.HWND, wintypes.LPWSTR, wintypes.UINT]
    u32.RealGetWindowClassW.restype = wintypes.UINT
    u32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
    u32.GetWindowRect.restype = wintypes.BOOL
    _WIN32_USER32 = u32
    return u32


def _win32_window_text(u32: Any, hwnd: int) -> str:
    length = int(u32.GetWindowTextLengthW(hwnd))
    if length <= 0:
        return ""
    cap = min(length + 2, 512)
    buf = ctypes.create_unicode_buffer(cap)
    n = int(u32.GetWindowTextW(hwnd, buf, cap))
    return buf.value[:n].strip() if n > 0 else ""


def _win32_class_name(u32: Any, hwnd: int) -> str:
    buf = ctypes.create_unicode_buffer(256)
    n = int(u32.RealGetWindowClassW(hwnd, buf, 256))
    return buf.value[:n].strip() if n > 0 else ""


def _map_win32_class_to_role(cls_name: str, is_top_level: bool) -> str:
    low = cls_name.lower()
    if low in _CLASS_ROLE_MAP:
        return _CLASS_ROLE_MAP[low]
    if "richedit" in low or "textbox" in low or "edit" in low:
        return "AXTextField"
    if "combobox" in low:
        return "AXComboBox"
    if "button" in low:
        return "AXButton"
    if is_top_level:
        return "AXWindow"
    return "AXGroup"


def _deepest_win32_hwnd_at(u32: Any, ix: int, iy: int) -> int:
    hwnd = u32.WindowFromPoint(wintypes.POINT(ix, iy))
    if not hwnd:
        return 0
    flags = 0x0001 | 0x0002 | 0x0004  # CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT
    cur = hwnd
    seen: set[int] = set()
    for _ in range(16):
        if not cur or int(cur) in seen:
            break
        seen.add(int(cur))
        pt = wintypes.POINT(ix, iy)
        if not u32.ScreenToClient(cur, ctypes.byref(pt)):
            break
        child = u32.ChildWindowFromPointEx(cur, pt, flags)
        if not child or child == cur:
            break
        cur = child

    best = int(cur)
    best_area = 1 << 60
    rc = wintypes.RECT()
    if u32.GetWindowRect(cur, ctypes.byref(rc)):
        if rc.left <= ix < rc.right and rc.top <= iy < rc.bottom:
            best_area = max(1, rc.right - rc.left) * max(1, rc.bottom - rc.top)

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def _child_cb(ch: int, _lp: int) -> bool:
        nonlocal best, best_area
        if not u32.IsWindowVisible(ch) or not u32.IsWindowEnabled(ch):
            return True
        crc = wintypes.RECT()
        if not u32.GetWindowRect(ch, ctypes.byref(crc)):
            return True
        if not (crc.left <= ix < crc.right and crc.top <= iy < crc.bottom):
            return True
        area = max(1, crc.right - crc.left) * max(1, crc.bottom - crc.top)
        if 0 < area <= best_area:
            best_area = area
            best = int(ch)
        return True

    try:
        u32.EnumChildWindows(cur, _child_cb, 0)
    except Exception:
        pass
    return best


def _win32_element_chain(gx: float, gy: float, depth: int = 4) -> list[_ax_mod.AXElement]:
    """Return the Win32 window/control at `(gx, gy)` plus up to `depth` ancestors."""
    try:
        if not (math.isfinite(gx) and math.isfinite(gy)):
            return []
        u32 = _get_user32()
        ix, iy = int(round(gx)), int(round(gy))
        hwnd = _deepest_win32_hwnd_at(u32, ix, iy)
        if not hwnd:
            return []
        desktop = u32.GetDesktopWindow()
        chain: list[_ax_mod.AXElement] = []
        seen: set[int] = set()
        cur = hwnd
        max_nodes = max(0, int(depth)) + 1
        while cur and cur != desktop and int(cur) not in seen and len(chain) < max_nodes:
            seen.add(int(cur))
            parent = u32.GetAncestor(cur, _GA_PARENT)
            is_top = not parent or parent == desktop
            cls_name = _win32_class_name(u32, cur)
            title = _win32_window_text(u32, cur)
            rect = wintypes.RECT()
            x = y = w = h = 0.0
            if u32.GetWindowRect(cur, ctypes.byref(rect)):
                x = float(rect.left)
                y = float(rect.top)
                w = float(max(0, rect.right - rect.left))
                h = float(max(0, rect.bottom - rect.top))
            chain.append(
                _ax_mod.AXElement(
                    role=_map_win32_class_to_role(cls_name, is_top),
                    title=title,
                    description=cls_name,
                    value="",
                    x=x,
                    y=y,
                    w=w,
                    h=h,
                    ref=int(cur),
                )
            )
            if is_top:
                break
            cur = parent
        return chain
    except Exception:
        return []


def _win32_is_trusted() -> bool:
    return True


def _patched_system_prompt(
    space: str = "pixels",
    *,
    pointer: bool = False,
    elements: bool = False,
    guide: bool = False,
    platform: str | None = None,
    language: str = "",
    app_client: bool = False,
    draw: bool = True,
    draw_visible: bool = False,
) -> str:
    resolved = resolve_platform(platform)
    prompt = _ORIG_SYSTEM_PROMPT(
        space,
        pointer=pointer,
        elements=elements,
        guide=guide,
        platform=platform,
        language=language,
        app_client=app_client,
        draw=draw,
        draw_visible=draw_visible,
    )
    if app_client and not guide and resolved == "windows":
        if "copy X Y W H" not in prompt:
            prompt = prompt.replace("wait MS ", WINDOWS_OPEN_COMMAND_LINE + "wait MS ", 1)
        if _WINDOWS_START_LINE in prompt:
            prompt = prompt.replace(_WINDOWS_START_LINE, _WINDOWS_OPEN_LINES, 1)
    return prompt


def _patched_session_brain(
    self: Any,
    provider: Any = None,
    decider: Any = None,
    planning: bool = False,
    model: Any = None,
) -> Any:
    # Direct command batches (`freefall_act`, planning=False) are already authored by the caller:
    # use the 0ms offline LocalDecider instead of burning cloud VLM calls / hitting HTTP 429 stalls on each line.
    effective_decider = "local" if (not planning and decider is None) else decider
    b = _ORIG_SESSION_BRAIN(self, provider=provider, decider=effective_decider, planning=planning, model=model)
    # For planned tasks (`freefall_run_task`), keep `b.decider` on the configured VLM decider for visual
    # `step_done` verification while running per-command WireGate risk scoring on the fast offline LocalDecider
    # (which still enforces 100% of hard-deny rules, always-confirm chords, 11-language risky words, and UIA element floors).
    if planning and decider is None and getattr(b, "gate", None) is not None:
        b.gate.decider = LocalDecider()
    if (
        planning
        and not self.local
        and self.mode == "background"
        and resolve_platform(self.platform) == "windows"
        and WINDOWS_BACKGROUND_HINT not in b.hints
    ):
        b.hints.insert(0, WINDOWS_BACKGROUND_HINT)
    # Attach Windows foreground ElementTable holder when client supports `ax.elements.win`
    if (
        not self.local
        and b.elements is None
        and not b.cfg.guide
        and resolve_platform(self.platform) == "windows"
        and "ax.elements.win" in getattr(self, "capabilities", ())
    ):
        b.elements = _WinTableHolder(self)
    return b


def _format_win_uia_controls_hint(ax_res: dict[str, Any], space: str, fallback_w: int, fallback_h: int) -> str | None:
    raw_els = ax_res.get("elements")
    if not isinstance(raw_els, list) or not raw_els:
        return None
    fsize = ax_res.get("frame")
    fw = int(fsize[0]) if isinstance(fsize, list) and len(fsize) == 2 and int(fsize[0]) > 0 else max(1, fallback_w)
    fh = int(fsize[1]) if isinstance(fsize, list) and len(fsize) == 2 and int(fsize[1]) > 0 else max(1, fallback_h)

    lines: list[str] = []
    for el in raw_els:
        if not isinstance(el, dict) or el.get("enabled") is False:
            continue
        try:
            x, y, w, h = int(el["x"]), int(el["y"]), int(el["w"]), int(el["h"])
        except (KeyError, TypeError, ValueError):
            continue
        if w <= 1 or h <= 1:
            continue
        cx, cy = x + w // 2, y + h // 2
        if not (0 <= cx < fw and 0 <= cy < fh):
            continue
        bx, by, bw, bh = x, y, w, h
        if space == "norm1000":
            cx = round(cx * 1000 / fw)
            cy = round(cy * 1000 / fh)
            bx = round(x * 1000 / fw)
            by = round(y * 1000 / fh)
            bw = max(1, round(w * 1000 / fw))
            bh = max(1, round(h * 1000 / fh))

        role = element_role(el)
        title = str(el.get("title") or el.get("help") or el.get("id") or el.get("ancestor") or "").strip()
        val = str(el.get("value") or "").strip()
        if not title and not val and role not in ("text field", "search field", "combo box"):
            continue
        desc = role
        if title:
            desc += " " + quote(title[:50])
        if val and val != title:
            desc += "=" + quote(val[:40])
        layer = el.get("layer")
        if isinstance(layer, str) and layer:
            desc += f" [{layer}]"
        lines.append(f"- {desc}: click {cx} {cy} | box {bx} {by} {bw} {bh}")
        if len(lines) >= 48:
            break

    if not lines:
        return None
    header = (
        f"{_WIN_UIA_HINT_PREFIX}{space} coordinates; use `click CX CY` to click a control's exact center, "
        f"or `box X Y W H` / `highlight X Y W H` with its top-left X Y; never write `#N` element refs):\n"
    )
    return header + "\n".join(lines)


async def _patched_session_brain_turn(self: Any, turn: int):
    global _WIN_AX_QUERY_SEQ
    s = getattr(self.executor, "s", None)
    if (
        s is not None
        and not getattr(s, "local", True)
        and "ax.query" in getattr(s, "capabilities", ())
        and resolve_platform(getattr(s, "platform", None)) == "windows"
    ):
        frame = self.ring.newest() if getattr(self, "ring", None) is not None else None
        if frame is not None:
            _WIN_AX_QUERY_SEQ += 1
            qid = f"win_uia_{_WIN_AX_QUERY_SEQ}"
            try:
                ax_res = await s.request(qid, "ax.query", 0.65, query_id=qid)
            except Exception:
                ax_res = None
            self.hints = [h for h in self.hints if not (isinstance(h, str) and h.startswith(_WIN_UIA_HINT_PREFIX))]
            if isinstance(ax_res, dict):
                # 1. Build live #N ElementTable when client advertises `ax.elements.win` so `press #N` / `type #N` work natively!
                if "ax.elements.win" in getattr(s, "capabilities", ()) and not self.cfg.guide:
                    built_table = _build_win_element_table_from_ax(ax_res, frame)
                    if built_table is not None:
                        s._win_latest_table = built_table
                        self.table = built_table
                # 2. If table is unavailable (or in guide mode), fall back to coordinate hint
                if getattr(self, "table", None) is None:
                    hint = _format_win_uia_controls_hint(ax_res, self.space, frame.width, frame.height)
                    if hint:
                        self.hints.append(hint)
                # 3. Foreground Window Auto-Crop zoom preview for compact non-maximized windows (<58% of screen)
                if not self.cfg.guide and not self.extra_images:
                    fg_zoom = _maybe_crop_foreground_window_zoom(ax_res, frame)
                    if fg_zoom is not None:
                        self.extra_images.append(fg_zoom)
    return await _ORIG_SESSION_BRAIN_TURN(self, turn)


def _patch_session_table_injected() -> None:
    """Preserve `self.table` across `Brain._turn`'s `self.elements` check when Windows injected `_win_latest_table`."""
    pass


def _build_win_element_table_from_ax(ax_res: dict[str, Any], frame: Frame) -> ElementTable | None:
    raw_els = ax_res.get("elements")
    table_id = str(ax_res.get("table_id") or "")
    if not table_id or not isinstance(raw_els, list) or not raw_els:
        return None
    numbered: list[dict[str, Any]] = []
    for idx, el in enumerate(raw_els[:120], 1):
        if not isinstance(el, dict):
            continue
        item = dict(el)
        item["n"] = idx
        numbered.append(item)
    if not numbered:
        return None
    try:
        return parse_table(
            {
                "table": table_id,
                "frame_seq": int(frame.seq),
                "frame": [int(frame.width), int(frame.height)],
                "elements": numbered,
            }
        )
    except Exception:
        return None


def _maybe_crop_foreground_window_zoom(ax_res: dict[str, Any], frame: Frame) -> Frame | None:
    """Crop compact foreground windows (<58% screen area, e.g. Calculator/dialogs) so VLM sees 2x-3x sharper buttons."""
    wins = ax_res.get("windows")
    if not isinstance(wins, list) or not wins or not isinstance(wins[0], list) or len(wins[0]) < 4:
        return None
    try:
        wx, wy, ww, wh = (int(wins[0][0]), int(wins[0][1]), int(wins[0][2]), int(wins[0][3]))
    except (TypeError, ValueError):
        return None
    if ww < 120 or wh < 100:
        return None
    screen_area = max(1, frame.width * frame.height)
    if (ww * wh) >= screen_area * 0.58:
        return None
    pad = 10
    left = max(0, wx - pad)
    top = max(0, wy - pad)
    right = min(frame.width, wx + ww + pad)
    bottom = min(frame.height, wy + wh + pad)
    if right - left < 80 or bottom - top < 80:
        return None
    try:
        with Image.open(BytesIO(frame.jpeg)) as im:
            crop = im.crop((left, top, right, bottom)).convert("RGB")
            scale = min(2.2, 960.0 / max(crop.width, crop.height, 1))
            if scale > 1.15:
                crop = crop.resize((int(round(crop.width * scale)), int(round(crop.height * scale))))
            buf = BytesIO()
            crop.save(buf, format="JPEG", quality=82)
            return Frame(
                jpeg=buf.getvalue(),
                width=crop.width,
                height=crop.height,
                t=frame.t,
                label=f"foreground window zoom ({left}, {top}, {right}, {bottom})",
            )
    except Exception:
        return None


class _WinTableHolder:
    """Lightweight `elements` adapter exposing the latest foreground UIA `ElementTable` to `SessionBrain`."""

    def __init__(self, session: Any) -> None:
        self._s = session

    async def wait_for(self, seq: int, width: int, height: int) -> ElementTable | None:
        tbl: ElementTable | None = getattr(self._s, "_win_latest_table", None)
        if tbl is not None and tbl.fits(width, height):
            return tbl
        return None


# --------------------------------- Bilingual Indonesian + English AX & Instant Grammar
_ID_MULTIWORD_SUBS = (
    (re.compile(r"\bpaling\s+atas\b", re.I), "teratas"),
    (re.compile(r"\bpaling\s+bawah\b", re.I), "terbawah"),
    (re.compile(r"\bpaling\s+awal\b", re.I), "pertama"),
    (re.compile(r"\bpaling\s+akhir\b", re.I), "terakhir"),
    (re.compile(r"\bnomor\s+satu\b", re.I), "pertama"),
    (re.compile(r"\bnomor\s+dua\b", re.I), "kedua"),
    (re.compile(r"\bnomor\s+tiga\b", re.I), "ketiga"),
)

_ID_COMPOUND_GUARD = re.compile(
    r"\b(dan|lalu|kemudian|habis\s+itu|setelah\s+itu|terus|serta|sambil)\b|[,;]",
    re.I,
)
_ID_POLITE_PREFIX = re.compile(
    r"^(?:tolong|coba|mohon|silakan|bantu|hei\s+freedive|halo\s+freedive|freedive|gunakan\s+freedive\s+untuk)\s+",
    re.I,
)
_ID_OPEN_APP_ALIASES = {
    "kalkulator": "Calculator",
    "pengaturan": "Settings",
    "setelan": "Settings",
    "unduhan": "Downloads",
    "dokumen": "Documents",
    "gambar": "Pictures",
    "berkas": "File Explorer",
    "file explorer": "File Explorer",
}
_ID_NUM_WORDS = {"satu": "1", "sebuah": "1", "dua": "2", "tiga": "3", "empat": "4", "lima": "5"}


def _extend_resolve_indonesian() -> None:
    _resolve_mod.ORDINALS.update(
        {
            "pertama": 1,
            "kesatu": 1,
            "teratas": 1,
            "kedua": 2,
            "ketiga": 3,
            "keempat": 4,
            "kelima": 5,
            "terakhir": -1,
            "terbawah": -1,
        }
    )
    _resolve_mod.ROLE_WORDS.update(
        {
            "tombol": _resolve_mod.BUTTON_ROLES,
            "kolom": _resolve_mod.TEXT_ROLES,
            "kotak": _resolve_mod.TEXT_ROLES,
            "inputan": _resolve_mod.TEXT_ROLES,
            "pencarian": _resolve_mod.TEXT_ROLES,
            "tautan": {"AXLink"},
        }
    )
    _resolve_mod.STOP.update(
        {
            "di",
            "ke",
            "pada",
            "yang",
            "untuk",
            "dari",
            "dalam",
            "daftar",
            "aplikasi",
            "jendela",
            "layar",
            "bagian",
            "klik",
            "tekan",
            "pilih",
            "putar",
            "mainkan",
            "tolong",
            "coba",
            "dong",
        }
    )

    def _win_candidate_text(c: dict[str, Any]) -> str:
        return " ".join(str(c.get(k) or "") for k in ("title", "label", "placeholder", "help", "id", "value", "ancestor"))

    _resolve_mod.candidate_text = _win_candidate_text


def _normalize_id_target_phrase(text: str) -> str:
    out = text.strip()
    for rx, rep in _ID_MULTIWORD_SUBS:
        out = rx.sub(rep, out)
    return out


def translate_indonesian_instant(text: str) -> str:
    """Translate single-step Indonesian voice/UI commands into canonical `instant.py` English phrases (<0.1ms)."""
    raw = (text or "").strip()
    if not raw or len(raw) > 120 or _ID_COMPOUND_GUARD.search(raw):
        return raw
    s = raw.rstrip(".! ")
    for _ in range(2):
        s = _ID_POLITE_PREFIX.sub("", s).strip()
    low = s.lower()

    exact_map = {
        "lagi": "again",
        "sekali lagi": "again",
        "sedikit lagi": "a little more",
        "halaman berikutnya": "another page",
        "satu halaman lagi": "one more page",
        "tab berikutnya": "next tab",
        "tab selanjutnya": "next tab",
        "pindah tab berikutnya": "next tab",
        "tab sebelumnya": "previous tab",
        "pindah tab sebelumnya": "previous tab",
        "tab baru": "new tab",
        "buka tab baru": "open a new tab",
        "muat ulang": "reload",
        "muat ulang halaman": "reload this page",
        "segarkan halaman": "refresh this page",
        "refresh halaman": "refresh this page",
        "kembali": "go back",
        "halaman sebelumnya": "go back a page",
        "maju": "go forward",
        "cari di halaman": "find on this page",
        "cari di halaman ini": "find on this page",
        "batalkan": "undo",
        "urungkan": "undo",
        "perbesar": "zoom in",
        "zoom masuk": "zoom in",
        "perkecil": "zoom out",
        "zoom keluar": "zoom out",
        "klik": "click",
        "klik di sini": "click here",
        "klik itu": "click that",
        "klik dua kali": "double click",
        "klik 2 kali": "double click",
        "dobel klik": "double click",
        "klik kanan": "right click",
    }
    if low in exact_map:
        return exact_map[low]

    # Scroll / geser / gulir
    m_page = re.match(
        r"^(?:scroll|geser|gulir)\s+(?:ke\s+)?(bawah|atas|turun|naik)\s+"
        r"(setengah|satu|dua|tiga|empat|lima|\d{1,2})\s+(?:halaman|layar)$",
        low,
    )
    if m_page:
        direction = "down" if m_page.group(1) in ("bawah", "turun") else "up"
        amt = m_page.group(2)
        if amt == "setengah":
            return f"scroll {direction} half a page"
        num = _ID_NUM_WORDS.get(amt, amt)
        return f"scroll {direction} {num} pages" if num != "1" else f"scroll {direction} a page"

    m_scroll = re.match(
        r"^(?:scroll|geser|gulir)\s+(?:ke\s+)?(bawah|atas|turun|naik)"
        r"(?:\s+(\d{1,2})(?:\s*(?:kali|langkah|baris))?|\s+(sedikit|banyak))?$",
        low,
    )
    if m_scroll:
        direction = "down" if m_scroll.group(1) in ("bawah", "turun") else "up"
        if m_scroll.group(2):
            return f"scroll {direction} {m_scroll.group(2)}"
        if m_scroll.group(3) == "sedikit":
            return f"scroll {direction} a little"
        if m_scroll.group(3) == "banyak":
            return f"scroll {direction} a lot"
        return f"scroll {direction}"

    # Single-step `buka <aplikasi/folder>`
    m_open = re.match(r"^buka(?:\s+aplikasi|\s+folder|\s+jendela)?\s+([\w .'&+~/-]{2,50})$", s, re.I)
    if m_open:
        app_raw = m_open.group(1).strip()
        if not _instant_mod._TASKY.search(app_raw):
            mapped = _ID_OPEN_APP_ALIASES.get(app_raw.lower(), app_raw)
            return f"open {mapped}"

    return raw


def _patched_instant_match(
    text: str,
    *,
    last_scroll: Any = None,
    now: float = 0.0,
    platform: str | None = None,
    app: str | None = None,
) -> Any:
    res = _ORIG_INSTANT_MATCH(text, last_scroll=last_scroll, now=now, platform=platform, app=app)
    if res is not None:
        return res
    translated = translate_indonesian_instant(text)
    if translated != text:
        return _ORIG_INSTANT_MATCH(translated, last_scroll=last_scroll, now=now, platform=platform, app=app)
    return None


# ----------------------------- Phase 1: 3-Tier Semantic Target Resolver (`WindowsHybridPointer`)
def _extract_point_action_and_target(instruction: str) -> tuple[str, str]:
    """Parse optional action verb (`click` | `double` | `right` | `move`) + clean target description."""
    s = (instruction or "").strip()
    patterns = (
        (re.compile(r"^(?:double[\s-]*click|klik\s+dua\s+kali|klik\s+2\s+kali|dobel\s+klik)(?:\s*[:,-]\s*|\s+(?:on|pada|di)\s+|\s+)", re.I), "double"),
        (re.compile(r"^(?:right[\s-]*click|klik\s+kanan)(?:\s*[:,-]\s*|\s+(?:on|pada|di)\s+|\s+)", re.I), "right"),
        (re.compile(r"^(?:move\s+to|hover\s+over|hover|point\s+at|point\s+to|arahkan\s+ke|tunjuk)(?:\s*[:,-]\s*|\s+)", re.I), "move"),
        (re.compile(r"^(?:click|press|tap|klik|tekan|pilih)(?:\s*[:,-]\s*|\s+(?:on|pada|di)\s+|\s+)", re.I), "click"),
    )
    for rx, act in patterns:
        m = rx.match(s)
        if m:
            rem = s[m.end() :].strip()
            if rem:
                return act, rem
    low = s.lower()
    if "double click" in low or "klik dua kali" in low or "dobel klik" in low:
        return "double", s
    if "right click" in low or "klik kanan" in low:
        return "right", s
    return "click", s


class WindowsHybridPointer:
    """Skydive-class 3-Tier Windows Pointer Lane:
    Tier 1: `FreediveUia` `ax.query` + bilingual `match_ax` (<15ms, 0 tokens).
    Tier 2: Foreground-window auto-cropped `ProviderGrounder` (`gemini-computer-use`).
    Tier 3: Coarse-to-Fine 1:1 native `2880x1800` HiDPI patch refinement (`native.crop`, 640x400).
    """

    name = "freedive-hybrid"

    def __init__(self, session: Any) -> None:
        self._s = session
        self._grounder: Any = None

    def _get_grounder(self) -> Any:
        if self._grounder is None:
            cfg = self._s.cfg
            spec = getattr(cfg, "grounder", "") or getattr(cfg, "provider", "gemini:gemini-3.5-flash-lite")
            self._grounder = _resolve_mod.ProviderGrounder(spec, cfg)
        return self._grounder

    @staticmethod
    def _format_action_line(action: str, x: int, y: int) -> str:
        if action == "double":
            return f"double {x} {y}"
        if action == "right":
            return f"click {x} {y} right"
        if action == "move":
            return f"move {x} {y}"
        return f"click {x} {y}"

    async def point(
        self,
        instruction: str,
        *,
        frames: Any,
        dispatch: Any,
        should_stop: Any = lambda: False,
        stop_after_press: bool = False,
    ) -> PointResult:
        global _WIN_AX_QUERY_SEQ, _WIN_CROP_REQ_SEQ
        t0 = time.perf_counter()
        if should_stop():
            return PointResult(status="stopped", detail="stopped before resolving")

        frame: Frame | None = frames.newest()
        if frame is None:
            return PointResult(status="error", detail="no screen frame")

        action, clean_target = _extract_point_action_and_target(instruction)
        norm_target = _normalize_id_target_phrase(clean_target)

        # ---------------- Tier 1: Live UIA Tree Fuzzy + Ordinal Match (<15 ms, 0 tokens)
        ax_res: dict[str, Any] | None = None
        if not getattr(self._s, "local", True) and "ax.query" in getattr(self._s, "capabilities", ()):
            _WIN_AX_QUERY_SEQ += 1
            qid = f"pt_uia_{_WIN_AX_QUERY_SEQ}"
            try:
                ax_res = await self._s.request(qid, "ax.query", 0.75, query_id=qid)
            except Exception:
                ax_res = None

        cands = (ax_res or {}).get("elements") if isinstance(ax_res, dict) else None
        if isinstance(cands, list) and cands:
            low_clean = clean_target.strip().lower()
            low_norm = norm_target.strip().lower()
            exact_el = next(
                (
                    c
                    for c in cands
                    if isinstance(c, dict)
                    and c.get("enabled") is not False
                    and any(
                        str(c.get(k) or "").strip().lower() in (low_clean, low_norm)
                        for k in ("title", "help", "id")
                        if c.get(k)
                    )
                ),
                None,
            )
            matched = (exact_el, 1.0) if exact_el is not None else _resolve_mod.match_ax(norm_target, cands, threshold=0.50)
            if matched is not None:
                el, score = matched
                cx = max(0, min(frame.width - 1, int(round(el["x"] + el["w"] * 0.5))))
                cy = max(0, min(frame.height - 1, int(round(el["y"] + el["h"] * 0.5))))
                dt_ms = (time.perf_counter() - t0) * 1000.0
                line = self._format_action_line(action, cx, cy)
                ok = await dispatch(line)
                status = ("pressed" if stop_after_press else "done") if ok else "error"
                return PointResult(
                    status=status,
                    detail=f"uia:{el.get('title') or el.get('role')} ({score:.2f})",
                    steps=1,
                    step_ms=[dt_ms],
                    lines=[line],
                    first_press_ms=dt_ms,
                )

        if should_stop():
            return PointResult(status="stopped", detail="stopped")

        # ---------------- Tier 2: Foreground Window Auto-Crop + Grounder VLM
        t_inf0 = time.perf_counter()
        grounder = self._get_grounder()
        crop_off_x, crop_off_y = 0, 0
        search_frame = frame
        wins = (ax_res or {}).get("windows") if isinstance(ax_res, dict) else None
        if isinstance(wins, list) and wins and isinstance(wins[0], list) and len(wins[0]) >= 4:
            try:
                wx, wy, ww, wh = (int(wins[0][0]), int(wins[0][1]), int(wins[0][2]), int(wins[0][3]))
                if ww >= 120 and wh >= 100 and (ww * wh) < (frame.width * frame.height * 0.72):
                    pad = 12
                    x0 = max(0, wx - pad)
                    y0 = max(0, wy - pad)
                    x1 = min(frame.width, wx + ww + pad)
                    y1 = min(frame.height, wy + wh + pad)
                    if x1 - x0 >= 80 and y1 - y0 >= 80:
                        with Image.open(BytesIO(frame.jpeg)) as im:
                            cropped_rgb = im.crop((x0, y0, x1, y1)).convert("RGB")
                            buf = BytesIO()
                            cropped_rgb.save(buf, format="JPEG", quality=85)
                            search_frame = Frame(
                                jpeg=buf.getvalue(),
                                width=cropped_rgb.width,
                                height=cropped_rgb.height,
                                t=frame.t,
                            )
                            crop_off_x, crop_off_y = x0, y0
            except Exception:
                search_frame = frame
                crop_off_x, crop_off_y = 0, 0

        try:
            coarse_pt = await grounder.locate(clean_target, search_frame)
        except Exception as exc:
            return PointResult(status="error", detail=f"grounder error: {exc}")
        inf1_ms = (time.perf_counter() - t_inf0) * 1000.0
        if coarse_pt is None:
            return PointResult(
                status="impossible",
                detail=f"target not visible: {clean_target!r}",
                inference_ms=[inf1_ms],
            )

        fx = max(0, min(frame.width - 1, crop_off_x + int(coarse_pt[0])))
        fy = max(0, min(frame.height - 1, crop_off_y + int(coarse_pt[1])))
        inf_list = [inf1_ms]
        via_detail = f"grounder:{grounder.name}"

        # ---------------- Tier 3: Coarse-to-Fine 1:1 Native HiDPI Patch Refinement (640x400)
        mapping = Mapping.for_frame(frame)
        hi_dpi_ratio = mapping.width_pt / max(1.0, float(frame.width))
        if (
            not should_stop()
            and hi_dpi_ratio > 1.18
            and not getattr(self._s, "local", True)
            and "native.crop" in getattr(self._s, "capabilities", ())
        ):
            gx, gy = mapping.to_global(float(fx), float(fy))
            _WIN_CROP_REQ_SEQ += 1
            cid = f"ncrop_{_WIN_CROP_REQ_SEQ}"
            try:
                crop_resp = await self._s.request(
                    cid,
                    "native.crop",
                    0.6,
                    crop_id=cid,
                    gx=round(gx, 1),
                    gy=round(gy, 1),
                    w=640,
                    h=400,
                )
            except Exception:
                crop_resp = None
            if isinstance(crop_resp, dict) and crop_resp.get("ok") is True and crop_resp.get("jpeg_b64"):
                import base64

                try:
                    t_inf2 = time.perf_counter()
                    patch_bytes = base64.b64decode(str(crop_resp["jpeg_b64"]))
                    pw = int(crop_resp["w"])
                    ph = int(crop_resp["h"])
                    ox = float(crop_resp["origin_x"])
                    oy = float(crop_resp["origin_y"])
                    patch_frame = Frame(jpeg=patch_bytes, width=pw, height=ph, t=frame.t)
                    fine_pt = await grounder.locate(clean_target, patch_frame)
                    inf_list.append((time.perf_counter() - t_inf2) * 1000.0)
                    if fine_pt is not None:
                        refined_gx = ox + float(fine_pt[0])
                        refined_gy = oy + float(fine_pt[1])
                        shot_xy = mapping.to_shot(refined_gx, refined_gy)
                        if shot_xy is not None:
                            fx, fy = shot_xy
                            via_detail += "+1:1zoom"
                except Exception:
                    pass

        total_ms = (time.perf_counter() - t0) * 1000.0
        line = self._format_action_line(action, fx, fy)
        ok = await dispatch(line)
        status = ("pressed" if stop_after_press else "done") if ok else "error"
        return PointResult(
            status=status,
            detail=via_detail,
            steps=1,
            step_ms=[total_ms],
            inference_ms=inf_list,
            lines=[line],
            first_press_ms=total_ms,
        )


def _patched_session_pointer(self: Any) -> Any:
    ptr = _ORIG_SESSION_POINTER(self)
    if ptr is not None:
        return ptr
    if not self.local and resolve_platform(getattr(self, "platform", None)) == "windows":
        return WindowsHybridPointer(self)
    return None


async def _patched_session_receive(self: Any, msg: Any) -> None:
    if isinstance(msg, str) and '"native.crop.result"' in msg:
        import json as _json

        ev = _json.loads(msg)
        if ev.get("type") == "native.crop.result" and isinstance(ev.get("data"), dict):
            d = ev["data"]
            self.resolve(str(d.get("crop_id", "")), d)
            return
    return await _ORIG_SESSION_RECEIVE(self, msg)


def _win32_exit_with_app(stdin: Any = None) -> None:
    """Watch raw fd 0 without holding sys.stdin.buffer's BufferedReader lock on shutdown."""
    if stdin is not None:
        _ORIG_EXIT_WITH_APP(stdin)
        return
    import os
    import signal
    import threading

    def watch() -> None:
        try:
            while os.read(0, 4096):
                pass
        except OSError:
            pass
        try:
            os.kill(os.getpid(), signal.SIGTERM)
        except OSError:
            os._exit(0)

    threading.Thread(target=watch, name="exit-with-app", daemon=True).start()


def _patched_client_focus(self: Any) -> dict[str, Any] | None:
    """Accept post-command `ax_focus` immediately when `after_cmd >= focus_moved_serial > 0`."""
    s = self.executor.s
    f = s.state.get("ax_focus")
    if not isinstance(f, dict):
        return None
    after = _dispatch_mod._cmd_serial(f.get("after_cmd"))
    moved_serial = getattr(s, "focus_moved_serial", 0)
    if after < moved_serial or after > s.serial:
        return None
    if not (moved_serial > 0 and after >= moved_serial):
        if getattr(s, "state_t", 0.0) < getattr(s, "focus_moved_t", 0.0) + _dispatch_mod.FOCUS_REPORT_LAG_S:
            return None
    role, title, context = (_dispatch_mod._clean_text(f.get(k)) for k in ("role", "title", "context"))
    if not role:
        return None
    el: dict[str, Any] = {"role": role[:64]}
    if title:
        el["title"] = title
    if context:
        el["dialog"] = context
    return el


def _patched_brain_plan(self: Any, cmd: Command) -> dict[str, Any]:
    res = _ORIG_BRAIN_PLAN(self, cmd)
    if _loop_mod.moves_focus(cmd):
        self._unexecuted_focus_moves = getattr(self, "_unexecuted_focus_moves", 0) + 1
    return res


def _patched_brain_not_run(self: Any, cmd: Command) -> None:
    if _loop_mod.moves_focus(cmd):
        cur = getattr(self, "_unexecuted_focus_moves", 0)
        if cur > 0:
            self._unexecuted_focus_moves = cur - 1
    _ORIG_BRAIN_NOT_RUN(self, cmd)


def _patched_session_note_focus_moved(self: Any) -> None:
    cur = getattr(self, "_unexecuted_focus_moves", 0)
    if cur > 0:
        self._unexecuted_focus_moves = cur - 1
    _ORIG_SESSION_NOTE_FOCUS_MOVED(self)


def _patched_brain_focused(self: Any) -> list[dict[str, Any]]:
    out = [self._focus] if self._focus is not None else []
    s = getattr(self.executor, "s", None)
    fresh_post_cmd = False
    if s is not None and getattr(self, "_unexecuted_focus_moves", 0) == 0:
        raw_f = s.state.get("ax_focus")
        if isinstance(raw_f, dict):
            after = _dispatch_mod._cmd_serial(raw_f.get("after_cmd"))
            moved_serial = getattr(s, "focus_moved_serial", 0)
            if moved_serial > 0 and after >= moved_serial:
                fresh_post_cmd = True
    if (not self._client_stale or fresh_post_cmd) and (f := self.client_focus()):
        if f not in out:
            out.append(f)
    return out


def _patched_brain_hit(self: Any, x: int, y: int) -> dict[str, Any] | None:
    hit = _ORIG_BRAIN_HIT(self, x, y)
    if hit is not None or sys.platform != "win32":
        return hit
    frame = self.ring.newest() if getattr(self, "ring", None) is not None else None
    if frame is None:
        return None
    try:
        mapping = Mapping.for_frame(frame)
        gx, gy = mapping.to_global(float(x), float(y))
        chain = _win32_element_chain(gx, gy, depth=2)
        if not chain:
            return None
        chosen = next((node for node in chain if node.role in _CONCRETE_HIT_ROLES), None)
        if chosen is None:
            return None
        dialog_ctx = next((node.title for node in chain if node.role == "AXDialog" and node.title), "")
        sx = mapping.shot_w / max(1.0, mapping.width_pt)
        sy = mapping.shot_h / max(1.0, mapping.height_pt)
        fx = max(0, min(mapping.shot_w - 1, int(round((chosen.x - mapping.origin_x) * sx))))
        fy = max(0, min(mapping.shot_h - 1, int(round((chosen.y - mapping.origin_y) * sy))))
        fw = max(1, int(round(chosen.w * sx)))
        fh = max(1, int(round(chosen.h * sy)))
        el: dict[str, Any] = {
            "role": chosen.role,
            "title": chosen.title,
            "x": fx,
            "y": fy,
            "w": fw,
            "h": fh,
        }
        if dialog_ctx:
            el["dialog"] = dialog_ctx
        return el
    except Exception:
        return None


def _patched_windows_backend_post(self: Any, e: Any) -> None:
    """Delegate to Freefall v0.3.0's native 15ms/VK_TAB pacing when available, keeping WinUI3 modifier settling."""
    import freefall.act.windows as _win_act

    if e.kind == "unicode":
        # Freefall v0.3.0+ implements native 15ms per-character SendInput pacing (TYPE_GAP_S = 0.015),
        # explicit VK_RETURN / VK_TAB dispatch, and surrogate-pair grouping.
        if hasattr(_win_act, "TYPE_GAP_S"):
            _ORIG_WINDOWS_POST(self, e)
            return

        text = (e.text or "").replace("\r\n", "\n")
        if not text:
            return
        for n, ch in enumerate(text):
            if n:
                time.sleep(0.015)
            if ch in ("\n", "\r"):
                self._dispatch(self._vk_inputs(0x0D, up=False) + self._vk_inputs(0x0D, up=True))
                continue
            if ch == "\t":
                self._dispatch(self._vk_inputs(0x09, up=False) + self._vk_inputs(0x09, up=True))
                continue
            units = ch.encode("utf-16-le")
            char_inputs = []
            for i in range(0, len(units), 2):
                code_unit = units[i] | (units[i + 1] << 8)
                char_inputs.append(_win_act._key_input(scan=code_unit, flags=_win_act.KEYEVENTF_UNICODE))
                char_inputs.append(
                    _win_act._key_input(
                        scan=code_unit,
                        flags=_win_act.KEYEVENTF_UNICODE | _win_act.KEYEVENTF_KEYUP,
                    )
                )
            self._dispatch(char_inputs)
        time.sleep(0.004)
        return

    _ORIG_WINDOWS_POST(self, e)
    if e.kind in {"key_down", "key_up"} and (e.key or "") in _WIN_MODIFIER_KEYS:
        time.sleep(0.004)


async def _patched_executor_post_events(self: Any, res: Any) -> None:
    """Reliable Windows 11 mouse hover-settle, press-hold, and double-click cadence for CEF/Spotify, XAML & WinUI3."""
    if not self.live or sys.platform != "win32":
        return await _ORIG_EXEC_POST_EVENTS(self, res)

    has_mouse_press = any(getattr(ev, "kind", "") in ("mouse_down", "mouse_up") for ev in res.events)
    if not has_mouse_press:
        return await _ORIG_EXEC_POST_EVENTS(self, res)

    from freefall.act.events import OSEvent

    paced: list[Any] = []
    prev_kind = ""
    for ev in res.events:
        k = getattr(ev, "kind", "")
        if prev_kind == "mouse_move" and k == "mouse_down":
            # 42ms (~2.5 frames @ 60Hz) lets Spotify/Chromium :hover reveal dynamic row Play buttons before press
            paced.append(OSEvent("sleep", ms=42))
        elif prev_kind == "mouse_down" and k == "mouse_up":
            # 26ms button hold prevents 0ms down+up coalescing drops in XAML/CEF/Qt controls
            paced.append(OSEvent("sleep", ms=26))
        elif prev_kind == "mouse_up" and k == "mouse_down":
            # 55ms inter-click gap registers clean Win32 double-clicks on track rows and list items
            paced.append(OSEvent("sleep", ms=55))
        paced.append(ev)
        prev_kind = k
    res.events = paced
    return await _ORIG_EXEC_POST_EVENTS(self, res)


def apply() -> bool:
    """Idempotently patch `freefall` in memory for Windows 11 Freedive."""
    global _APPLIED, _ORIG_WINDOWS_POST
    _dispatch_mod.stale = _patched_stale
    _stt_mod.LANGUAGES["id"] = "Indonesian"

    if sys.platform == "win32":
        import freefall.act.windows as _win_act

        if _ORIG_WINDOWS_POST is None:
            _ORIG_WINDOWS_POST = _win_act.WindowsBackend.post
        _win_act.WindowsBackend.post = _patched_windows_backend_post
        _exec_mod.Executor._post_events = _patched_executor_post_events
        _ax_mod.element_chain = _win32_element_chain
        _ax_mod.is_trusted = _win32_is_trusted
        _cli_mod.exit_with_app = _win32_exit_with_app

    _extend_resolve_indonesian()
    _instant_mod.match = _patched_instant_match
    _prompt_mod.system_prompt = _patched_system_prompt
    _loop_mod.system_prompt = _patched_system_prompt
    _brain_pkg.system_prompt = _patched_system_prompt
    _session_mod.Session.brain = _patched_session_brain
    _session_mod.Session.pointer = _patched_session_pointer
    _session_mod.Session.receive = _patched_session_receive
    _dispatch_mod.SessionBrain.client_focus = _patched_client_focus
    _dispatch_mod.SessionBrain._note_focus_moved = _patched_session_note_focus_moved
    _dispatch_mod.SessionBrain._turn = _patched_session_brain_turn
    _loop_mod.Brain._plan = _patched_brain_plan
    _loop_mod.Brain._not_run = _patched_brain_not_run
    _loop_mod.Brain._focused = _patched_brain_focused
    _loop_mod.Brain._hit = _patched_brain_hit

    _APPLIED = True
    return True
