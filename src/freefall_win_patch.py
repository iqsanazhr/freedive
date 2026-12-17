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
import freefall.audio.stt as _stt_mod
import freefall.brain as _brain_pkg
import freefall.brain.loop as _loop_mod
import freefall.brain.prompt as _prompt_mod
import freefall.cli as _cli_mod
from freefall.act.mapping import Mapping
from freefall.commands import ELEMENT_REF_VERBS, Command
from freefall.platforms import resolve_platform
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
    "ctrl+t opens a new tab, ctrl+n a new window or document."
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
_ORIG_BRAIN_HIT = _loop_mod.Brain._hit
_ORIG_WINDOWS_POST: Any = None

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
    b = _ORIG_SESSION_BRAIN(self, provider=provider, decider=decider, planning=planning, model=model)
    if (
        planning
        and not self.local
        and self.mode == "background"
        and resolve_platform(self.platform) == "windows"
        and WINDOWS_BACKGROUND_HINT not in b.hints
    ):
        b.hints.insert(0, WINDOWS_BACKGROUND_HINT)
    return b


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
        _ax_mod.element_chain = _win32_element_chain
        _ax_mod.is_trusted = _win32_is_trusted
        _cli_mod.exit_with_app = _win32_exit_with_app

    _prompt_mod.system_prompt = _patched_system_prompt
    _loop_mod.system_prompt = _patched_system_prompt
    _brain_pkg.system_prompt = _patched_system_prompt
    _session_mod.Session.brain = _patched_session_brain
    _dispatch_mod.SessionBrain.client_focus = _patched_client_focus
    _dispatch_mod.SessionBrain._note_focus_moved = _patched_session_note_focus_moved
    _loop_mod.Brain._plan = _patched_brain_plan
    _loop_mod.Brain._not_run = _patched_brain_not_run
    _loop_mod.Brain._focused = _patched_brain_focused
    _loop_mod.Brain._hit = _patched_brain_hit

    _APPLIED = True
    return True
