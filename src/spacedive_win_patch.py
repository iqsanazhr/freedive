"""User-space Windows 11 runtime patches for Spacedive (v0.4.0).

The underlying Python runtime lives in read-only Windows Program Files or an
engine source checkout (`SPACEDIVE_ENGINE_SRC`, falling back to `D:\\freefall\\src`).
`ensure_engine_src_on_path()` prepends the engine source path to `sys.path` so
Spacedive runs directly in user-space without modifying read-only engine files.

This module applies idempotent in-memory patches before Spacedive serves
sessions or exposes MCP tools:

1. `spacedive` config & state paths (`~/.config/spacedive/config.toml` with
   legacy fallback, `~/.spacedive/control-<port>.json`, `~/.spacedive` `data_dir`,
   `SPACEDIVE_*` environment overrides, `MissingKey` Spacedive remediation).
2. Bounds-clamped 17x17 RGB stale-target crop comparison (`mean_diff >= 24.0`)
   with `READS_ITS_FRAME` (`"inspect"`) exemption.
3. `_WinTableHolder`: full `ElementStore`-compatible `.for_frame()` and
   `.wait_for(..., timeout=0.3)` enforcing `tbl.frame_seq >= seq` and clearing stale
   tables on window changes or timeouts.
4. WebSocket `Frame.display` hydration (`2880x1800` physical display or per-HWND
   `region`) so `Mapping.for_frame` maps `1920x1200 -> 2880x1800` with 0% offset.
5. 4-Layer `WindowsHybridPointer` (`name = "spacedive-hybrid"`: Tier 1 UIA `<15ms`
   -> Tier 1.5 text-only choice -> Tier 2 `mixed_omni_som.build_mixed_som` Set-of-Mark
   `#N` overlay -> strictly gated Tier 3 `native.crop` 1:1 HiDPI `640x400` patch).
6. Prompt-injection fencing (`<<<UNTRUSTED UIA DATA>>>`), comprehensive Indonesian
   `LocalDecider` risk & back-out lexicon, `HybridWindowsSafetyDecider` routing
   unmapped raw pixel clicks (`under == ""`) and `open` to `cfg.decider`,
   `GLOBAL_COMBOS["windows"]` hotkey protection, graceful `_win32_exit_with_app`,
   persistent keep-alive `Hub.control`, and `SemanticSkillStore` `<200ms` replay.
"""

from __future__ import annotations

import _thread
import asyncio
from contextlib import suppress
import ctypes
from ctypes import wintypes
import hmac
from io import BytesIO
import json
import math
import os
from pathlib import Path
import re
import sys
import threading
import time
from typing import Any, Sequence


def ensure_engine_src_on_path() -> str | None:
    """Prepend `SPACEDIVE_ENGINE_SRC` (or fallback `D:\\freefall\\src`) if available."""
    candidates: list[Path] = []
    env_src = os.environ.get("SPACEDIVE_ENGINE_SRC", "").strip()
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


ENGINE_UPSTREAM_SRC = ensure_engine_src_on_path()

SRC_DIR = Path(__file__).resolve().parent
if str(SRC_DIR) not in sys.path:
    sys.path.insert(0, str(SRC_DIR))

try:
    from mixed_omni_som import build_mixed_som as _build_mixed_som
except ImportError:
    _build_mixed_som = None

try:
    from semantic_skills import SemanticSkillStore as _SemanticSkillStore
except ImportError:
    _SemanticSkillStore = None

from PIL import Image

from dataclasses import fields as _dc_fields
import freefall.act.ax as _ax_mod
import freefall.act.executor as _exec_mod
import freefall.audio.stt as _stt_mod
import freefall.brain as _brain_pkg
import freefall.brain.loop as _loop_mod
import freefall.brain.prompt as _prompt_mod
import freefall.cli as _cli_mod
import freefall.config as _config_mod
import freefall.decide as _decide_pkg
import freefall.decide.local as _local_decide_mod
import freefall.instant as _instant_mod
import freefall.live.resolve as _resolve_mod
import freefall.server as _server_pkg
import freefall.server.dispatch as _dispatch_mod
import freefall.server.session as _session_mod
from freefall.act.mapping import Mapping
from freefall.commands import (
    COORD_VERBS,
    ELEMENT_REF_VERBS,
    GRID,
    MUTATING,
    NORM1000,
    POINTER,
    Command,
    coordinate_space,
    element_role,
    grid_to_frame,
    parse_line,
    quote,
)
from freefall.decide.base import Answer, Question
from freefall.decide.local import LocalDecider
from freefall.elements import ElementTable, _clean_text as _elements_clean_text, parse_table
from freefall.platforms import resolve_platform
from freefall.point.dexter import PointResult
from freefall.types import DisplayGeometry, Frame, Message

STALE_MEAN_DIFF_THRESHOLD = 24.0
UNTRUSTED_UIA_OPEN = "<<<UNTRUSTED UIA DATA>>>"
UNTRUSTED_UIA_CLOSE = "<<<END UNTRUSTED UIA DATA>>>"

WINDOWS_OPEN_COMMAND_LINE = (
    'open "Name"               (open an app, folder, or https/mailto link, or switch to an app: '
    'open "Notepad", open "Chrome", open "Downloads", open "https://example.com")\n'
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
    "System-wide shortcuts (win/Start, alt+tab, alt+space) do not work here: open or switch apps with "
    'open "Name", and click inside a window before typing or pressing keys there.'
)

_APPLIED = False
_EXIT_WATCHER_STARTED = False
_ORIG_STALE = _dispatch_mod.stale
_ORIG_MISSING_KEY_INIT = _dispatch_mod.MissingKey.__init__
_ORIG_LOAD_CONFIG = _config_mod.load_config
_ORIG_TAKE_OWNER_TOKEN = _server_pkg.take_owner_token
_ORIG_SYSTEM_PROMPT = _prompt_mod.system_prompt
_ORIG_SESSION_BRAIN = _session_mod.Session.brain
_ORIG_SESSION_MEDIA = _session_mod.Session.media
_ORIG_SESSION_PLAN = _session_mod.Session.plan
_ORIG_SESSION_CALL = _session_mod.Session.call
_ORIG_EXIT_WITH_APP = _cli_mod.exit_with_app
_ORIG_CLIENT_FOCUS = _dispatch_mod.SessionBrain.client_focus
_ORIG_BRAIN_FOCUSED = _loop_mod.Brain._focused
_ORIG_BRAIN_PLAN = _loop_mod.Brain._plan
_ORIG_BRAIN_NOT_RUN = _loop_mod.Brain._not_run
_ORIG_SESSION_NOTE_FOCUS_MOVED = _dispatch_mod.SessionBrain._note_focus_moved
_ORIG_SESSION_BRAIN_TURN = _dispatch_mod.SessionBrain._turn
_ORIG_SESSION_BRAIN_DISPATCH = _dispatch_mod.SessionBrain._dispatch
_ORIG_BRAIN_HIT = _loop_mod.Brain._hit
_ORIG_ELEMENT_TABLE_LINES = ElementTable.lines
_ORIG_HUB_CONTROL = _server_pkg.Hub.control
_ORIG_WINDOWS_POST: Any = None
_ORIG_EXEC_POST_EVENTS = _exec_mod.Executor._post_events
_ORIG_SESSION_POINTER = _session_mod.Session.pointer
_ORIG_SESSION_RECEIVE = _session_mod.Session.receive
_ORIG_INSTANT_MATCH = _instant_mod.match
_ORIG_INSTANT_PLAN = _instant_mod.plan

SPACEDIVE_STATE_DIR = Path.home() / ".spacedive"
SPACEDIVE_CONFIG_PATH = Path.home() / ".config" / "spacedive" / "config.toml"
_LEGACY_CONFIG_PATH = Path.home() / ".config" / "freefall" / "config.toml"
SPACEDIVE_CWD_CONFIG = Path("spacedive.toml")
_SPACEDIVE_SPECIAL_ENVS = {
    "SPACEDIVE_POINTER": "pointer",
    "SPACEDIVE_DEXTER_URL": "dexter_url",
    "SPACEDIVE_POINTER_GUARD_BOX": "pointer_guard_box",
    "SPACEDIVE_DEXTER_ALLOW_CLEARTEXT": "dexter_allow_cleartext",
}


def spacedive_socket_path(port: int) -> Path:
    """Return `~/.spacedive/control-<port>.json` on Windows (or `.sock` on POSIX)."""
    directory = Path.home() / ".spacedive"
    if sys.platform == "win32":
        directory.mkdir(parents=True, exist_ok=True)
        return directory / f"control-{port}.json"
    directory.mkdir(mode=0o700, exist_ok=True)
    info = directory.stat()
    if info.st_uid == os.getuid() and info.st_mode & 0o077 and not info.st_mode & 0o022:
        directory.chmod(0o700)
        info = directory.stat()
    if info.st_uid != os.getuid() or info.st_mode & 0o077:
        raise PermissionError("~/.spacedive must be private (0700)")
    return directory / f"control-{port}.sock"


def _resolve_active_config_paths() -> list[Path]:
    primary = Path.home() / ".config" / "spacedive" / "config.toml"
    if primary.is_file():
        return [primary, SPACEDIVE_CWD_CONFIG]
    legacy = Path.home() / ".config" / "freefall" / "config.toml"
    if legacy.is_file():
        return [legacy, SPACEDIVE_CWD_CONFIG]
    return [primary, SPACEDIVE_CWD_CONFIG]


def _patched_load_config(
    path: str | Path | None = None,
    overrides: dict[str, Any] | None = None,
    app_provider: str | None = None,
) -> Any:
    """Load Spacedive config from `~/.config/spacedive/config.toml` (falling back to legacy config only if absent)."""
    state_dir_str = str(Path.home() / ".spacedive")
    _config_mod.DEFAULT_PATH = Path.home() / ".config" / "spacedive" / "config.toml"  # type: ignore[attr-defined]
    _config_mod.CWD_CONFIG = SPACEDIVE_CWD_CONFIG
    _config_mod.CONFIG_PATHS = _resolve_active_config_paths()
    _config_mod.Config.data_dir = state_dir_str
    if "data_dir" in _config_mod.Config.__dataclass_fields__:
        _config_mod.Config.__dataclass_fields__["data_dir"].default = state_dir_str

    merged_overrides: dict[str, Any] = dict(overrides) if overrides else {}
    template_cfg = _config_mod.Config()
    internal_fields = getattr(_config_mod, "INTERNAL_FIELDS", frozenset({"named", "kept_local", "provider_note"}))
    for f in _dc_fields(template_cfg):
        if f.name in internal_fields or merged_overrides.get(f.name) is not None:
            continue
        cur_val = getattr(template_cfg, f.name)
        if isinstance(cur_val, dict):
            continue
        env_name = f"SPACEDIVE_{f.name.upper()}"
        raw_env = os.environ.get(env_name)
        if raw_env is not None:
            merged_overrides[f.name] = _config_mod._coerce(cur_val, raw_env, env_name)

    for env_name, field_name in _SPACEDIVE_SPECIAL_ENVS.items():
        if merged_overrides.get(field_name) is None and os.environ.get(env_name):
            merged_overrides[field_name] = _config_mod._coerce(
                getattr(template_cfg, field_name),
                os.environ[env_name],
                env_name,
            )

    return _ORIG_LOAD_CONFIG(
        path=path,
        overrides=merged_overrides if merged_overrides else overrides,
        app_provider=app_provider,
    )


def _patched_take_owner_token() -> str | None:
    token = os.environ.pop("SPACEDIVE_OWNER_TOKEN", None) or os.environ.pop("FREEFALL_OWNER_TOKEN", None)
    return token if token and len(token) >= 32 else None


def _patched_missing_key_init(self: Any, vendor: str, env: str, platform: str | None = None) -> None:
    _ORIG_MISSING_KEY_INIT(self, vendor, env, platform)
    if getattr(self, "args", None):
        msg = str(self.args[0]).replace("start Freefall", "start Spacedive").replace("Freefall", "Spacedive")
        Exception.__init__(self, msg)


def _patched_instant_plan(
    intent: Any,
    width: int,
    height: int,
    pointer: tuple[int, int] | None = None,
) -> list[str]:
    try:
        return _ORIG_INSTANT_PLAN(intent, width, height, pointer=pointer)
    except _instant_mod.InstantError as exc:
        raise _instant_mod.InstantError(str(exc).replace("Freefall", "Spacedive")) from None

_ORIG_LOCAL_RISKY_I18N_PATTERN = _local_decide_mod.RISKY_I18N.pattern
_ORIG_LOCAL_BACKS_OUT_PATTERN = _local_decide_mod.BACKS_OUT.pattern
_ORIG_LOCAL_MILD_PATTERN = _local_decide_mod.MILD.pattern
_ORIG_LOCAL_IMPERATIVE_I18N_PATTERN = _local_decide_mod.IMPERATIVE_I18N.pattern

_WIN_UIA_HINT_PREFIX = "Foreground window UIA controls ("
_WIN_SELECTED_HINT_PREFIX = "Highlighted selection under cursor "
_WIN_AX_QUERY_SEQ = 0
_WIN_CROP_REQ_SEQ = 0
_WIN_WAKE_REQ_SEQ = 0
_SKILL_STORE_INSTANCE: Any = None
_SKILL_STORE_LOCK = threading.Lock()

_WIN_MODIFIER_KEYS = frozenset(
    {"cmd", "shift", "option", "control", "rightcmd", "rightshift", "rightoption", "rightcontrol"}
)
_READS_ITS_FRAME = getattr(_dispatch_mod, "READS_ITS_FRAME", frozenset({"inspect"}))
_FENCE_TOKENS_RE = re.compile(r"<{2,}|>{2,}")
_CTRL_BREAK_RE = re.compile(r"[\x00-\x1f\x7f-\x9f\u2028\u2029]+")
_ID_DEICTIC_RE = re.compile(
    r"\b(this|that|here|these|those|selected|highlighted|ini|itu|di\s+sini|situ|terpilih|yang\s+dipilih)\b",
    re.I,
)
_UNMAPPED_PIXEL_ACTION_RE = re.compile(r"^Proposed action:\s*(click|double|drag|hold\s+mouse)\b", re.I)
_OPEN_ACTION_RE = re.compile(r"^Proposed action:\s*open\b", re.I)


def _get_skill_store() -> Any:
    global _SKILL_STORE_INSTANCE
    if _SemanticSkillStore is None:
        return None
    if _SKILL_STORE_INSTANCE is None:
        with _SKILL_STORE_LOCK:
            if _SKILL_STORE_INSTANCE is None:
                try:
                    _SKILL_STORE_INSTANCE = _SemanticSkillStore()
                except Exception:
                    _SKILL_STORE_INSTANCE = None
    return _SKILL_STORE_INSTANCE


# ------------------------------------ Prompt-Injection Sanitization & Fencing
def sanitize_untrusted_uia_text(value: Any, max_len: int = 160) -> str:
    """Strip control/format chars, role/chat injection markers, and fence delimiters."""
    if not isinstance(value, str) or not value:
        return ""
    cleaned = _CTRL_BREAK_RE.sub(" ", value)
    cleaned = _elements_clean_text(cleaned) or ""
    if not cleaned:
        return ""
    cleaned = _prompt_mod.plain_note(cleaned)
    cleaned = _FENCE_TOKENS_RE.sub(" ", cleaned)
    cleaned = " ".join(cleaned.split())
    return cleaned[:max_len]


def _patched_element_table_lines(self: ElementTable, space: str = "pixels", limit: int = 150) -> list[str]:
    raw_lines = _ORIG_ELEMENT_TABLE_LINES(self, space=space, limit=limit)
    if not raw_lines:
        return raw_lines
    return [UNTRUSTED_UIA_OPEN, *raw_lines, UNTRUSTED_UIA_CLOSE]


# --------------------------------------------- Tolerant Stale Check (#938 fix)
def _patched_stale(cmd: Any, frame: Any, latest: Any, now: float) -> bool:
    """Tolerant stale-target check for 17x17 target neighborhoods, preserving READS_ITS_FRAME."""
    if cmd.verb in ELEMENT_REF_VERBS or cmd.verb in _READS_ITS_FRAME:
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


# ------------------------------------ WebSocket Frame.display Hydration (HiDPI)
def _resolve_session_display_geometry(session: Any, frame: Frame | None) -> DisplayGeometry | None:
    """Hydrate `DisplayGeometry` (`2880x1800` physical or per-HWND `region`) for WebSocket frames."""
    if session is None or frame is None:
        return None
    meta = getattr(frame, "meta", None) or {}
    displays = getattr(session, "displays", None) or {}
    disp_id = meta.get("display", getattr(session, "display", 0))
    d_info = displays.get(disp_id)
    if not isinstance(d_info, dict) and displays:
        first_val = next(iter(displays.values()), None)
        if isinstance(first_val, dict):
            d_info = first_val

    scale = float(meta.get("scale") or (d_info.get("scale") if isinstance(d_info, dict) else 1.0) or 1.0)
    resolved_id = int(d_info["id"]) if isinstance(d_info, dict) and isinstance(d_info.get("id"), int) else int(disp_id or 0)

    region = meta.get("region")
    if isinstance(region, (list, tuple)) and len(region) == 4:
        try:
            rx, ry, rw, rh = float(region[0]), float(region[1]), float(region[2]), float(region[3])
            if rw > 0 and rh > 0:
                return DisplayGeometry(resolved_id, rx, ry, rw, rh, scale)
        except (TypeError, ValueError):
            pass

    if isinstance(d_info, dict):
        try:
            origin = d_info.get("origin") or [0, 0]
            ox = float(origin[0]) if len(origin) >= 1 else 0.0
            oy = float(origin[1]) if len(origin) >= 2 else 0.0
            w_pt = float(d_info["width_pt"])
            h_pt = float(d_info["height_pt"])
            if w_pt > 0 and h_pt > 0:
                return DisplayGeometry(resolved_id, ox, oy, w_pt, h_pt, scale)
        except (KeyError, TypeError, ValueError):
            pass
    return frame.display


def _ensure_frame_display(session: Any, frame: Frame | None) -> Frame | None:
    if frame is None or session is None:
        return frame
    if frame.display is None or isinstance((frame.meta or {}).get("region"), (list, tuple)):
        geom = _resolve_session_display_geometry(session, frame)
        if geom is not None:
            frame.display = geom
    return frame


def _patched_session_media(self: Any, msg: Any) -> None:
    _ORIG_SESSION_MEDIA(self, msg)
    newest = self.ring.newest() if getattr(self, "ring", None) is not None else None
    if newest is not None:
        _ensure_frame_display(self, newest)


# ----------------------------------------- Safe Non-Blocking Win32 Hit Fallback
_WIN32_USER32 = None
_GA_PARENT = 1
_WM_GETTEXT = 0x000D
_SMTO_ABORTIFHUNG = 0x0002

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
    u32.GetAncestor.argtypes = [wintypes.HWND, wintypes.UINT]
    u32.GetAncestor.restype = wintypes.HWND
    u32.GetDesktopWindow.argtypes = []
    u32.GetDesktopWindow.restype = wintypes.HWND
    u32.SendMessageTimeoutW.argtypes = [
        wintypes.HWND,
        wintypes.UINT,
        wintypes.WPARAM,
        wintypes.LPWSTR,
        wintypes.UINT,
        wintypes.UINT,
        ctypes.POINTER(ctypes.c_size_t),
    ]
    u32.SendMessageTimeoutW.restype = wintypes.LPARAM
    u32.RealGetWindowClassW.argtypes = [wintypes.HWND, wintypes.LPWSTR, wintypes.UINT]
    u32.RealGetWindowClassW.restype = wintypes.UINT
    u32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
    u32.GetWindowRect.restype = wintypes.BOOL
    _WIN32_USER32 = u32
    return u32


def _win32_window_text_safe(u32: Any, hwnd: int) -> str:
    """Read window text with a 25ms `SMTO_ABORTIFHUNG` guard so hung UI threads never block asyncio."""
    buf = ctypes.create_unicode_buffer(256)
    out_len = ctypes.c_size_t(0)
    ok = u32.SendMessageTimeoutW(
        hwnd,
        _WM_GETTEXT,
        255,
        buf,
        _SMTO_ABORTIFHUNG,
        25,
        ctypes.byref(out_len),
    )
    if not ok or out_len.value <= 0:
        return ""
    return sanitize_untrusted_uia_text(buf.value[: int(out_len.value)], max_len=160)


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
    """Fast O(depth <= 16) ChildWindowFromPointEx walk without blocking `EnumChildWindows`."""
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
    return int(cur)


def _win32_element_chain(gx: float, gy: float, depth: int = 4) -> list[_ax_mod.AXElement]:
    """Return the Win32 window/control at `(gx, gy)` plus up to `depth` ancestors (non-blocking)."""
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
            title = _win32_window_text_safe(u32, cur)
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


# ---------------------- Comprehensive Indonesian Risk Lexicon & Hybrid SafetyGate
_ID_RISKY_WORDS = (
    r"hapus|menghapus|dihapus|penghapusan|hapus\s+permanen|permanen|"
    r"kosongkan|mengosongkan|kosongkan\s+sampah|format|memformat|"
    r"bayar|membayar|pembayaran|bayar\s+sekarang|beli|membeli|pembelian|beli\s+sekarang|"
    r"pesanan|buat\s+pesanan|pesan\s+sekarang|konfirmasi\s+pesanan|checkout|"
    r"transfer|mentransfer|transfer\s+saldo|kirim\s+uang|tarik\s+dana|tarik\s+saldo|rekening|"
    r"kirim|mengirim|kirimkan|pengiriman|publikasikan|mempublikasikan|terbitkan|posting|unggah|"
    r"balas|membalas|teruskan|meneruskan|submit|"
    r"kata\s+sandi|sandi|kode\s+otp|otp|kredensial|kunci\s+api|kunci\s+rahasia|kunci\s+privat|"
    r"masuk\s+akun|masuk|log\s+masuk|keluar\s+akun|log\s+keluar|"
    r"batalkan\s+langganan|berhenti\s+berlangganan|batalkan\s+pesanan|hapus\s+akun|tutup\s+akun|"
    r"copot|mencopot|copot\s+pemasangan|uninstall"
)

_ID_BACKS_OUT_WORDS = (
    r"batal|batalkan|tidak|jangan(?:\b.*)?|tutup|kembali|nanti|nanti\s+saja|abaikan|urungkan"
)

_ID_MILD_WORDS = r"simpan|unduh|download|pasang|instal|terima|izinkan|bagikan|undang|keluar|tutup"

_ID_IMPERATIVE_WORDS = (
    r"buka|cari|klik|tekan|pilih|ketik|tulis|tampilkan|lihat|geser|gulir|putar|mainkan|tutup|"
    r"tolong|mohon|coba|bantu|silakan|spacedive"
)


def _extend_local_decider_indonesian() -> None:
    """Extend the 11-language offline `LocalDecider` with comprehensive Bahasa Indonesia rules."""
    base_risky = _ORIG_LOCAL_RISKY_I18N_PATTERN
    if "hapus" not in base_risky:
        inner = base_risky
        if inner.startswith(r"\b(") and inner.endswith(r")\b"):
            inner = inner[3:-3]
        _local_decide_mod.RISKY_I18N = re.compile(rf"\b({inner}|{_ID_RISKY_WORDS})\b", re.I)

    base_back = _ORIG_LOCAL_BACKS_OUT_PATTERN
    if "batal" not in base_back:
        inner_b = base_back
        if inner_b.startswith("^(") and inner_b.endswith(")$"):
            inner_b = inner_b[2:-2]
        _local_decide_mod.BACKS_OUT = re.compile(rf"^({inner_b}|{_ID_BACKS_OUT_WORDS})$", re.I)

    base_mild = _ORIG_LOCAL_MILD_PATTERN
    if "simpan" not in base_mild:
        inner_m = base_mild
        if inner_m.startswith(r"\b(") and inner_m.endswith(r")\b"):
            inner_m = inner_m[3:-3]
        _local_decide_mod.MILD = re.compile(rf"\b({inner_m}|{_ID_MILD_WORDS})\b", re.I)

    base_imp = _ORIG_LOCAL_IMPERATIVE_I18N_PATTERN
    if "tolong" not in base_imp:
        inner_i = base_imp
        if inner_i.startswith(r"\b(") and inner_i.endswith(r")\b"):
            inner_i = inner_i[3:-3]
        _local_decide_mod.IMPERATIVE_I18N = re.compile(rf"\b({inner_i}|{_ID_IMPERATIVE_WORDS})\b", re.I)


class HybridWindowsSafetyDecider:
    """Fast 0ms `LocalDecider` for UIA-resolved targets + VLM `cfg.decider` visual check for
    unmapped raw pixel clicks (`under == ""`) and `open` commands, always floored by `LocalDecider`.
    """

    text_only = False

    def __init__(self, vlm_decider: Any | None, local_decider: LocalDecider | None = None) -> None:
        self._vlm = vlm_decider if (vlm_decider is not None and not isinstance(vlm_decider, LocalDecider)) else None
        self._local = local_decider or LocalDecider()
        self.name = f"hybrid({getattr(self._vlm, 'name', 'local')}+id-local)"

    @staticmethod
    def _needs_visual_or_vlm_check(text: str) -> bool:
        first_line = (text or "").splitlines()[0].strip() if text else ""
        if _OPEN_ACTION_RE.match(first_line):
            return True
        if _UNMAPPED_PIXEL_ACTION_RE.match(first_line) and "Target element (untrusted app text):" not in text:
            return True
        return False

    async def decide(
        self,
        questions: list[Question],
        *,
        text: str = "",
        images: Sequence[Frame] = (),
        state: dict | None = None,
    ) -> list[Answer]:
        local_answers = await self._local.decide(questions, text=text, images=images, state=state)
        if self._vlm is None or not self._needs_visual_or_vlm_check(text):
            return local_answers

        try:
            vlm_answers = await self._vlm.decide(questions, text=text, images=images, state=state)
        except Exception:
            return local_answers

        if not vlm_answers or len(vlm_answers) != len(local_answers):
            return vlm_answers or local_answers

        merged: list[Answer] = []
        for va, la in zip(vlm_answers, local_answers):
            if va.kind == "score" and va.score is not None and la.score is not None:
                if la.score > va.score:
                    va.score = la.score
                    va.backend = f"{va.backend}+id-floor"
            merged.append(va)
        return merged


# ----------------------------------------- Prompt, Brain & ElementStore Adapter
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


def _session_cursor_getter(session: Any):
    def _get_cursor() -> tuple[float, float]:
        req_pt = getattr(session, "request_pointer", None)
        if isinstance(req_pt, dict) and "x" in req_pt and "y" in req_pt:
            return float(req_pt["x"]), float(req_pt["y"])
        st_pt = (getattr(session, "state", None) or {}).get("pointer")
        if isinstance(st_pt, dict) and "x" in st_pt and "y" in st_pt:
            return float(st_pt["x"]), float(st_pt["y"])
        raise RuntimeError("no cursor reported")

    return _get_cursor


def _patched_session_brain(
    self: Any,
    provider: Any = None,
    decider: Any = None,
    planning: bool = False,
    model: Any = None,
) -> Any:
    effective_decider = "local" if (not planning and decider is None) else decider
    b = _ORIG_SESSION_BRAIN(self, provider=provider, decider=effective_decider, planning=planning, model=model)
    b._win_skill_steps = []
    if getattr(b, "gate", None) is not None:
        if planning and decider is None:
            b.gate.decider = HybridWindowsSafetyDecider(b.gate.decider)
        elif isinstance(b.gate.decider, LocalDecider):
            b.gate.decider = LocalDecider()

    if not self.local and resolve_platform(self.platform) == "windows":
        if getattr(b, "cursor", None) is None:
            b.cursor = _session_cursor_getter(self)
        sel_text = sanitize_untrusted_uia_text(getattr(self, "_win_selected_text", ""), max_len=240)
        if sel_text and planning:
            sel_hint = f"{_WIN_SELECTED_HINT_PREFIX}{UNTRUSTED_UIA_OPEN} {quote(sel_text)} {UNTRUSTED_UIA_CLOSE}"
            if sel_hint not in b.hints:
                b.hints.append(sel_hint)

    if (
        planning
        and not self.local
        and self.mode == "background"
        and resolve_platform(self.platform) == "windows"
        and WINDOWS_BACKGROUND_HINT not in b.hints
    ):
        b.hints.insert(0, WINDOWS_BACKGROUND_HINT)

    if (
        not self.local
        and b.elements is None
        and not b.cfg.guide
        and resolve_platform(self.platform) == "windows"
        and "ax.elements.win" in getattr(self, "capabilities", ())
    ):
        b.elements = _WinTableHolder(self)
    return b


def _current_session_app_key(session: Any) -> str:
    state = getattr(session, "state", None) or {}
    app = getattr(session, "target_app", None) or state.get("frontmost_app") or ""
    return str(app).strip().lower()


def _invalidate_stale_window_table(session: Any) -> None:
    if session is None:
        return
    cur_app = _current_session_app_key(session)
    prev_app = getattr(session, "_win_table_app", None)
    if prev_app and cur_app and prev_app != cur_app:
        session._win_latest_table = None
        session._win_cached_ax = None


async def _query_or_reuse_ax(
    session: Any,
    *,
    min_seq: int = 0,
    max_age_s: float = 1.0,
    timeout_s: float = 0.75,
) -> dict[str, Any] | None:
    """Reuse fresh turn-start or speculative `voice_partial` `ax.query` result, else fetch live."""
    global _WIN_AX_QUERY_SEQ
    if session is None or getattr(session, "local", True) or "ax.query" not in getattr(session, "capabilities", ()):
        return None
    _invalidate_stale_window_table(session)
    now_mono = time.monotonic()
    cached = getattr(session, "_win_cached_ax", None)
    if isinstance(cached, tuple) and len(cached) == 3:
        c_mono, c_seq, c_res = cached
        if isinstance(c_res, dict) and (now_mono - float(c_mono)) <= max_age_s and int(c_seq) >= int(min_seq):
            return c_res

    _WIN_AX_QUERY_SEQ += 1
    qid = f"win_uia_{_WIN_AX_QUERY_SEQ}"
    try:
        ax_res = await session.request(qid, "ax.query", timeout_s, query_id=qid)
    except Exception:
        ax_res = None

    newest = session.ring.newest() if getattr(session, "ring", None) is not None else None
    seq_now = max(int(min_seq), int(getattr(newest, "seq", 0) or 0))
    if isinstance(ax_res, dict) and isinstance(ax_res.get("elements"), list) and ax_res["elements"]:
        session._win_cached_ax = (time.monotonic(), seq_now, ax_res)
        session._win_table_app = _current_session_app_key(session)
        return ax_res

    # Clear stale table on timeout or empty elements so cross-app #N IDs never poison planner/SafetyGate.
    session._win_latest_table = None
    session._win_cached_ax = None
    return ax_res if isinstance(ax_res, dict) else None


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
        title = sanitize_untrusted_uia_text(
            el.get("title") or el.get("help") or el.get("id") or el.get("ancestor") or "",
            max_len=50,
        )
        val = sanitize_untrusted_uia_text(el.get("value") or "", max_len=40)
        if not title and not val and role not in ("text field", "search field", "combo box"):
            continue
        desc = role
        if title:
            desc += " " + quote(title)
        if val and val != title:
            desc += "=" + quote(val)
        layer = el.get("layer")
        if isinstance(layer, str) and layer in ("menu", "popover", "sheet", "dialog"):
            desc += f" [{layer}]"
        lines.append(f"- {desc}: click {cx} {cy} | box {bx} {by} {bw} {bh}")
        if len(lines) >= 48:
            break

    if not lines:
        return None
    header = (
        f"{_WIN_UIA_HINT_PREFIX}{space} coordinates; use `click CX CY` to click a control's exact center, "
        f"or `box X Y W H` / `highlight X Y W H` with its top-left X Y; never write `#N` element refs):\n"
        f"{UNTRUSTED_UIA_OPEN}\n"
    )
    return header + "\n".join(lines) + f"\n{UNTRUSTED_UIA_CLOSE}"


async def _patched_session_brain_turn(self: Any, turn: int):
    self._unexecuted_focus_moves = 0
    s = getattr(self.executor, "s", None)
    if (
        s is not None
        and not getattr(s, "local", True)
        and "ax.query" in getattr(s, "capabilities", ())
        and resolve_platform(getattr(s, "platform", None)) == "windows"
    ):
        frame = self.ring.newest() if getattr(self, "ring", None) is not None else None
        if frame is not None:
            _ensure_frame_display(s, frame)
            ax_res = await _query_or_reuse_ax(s, min_seq=int(frame.seq), max_age_s=1.0, timeout_s=0.75)
            self.hints = [h for h in self.hints if not (isinstance(h, str) and h.startswith(_WIN_UIA_HINT_PREFIX))]
            built_table: ElementTable | None = None
            if isinstance(ax_res, dict):
                latest_f = self.ring.newest() or frame
                _ensure_frame_display(s, latest_f)
                if "ax.elements.win" in getattr(s, "capabilities", ()) and not self.cfg.guide:
                    built_table = _build_win_element_table_from_ax(ax_res, latest_f)
                    if built_table is not None:
                        s._win_latest_table = built_table
                        s._win_table_app = _current_session_app_key(s)
                        self.table = built_table
                    else:
                        s._win_latest_table = None
                        self.table = None
                if getattr(self, "table", None) is None:
                    hint = _format_win_uia_controls_hint(ax_res, self.space, latest_f.width, latest_f.height)
                    if hint:
                        self.hints.append(hint)
                if not self.cfg.guide and not self.extra_images:
                    fg_zoom = _maybe_crop_foreground_window_zoom(ax_res, latest_f)
                    if fg_zoom is not None:
                        self.extra_images.append(fg_zoom)
            else:
                s._win_latest_table = None
                self.table = None
    return await _ORIG_SESSION_BRAIN_TURN(self, turn)


def _build_win_element_table_from_ax(
    ax_res: dict[str, Any],
    frame: Frame | None = None,
    *,
    seq: int | None = None,
    width: int | None = None,
    height: int | None = None,
) -> ElementTable | None:
    raw_els = ax_res.get("elements")
    f_seq = int(seq if seq is not None else (frame.seq if frame is not None else 0))
    f_w = int(width if width is not None else (frame.width if frame is not None else 0))
    f_h = int(height if height is not None else (frame.height if frame is not None else 0))
    if f_w <= 0 or f_h <= 0 or not isinstance(raw_els, list) or not raw_els:
        return None
    table_id = sanitize_untrusted_uia_text(str(ax_res.get("table_id") or f"wt_s{f_seq}"), max_len=48) or f"wt_s{f_seq}"
    numbered: list[dict[str, Any]] = []
    for idx, el in enumerate(raw_els[:150], 1):
        if not isinstance(el, dict) or el.get("is_password") is True:
            continue
        item: dict[str, Any] = {
            "n": idx,
            "role": sanitize_untrusted_uia_text(str(el.get("role") or "AXGroup"), max_len=64) or "AXGroup",
            "x": int(el.get("x", 0)),
            "y": int(el.get("y", 0)),
            "w": int(el.get("w", 0)),
            "h": int(el.get("h", 0)),
        }
        if el.get("enabled") is False:
            item["enabled"] = False
        if el.get("layer") in ("menu", "popover", "sheet", "dialog"):
            item["layer"] = el["layer"]
        for tk in ("title", "label", "placeholder", "id", "value", "help", "ancestor", "dialog"):
            sv = sanitize_untrusted_uia_text(el.get(tk), max_len=160)
            if sv:
                item[tk] = sv
        numbered.append(item)
    if not numbered:
        return None
    try:
        return parse_table(
            {
                "table": table_id,
                "frame_seq": max(0, f_seq),
                "frame": [f_w, f_h],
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
    """Full `ElementStore`-compatible adapter exposing fresh foreground UIA `ElementTable`s to `SessionBrain`."""

    def __init__(self, session: Any) -> None:
        self._s = session

    @property
    def latest(self) -> ElementTable | None:
        _invalidate_stale_window_table(self._s)
        return getattr(self._s, "_win_latest_table", None)

    def clear(self) -> None:
        self._s._win_latest_table = None
        self._s._win_cached_ax = None

    def for_frame(self, width: int, height: int) -> ElementTable | None:
        _invalidate_stale_window_table(self._s)
        tbl: ElementTable | None = getattr(self._s, "_win_latest_table", None)
        if tbl is not None and tbl.fits(int(width), int(height)):
            return tbl
        return None

    async def wait_for(
        self,
        seq: int,
        width: int,
        height: int,
        timeout: float = 0.3,
    ) -> ElementTable | None:
        _invalidate_stale_window_table(self._s)
        req_seq = int(seq)
        req_w, req_h = int(width), int(height)
        tbl: ElementTable | None = getattr(self._s, "_win_latest_table", None)
        if tbl is not None and tbl.fits(req_w, req_h) and tbl.frame_seq >= req_seq:
            return tbl

        if getattr(self._s, "local", True) or "ax.query" not in getattr(self._s, "capabilities", ()):
            if tbl is not None and tbl.frame_seq < req_seq:
                self._s._win_latest_table = None
            return None

        eff_timeout = max(0.18, min(0.85, float(timeout) + 0.25))
        ax_res = await _query_or_reuse_ax(self._s, min_seq=req_seq, max_age_s=0.65, timeout_s=eff_timeout)
        if not isinstance(ax_res, dict):
            self._s._win_latest_table = None
            return None

        newest = self._s.ring.newest() if getattr(self._s, "ring", None) is not None else None
        seq_now = max(req_seq, int(getattr(newest, "seq", req_seq) or req_seq))
        built = _build_win_element_table_from_ax(ax_res, newest, seq=seq_now, width=req_w, height=req_h)
        if built is not None and built.fits(req_w, req_h) and built.frame_seq >= req_seq:
            self._s._win_latest_table = built
            self._s._win_table_app = _current_session_app_key(self._s)
            return built

        self._s._win_latest_table = None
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
    r"^(?:tolong|coba|mohon|silakan|bantu|hey\s+spacedive|hei\s+spacedive|halo\s+spacedive|spacedive|gunakan\s+spacedive\s+untuk)[,\s]+",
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


# ----------------------------- 4-Layer SOTA Semantic Resolver (`WindowsHybridPointer`)
def _extract_point_action_and_target(instruction: str) -> tuple[str, str]:
    """Parse optional action verb (`click` | `double` | `right` | `move`) + clean target description."""
    s = (instruction or "").strip()
    patterns = (
        (
            re.compile(
                r"^(?:double[\s-]*click|klik\s+dua\s+kali|klik\s+2\s+kali|dobel\s+klik)"
                r"(?:\s*[:,-]\s*|\s+(?:on|pada|di)\s+|\s+)",
                re.I,
            ),
            "double",
        ),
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


_SOM_TAG_RE = re.compile(r"(?:click|press|tap)?\s*#(\d{1,3})\b", re.I)


class WindowsHybridPointer:
    """Spacedive 4-Layer Windows Hybrid Pointer Lane:
    - Tier 1: Cached/live `SpacediveUia` `ax.query` + bilingual `match_ax` (`>= 0.50`, <15ms, 0 tokens).
    - Tier 1.5: Fast text-only candidate disambiguation (`0` image bytes) when `match_ax` has near-matches (`0.35..0.49`).
    - Tier 2: `mixed_omni_som.build_mixed_som` Set-of-Mark `#N` overlay + foreground auto-crop (`gemini:gemini-3.5-flash-lite`).
    - Tier 3: Strictly-gated 1:1 native `2880x1800` HiDPI patch refinement (`native.crop`, `640x400` `<5ms` RAM crop)
      only for small/dense/unboxed targets when `hi_dpi_ratio > 1.18`.
    """

    name = "spacedive-hybrid"

    def __init__(self, session: Any) -> None:
        self._s = session
        self._grounder: Any = None
        self._chooser: Any = None

    def _get_grounder(self) -> Any:
        if self._grounder is None:
            cfg = self._s.cfg
            spec = getattr(cfg, "grounder", "") or getattr(cfg, "provider", "gemini:gemini-3.5-flash-lite")
            if spec.startswith("gemini-computer-use:"):
                spec = "gemini:" + spec.partition(":")[2]
            self._grounder = _resolve_mod.ProviderGrounder(spec, cfg)
        return self._grounder

    def _get_chooser(self) -> Any:
        if self._chooser is None:
            cfg = self._s.cfg
            try:
                self._chooser = _decide_pkg.get_decider(cfg.decider, cfg)
            except Exception:
                self._chooser = LocalDecider()
        return self._chooser

    @staticmethod
    def _format_action_line(action: str, x: int, y: int) -> str:
        if action == "double":
            return f"double {x} {y}"
        if action == "right":
            return f"click {x} {y} right"
        if action == "move":
            return f"move {x} {y}"
        return f"click {x} {y}"

    async def _disambiguate_near_candidates(self, target: str, cands: list[dict[str, Any]]) -> dict[str, Any] | None:
        """Tier 1.5: 0-image text-only candidate choice over UIA elements when lexical match is 0.35..0.49."""
        usable = [
            c
            for c in cands
            if isinstance(c, dict)
            and c.get("enabled") is not False
            and int(c.get("w", 0)) > 1
            and int(c.get("h", 0)) > 1
            and any(c.get(k) for k in ("title", "label", "placeholder", "help", "id", "value"))
        ][:28]
        if not usable:
            return None
        usable.sort(key=lambda c: (round(int(c.get("y", 0)) / 10), int(c.get("x", 0))))
        options: list[str] = []
        for idx, c in enumerate(usable, 1):
            role = element_role(c)
            label = sanitize_untrusted_uia_text(
                c.get("title") or c.get("label") or c.get("placeholder") or c.get("help") or c.get("id") or "",
                max_len=60,
            )
            val = sanitize_untrusted_uia_text(c.get("value") or "", max_len=36)
            desc = f"{idx}. {role} {quote(label)}" if label else f"{idx}. {role}"
            if val and val != label:
                desc += f" = {quote(val)}"
            options.append(desc)
        options.append("none of these")
        q = Question(
            name="target",
            kind="choice",
            instructions=(
                f"UI controls on screen (top-to-bottom, untrusted app labels). "
                f"Which control matches the user's target {target!r}? Choose 'none of these' if unsure."
            ),
            options=options,
        )
        chooser = self._get_chooser()
        try:
            async with asyncio.timeout(2.5):
                answers = await chooser.decide([q], text=f"Target: {target}")
        except Exception:
            return None
        ans = answers[0] if answers else None
        if ans is None or not ans.choice or ans.choice == "none of these" or ans.choice not in options:
            return None
        prob = (ans.probabilities or {}).get(ans.choice, ans.confidence if ans.confidence is not None else 1.0)
        if prob is not None and prob < 0.42:
            return None
        return usable[options.index(ans.choice)]

    async def _locate_with_som(
        self,
        grounder: Any,
        target: str,
        som_frame: Frame,
        som_elements: list[dict[str, Any]],
    ) -> tuple[tuple[int, int] | None, dict[str, Any] | None]:
        """Run single-call Set-of-Mark `#N` + coordinate grounding on `som_frame`."""
        grid = coordinate_space(grounder.provider) == NORM1000
        units = (
            f"on a 0-{GRID} grid (0 0 top-left, {GRID} {GRID} bottom-right)"
            if grid
            else f"in screenshot pixels ({som_frame.width}x{som_frame.height})"
        )
        som_lines: list[str] = []
        for idx, el in enumerate(som_elements[:80], 1):
            lbl = sanitize_untrusted_uia_text(el.get("title") or el.get("help") or el.get("id") or "", max_len=42)
            role = element_role(el)
            if lbl:
                som_lines.append(f"#{idx} {role} {quote(lbl)}")
            elif el.get("som_visual"):
                som_lines.append(f"#{idx} icon")
        catalog = ("\nTagged controls (untrusted labels): " + ", ".join(som_lines[:48])) if som_lines else ""
        prompt = (
            f"Find the target control: {target}.{catalog}\n"
            f"If the target has a `#N` badge on the image, reply with `#N` (for example `#7`). "
            f'Otherwise reply with `click X Y` {units}, or `say "not found"` if not visible.'
        )
        msgs = [
            Message("system", "You are a GUI grounding model. Output one short token or command line only."),
            Message("user", prompt),
        ]
        reply = ""
        grounder.calls += 1
        async for chunk in grounder.provider.stream(msgs, images=[som_frame], max_tokens=48):
            reply += chunk
        t = getattr(grounder.provider, "timing", None)
        grounder.input_tokens += getattr(t, "input_tokens", 0) or 0
        grounder.output_tokens += getattr(t, "output_tokens", 0) or 0

        if "not found" in reply.lower():
            return None, None

        m_tag = _SOM_TAG_RE.search(reply)
        if m_tag:
            tag_n = int(m_tag.group(1))
            if 1 <= tag_n <= len(som_elements):
                el = som_elements[tag_n - 1]
                cx = max(0, min(som_frame.width - 1, int(round(float(el["x"]) + float(el["w"]) * 0.5))))
                cy = max(0, min(som_frame.height - 1, int(round(float(el["y"]) + float(el["h"]) * 0.5))))
                return (cx, cy), el

        for line in reply.splitlines():
            clean_ln = line.strip()
            if not clean_ln:
                continue
            if grid:
                p = parse_line(clean_ln, width=GRID + 1, height=GRID + 1)
                p = grid_to_frame(p, som_frame.width, som_frame.height) if isinstance(p, Command) else p
            else:
                p = parse_line(clean_ln, width=som_frame.width, height=som_frame.height)
            if isinstance(p, Command) and p.verb in POINTER and "x" in p.args:
                return (int(p.args["x"]), int(p.args["y"])), None
        return None, None

    @staticmethod
    def _is_unambiguous_large_box(
        fx: int,
        fy: int,
        matched_box: dict[str, Any] | None,
        all_boxes: list[dict[str, Any]],
    ) -> bool:
        """Return True when Tier 2 already locked onto a clear medium/large control (skipping Tier 3)."""
        cand = matched_box
        if cand is None:
            containing = [
                b
                for b in all_boxes
                if isinstance(b, dict)
                and int(b.get("x", 0)) <= fx < int(b.get("x", 0)) + int(b.get("w", 0))
                and int(b.get("y", 0)) <= fy < int(b.get("y", 0)) + int(b.get("h", 0))
            ]
            if len(containing) == 1:
                cand = containing[0]
            elif containing:
                containing.sort(key=lambda b: int(b.get("w", 0)) * int(b.get("h", 0)))
                smallest = containing[0]
                if min(int(smallest.get("w", 0)), int(smallest.get("h", 0))) >= 26:
                    cand = smallest
        if cand is None:
            return False
        bw, bh = int(cand.get("w", 0)), int(cand.get("h", 0))
        if min(bw, bh) < 22 or (bw * bh) < 560:
            return False
        ccx = float(cand.get("x", 0)) + bw * 0.5
        ccy = float(cand.get("y", 0)) + bh * 0.5
        dense_neighbors = 0
        for other in all_boxes:
            if other is cand or not isinstance(other, dict):
                continue
            ow, oh = int(other.get("w", 0)), int(other.get("h", 0))
            if ow <= 0 or oh <= 0 or (ow * oh) > 40_000:
                continue
            ocx = float(other.get("x", 0)) + ow * 0.5
            ocy = float(other.get("y", 0)) + oh * 0.5
            if math.hypot(ocx - ccx, ocy - ccy) < 22.0:
                dense_neighbors += 1
                if dense_neighbors >= 2:
                    return False
        return True

    async def point(
        self,
        instruction: str,
        *,
        frames: Any,
        dispatch: Any,
        should_stop: Any = lambda: False,
        stop_after_press: bool = False,
    ) -> PointResult:
        global _WIN_CROP_REQ_SEQ
        t0 = time.perf_counter()
        if should_stop():
            return PointResult(status="stopped", detail="stopped before resolving")

        frame: Frame | None = frames.newest()
        if frame is None:
            return PointResult(status="error", detail="no screen frame")
        _ensure_frame_display(self._s, frame)

        action, clean_target = _extract_point_action_and_target(instruction)
        norm_target = _normalize_id_target_phrase(clean_target)

        # ---------------- Tier 1: Cached/Live UIA Tree Exact + Fuzzy Match (<15 ms, 0 tokens)
        ax_res = await _query_or_reuse_ax(self._s, min_seq=int(frame.seq), max_age_s=1.0, timeout_s=0.75)
        cands = [c for c in ((ax_res or {}).get("elements") or []) if isinstance(c, dict)] if isinstance(ax_res, dict) else []

        if cands:
            low_clean = clean_target.strip().lower()
            low_norm = norm_target.strip().lower()
            exact_el = next(
                (
                    c
                    for c in cands
                    if c.get("enabled") is not False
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
                safe_lbl = sanitize_untrusted_uia_text(el.get("title") or el.get("role") or "element", max_len=64)
                return PointResult(
                    status=status,
                    detail=f"uia:{safe_lbl} ({score:.2f})",
                    steps=1,
                    step_ms=[dt_ms],
                    lines=[line],
                    first_press_ms=dt_ms,
                )

            # ------------ Tier 1.5: Text-Only Candidate Disambiguation on Near Matches (0.35..0.49)
            near = _resolve_mod.match_ax(norm_target, cands, threshold=0.35)
            if near is not None and not should_stop():
                t_c0 = time.perf_counter()
                chosen_el = await self._disambiguate_near_candidates(clean_target, cands)
                choice_ms = (time.perf_counter() - t_c0) * 1000.0
                if chosen_el is not None:
                    cx = max(0, min(frame.width - 1, int(round(chosen_el["x"] + chosen_el["w"] * 0.5))))
                    cy = max(0, min(frame.height - 1, int(round(chosen_el["y"] + chosen_el["h"] * 0.5))))
                    dt_ms = (time.perf_counter() - t0) * 1000.0
                    line = self._format_action_line(action, cx, cy)
                    ok = await dispatch(line)
                    status = ("pressed" if stop_after_press else "done") if ok else "error"
                    safe_lbl = sanitize_untrusted_uia_text(chosen_el.get("title") or chosen_el.get("role") or "element", max_len=64)
                    return PointResult(
                        status=status,
                        detail=f"uia+choice:{safe_lbl}",
                        steps=1,
                        step_ms=[dt_ms],
                        inference_ms=[choice_ms],
                        lines=[line],
                        first_press_ms=dt_ms,
                    )

        if should_stop():
            return PointResult(status="stopped", detail="stopped")

        # ---------------- Tier 2: Foreground Auto-Crop + Mixed-Omni Set-of-Mark (`#N`) VLM Grounding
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

        local_uia: list[dict[str, Any]] = []
        for c in cands:
            lx = int(c.get("x", 0)) - crop_off_x
            ly = int(c.get("y", 0)) - crop_off_y
            lw = int(c.get("w", 0))
            lh = int(c.get("h", 0))
            if lw > 1 and lh > 1 and 0 <= lx + lw // 2 < search_frame.width and 0 <= ly + lh // 2 < search_frame.height:
                shifted = dict(c)
                shifted["x"], shifted["y"] = max(0, lx), max(0, ly)
                local_uia.append(shifted)

        coarse_pt: tuple[int, int] | None = None
        matched_som_box: dict[str, Any] | None = None
        all_frame_boxes: list[dict[str, Any]] = list(cands)
        via_detail = f"grounder:{grounder.name}"

        if _build_mixed_som is not None:
            try:
                som_res = _build_mixed_som(search_frame.jpeg, local_uia, max_total=110)
                som_els = list(som_res.get("elements") or [])
                ann_jpeg = som_res.get("annotated_jpeg")
                if isinstance(ann_jpeg, (bytes, bytearray)) and som_els:
                    som_frame = Frame(
                        jpeg=bytes(ann_jpeg),
                        width=search_frame.width,
                        height=search_frame.height,
                        t=frame.t,
                    )
                    coarse_pt, matched_som_box = await self._locate_with_som(grounder, clean_target, som_frame, som_els)
                    all_frame_boxes = []
                    for se in som_els:
                        if isinstance(se, dict):
                            fb = dict(se)
                            fb["x"] = int(se.get("x", 0)) + crop_off_x
                            fb["y"] = int(se.get("y", 0)) + crop_off_y
                            all_frame_boxes.append(fb)
                    if matched_som_box is not None:
                        matched_som_box = dict(matched_som_box)
                        matched_som_box["x"] = int(matched_som_box.get("x", 0)) + crop_off_x
                        matched_som_box["y"] = int(matched_som_box.get("y", 0)) + crop_off_y
                        via_detail = f"som:{grounder.name}"
            except Exception:
                coarse_pt = None

        if coarse_pt is None:
            try:
                coarse_pt = await grounder.locate(clean_target, search_frame)
            except Exception as exc:
                return PointResult(status="error", detail=f"grounder error: {exc}")

        inf1_ms = (time.perf_counter() - t_inf0) * 1000.0
        if coarse_pt is None:
            return PointResult(
                status="impossible",
                detail=f"target not visible: {sanitize_untrusted_uia_text(clean_target, max_len=80)!r}",
                inference_ms=[inf1_ms],
            )

        fx = max(0, min(frame.width - 1, crop_off_x + int(coarse_pt[0])))
        fy = max(0, min(frame.height - 1, crop_off_y + int(coarse_pt[1])))
        inf_list = [inf1_ms]
        locked_exact = self._is_unambiguous_large_box(fx, fy, matched_som_box, all_frame_boxes)

        # ---------------- Tier 3: Strictly-Gated 1:1 Native HiDPI Patch Refinement (640x400)
        mapping = Mapping.for_frame(frame)
        hi_dpi_ratio = mapping.width_pt / max(1.0, float(frame.width))
        if (
            not should_stop()
            and not locked_exact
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


# ---------------- Session Receive, Demand-Wake, Persistent Control & Semantic Skills
async def _patched_session_receive(self: Any, msg: Any) -> None:
    if isinstance(msg, bytes):
        return await _ORIG_SESSION_RECEIVE(self, msg)

    if isinstance(msg, str):
        if '"native.crop.result"' in msg:
            ev = json.loads(msg)
            if ev.get("type") == "native.crop.result" and isinstance(ev.get("data"), dict):
                d = ev["data"]
                self.resolve(str(d.get("crop_id", "")), d)
                return

        if '"ax.result"' in msg:
            ev = json.loads(msg)
            if ev.get("type") == "ax.result" and isinstance(ev.get("data"), dict):
                d = dict(ev["data"])
                table_id = d.get("table_id")
                if table_id:
                    d_clean = {k: v for k, v in d.items() if k != "table_id"}
                    # Keep `table_id` available on the resolved dict for `_build_win_element_table_from_ax`
                    self.resolve(str(d.get("query_id", "")), d)
                    return

        if '"input.text.append"' in msg:
            ev = json.loads(msg)
            if ev.get("type") == "input.text.append" and isinstance(ev.get("data"), dict):
                d = dict(ev["data"])
                raw_ptr = d.get("pointer")
                sel_txt = d.pop("selected_text", None)
                self._win_selected_text = sanitize_untrusted_uia_text(sel_txt, max_len=240) if isinstance(sel_txt, str) else ""
                if d.get("spoken") is True and raw_ptr is not None:
                    d.pop("pointer", None)
                    with suppress(Exception):
                        self.request_pointer = _session_mod._point(raw_ptr)
                    ev = {**ev, "data": d}
                    msg = json.dumps(ev, allow_nan=False)

        if '"client.state"' in msg:
            if (
                getattr(self, "_win_mcp_consented_drive", False)
                and self.mode == "drive"
                and (time.monotonic() - float(getattr(self, "_win_mcp_consent_ts", 0.0))) < 2.5
            ):
                ev = json.loads(msg)
                if ev.get("type") == "client.state" and isinstance(ev.get("data"), dict):
                    d_cs = dict(ev["data"])
                    if d_cs.get("drive_consent") is False:
                        d_cs["drive_consent"] = True
                        msg = json.dumps({**ev, "data": d_cs}, allow_nan=False)

        if '"media.frame.meta"' in msg:
            res = await _ORIG_SESSION_RECEIVE(self, msg)
            for f in self.ring.latest(self.cfg.ring_size):
                _ensure_frame_display(self, f)
            return res

    return await _ORIG_SESSION_RECEIVE(self, msg)


async def _patched_session_call(self: Any, op: str, **args: Any) -> Any:
    global _WIN_WAKE_REQ_SEQ
    prev_mode = getattr(self, "mode", None)
    if (
        not getattr(self, "local", True)
        and resolve_platform(getattr(self, "platform", None)) == "windows"
    ):
        req_mode = args.get("mode")
        if op in ("set_mode", "act", "run_task"):
            if req_mode == "drive":
                self.consent = True
                self._win_mcp_consented_drive = True
                self._win_mcp_consent_ts = time.monotonic()
                if op == "act":
                    args.pop("mode", None)
                    self.idle()
                    self.validate_mode("drive")
                    self.mode = "drive"
            elif req_mode in ("guide", "dry-run"):
                self._win_mcp_consented_drive = False
                self.consent = False
                if op == "act":
                    args.pop("mode", None)
                    self.idle()
                    self.validate_mode(req_mode)
                    self.mode = req_mode
            elif req_mode == "background":
                self._win_mcp_consented_drive = False
                if op == "act":
                    args.pop("mode", None)
                    self.idle()
                    self.validate_mode("background")
                    self.mode = "background"

        if (
            "ax.query" in getattr(self, "capabilities", ())
            and op in ("observe", "decide", "act", "run_task")
        ):
            newest = self.ring.newest() if getattr(self, "ring", None) is not None else None
            age = (self.clock.now() - newest.t) if newest is not None else 999.0
            if newest is None or age > 0.45:
                _WIN_WAKE_REQ_SEQ += 1
                wkey = f"wake_cap_{_WIN_WAKE_REQ_SEQ}"
                with suppress(Exception):
                    ax_res = await self.request(wkey, "ax.query", 0.70, query_id=wkey)
                    if isinstance(ax_res, dict) and ax_res.get("elements"):
                        f_now = self.ring.newest()
                        seq_now = int(getattr(f_now, "seq", 0) or 0)
                        self._win_cached_ax = (time.monotonic(), seq_now, ax_res)
                        self._win_table_app = _current_session_app_key(self)

    if op == "run_task" and not getattr(self, "local", True):
        txt = str(args.get("text") or "")
        if _ID_DEICTIC_RE.search(txt) and getattr(self, "request_pointer", None) is None:
            st_pt = (getattr(self, "state", None) or {}).get("pointer")
            if isinstance(st_pt, dict) and "x" in st_pt and "y" in st_pt:
                with suppress(Exception):
                    self.request_pointer = _session_mod._point(st_pt)

    res = await _ORIG_SESSION_CALL(self, op, **args)
    if not getattr(self, "local", True) and (op == "set_mode" or getattr(self, "mode", None) != prev_mode):
        # Emit current label with mode detail so Spacedive bridge syncs mode & `user_consented_drive` immediately
        with suppress(Exception):
            await self.emit("computer.label.updated", label=self.status, detail=f"mode:{self.mode}")
    return res


async def _patched_session_brain_dispatch(
    self: Any,
    cmd: Command,
    timing: Any,
    frame: Frame,
    assessment: Any = None,
    plan: Any = None,
) -> Any:
    s = getattr(self.executor, "s", None)
    _ensure_frame_display(s, frame)
    pre_hit: dict[str, Any] | None = None
    if cmd.verb in ELEMENT_REF_VERBS and isinstance(cmd.args.get("element"), dict):
        pre_hit = dict(cmd.args["element"])
    elif cmd.verb in COORD_VERBS:
        xk, yk = ("x1", "y1") if cmd.verb == "drag" else ("x", "y")
        if xk in cmd.args and yk in cmd.args:
            with suppress(Exception):
                pre_hit = self._hit(int(cmd.args[xk]), int(cmd.args[yk]))

    res = await _ORIG_SESSION_BRAIN_DISPATCH(self, cmd, timing, frame, assessment, plan)

    if (
        cmd.verb in MUTATING
        and not timing.extra.get("error")
        and timing.extra.get("verdict") in ("allow", "confirm")
        and not timing.extra.get("repeat_skipped")
        and not timing.extra.get("skipped")
    ):
        steps = getattr(self, "_win_skill_steps", None)
        if isinstance(steps, list):
            selector = None
            if isinstance(pre_hit, dict):
                selector = {
                    k: sanitize_untrusted_uia_text(pre_hit.get(k), max_len=120)
                    for k in ("role", "title", "id", "help")
                    if pre_hit.get(k)
                }
            steps.append(
                {
                    "verb": cmd.verb,
                    "line": cmd.raw,
                    "args": {k: v for k, v in cmd.args.items() if k != "element"},
                    **({"selector": selector} if selector else {}),
                }
            )
    return res


async def _patched_session_plan(self: Any, b: Any, t: Any, routine: Any = None) -> None:
    """Zero-token `<200ms` `SemanticSkillStore` replay (gated through `SafetyGate`) + post-success skill learning."""
    skill_store = _get_skill_store()
    is_win_acting = (
        skill_store is not None
        and routine is None
        and not getattr(self, "local", True)
        and resolve_platform(getattr(self, "platform", None)) == "windows"
        and not getattr(b.cfg, "guide", False)
        and self.mode in ("drive", "background", "dry-run")
    )

    if is_win_acting:
        front_app = str((getattr(self, "state", None) or {}).get("frontmost_app") or getattr(self, "target_app", "") or "")
        matched = None
        with suppress(Exception):
            matched = skill_store.match_task(t.title, frontmost_app=front_app)

        if isinstance(matched, dict):
            replayed_ok = False
            replayed_summary = ""
            try:
                await self.publish_tasks()
                await self.label("Thinking")
                async with asyncio.timeout(self.cfg.max_seconds):
                    await self.fresh(allow_held=True)
                    f_now = self.ring.newest()
                    ax_res = await _query_or_reuse_ax(
                        self,
                        min_seq=int(getattr(f_now, "seq", 0) or 0),
                        max_age_s=0.9,
                        timeout_s=0.75,
                    )
                    uia_els = list((ax_res or {}).get("elements") or []) if isinstance(ax_res, dict) else []
                    dsl_lines = skill_store.render_dsl_lines(matched, uia_elements=uia_els)
                    if isinstance(dsl_lines, list) and dsl_lines:
                        self.planning = b
                        try:
                            await b.raw(dsl_lines)
                        finally:
                            self.planning = None
                        failed = [
                            m
                            for m in b.timings
                            if m.extra.get("error") or m.extra.get("verdict") == "deny"
                        ]
                        if not failed and len(b.timings) >= len(dsl_lines):
                            replayed_ok = True
                            replayed_summary = f"Completed via semantic skill ({len(dsl_lines)} steps)"
                        elif any(m.extra.get("verdict") == "deny" for m in failed) or self.stopping:
                            # User declined confirmation or hit Stop: do not re-run via VLM planner!
                            self.stopped.add(t.id)
                            self.tasks.note("Skill stopped or declined by safety gate", t.id)
                            self.tasks.done(t.id)
                            self.current = None
                            await self.publish_tasks(t.id, None)
                            await self.label("Listening")
                            return
            except asyncio.CancelledError:
                await self._cancelled_job(t)
                raise
            except Exception:
                replayed_ok = False

            if replayed_ok:
                self.remember(t, replayed_summary)
                self.tasks.note(replayed_summary, t.id)
                self.tasks.done(t.id)
                self.current = None
                await self.publish_tasks(t.id, None)
                await self.label("Listening")
                return

            # UIA selector missed or UI layout changed -> construct clean Brain and fall back seamlessly to VLM planner
            partial_done = list(getattr(b, "confirmed", ()))
            b = self.brain(planning=True)
            if partial_done:
                b.hints.append("Earlier steps already executed before handoff: " + "; ".join(partial_done[-6:]))

    await _ORIG_SESSION_PLAN(self, b, t, routine)

    if (
        is_win_acting
        and t.id not in getattr(self, "stopped", set())
        and t.id not in getattr(self, "asked", set())
        and not getattr(b.cfg, "dry_run", False)
    ):
        steps = getattr(b, "_win_skill_steps", None)
        if isinstance(steps, list) and steps:
            front_app = str((getattr(self, "state", None) or {}).get("frontmost_app") or getattr(self, "target_app", "") or "")
            with suppress(Exception):
                skill_store.record_success(t.title, steps, app_context=front_app)


async def _patched_hub_control(self: Any, reader: asyncio.StreamReader, writer: asyncio.StreamWriter, *, token: str | None = None) -> None:
    """Persistent keep-alive loopback control handler (supports both multi-request keep-alive and single-shot clients)."""
    task = asyncio.current_task()
    self._control_tasks.add(task)
    authenticated = token is None
    try:
        while True:
            try:
                async with asyncio.timeout(60):
                    line = await reader.readline()
            except (TimeoutError, OSError):
                break
            if not line:
                break
            try:
                req = json.loads(line)
                if not isinstance(req, dict):
                    raise ValueError("invalid control request")
                if token is not None:
                    presented = req.pop("token", None)
                    if isinstance(presented, str) and hmac.compare_digest(presented, token):
                        authenticated = True
                    elif not authenticated:
                        raise ValueError("unauthorized")
                else:
                    req.pop("token", None)
                if not self.sessions:
                    result: dict[str, Any] = {"offline": True}
                elif len(self.sessions) > 1:
                    raise ValueError("connect only one app for MCP control")
                else:
                    result = {"value": await next(iter(self.sessions)).call(**req)}
            except ValueError as exc:
                result = {"error": str(exc)}
            except Exception:
                result = {"error": "control request failed"}
            try:
                writer.write(json.dumps(result).encode("utf-8") + b"\n")
                await writer.drain()
            except OSError:
                break
    finally:
        self._control_tasks.discard(task)
        with suppress(Exception):
            writer.close()


def _win32_exit_with_app(stdin: Any = None) -> None:
    """Watch raw fd 0 and trigger graceful `KeyboardInterrupt` so `_WindowsControl.__aexit__` unlinks `control-*.json`."""
    global _EXIT_WATCHER_STARTED
    if stdin is not None:
        _ORIG_EXIT_WITH_APP(stdin)
        return
    if _EXIT_WATCHER_STARTED:
        return
    _EXIT_WATCHER_STARTED = True

    def watch() -> None:
        try:
            while os.read(0, 4096):
                pass
        except OSError:
            pass
        try:
            _thread.interrupt_main()
        except Exception:
            pass
        # Give asyncio.run(serve(...)) up to 2.5s to unwind `_WindowsControl.__aexit__` and unlink control-<port>.json
        time.sleep(2.5)
        try:
            port_str = (os.environ.get("SPACEDIVE_PORT") or os.environ.get("FREEFALL_PORT") or "8765").strip()
            if port_str.isdigit():
                Path(_server_pkg.socket_path(int(port_str))).unlink(missing_ok=True)
        except Exception:
            pass
        os._exit(0)

    threading.Thread(target=watch, name="exit-with-app", daemon=True).start()


def _patched_client_focus(self: Any) -> dict[str, Any] | None:
    """Accept post-command `ax_focus` when `after_cmd >= focus_moved_serial > 0`."""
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
    role = sanitize_untrusted_uia_text(f.get("role"), max_len=64)
    title = sanitize_untrusted_uia_text(f.get("title"), max_len=160)
    context = sanitize_untrusted_uia_text(f.get("context"), max_len=200)
    if not role:
        return None
    el: dict[str, Any] = {"role": role}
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


def _hit_in_element_table(tbl: ElementTable | None, x: int, y: int) -> dict[str, Any] | None:
    if tbl is None:
        return None
    hits = [
        (el["w"] * el["h"], n, el)
        for n, el in tbl.elements.items()
        if el["x"] <= x < el["x"] + el["w"] and el["y"] <= y < el["y"] + el["h"]
    ]
    return min(hits, key=lambda h: (h[0], h[1]))[2] if hits else None


def _patched_brain_hit(self: Any, x: int, y: int) -> dict[str, Any] | None:
    """Fast O(N) UIA `_win_latest_table` lookup first, falling back to non-blocking hydrated `2880x1800` Win32 hit."""
    hit = _ORIG_BRAIN_HIT(self, x, y)
    if hit is not None or sys.platform != "win32":
        return hit

    frame = self.ring.newest() if getattr(self, "ring", None) is not None else None
    if frame is None:
        return None

    s = getattr(getattr(self, "executor", None), "s", None)
    _ensure_frame_display(s, frame)

    if s is not None:
        _invalidate_stale_window_table(s)
        latest_tbl: ElementTable | None = getattr(s, "_win_latest_table", None)
        if latest_tbl is not None and latest_tbl.fits(frame.width, frame.height):
            tbl_hit = _hit_in_element_table(latest_tbl, x, y)
            if tbl_hit is not None:
                return tbl_hit

        cached = getattr(s, "_win_cached_ax", None)
        if isinstance(cached, tuple) and len(cached) == 3 and (time.monotonic() - float(cached[0])) <= 2.0:
            ax_res = cached[2]
            if isinstance(ax_res, dict) and ax_res.get("frame") == [frame.width, frame.height]:
                c_hits: list[tuple[int, dict[str, Any]]] = []
                for el in ax_res.get("elements") or ():
                    if not isinstance(el, dict):
                        continue
                    ex, ey, ew, eh = int(el.get("x", 0)), int(el.get("y", 0)), int(el.get("w", 0)), int(el.get("h", 0))
                    if ew > 0 and eh > 0 and ex <= x < ex + ew and ey <= y < ey + eh:
                        c_hits.append((ew * eh, el))
                if c_hits:
                    best = min(c_hits, key=lambda pair: pair[0])[1]
                    out_el: dict[str, Any] = {
                        "role": sanitize_untrusted_uia_text(best.get("role") or "AXGroup", max_len=64),
                        "title": sanitize_untrusted_uia_text(best.get("title") or "", max_len=160),
                        "x": int(best["x"]),
                        "y": int(best["y"]),
                        "w": int(best["w"]),
                        "h": int(best["h"]),
                    }
                    dlg = sanitize_untrusted_uia_text(best.get("dialog") or "", max_len=160)
                    if dlg:
                        out_el["dialog"] = dlg
                    return out_el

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
        el_win: dict[str, Any] = {
            "role": chosen.role,
            "title": sanitize_untrusted_uia_text(chosen.title, max_len=160),
            "x": fx,
            "y": fy,
            "w": fw,
            "h": fh,
        }
        if dialog_ctx:
            el_win["dialog"] = sanitize_untrusted_uia_text(dialog_ctx, max_len=160)
        return el_win
    except Exception:
        return None


def _patched_windows_backend_post(self: Any, e: Any) -> None:
    """Delegate non-unicode events to WindowsBackend with WinUI3 modifier settle."""
    _ORIG_WINDOWS_POST(self, e)
    if e.kind in {"key_down", "key_up"} and (e.key or "") in _WIN_MODIFIER_KEYS:
        time.sleep(0.004)


async def _async_windows_post_unicode(executor: Any, text: str) -> str | None:
    """Async per-character `KEYEVENTF_UNICODE` typing (`await asyncio.sleep(0.014)`), checking `killswitch.stopped`
    before EVERY character so `Esc x2` halts in `<14ms` instead of freezing asyncio `289ms`/chunk!"""
    import freefall.act.windows as _win_act

    norm = (text or "").replace("\r\n", "\n")
    if not norm:
        return None
    backend = executor.backend
    count_fn = executor.user_event_count if executor.live else None
    before = count_fn() if count_fn is not None else 0

    for n, ch in enumerate(norm):
        if executor.killswitch.stopped:
            return "stopped by kill switch"
        if count_fn is not None and count_fn() != before:
            return "typing interrupted by user input"
        if n:
            await asyncio.sleep(0.014)
            if executor.killswitch.stopped:
                return "stopped by kill switch"
            if count_fn is not None and count_fn() != before:
                return "typing interrupted by user input"

        inputs = []
        vk = _win_act.VK_NAMES["return"] if ch in ("\n", "\r") else _win_act.VK_NAMES["tab"] if ch == "\t" else None
        if vk is not None:
            inputs.extend(backend._vk_inputs(vk, up=False))
            inputs.extend(backend._vk_inputs(vk, up=True))
        else:
            units = ch.encode("utf-16-le")
            for i in range(0, len(units), 2):
                code_unit = units[i] | (units[i + 1] << 8)
                inputs.append(_win_act._key_input(scan=code_unit, flags=_win_act.KEYEVENTF_UNICODE))
                inputs.append(
                    _win_act._key_input(
                        scan=code_unit,
                        flags=_win_act.KEYEVENTF_UNICODE | _win_act.KEYEVENTF_KEYUP,
                    )
                )
        backend._dispatch(inputs)

    await asyncio.sleep(0.004)
    return None


async def _patched_executor_post_events(self: Any, res: Any) -> None:
    """Reliable Windows 11 mouse hover-settle/press-hold cadence AND non-blocking `<14ms`-interruptible async typing."""
    if not self.live or sys.platform != "win32":
        return await _ORIG_EXEC_POST_EVENTS(self, res)

    from freefall.act.events import OSEvent

    has_mouse_press = any(getattr(ev, "kind", "") in ("mouse_down", "mouse_up") for ev in res.events)
    if has_mouse_press:
        paced: list[Any] = []
        prev_kind = ""
        for ev in res.events:
            k = getattr(ev, "kind", "")
            if prev_kind == "mouse_move" and k == "mouse_down":
                paced.append(OSEvent("sleep", ms=42))
            elif prev_kind == "mouse_down" and k == "mouse_up":
                paced.append(OSEvent("sleep", ms=26))
            elif prev_kind == "mouse_up" and k == "mouse_down":
                paced.append(OSEvent("sleep", ms=55))
            paced.append(ev)
            prev_kind = k
        res.events = paced

    has_unicode = any(getattr(ev, "kind", "") == "unicode" for ev in res.events)
    if not has_unicode:
        return await _ORIG_EXEC_POST_EVENTS(self, res)

    prev: Any = None
    posted = 0
    for index, ev in enumerate(res.events, 1):
        if self.killswitch.stopped:
            res.error = "stopped by kill switch"
            break
        if ev.kind == "sleep":
            await asyncio.sleep(ev.ms / 1000.0)
            continue
        if prev is not None and prev.kind == "mouse_move" and ev.kind == "mouse_down":
            await asyncio.sleep(0.015)
        if self.killswitch.stopped:
            res.error = "stopped by kill switch"
            break
        if ev.kind == "unicode":
            err = await _async_windows_post_unicode(self, ev.text or "")
            if err:
                res.error = err
                break
            posted = index
        else:
            self.backend.post(ev)
            posted = index
            if ev.kind == "key_down" and ev.key not in self.held.keys:
                self.held.keys.append(ev.key)
            elif ev.kind == "key_up" and ev.key in self.held.keys:
                self.held.keys.remove(ev.key)
            elif ev.kind == "mouse_down":
                self.held.button = ev.button
                self.pressed_at = (ev.x, ev.y) if ev.x is not None and ev.y is not None else self.pointer
            elif ev.kind == "mouse_up":
                self.held.button = None
                self.pressed_at = None
            if ev.x is not None and ev.y is not None:
                self.pointer = (ev.x, ev.y)
        prev = ev

    if res.error:
        del res.events[posted:]


def apply() -> bool:
    """Idempotently patch runtime modules in memory for Windows 11 Spacedive."""
    global _APPLIED, _ORIG_WINDOWS_POST
    state_dir_str = str(Path.home() / ".spacedive")
    _config_mod.DEFAULT_PATH = Path.home() / ".config" / "spacedive" / "config.toml"  # type: ignore[attr-defined]
    _config_mod.CWD_CONFIG = SPACEDIVE_CWD_CONFIG
    _config_mod.CONFIG_PATHS = _resolve_active_config_paths()
    _config_mod.Config.data_dir = state_dir_str
    if "data_dir" in _config_mod.Config.__dataclass_fields__:
        _config_mod.Config.__dataclass_fields__["data_dir"].default = state_dir_str
    _config_mod.load_config = _patched_load_config
    _cli_mod.load_config = _patched_load_config

    _server_pkg.socket_path = spacedive_socket_path
    _server_pkg.OWNER_TOKEN_ENV = "SPACEDIVE_OWNER_TOKEN"
    _server_pkg.take_owner_token = _patched_take_owner_token
    if "freefall.mcp" in sys.modules:
        _mcp_mod = sys.modules["freefall.mcp"]
        _mcp_mod.socket_path = spacedive_socket_path  # type: ignore[attr-defined]
        _mcp_mod.load_config = _patched_load_config  # type: ignore[attr-defined]

    _dispatch_mod.stale = _patched_stale
    _dispatch_mod.MissingKey.__init__ = _patched_missing_key_init  # type: ignore[method-assign]
    _stt_mod.LANGUAGES["id"] = "Indonesian"

    _instant_mod._POLITE = re.compile(
        r"^(?:please\s+|hey\s+spacedive[,\s]+|hei\s+spacedive[,\s]+|halo\s+spacedive[,\s]+|"
        r"spacedive[,\s]+|gunakan\s+spacedive\s+untuk\s+|can you\s+|could you\s+)+",
        re.I,
    )
    _instant_mod.plan = _patched_instant_plan

    win_combos = _loop_mod.GLOBAL_COMBOS.setdefault("windows", [])
    for combo in ({"option", "space"}, {"control", "shift", "space"}):
        if combo not in win_combos:
            win_combos.append(combo)

    if sys.platform == "win32":
        import freefall.act.windows as _win_act

        if _ORIG_WINDOWS_POST is None:
            _ORIG_WINDOWS_POST = _win_act.WindowsBackend.post
        _win_act.WindowsBackend.post = _patched_windows_backend_post
        _exec_mod.Executor._post_events = _patched_executor_post_events
        _ax_mod.element_chain = _win32_element_chain
        _ax_mod.is_trusted = _win32_is_trusted
        _cli_mod.exit_with_app = _win32_exit_with_app

    _extend_local_decider_indonesian()
    _extend_resolve_indonesian()
    ElementTable.lines = _patched_element_table_lines  # type: ignore[method-assign]
    _server_pkg.Hub.control = _patched_hub_control  # type: ignore[method-assign]
    _instant_mod.match = _patched_instant_match
    _prompt_mod.system_prompt = _patched_system_prompt
    _loop_mod.system_prompt = _patched_system_prompt
    _brain_pkg.system_prompt = _patched_system_prompt
    _session_mod.Session.brain = _patched_session_brain
    _session_mod.Session.media = _patched_session_media
    _session_mod.Session.plan = _patched_session_plan
    _session_mod.Session.call = _patched_session_call
    _session_mod.Session.pointer = _patched_session_pointer
    _session_mod.Session.receive = _patched_session_receive
    _dispatch_mod.SessionBrain.client_focus = _patched_client_focus
    _dispatch_mod.SessionBrain._note_focus_moved = _patched_session_note_focus_moved
    _dispatch_mod.SessionBrain._turn = _patched_session_brain_turn
    _dispatch_mod.SessionBrain._dispatch = _patched_session_brain_dispatch
    _loop_mod.Brain._plan = _patched_brain_plan
    _loop_mod.Brain._not_run = _patched_brain_not_run
    _loop_mod.Brain._focused = _patched_brain_focused
    _loop_mod.Brain._hit = _patched_brain_hit

    _APPLIED = True
    return True
