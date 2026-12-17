"""Freedive PRISM Windows 11 Session Bridge (v0.3.0).

Connects the native Windows Freedive 120Hz overlay/popover UI to Freefall's
patched Python brain (`freedive_serve.py` on ws://127.0.0.1:8765/v1/session)
and native x64 UI Automation daemon (`FreediveUia.exe`).

Because this bridge holds the single active /v1/session connection on port 8765,
every MCP call from Google Antigravity (`agy`) and Hermes (`D:\\hermes`)
automatically attaches via ~/.freefall/control-8765.json and drives:
  - `drive`: smooth quadratic Bezier physical OS cursor glide synchronized with
    the 120Hz Pelagic Manta (`OUR_TAG = 0x05C7D1FE`, instant `<16ms` Esc x2 halt).
  - `background`: silent UI Automation / Win32 message dispatch via
    `FreediveUia.exe` without moving or stealing the user's physical cursor.
  - `guide` / `dry-run`: glass guidance lenses and non-acting simulation.
"""

from __future__ import annotations

import argparse
import asyncio
import base64
import ctypes
from ctypes import wintypes
import hashlib
import hmac
from io import BytesIO
import json
import math
import os
from pathlib import Path
import secrets
import shutil
import socket
import struct
import subprocess
import sys
import threading
import time
from typing import Any
import winreg

from PIL import Image, ImageDraw

SRC_DIR = Path(__file__).resolve().parent
if str(SRC_DIR) not in sys.path:
    sys.path.insert(0, str(SRC_DIR))

import freefall_win_patch

freefall_win_patch.apply()

try:
    from freefall.open_links import instant_link as _ff_instant_link, link_error as _ff_link_error
except ImportError:
    _ff_instant_link = None
    _ff_link_error = None

from websockets.asyncio.client import connect as ws_connect

from freefall import draw
from freefall._win32 import ensure_dpi_aware
from freefall.act.backend import make_input_backend
from freefall.act.executor import Executor
from freefall.act.interrupt import UserInputMonitor
from freefall.act.mapping import Mapping
from freefall.capture.backends import make_backend
from freefall.capture.capturer import Capturer
from freefall.capture.displays import cursor_position, list_displays, pick_display
from freefall.capture.gate import ChangeGate
from freefall.capture.ring import FrameRing
from freefall.clock import SessionClock
from freefall.commands import ELEMENT_REF_VERBS, Command, describe_command, parse_line
from freefall.config import load_config
from freefall.safety import KillSwitch
from freefall.server import socket_path
from freefall.server.dispatch import crop_png
from freefall.types import Frame

HEADER = struct.Struct(">BdI")
DEFAULT_PORT = int(os.environ.get("FREEFALL_PORT", "8765"))
VALID_MODES = ("dry-run", "background", "drive", "guide")
DRIVE_GLIDE_VERBS = ("move", "click", "double", "scroll", "drag")
MOUSE_TAKEOVER_DISTANCE_PX = 110.0
MOUSE_TAKEOVER_WINDOW_S = 0.30


class _BridgeElementTable:
    """Stores numbered foreground UIA elements (both frame-scaled and raw physical bounds)."""

    def __init__(self, table_id: str) -> None:
        self.table = table_id
        self.by_n: dict[int, dict[str, Any]] = {}
        self.phys_by_n: dict[int, dict[str, Any]] = {}

    def get(self, n: int) -> dict[str, Any] | None:
        return self.by_n.get(int(n))


def _grab_native_crop_jpeg(
    gx: float,
    gy: float,
    w: int,
    h: int,
    disp_bounds: tuple[int, int, int, int],
    secure_rects: list[tuple[int, int, int, int]],
    jpeg_quality: int = 88,
) -> tuple[int, int, int, int, str] | None:
    """Grab a 1:1 physical pixel patch `(w x h)` centered at `(gx, gy)` directly from the display."""
    import mss

    dx, dy, dw, dh = disp_bounds
    cw = max(64, min(int(w), max(64, dw)))
    ch = max(64, min(int(h), max(64, dh)))
    ox = int(round(gx - cw * 0.5))
    oy = int(round(gy - ch * 0.5))
    ox = max(dx, min(dx + dw - cw, ox))
    oy = max(dy, min(dy + dh - ch, oy))

    with mss.mss() as sct:
        shot = sct.grab({"left": ox, "top": oy, "width": cw, "height": ch})
        im = Image.frombytes("RGB", shot.size, shot.bgra, "raw", "BGRX")

    if secure_rects:
        painter = ImageDraw.Draw(im)
        for sx, sy, sw, sh in secure_rects:
            ix1 = max(0, sx - ox - 4)
            iy1 = max(0, sy - oy - 4)
            ix2 = min(cw, sx + sw - ox + 4)
            iy2 = min(ch, sy + sh - oy + 4)
            if ix2 > ix1 and iy2 > iy1:
                painter.rectangle([ix1, iy1, ix2, iy2], fill=(0, 0, 0))

    buf = BytesIO()
    im.save(buf, format="JPEG", quality=max(60, min(95, int(jpeg_quality))))
    b64 = base64.b64encode(buf.getvalue()).decode("ascii")
    return ox, oy, cw, ch, b64

ROOT_DIR = SRC_DIR.parent
SERVE_SCRIPT = SRC_DIR / "freedive_serve.py"
UIA_EXE = ROOT_DIR / "bin" / "FreediveUia.exe"
ACTIVE_PORT_FILE = Path.home() / ".freefall" / "freedive-active-port.txt"
OWNER_APP_ROLE = b"freefall owner app\n"
OWNER_BRAIN_ROLE = b"freefall owner brain\n"


def compute_owner_proof(token: str, role: bytes, nonce: str) -> str:
    return hmac.new(token.encode("utf-8"), role + nonce.encode("utf-8"), hashlib.sha256).hexdigest()


def log_err(msg: str) -> None:
    try:
        ts = time.strftime("%Y-%m-%d %H:%M:%S")
        sys.stderr.write(f"[{ts}] [freedive-bridge] {msg}\n")
        sys.stderr.flush()
    except OSError:
        pass


def emit_ui(event: str, **data: Any) -> None:
    payload = {"ui": event, **data}
    try:
        sys.stdout.write(json.dumps(payload, ensure_ascii=True) + "\n")
        sys.stdout.flush()
    except OSError:
        pass


def resolve_initial_mode(cli_mode: str | None = None, env: dict[str, str] | None = None) -> str:
    """Resolve initial session mode from `--mode` CLI flag or `FREEDIVE_DEFAULT_MODE`."""
    if cli_mode is not None and cli_mode.strip():
        candidate = cli_mode.strip().lower()
        if candidate in VALID_MODES:
            return candidate
        log_err(f"Ignoring invalid --mode {cli_mode!r}; expected one of {VALID_MODES}")

    env_map = os.environ if env is None else env
    raw_env = env_map.get("FREEDIVE_DEFAULT_MODE")
    if raw_env is not None and raw_env.strip():
        candidate = raw_env.strip().lower()
        if candidate in VALID_MODES:
            return candidate
        if candidate in ("1", "true", "yes", "default"):
            return "drive"
        log_err(f"Invalid FREEDIVE_DEFAULT_MODE={raw_env!r}; defaulting to 'drive'")
        return "drive"

    return "background"


def extract_open_target(args: dict[str, Any]) -> str:
    """Extract target app/folder name from `open` command args (`text` in `commands.py`)."""
    return str(args.get("text") or args.get("target") or args.get("name") or "").strip()


def port_open(host: str, port: int) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.settimeout(0.25)
        return sock.connect_ex((host, port)) == 0


def _listening_pid_on_port(port: int) -> int | None:
    creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
    try:
        res = subprocess.run(
            ["netstat", "-ano", "-p", "tcp"],
            capture_output=True,
            text=True,
            timeout=2.5,
            creationflags=creationflags,
        )
    except Exception:
        return None
    needle = f"127.0.0.1:{port}"
    needle_any = f"0.0.0.0:{port}"
    for line in res.stdout.splitlines():
        parts = line.split()
        if len(parts) >= 5 and parts[0].upper() == "TCP" and parts[3].upper() == "LISTENING":
            if parts[1] in (needle, needle_any) and parts[4].isdigit():
                return int(parts[4])
    return None


def _process_command_line(pid: int) -> str:
    creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
    try:
        res = subprocess.run(
            [
                "powershell.exe",
                "-NoProfile",
                "-Command",
                f"(Get-CimInstance Win32_Process -Filter 'ProcessId = {int(pid)}').CommandLine",
            ],
            capture_output=True,
            text=True,
            timeout=3.0,
            creationflags=creationflags,
        )
        return (res.stdout or "").strip()
    except Exception:
        return ""


def _terminate_pid(pid: int) -> bool:
    PROCESS_TERMINATE = 0x0001
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    k32.OpenProcess.restype = wintypes.HANDLE
    k32.TerminateProcess.argtypes = [wintypes.HANDLE, wintypes.UINT]
    k32.TerminateProcess.restype = wintypes.BOOL
    k32.CloseHandle.argtypes = [wintypes.HANDLE]
    k32.CloseHandle.restype = wintypes.BOOL
    h = k32.OpenProcess(PROCESS_TERMINATE, False, int(pid))
    if not h:
        return False
    try:
        return bool(k32.TerminateProcess(h, 0))
    finally:
        k32.CloseHandle(h)


def _prepare_brain_port(preferred_port: int) -> int:
    """Stop orphaned Freefall/Freedive brain on `preferred_port`, or move to next free port if a foreign app holds it."""
    for offset in range(11):
        cand = preferred_port + offset
        if not port_open("127.0.0.1", cand):
            return cand
        pid = _listening_pid_on_port(cand)
        if not pid or pid == os.getpid():
            continue
        cmdline = _process_command_line(pid).lower()
        if "freefall.cli" in cmdline or "freedive_serve.py" in cmdline:
            log_err(f"Replacing existing Freefall brain (pid={pid}) on 127.0.0.1:{cand} for v0.3.0 owner handshake")
            if _terminate_pid(pid):
                deadline = time.monotonic() + 3.0
                while time.monotonic() < deadline and port_open("127.0.0.1", cand):
                    time.sleep(0.1)
                try:
                    Path(socket_path(cand)).unlink(missing_ok=True)
                except OSError:
                    pass
                if not port_open("127.0.0.1", cand):
                    return cand
        elif offset == 0:
            log_err(f"Port 127.0.0.1:{cand} is held by another program (pid={pid}); trying next free port")
    return preferred_port


def start_bundled_brain(preferred_port: int) -> tuple[subprocess.Popen, int, str]:
    port = _prepare_brain_port(preferred_port)
    owner_token = secrets.token_hex(32)
    env = dict(os.environ)
    env["FREEFALL_EXIT_WITH_APP"] = "1"
    env["FREEFALL_OWNER_TOKEN"] = owner_token
    creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
    cmd = [sys.executable, "-B", str(SERVE_SCRIPT), "--host", "127.0.0.1", "--port", str(port)]
    proc = subprocess.Popen(
        cmd,
        stdin=subprocess.PIPE,
        stdout=subprocess.DEVNULL,
        stderr=sys.stderr,
        env=env,
        creationflags=creationflags,
    )
    ctrl_file = Path(socket_path(port))
    deadline = time.monotonic() + 25.0
    while time.monotonic() < deadline:
        if proc.poll() is not None:
            raise RuntimeError(f"freedive_serve.py exited early with code {proc.returncode}")
        if port_open("127.0.0.1", port) and ctrl_file.is_file():
            try:
                ACTIVE_PORT_FILE.parent.mkdir(parents=True, exist_ok=True)
                ACTIVE_PORT_FILE.write_text(str(port), encoding="utf-8")
            except OSError:
                pass
            return proc, port, owner_token
        time.sleep(0.12)
    proc.terminate()
    raise RuntimeError(f"freedive_serve.py did not listen on 127.0.0.1:{port} within 25s")


async def control_call(port: int, op: str, **kwargs: Any) -> Any:
    path = Path(socket_path(port))
    if not path.is_file():
        raise RuntimeError("control endpoint file not ready")
    endpoint = json.loads(path.read_text(encoding="utf-8"))
    ctrl_port, token = int(endpoint["port"]), str(endpoint["token"])
    reader, writer = await asyncio.wait_for(asyncio.open_connection("127.0.0.1", ctrl_port), 4.0)
    try:
        req = {"op": op, "token": token, **kwargs}
        writer.write(json.dumps(req).encode("utf-8") + b"\n")
        await writer.drain()
        raw = await asyncio.wait_for(reader.readline(), 5.0)
        resp = json.loads(raw.decode("utf-8"))
    finally:
        writer.close()
    if "error" in resp:
        raise RuntimeError(str(resp["error"]))
    return resp.get("value")


# ------------------------------------------------ Bezier & Flight Choreography
def flight_duration(x1: float, y1: float, x2: float, y2: float) -> float:
    """Snappy macOS Skydive-class Bezier glide duration (120ms..260ms)."""
    dist = math.hypot(x2 - x1, y2 - y1)
    return min(max(dist / 3100.0, 0.12), 0.26)


def fast_smooth_ease(u: float) -> float:
    """Exact match to `Engine.fastSmoothEase(u)` in `app/physics.js`."""
    t = max(0.0, min(1.0, float(u)))
    if t >= 0.999:
        return 1.0
    raw = 1.0 - ((1.0 - t) ** 3.15) * (1.0 + 2.15 * t)
    return max(0.0, min(1.0, raw))


def bezier_control_point(x0: float, y0: float, x1: float, y1: float) -> tuple[float, float]:
    """Quadratic Bezier hydro-lift control point matching `planFlight()` in `app/overlay.js`."""
    dx = x1 - x0
    dy = y1 - y0
    dist = max(1.0, math.hypot(dx, dy))
    mid_x = (x0 + x1) * 0.5
    mid_y = (y0 + y1) * 0.5
    nx = -dy / dist
    ny = dx / dist
    if ny > 0.0 or (ny == 0.0 and nx > 0.0):
        nx = -nx
        ny = -ny
    lift = min(dist * 0.16, 72.0)
    return mid_x + nx * lift, mid_y + ny * lift


def bezier_point(
    x0: float, y0: float, cx: float, cy: float, x1: float, y1: float, u: float
) -> tuple[float, float]:
    e = fast_smooth_ease(u)
    om = 1.0 - e
    px = om * om * x0 + 2.0 * om * e * cx + e * e * x1
    py = om * om * y0 + 2.0 * om * e * cy + e * e * y1
    return px, py


def bezier_arc_points(x0: float, y0: float, x1: float, y1: float, steps: int = 50) -> list[tuple[float, float]]:
    """Precompute `steps` eased points along the quadratic Bezier flight arc."""
    n = max(2, int(steps))
    cx, cy = bezier_control_point(x0, y0, x1, y1)
    return [bezier_point(x0, y0, cx, cy, x1, y1, i / n) for i in range(1, n + 1)]


# --------------------------------------------------------- Coordinate Scaling
def scale_draw_args(verb: str, args: dict[str, Any], mapping: Mapping) -> dict[str, Any]:
    out = dict(args)
    if "x" in out and "y" in out:
        gx, gy = mapping.to_global(float(out["x"]), float(out["y"]))
        out["x"], out["y"] = round(gx, 1), round(gy, 1)
    if "x1" in out and "y1" in out:
        gx1, gy1 = mapping.to_global(float(out["x1"]), float(out["y1"]))
        out["x1"], out["y1"] = round(gx1, 1), round(gy1, 1)
    if "x2" in out and "y2" in out:
        gx2, gy2 = mapping.to_global(float(out["x2"]), float(out["y2"]))
        out["x2"], out["y2"] = round(gx2, 1), round(gy2, 1)
    if "w" in out and "h" in out:
        dw, dh = mapping.scale_delta(float(out["w"]), float(out["h"]))
        out["w"], out["h"] = round(dw, 1), round(dh, 1)
    if "r" in out:
        drx, dry = mapping.scale_delta(float(out["r"]), float(out["r"]))
        out["r"] = round((abs(drx) + abs(dry)) * 0.5, 1)
    if "pts" in out and isinstance(out["pts"], list):
        out["pts"] = [list(mapping.to_global(float(px), float(py))) for px, py in out["pts"]]
    if "moves" in out and isinstance(out["moves"], list):
        out["moves"] = [
            [round(dx, 1), round(dy, 1)]
            for dx, dy in (mapping.scale_delta(float(mx), float(my)) for mx, my in out["moves"])
        ]
    return out


def scale_rect_to_frame(
    gx: float, gy: float, gw: float, gh: float, mapping: Mapping
) -> tuple[int, int, int, int] | None:
    """Convert a physical screen rectangle `(gx, gy, gw, gh)` to `frame` pixel `[x, y, w, h]`."""
    if mapping.width_pt <= 0 or mapping.height_pt <= 0 or gw <= 0 or gh <= 0:
        return None
    sx = mapping.shot_w / mapping.width_pt
    sy = mapping.shot_h / mapping.height_pt
    x1 = (gx - mapping.origin_x) * sx
    y1 = (gy - mapping.origin_y) * sy
    x2 = (gx + gw - mapping.origin_x) * sx
    y2 = (gy + gh - mapping.origin_y) * sy
    cx1 = max(0, min(mapping.shot_w, int(round(x1))))
    cy1 = max(0, min(mapping.shot_h, int(round(y1))))
    cx2 = max(0, min(mapping.shot_w, int(round(x2))))
    cy2 = max(0, min(mapping.shot_h, int(round(y2))))
    if cx2 <= cx1 or cy2 <= cy1:
        return None
    return cx1, cy1, cx2 - cx1, cy2 - cy1


_AX_QUERY_ROLE_MAP = {
    "button": "AXButton",
    "axbutton": "AXButton",
    "edit": "AXTextField",
    "field": "AXTextField",
    "document": "AXTextArea",
    "textfield": "AXTextField",
    "axtextfield": "AXTextField",
    "axtextarea": "AXTextArea",
    "combobox": "AXComboBox",
    "axcombobox": "AXComboBox",
    "checkbox": "AXCheckBox",
    "axcheckbox": "AXCheckBox",
    "radiobutton": "AXRadioButton",
    "axradiobutton": "AXRadioButton",
    "hyperlink": "AXLink",
    "link": "AXLink",
    "axlink": "AXLink",
    "menuitem": "AXMenuItem",
    "axmenuitem": "AXMenuItem",
    "tabitem": "AXTab",
    "tab": "AXTab",
    "axtab": "AXTab",
    "listitem": "AXRow",
    "axrow": "AXRow",
    "axcell": "AXCell",
    "text": "AXStaticText",
    "static": "AXStaticText",
    "axstatictext": "AXStaticText",
}


def normalize_ax_query_role(role: str) -> str:
    clean = str(role or "").strip()
    if not clean:
        return "AXGroup"
    mapped = _AX_QUERY_ROLE_MAP.get(clean.lower())
    if mapped:
        return mapped
    return clean if clean.startswith("AX") else f"AX{clean}"


# ----------------------------------------- Win32 Non-Cursor Fallbacks & Open
class _GUITHREADINFO(ctypes.Structure):
    _fields_ = [
        ("cbSize", wintypes.DWORD),
        ("flags", wintypes.DWORD),
        ("hwndActive", wintypes.HWND),
        ("hwndFocus", wintypes.HWND),
        ("hwndCapture", wintypes.HWND),
        ("hwndMenuOwner", wintypes.HWND),
        ("hwndMoveSize", wintypes.HWND),
        ("hwndCaret", wintypes.HWND),
        ("rcCaret", wintypes.RECT),
    ]


_U32 = None
_K32 = None


def _win32_apis() -> tuple[Any, Any]:
    global _U32, _K32
    if _U32 is not None and _K32 is not None:
        return _U32, _K32
    ensure_dpi_aware()
    u32 = ctypes.WinDLL("user32", use_last_error=True)
    k32 = ctypes.WinDLL("kernel32", use_last_error=True)

    u32.WindowFromPoint.argtypes = [wintypes.POINT]
    u32.WindowFromPoint.restype = wintypes.HWND
    u32.ChildWindowFromPointEx.argtypes = [wintypes.HWND, wintypes.POINT, wintypes.UINT]
    u32.ChildWindowFromPointEx.restype = wintypes.HWND
    u32.ScreenToClient.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.POINT)]
    u32.ScreenToClient.restype = wintypes.BOOL
    u32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
    u32.PostMessageW.restype = wintypes.BOOL
    u32.GetForegroundWindow.argtypes = []
    u32.GetForegroundWindow.restype = wintypes.HWND
    u32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
    u32.GetWindowThreadProcessId.restype = wintypes.DWORD
    u32.GetGUIThreadInfo.argtypes = [wintypes.DWORD, ctypes.POINTER(_GUITHREADINFO)]
    u32.GetGUIThreadInfo.restype = wintypes.BOOL
    u32.GetWindowTextLengthW.argtypes = [wintypes.HWND]
    u32.GetWindowTextLengthW.restype = ctypes.c_int
    u32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
    u32.GetWindowTextW.restype = ctypes.c_int
    u32.RealGetWindowClassW.argtypes = [wintypes.HWND, wintypes.LPWSTR, wintypes.UINT]
    u32.RealGetWindowClassW.restype = wintypes.UINT
    u32.GetWindowRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
    u32.GetWindowRect.restype = wintypes.BOOL
    u32.IsWindowVisible.argtypes = [wintypes.HWND]
    u32.IsWindowVisible.restype = wintypes.BOOL
    u32.IsIconic.argtypes = [wintypes.HWND]
    u32.IsIconic.restype = wintypes.BOOL
    u32.ShowWindow.argtypes = [wintypes.HWND, ctypes.c_int]
    u32.ShowWindow.restype = wintypes.BOOL
    u32.SetForegroundWindow.argtypes = [wintypes.HWND]
    u32.SetForegroundWindow.restype = wintypes.BOOL
    u32.IsWindowEnabled.argtypes = [wintypes.HWND]
    u32.IsWindowEnabled.restype = wintypes.BOOL
    u32.EnumWindows.argtypes = [ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM), wintypes.LPARAM]
    u32.EnumWindows.restype = wintypes.BOOL
    u32.EnumChildWindows.argtypes = [
        wintypes.HWND,
        ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM),
        wintypes.LPARAM,
    ]
    u32.EnumChildWindows.restype = wintypes.BOOL

    k32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    k32.OpenProcess.restype = wintypes.HANDLE
    k32.QueryFullProcessImageNameW.argtypes = [
        wintypes.HANDLE,
        wintypes.DWORD,
        wintypes.LPWSTR,
        ctypes.POINTER(wintypes.DWORD),
    ]
    k32.QueryFullProcessImageNameW.restype = wintypes.BOOL
    k32.CloseHandle.argtypes = [wintypes.HANDLE]
    k32.CloseHandle.restype = wintypes.BOOL

    _U32, _K32 = u32, k32
    return u32, k32


def _hwnd_title(u32: Any, hwnd: int) -> str:
    length = int(u32.GetWindowTextLengthW(hwnd))
    if length <= 0:
        return ""
    cap = min(length + 2, 512)
    buf = ctypes.create_unicode_buffer(cap)
    n = int(u32.GetWindowTextW(hwnd, buf, cap))
    return buf.value[:n].strip() if n > 0 else ""


def _hwnd_class(u32: Any, hwnd: int) -> str:
    buf = ctypes.create_unicode_buffer(256)
    n = int(u32.RealGetWindowClassW(hwnd, buf, 256))
    return buf.value[:n].strip() if n > 0 else ""


def _hwnd_proc_info(u32: Any, k32: Any, hwnd: int) -> tuple[int, str, str]:
    pid = wintypes.DWORD(0)
    u32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    if not pid.value:
        return 0, "", ""
    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    h = k32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid.value)
    if not h:
        return int(pid.value), "", ""
    try:
        size = wintypes.DWORD(512)
        buf = ctypes.create_unicode_buffer(512)
        if k32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(size)):
            full_path = buf.value[: size.value]
            return int(pid.value), Path(full_path).stem, full_path
        return int(pid.value), "", ""
    finally:
        k32.CloseHandle(h)


def _is_freedive_own_process(proc_name: str, full_path: str) -> bool:
    plow = proc_name.lower()
    if plow in ("freedive", "freedivevoicesync", "freediveuia"):
        return True
    if full_path:
        try:
            norm_full = os.path.normcase(os.path.abspath(full_path))
            norm_root = os.path.normcase(os.path.abspath(str(ROOT_DIR))) + os.sep
            if norm_full.startswith(norm_root):
                return True
        except OSError:
            pass
    return False


def _pack_lparam_xy(x: int, y: int) -> int:
    return ((int(y) & 0xFFFF) << 16) | (int(x) & 0xFFFF)


def _deepest_hwnd_at(u32: Any, gx: int, gy: int) -> int:
    hwnd = u32.WindowFromPoint(wintypes.POINT(gx, gy))
    if not hwnd:
        return 0
    CWP_SKIPINVISIBLE = 0x0001
    CWP_SKIPDISABLED = 0x0002
    CWP_SKIPTRANSPARENT = 0x0004
    flags = CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT
    seen: set[int] = set()
    cur = hwnd
    while cur and int(cur) not in seen:
        seen.add(int(cur))
        pt = wintypes.POINT(gx, gy)
        if not u32.ScreenToClient(cur, ctypes.byref(pt)):
            break
        child = u32.ChildWindowFromPointEx(cur, pt, flags)
        if not child or child == cur:
            break
        cur = child
    return int(cur)


def _fallback_bg_click(gx: int, gy: int, button: str = "left", count: int = 1) -> str | None:
    u32, _ = _win32_apis()
    hwnd = _deepest_hwnd_at(u32, gx, gy)
    if not hwnd:
        return "no_target_app"
    pt = wintypes.POINT(gx, gy)
    u32.ScreenToClient(hwnd, ctypes.byref(pt))
    lp = _pack_lparam_xy(pt.x, pt.y)

    WM_LBUTTONDOWN, WM_LBUTTONUP, WM_LBUTTONDBLCLK = 0x0201, 0x0202, 0x0203
    WM_RBUTTONDOWN, WM_RBUTTONUP = 0x0204, 0x0205
    WM_MBUTTONDOWN, WM_MBUTTONUP = 0x0207, 0x0208
    MK_LBUTTON, MK_RBUTTON, MK_MBUTTON = 0x0001, 0x0002, 0x0010

    btn = button.lower()
    if btn == "right":
        down_msg, up_msg, mk = WM_RBUTTONDOWN, WM_RBUTTONUP, MK_RBUTTON
    elif btn == "middle":
        down_msg, up_msg, mk = WM_MBUTTONDOWN, WM_MBUTTONUP, MK_MBUTTON
    else:
        down_msg, up_msg, mk = WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON

    for idx in range(max(1, count)):
        msg = WM_LBUTTONDBLCLK if (btn == "left" and idx == 1 and count >= 2) else down_msg
        u32.PostMessageW(hwnd, msg, mk, lp)
        u32.PostMessageW(hwnd, up_msg, 0, lp)
    return None


def _fallback_bg_type(text: str, target_xy: tuple[int, int] | None = None) -> str | None:
    u32, _ = _win32_apis()
    hwnd = 0
    if target_xy is not None:
        hwnd = _deepest_hwnd_at(u32, target_xy[0], target_xy[1])
    if not hwnd:
        fg = u32.GetForegroundWindow()
        if fg:
            tid = u32.GetWindowThreadProcessId(fg, None)
            gti = _GUITHREADINFO()
            gti.cbSize = ctypes.sizeof(_GUITHREADINFO)
            if tid and u32.GetGUIThreadInfo(tid, ctypes.byref(gti)) and gti.hwndFocus:
                hwnd = int(gti.hwndFocus)
            else:
                hwnd = int(fg)
    if not hwnd:
        return "no_target_app"

    WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x0100, 0x0101, 0x0102
    VK_RETURN = 0x0D
    for ch in text:
        if ch == "\r":
            continue
        if ch == "\n":
            u32.PostMessageW(hwnd, WM_KEYDOWN, VK_RETURN, 0x001C0001)
            u32.PostMessageW(hwnd, WM_KEYUP, VK_RETURN, 0xC01C0001)
        else:
            units = ch.encode("utf-16-le")
            for i in range(0, len(units), 2):
                cu = units[i] | (units[i + 1] << 8)
                u32.PostMessageW(hwnd, WM_CHAR, cu, 1)
    return None


def _fallback_bg_scroll(gx: int, gy: int, dx_px: int, dy_px: int) -> str | None:
    u32, _ = _win32_apis()
    hwnd = _deepest_hwnd_at(u32, gx, gy)
    if not hwnd:
        return "no_target_app"
    WM_MOUSEWHEEL = 0x020A
    WM_MOUSEHWHEEL = 0x020E
    WHEEL_DELTA = 120
    lp = _pack_lparam_xy(gx, gy)
    if dy_px:
        lines_y = -round(dy_px / 40.0) or (-1 if dy_px > 0 else 1)
        wp = ((lines_y * WHEEL_DELTA) & 0xFFFF) << 16
        u32.PostMessageW(hwnd, WM_MOUSEWHEEL, wp, lp)
    if dx_px:
        lines_x = round(dx_px / 40.0) or (1 if dx_px > 0 else -1)
        wp = ((lines_x * WHEEL_DELTA) & 0xFFFF) << 16
        u32.PostMessageW(hwnd, WM_MOUSEHWHEEL, wp, lp)
    return None


def _fallback_bg_drag(x1: int, y1: int, x2: int, y2: int) -> str | None:
    u32, _ = _win32_apis()
    hwnd = _deepest_hwnd_at(u32, x1, y1)
    if not hwnd:
        return "no_target_app"
    WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x0200, 0x0201, 0x0202
    MK_LBUTTON = 0x0001
    p1 = wintypes.POINT(x1, y1)
    p2 = wintypes.POINT(x2, y2)
    u32.ScreenToClient(hwnd, ctypes.byref(p1))
    u32.ScreenToClient(hwnd, ctypes.byref(p2))
    u32.PostMessageW(hwnd, WM_LBUTTONDOWN, MK_LBUTTON, _pack_lparam_xy(p1.x, p1.y))
    steps = 6
    for i in range(1, steps + 1):
        ix = round(p1.x + (p2.x - p1.x) * i / steps)
        iy = round(p1.y + (p2.y - p1.y) * i / steps)
        u32.PostMessageW(hwnd, WM_MOUSEMOVE, MK_LBUTTON, _pack_lparam_xy(ix, iy))
    u32.PostMessageW(hwnd, WM_LBUTTONUP, 0, _pack_lparam_xy(p2.x, p2.y))
    return None


def _win32_role_from_class(cls_low: str) -> str:
    if not cls_low:
        return ""
    if "richedit" in cls_low or "textbox" in cls_low or "edit" in cls_low or "scintilla" in cls_low:
        return "field"
    if "combobox" in cls_low:
        return "combobox"
    if "button" in cls_low:
        return "button"
    if "syslink" in cls_low:
        return "link"
    if "systabcontrol" in cls_low:
        return "tab"
    if "listbox" in cls_low or "syslistview" in cls_low:
        return "listitem"
    return ""


def _fallback_focus_at_point(gx: int, gy: int, after_cmd: str) -> dict[str, Any] | None:
    u32, k32 = _win32_apis()
    hwnd = _deepest_hwnd_at(u32, gx, gy)
    if not hwnd:
        return None
    _, pname, full_path = _hwnd_proc_info(u32, k32, hwnd)
    if _is_freedive_own_process(pname, full_path):
        return None
    role = _win32_role_from_class(_hwnd_class(u32, hwnd).lower())
    if not role:
        return None
    out: dict[str, Any] = {"role": role}
    title = _hwnd_title(u32, hwnd)
    if title:
        out["title"] = title[:200]
    fg = u32.GetForegroundWindow()
    ctx = _hwnd_title(u32, fg) if fg else ""
    if ctx:
        out["context"] = ctx[:200]
    if after_cmd:
        out["after_cmd"] = after_cmd
    return out


def _fallback_state(after_cmd: str) -> dict[str, Any]:
    u32, k32 = _win32_apis()
    fg = u32.GetForegroundWindow()
    if not fg:
        return {}
    title = _hwnd_title(u32, fg)
    _, proc_name, full_path = _hwnd_proc_info(u32, k32, fg)
    if _is_freedive_own_process(proc_name, full_path):
        return {}
    frontmost = proc_name or title
    out: dict[str, Any] = {}
    if frontmost:
        out["frontmost_app"] = frontmost
    tid = u32.GetWindowThreadProcessId(fg, None)
    gti = _GUITHREADINFO()
    gti.cbSize = ctypes.sizeof(_GUITHREADINFO)
    focus_hwnd = int(gti.hwndFocus) if (tid and u32.GetGUIThreadInfo(tid, ctypes.byref(gti)) and gti.hwndFocus) else int(fg)
    role = _win32_role_from_class(_hwnd_class(u32, focus_hwnd).lower())
    if not role:
        # Check visible editable child HWND inside Win11 composite apps (bounded to <=64 children so huge Qt/Electron windows never stall)
        found_child = 0
        visited_children = 0

        @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
        def _find_edit_cb(ch: int, _lp: int) -> bool:
            nonlocal found_child, role, visited_children
            visited_children += 1
            if visited_children > 64:
                return False
            if not u32.IsWindowVisible(ch) or not u32.IsWindowEnabled(ch):
                return True
            r = _win32_role_from_class(_hwnd_class(u32, ch).lower())
            if r in ("field", "combobox"):
                found_child = int(ch)
                role = r
                return False
            return True

        try:
            u32.EnumChildWindows(fg, _find_edit_cb, 0)
        except Exception:
            pass
        if found_child:
            focus_hwnd = found_child

    if role:
        ax_focus: dict[str, Any] = {"role": role}
        ftitle = _hwnd_title(u32, focus_hwnd)
        if ftitle:
            ax_focus["title"] = ftitle
        if title:
            ax_focus["context"] = title
        if after_cmd:
            ax_focus["after_cmd"] = after_cmd
        out["ax_focus"] = ax_focus
    return out


def _switch_existing_window(query: str) -> bool:
    u32, k32 = _win32_apis()
    q = query.strip().lower().removesuffix(".exe")
    if not q:
        return False
    proc_hints = {
        "notepad": ("notepad",),
        "calculator": ("calculatorapp", "calc"),
        "calc": ("calculatorapp", "calc"),
        "chrome": ("chrome",),
        "google chrome": ("chrome",),
        "edge": ("msedge",),
        "microsoft edge": ("msedge",),
        "explorer": ("explorer",),
        "file explorer": ("explorer",),
        "code": ("code",),
        "vscode": ("code",),
        "visual studio code": ("code",),
        "terminal": ("windowsterminal", "wt"),
        "windows terminal": ("windowsterminal", "wt"),
        "paint": ("mspaint",),
        "spotify": ("spotify",),
        "telegram": ("telegram",),
        "discord": ("discord",),
        "whatsapp": ("whatsapp",),
    }.get(q, (q,))

    matched_hwnd = 0
    own_pid = os.getpid()

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def _enum_cb(hwnd: int, _lparam: int) -> bool:
        nonlocal matched_hwnd
        if not u32.IsWindowVisible(hwnd):
            return True
        title = _hwnd_title(u32, hwnd)
        if not title:
            return True
        pid, pname, full_path = _hwnd_proc_info(u32, k32, hwnd)
        plow = pname.lower()
        if pid == own_pid or _is_freedive_own_process(pname, full_path):
            return True
        tlow = title.lower()
        if any(h == plow or h in tlow for h in proc_hints):
            matched_hwnd = int(hwnd)
            return False
        return True

    u32.EnumWindows(_enum_cb, 0)
    if not matched_hwnd:
        return False
    SW_RESTORE = 9
    if u32.IsIconic(matched_hwnd):
        u32.ShowWindow(matched_hwnd, SW_RESTORE)
    u32.SetForegroundWindow(matched_hwnd)
    return True


def _lookup_app_paths(exe_name: str) -> str | None:
    candidates = [exe_name] if exe_name.lower().endswith(".exe") else [f"{exe_name}.exe", exe_name]
    for root in (winreg.HKEY_CURRENT_USER, winreg.HKEY_LOCAL_MACHINE):
        for cand in candidates:
            subkey = rf"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{cand}"
            try:
                with winreg.OpenKey(root, subkey) as key:
                    val, _ = winreg.QueryValueEx(key, "")
                    if isinstance(val, str) and val.strip() and Path(val.strip('"')).exists():
                        return val.strip('"')
            except OSError:
                continue
    return None


def _lookup_start_menu_shortcut(query: str) -> str | None:
    q = query.strip().lower()
    roots = [
        Path(os.environ.get("APPDATA", "")) / r"Microsoft\Windows\Start Menu\Programs",
        Path(os.environ.get("PROGRAMDATA", r"C:\ProgramData")) / r"Microsoft\Windows\Start Menu\Programs",
    ]
    partial: str | None = None
    for root in roots:
        if not root.is_dir():
            continue
        try:
            for lnk in root.rglob("*.lnk"):
                stem = lnk.stem.lower()
                if stem == q:
                    return str(lnk)
                if partial is None and q in stem:
                    partial = str(lnk)
        except OSError:
            continue
    return partial


def mask_jpeg_secure_rects(
    jpeg_bytes: bytes,
    secure_rects: list[tuple[int, int, int, int]],
    mapping: Mapping,
    jpeg_quality: int = 80,
) -> bytes:
    """Black out visible `IsPassword` rectangles in `jpeg_bytes` before frame leaves the client."""
    if not secure_rects:
        return jpeg_bytes
    boxes: list[tuple[int, int, int, int]] = []
    for gx, gy, gw, gh in secure_rects:
        sr = scale_rect_to_frame(float(gx), float(gy), float(gw), float(gh), mapping)
        if sr is not None:
            x, y, w, h = sr
            boxes.append(
                (
                    max(0, x - 4),
                    max(0, y - 4),
                    min(mapping.shot_w, x + w + 4),
                    min(mapping.shot_h, y + h + 4),
                )
            )
    if not boxes:
        return jpeg_bytes
    try:
        with Image.open(BytesIO(jpeg_bytes)) as im:
            rgb = im.convert("RGB")
            painter = ImageDraw.Draw(rgb)
            for x1, y1, x2, y2 in boxes:
                painter.rectangle([x1, y1, x2, y2], fill=(0, 0, 0))
            buf = BytesIO()
            rgb.save(buf, format="JPEG", quality=max(50, min(95, int(jpeg_quality))))
            return buf.getvalue()
    except Exception:
        return jpeg_bytes


def open_windows_app(name: str) -> str | None:
    target = name.strip()
    if not target:
        return "open_not_found"

    low = target.lower()
    # Validate explicit URI schemes & spoken web addresses via Freefall v0.3.0 open_links rules
    if low not in ("settings", "windows settings", "ms-settings:"):
        if _ff_link_error is not None:
            scheme_err = _ff_link_error(target)
            if scheme_err is not None:
                return scheme_err
        if _ff_instant_link is not None:
            maybe_url = _ff_instant_link(target)
            if maybe_url is not None:
                url_err = _ff_link_error(maybe_url) if _ff_link_error is not None else None
                if url_err is not None:
                    return url_err
                try:
                    os.startfile(maybe_url)  # type: ignore[attr-defined]
                    return None
                except OSError:
                    return "open_invalid_url"
    folder_aliases = {
        "downloads": Path.home() / "Downloads",
        "documents": Path.home() / "Documents",
        "desktop": Path.home() / "Desktop",
        "pictures": Path.home() / "Pictures",
    }
    if low in folder_aliases:
        try:
            os.startfile(str(folder_aliases[low]))  # type: ignore[attr-defined]
            return None
        except OSError:
            return "open_not_found"

    expanded = Path(os.path.expandvars(os.path.expanduser(target)))
    if expanded.exists():
        try:
            os.startfile(str(expanded))  # type: ignore[attr-defined]
            return None
        except OSError:
            return "open_not_found"

    if _switch_existing_window(target):
        return None

    aliases = {
        "notepad": "notepad.exe",
        "calculator": "calc.exe",
        "calc": "calc.exe",
        "explorer": "explorer.exe",
        "file explorer": "explorer.exe",
        "files": "explorer.exe",
        "cmd": "cmd.exe",
        "command prompt": "cmd.exe",
        "powershell": "powershell.exe",
        "terminal": "wt.exe",
        "windows terminal": "wt.exe",
        "wt": "wt.exe",
        "paint": "mspaint.exe",
        "mspaint": "mspaint.exe",
        "settings": "ms-settings:",
        "task manager": "taskmgr.exe",
        "taskmgr": "taskmgr.exe",
        "chrome": "chrome.exe",
        "google chrome": "chrome.exe",
        "edge": "msedge.exe",
        "microsoft edge": "msedge.exe",
        "code": "code",
        "vscode": "code",
        "visual studio code": "code",
    }
    resolved = aliases.get(low, target)
    resolved = _lookup_app_paths(resolved) or shutil.which(resolved) or _lookup_start_menu_shortcut(target) or resolved

    try:
        os.startfile(resolved)  # type: ignore[attr-defined]
        return None
    except OSError:
        try:
            creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
            res = subprocess.run(
                ["powershell.exe", "-NoProfile", "-Command", f"Start-Process -FilePath {json.dumps(resolved)}"],
                capture_output=True,
                text=True,
                timeout=4.0,
                creationflags=creationflags,
            )
            return None if res.returncode == 0 else "open_not_found"
        except Exception:
            return "open_not_found"


def _set_clipboard_png_fallback(png_b64: str) -> str | None:
    """STA PowerShell fallback for setting a PNG on Windows clipboard if FreediveUia.exe is absent."""
    ps_script = (
        "Add-Type -AssemblyName System.Windows.Forms, System.Drawing; "
        "$b64 = [Console]::In.ReadToEnd().Trim(); "
        "$bytes = [Convert]::FromBase64String($b64); "
        "$ms = New-Object System.IO.MemoryStream(,$bytes); "
        "$img = [System.Drawing.Image]::FromStream($ms); "
        "[System.Windows.Forms.Clipboard]::SetImage($img); "
        "$img.Dispose(); $ms.Dispose()"
    )
    creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
    try:
        res = subprocess.run(
            ["powershell.exe", "-NoProfile", "-STA", "-Command", ps_script],
            input=png_b64,
            capture_output=True,
            text=True,
            timeout=5.0,
            creationflags=creationflags,
        )
        return None if res.returncode == 0 else "clipboard_failed"
    except Exception as exc:
        log_err(f"Clipboard fallback error: {exc}")
        return "clipboard_failed"


# --------------------------------------------------- FreediveUia.exe JSON IPC
class FreediveUiaClient:
    """Persistent async JSON-lines IPC client for `bin\\FreediveUia.exe`."""

    def __init__(self, exe_path: Path = UIA_EXE) -> None:
        self.exe_path = exe_path
        self.proc: asyncio.subprocess.Process | None = None
        self._start_lock = asyncio.Lock()
        self._req_lock = asyncio.Lock()
        self._pending: dict[str, asyncio.Future[dict[str, Any]]] = {}
        self._reader_task: asyncio.Task[None] | None = None
        self._stderr_task: asyncio.Task[None] | None = None
        self._seq = 0
        self._mtime_ns: int | None = None

    async def ensure_started(self) -> bool:
        if not self.exe_path.is_file():
            return False
        async with self._start_lock:
            try:
                cur_mtime = self.exe_path.stat().st_mtime_ns
            except OSError:
                return False
            if self.proc is not None and self.proc.returncode is None:
                if self._mtime_ns == cur_mtime:
                    return True
                await self._stop_unlocked()

            creationflags = getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
            try:
                self.proc = await asyncio.create_subprocess_exec(
                    str(self.exe_path),
                    stdin=asyncio.subprocess.PIPE,
                    stdout=asyncio.subprocess.PIPE,
                    stderr=asyncio.subprocess.PIPE,
                    creationflags=creationflags,
                    limit=4 << 20,
                )
                self._mtime_ns = cur_mtime
                self._reader_task = asyncio.create_task(self._read_stdout(self.proc))
                self._stderr_task = asyncio.create_task(self._drain_stderr(self.proc))
                return True
            except Exception as exc:
                log_err(f"Failed to start FreediveUia.exe: {exc}")
                self.proc = None
                return False

    async def _read_stdout(self, proc: asyncio.subprocess.Process) -> None:
        assert proc.stdout is not None
        try:
            while True:
                raw = await proc.stdout.readline()
                if not raw:
                    break
                line = raw.decode("utf-8", errors="replace").strip()
                if not line or not line.startswith("{"):
                    continue
                try:
                    msg = json.loads(line)
                except ValueError:
                    continue
                req_id = str(msg.get("id", ""))
                fut = self._pending.pop(req_id, None)
                if fut is not None and not fut.done():
                    fut.set_result(msg)
        except Exception as exc:
            log_err(f"FreediveUia stdout reader ended: {exc}")
        finally:
            for fut in list(self._pending.values()):
                if not fut.done():
                    fut.cancel()
            self._pending.clear()

    async def _drain_stderr(self, proc: asyncio.subprocess.Process) -> None:
        assert proc.stderr is not None
        try:
            while True:
                raw = await proc.stderr.readline()
                if not raw:
                    break
                text = raw.decode("utf-8", errors="replace").strip()
                if text:
                    log_err(f"[FreediveUia] {text}")
        except Exception:
            pass

    async def request(
        self,
        op: str,
        timeout: float = 3.2,
        *,
        lock_timeout: float | None = None,
        **params: Any,
    ) -> dict[str, Any] | None:
        if not await self.ensure_started():
            return None
        if lock_timeout is not None:
            try:
                await asyncio.wait_for(self._req_lock.acquire(), lock_timeout)
            except TimeoutError:
                return None
        else:
            await self._req_lock.acquire()
        try:
            proc = self.proc
            if proc is None or proc.stdin is None or proc.returncode is not None:
                if not await self.ensure_started():
                    return None
                proc = self.proc
                if proc is None or proc.stdin is None or proc.returncode is not None:
                    return None
            self._seq += 1
            req_id = f"uia_{self._seq}"
            payload = {"id": req_id, "op": op, **params}
            fut: asyncio.Future[dict[str, Any]] = asyncio.get_running_loop().create_future()
            self._pending[req_id] = fut
            try:
                data = (json.dumps(payload, ensure_ascii=False) + "\n").encode("utf-8")
                proc.stdin.write(data)
                await proc.stdin.drain()
                return await asyncio.wait_for(fut, timeout)
            except Exception as exc:
                log_err(f"FreediveUia op={op!r} failed: {type(exc).__name__}: {exc}")
                return None
            finally:
                self._pending.pop(req_id, None)
        finally:
            self._req_lock.release()

    async def _stop_unlocked(self) -> None:
        proc, self.proc = self.proc, None
        for task in (self._reader_task, self._stderr_task):
            if task is not None:
                task.cancel()
        self._reader_task = None
        self._stderr_task = None
        if proc is not None:
            try:
                if proc.stdin is not None:
                    proc.stdin.close()
                if proc.returncode is None:
                    proc.terminate()
                    try:
                        await asyncio.wait_for(proc.wait(), 1.0)
                    except TimeoutError:
                        proc.kill()
            except Exception:
                pass

    async def close(self) -> None:
        async with self._start_lock:
            await self._stop_unlocked()


# --------------------------------------------------------- Session Bridge
class SkydiveSessionBridge:
    def __init__(self, port: int = DEFAULT_PORT, mode: str = "background") -> None:
        self.port = port
        self.ws_url = f"ws://127.0.0.1:{self.port}/v1/session"
        self.cfg = load_config()
        self.clock = SessionClock()
        self.ring = FrameRing(self.cfg.ring_size)
        self.killswitch = KillSwitch()
        self.live_backend = make_input_backend(True)
        self.dry_backend = make_input_backend(False)
        self.live_executor = Executor(self.live_backend, self.clock, self.killswitch, live=True)
        self.dry_executor = Executor(self.dry_backend, self.clock, self.killswitch, live=False)
        self.uia = FreediveUiaClient()
        self.ws: Any = None
        self.mode = mode if mode in VALID_MODES else "background"
        self.running = True
        self.last_tip: tuple[float, float] = cursor_position()
        self.last_cmd_id: str = ""
        self.last_bg_target: tuple[int, int] | None = None
        self.active_cmd_ids: list[str] = []
        self.secure_rects: list[tuple[int, int, int, int]] = []
        self.last_ax_elements: list[dict[str, Any]] = []
        self._ax_table_seq: int = 0
        self.element_tables: dict[str, _BridgeElementTable] = {}
        self.latest_table_id: str = ""
        self.mouse_takeover_yield: bool = True
        self._actively_driving_cursor: bool = False
        self._last_synthetic_xy: tuple[float, float] | None = None
        self._human_move_window_t: float = 0.0
        self._human_move_accum_px: float = 0.0
        self._last_human_sample_xy: tuple[float, float] | None = None
        self._takeover_in_flight: bool = False
        self.owner_token: str | None = None
        self.saved_routines: list[dict[str, Any]] = []
        self.preferred_port: int = port
        self.capturer: Capturer | None = None
        self.monitor: UserInputMonitor | None = None
        self.brain_proc: subprocess.Popen | None = None
        self._stdin_queue: asyncio.Queue[dict[str, Any] | None] = asyncio.Queue()

    def start_capture_and_hooks(self, loop: asyncio.AbstractEventLoop) -> None:
        display = pick_display(self.cfg.display)
        cap_backend = make_backend("auto", self.cfg.exclude_bundle_ids)
        self.capturer = Capturer(
            cap_backend,
            display,
            self.clock,
            self.ring,
            fps=self.cfg.fps,
            max_edge=self.cfg.max_edge,
            jpeg_quality=self.cfg.jpeg_quality,
            gate=ChangeGate(self.cfg.change_threshold, self.cfg.heartbeat_s),
        ).start()

        def on_kill() -> None:
            loop.call_soon_threadsafe(asyncio.create_task, self.handle_escape_killswitch())

        def on_user_input(kind: str, _keycode: int | None, at: float) -> None:
            self._on_physical_user_input(loop, kind, at)

        self.monitor = UserInputMonitor(self.killswitch, on_user_input=on_user_input, on_kill=on_kill).start()

    def _on_physical_user_input(self, loop: asyncio.AbstractEventLoop, kind: str, at: float) -> None:
        """Detect physical mouse nudge (`>=110px` in `300ms`) or physical mouse click during `drive`."""
        if (
            self._takeover_in_flight
            or not self.mouse_takeover_yield
            or self.mode != "drive"
            or not (self._actively_driving_cursor or bool(self.active_cmd_ids))
        ):
            self._human_move_accum_px = 0.0
            self._last_human_sample_xy = None
            return

        if kind == "mouse_down":
            self._takeover_in_flight = True
            self.killswitch.trigger("mouse takeover")
            loop.call_soon_threadsafe(asyncio.create_task, self.handle_mouse_takeover())
            return

        if kind in ("mouse_move", "mouse_drag"):
            cx, cy = cursor_position()
            if (at - self._human_move_window_t) > MOUSE_TAKEOVER_WINDOW_S or self._last_human_sample_xy is None:
                self._human_move_window_t = at
                self._human_move_accum_px = 0.0
                anchor = self._last_synthetic_xy if self._last_synthetic_xy is not None else (cx, cy)
                self._last_human_sample_xy = (cx, cy)
                step_d = math.hypot(cx - anchor[0], cy - anchor[1])
                if step_d <= 900.0:
                    self._human_move_accum_px += step_d
            else:
                prev_x, prev_y = self._last_human_sample_xy
                self._last_human_sample_xy = (cx, cy)
                self._human_move_accum_px += math.hypot(cx - prev_x, cy - prev_y)

            if self._human_move_accum_px >= MOUSE_TAKEOVER_DISTANCE_PX:
                self._takeover_in_flight = True
                self._human_move_accum_px = 0.0
                self._last_human_sample_xy = None
                self.killswitch.trigger("mouse takeover")
                loop.call_soon_threadsafe(asyncio.create_task, self.handle_mouse_takeover())

    async def handle_mouse_takeover(self) -> None:
        """Yield cursor immediately to the user when physical mouse movement overrides `drive`."""
        try:
            released = list(self.live_executor.held.keys)
            if self.live_executor.held.button:
                released.append(f"mouse_{self.live_executor.held.button}")
            nack_cmd_ids = list(self.active_cmd_ids)
            self.live_executor.release_all()
            emit_ui("escape", message="Paused (Mouse Takeover)")
            if self.ws is not None:
                try:
                    await self.send_ws(
                        "computer.input.nack",
                        scope="takeover",
                        cmd_ids=nack_cmd_ids,
                        released=released,
                    )
                except Exception:
                    pass
            await asyncio.sleep(0.035)
            self.killswitch = KillSwitch()
            self.live_executor.killswitch = self.killswitch
            self.dry_executor.killswitch = self.killswitch
            if self.monitor is not None:
                self.monitor.killswitch = self.killswitch
        finally:
            self._takeover_in_flight = False

    async def handle_escape_killswitch(self) -> None:
        released = list(self.live_executor.held.keys)
        if self.live_executor.held.button:
            released.append(f"mouse_{self.live_executor.held.button}")
        nack_cmd_ids = list(self.active_cmd_ids)
        self.live_executor.release_all()
        emit_ui("escape", message="Paused (Esc x2)")
        if self.ws is not None:
            try:
                await self.send_ws(
                    "computer.input.nack",
                    scope="escape",
                    cmd_ids=nack_cmd_ids,
                    released=released,
                )
            except Exception:
                pass
        # Keep the old killswitch tripped long enough for any active flight loop (<16ms) to see it,
        # then swap in a fresh KillSwitch and rebind UserInputMonitor + Executor!
        await asyncio.sleep(0.03)
        self.killswitch = KillSwitch()
        self.live_executor.killswitch = self.killswitch
        self.dry_executor.killswitch = self.killswitch
        if self.monitor is not None:
            self.monitor.killswitch = self.killswitch

    async def _interruptible_sleep(self, duration_s: float) -> bool:
        """Sleep up to `duration_s`, returning `False` within <16ms if `Esc x2` tripped."""
        deadline = time.perf_counter() + max(0.0, duration_s)
        while True:
            if self.killswitch.stopped:
                return False
            rem = deadline - time.perf_counter()
            if rem <= 0:
                return True
            await asyncio.sleep(min(rem, 0.014))

    async def _glide_physical_cursor(self, sx: float, sy: float, dur: float) -> bool:
        """Smoothly glide the real Windows OS cursor (`OUR_TAG`) along the Pelagic Manta Bezier arc."""
        self._actively_driving_cursor = True
        try:
            x0, y0 = cursor_position()
            self._last_synthetic_xy = (x0, y0)
            dist = math.hypot(sx - x0, sy - y0)
            if dist < 1.5:
                if self.killswitch.stopped:
                    return False
                self.live_backend._dispatch(self.live_backend._move_inputs(sx, sy))
                self.live_executor.pointer = (sx, sy)
                self._last_synthetic_xy = (sx, sy)
                return True

            steps = max(16, min(30, int(round(dur * 120))))
            cx, cy = bezier_control_point(x0, y0, sx, sy)
            t0 = time.perf_counter()
            for step in range(1, steps + 1):
                if self.killswitch.stopped:
                    return False
                target_t = t0 + (dur * step / steps)
                rem = target_t - time.perf_counter()
                if rem > 0:
                    await asyncio.sleep(min(rem, 0.014))
                    if self.killswitch.stopped:
                        return False
                u = 1.0 if step == steps else min(1.0, (time.perf_counter() - t0) / max(dur, 1e-3))
                px, py = bezier_point(x0, y0, cx, cy, sx, sy, u)
                self.live_backend._dispatch(self.live_backend._move_inputs(px, py))
                self.live_executor.pointer = (px, py)
                self._last_synthetic_xy = (px, py)
            return not self.killswitch.stopped
        finally:
            self._actively_driving_cursor = False

    async def send_ws(self, kind: str, **data: Any) -> None:
        if self.ws is None:
            return
        msg = {
            "type": kind,
            "id": f"c_{int(self.clock.now() * 1000)}",
            "ts": self.clock.now(),
            "data": data,
        }
        await self.ws.send(json.dumps(msg, allow_nan=False))

    async def frame_pump(self) -> None:
        last_sent_seq = 0
        while self.running and self.ws is not None:
            frame = self.ring.newest()
            if frame is not None and frame.seq > last_sent_seq:
                last_sent_seq = frame.seq
                ts = self.clock.now()
                captured_ts = min(ts, float(getattr(frame, "t", ts)))
                disp_id = frame.display.display_id if frame.display else 1
                scale = frame.display.scale if frame.display else 1.0
                jpeg_payload = frame.jpeg
                if self.secure_rects:
                    jpeg_payload = mask_jpeg_secure_rects(
                        jpeg_payload,
                        list(self.secure_rects),
                        Mapping.for_frame(frame),
                        jpeg_quality=int(getattr(self.cfg, "jpeg_quality", 80)),
                    )
                await self.ws.send(HEADER.pack(1, ts, frame.seq) + jpeg_payload)
                await self.send_ws(
                    "media.frame.meta",
                    seq=frame.seq,
                    width=int(frame.width),
                    height=int(frame.height),
                    display=int(disp_id),
                    scale=float(scale),
                    captured=float(captured_ts),
                )
            await asyncio.sleep(0.12)

    async def _query_element_focus_at(self, ix: int, iy: int, after_cmd: str) -> dict[str, Any] | None:
        """Resolve `ax_focus` for the UIA/Win32 control at `(ix, iy)` (essential for background clicks)."""
        specific_roles = {
            "field",
            "document",
            "combobox",
            "button",
            "checkbox",
            "radiobutton",
            "link",
            "menuitem",
            "tab",
            "listitem",
        }
        resp = await self.uia.request("element_at", timeout=1.5, lock_timeout=0.5, x=ix, y=iy, depth=3)
        if isinstance(resp, dict) and resp.get("ok") is True:
            chain = [c for c in (resp.get("chain") or []) if isinstance(c, dict)]
            if chain:
                chosen = next(
                    (c for c in chain if str(c.get("role") or "").strip().lower() in specific_roles),
                    None,
                )
                win_ctx = next(
                    (
                        str(c.get("title") or "").strip()
                        for c in reversed(chain)
                        if str(c.get("title") or "").strip()
                    ),
                    "",
                )
                if chosen is not None:
                    role = str(chosen.get("role") or "").strip().lower()[:64]
                    title = str(chosen.get("title") or "").strip()[:200]
                    focus: dict[str, Any] = {"role": role}
                    if title:
                        focus["title"] = title
                    if win_ctx and win_ctx != title:
                        focus["context"] = win_ctx[:200]
                    if after_cmd:
                        focus["after_cmd"] = after_cmd
                    return focus
        return await asyncio.to_thread(_fallback_focus_at_point, ix, iy, after_cmd)

    def _update_secure_rects_from_uia(self, raw_rects: Any) -> None:
        parsed_rects: list[tuple[int, int, int, int]] = []
        if isinstance(raw_rects, list):
            for r in raw_rects:
                if isinstance(r, (list, tuple)) and len(r) >= 4:
                    try:
                        rx, ry, rw, rh = int(r[0]), int(r[1]), int(r[2]), int(r[3])
                        if rw > 0 and rh > 0:
                            parsed_rects.append((rx, ry, rw, rh))
                    except (TypeError, ValueError):
                        continue
        self.secure_rects = parsed_rects

    async def _query_live_state(self, target_xy: tuple[int, int] | None = None) -> dict[str, Any]:
        after_cmd = self.last_cmd_id
        params: dict[str, Any] = {"after_cmd": after_cmd} if after_cmd else {}
        out: dict[str, Any] = {}
        resp = await self.uia.request("state", timeout=0.65, lock_timeout=0.25, **params)
        if isinstance(resp, dict) and resp.get("ok") is True:
            if "secure_rects" in resp:
                self._update_secure_rects_from_uia(resp.get("secure_rects"))
            front = resp.get("frontmost_app")
            if isinstance(front, str) and front.strip():
                out["frontmost_app"] = front.strip()[:120]
            focus = resp.get("ax_focus")
            if isinstance(focus, dict) and isinstance(focus.get("role"), str) and focus["role"].strip():
                clean_focus: dict[str, Any] = {
                    "role": focus["role"].strip()[:64],
                    "title": str(focus.get("title") or "").strip()[:200],
                }
                ctx_val = focus.get("context")
                if isinstance(ctx_val, str) and ctx_val.strip():
                    clean_focus["context"] = ctx_val.strip()[:200]
                if after_cmd:
                    clean_focus["after_cmd"] = after_cmd
                elif isinstance(focus.get("after_cmd"), str) and focus["after_cmd"]:
                    clean_focus["after_cmd"] = focus["after_cmd"]
                out["ax_focus"] = clean_focus
        else:
            out = await asyncio.to_thread(_fallback_state, after_cmd)

        # In background mode, bg_type targets `last_bg_target` even when another window stays foreground.
        if self.mode == "background" and self.last_bg_target is not None:
            pt_focus = await self._query_element_focus_at(self.last_bg_target[0], self.last_bg_target[1], after_cmd)
            if pt_focus is not None:
                out["ax_focus"] = pt_focus
        elif "ax_focus" not in out and target_xy is not None:
            pt_focus = await self._query_element_focus_at(target_xy[0], target_xy[1], after_cmd)
            if pt_focus is not None:
                out["ax_focus"] = pt_focus

        if "ax_focus" not in out:
            fb = await asyncio.to_thread(_fallback_state, after_cmd)
            if "ax_focus" in fb:
                out["ax_focus"] = fb["ax_focus"]
            if "frontmost_app" not in out and "frontmost_app" in fb:
                out["frontmost_app"] = fb["frontmost_app"]
        return out

    async def _push_client_state_now(self, target_xy: tuple[int, int] | None = None) -> None:
        if self.ws is None:
            return
        held = list(self.live_executor.held.keys)
        if self.live_executor.held.button:
            held.append(f"mouse_{self.live_executor.held.button}")
        cx, cy = cursor_position()
        extra = await self._query_live_state(target_xy=target_xy)
        try:
            await self.send_ws(
                "client.state",
                held=held,
                pointer={"x": round(float(cx), 1), "y": round(float(cy), 1)},
                drive_consent=True,
                **extra,
            )
        except Exception:
            pass

    async def state_pump(self) -> None:
        while self.running and self.ws is not None:
            held = list(self.live_executor.held.keys)
            if self.live_executor.held.button:
                held.append(f"mouse_{self.live_executor.held.button}")
            cx, cy = cursor_position()
            extra = await self._query_live_state()
            payload: dict[str, Any] = {
                "held": held,
                "pointer": {"x": round(float(cx), 1), "y": round(float(cy), 1)},
                "drive_consent": True,
                **extra,
            }
            try:
                await self.send_ws("client.state", **payload)
            except Exception:
                return
            await asyncio.sleep(1.5)

    async def handle_ax_query(self, query_id: str) -> None:
        if not query_id or self.ws is None:
            return
        frame = self.ring.newest()
        if frame is None:
            await self.send_ws("ax.result", query_id=query_id, frame=[0, 0], windows=[], elements=[])
            return
        mapping = Mapping.for_frame(frame)
        scaled_windows: list[list[int]] = []
        scaled_elements: list[dict[str, Any]] = []

        resp = await self.uia.request("ax_query", timeout=1.8, lock_timeout=0.4)
        if isinstance(resp, dict) and resp.get("ok") is True:
            if "secure_rects" in resp:
                self._update_secure_rects_from_uia(resp.get("secure_rects"))
            for w_rect in resp.get("windows") or []:
                if isinstance(w_rect, (list, tuple)) and len(w_rect) >= 4:
                    sr = scale_rect_to_frame(
                        float(w_rect[0]), float(w_rect[1]), float(w_rect[2]), float(w_rect[3]), mapping
                    )
                    if sr is not None:
                        scaled_windows.append([sr[0], sr[1], sr[2], sr[3]])
            for el in resp.get("elements") or []:
                if not isinstance(el, dict) or el.get("is_password") is True:
                    continue
                try:
                    sr = scale_rect_to_frame(
                        float(el.get("x", 0)),
                        float(el.get("y", 0)),
                        float(el.get("w", 0)),
                        float(el.get("h", 0)),
                        mapping,
                    )
                except (TypeError, ValueError):
                    sr = None
                if sr is None:
                    continue
                entry: dict[str, Any] = {
                    "role": normalize_ax_query_role(str(el.get("role", ""))),
                    "title": str(el.get("title") or "").strip()[:160],
                    "x": sr[0],
                    "y": sr[1],
                    "w": sr[2],
                    "h": sr[3],
                    "enabled": bool(el.get("enabled", True)),
                }
                for opt_key, max_len in (("value", 160), ("help", 160), ("id", 120), ("dialog", 200), ("ancestor", 120)):
                    opt_val = el.get(opt_key)
                    if isinstance(opt_val, str) and opt_val.strip():
                        entry[opt_key] = opt_val.strip()[:max_len]
                layer_val = el.get("layer")
                if isinstance(layer_val, str) and layer_val in ("menu", "popover", "sheet", "dialog"):
                    entry["layer"] = layer_val
                scaled_elements.append(entry)
        else:
            # Fast Win32 foreground window bounding rect fallback if FreediveUia.exe is not built yet
            u32, _ = _win32_apis()
            fg = u32.GetForegroundWindow()
            if fg:
                rc = wintypes.RECT()
                if u32.GetWindowRect(fg, ctypes.byref(rc)):
                    sr = scale_rect_to_frame(
                        float(rc.left),
                        float(rc.top),
                        float(max(0, rc.right - rc.left)),
                        float(max(0, rc.bottom - rc.top)),
                        mapping,
                    )
                    if sr is not None:
                        scaled_windows.append([sr[0], sr[1], sr[2], sr[3]])

        self._ax_table_seq += 1
        table_id = f"wt_{self._ax_table_seq}"
        tbl = _BridgeElementTable(table_id)
        raw_uia_list = (resp.get("elements") or []) if (isinstance(resp, dict) and resp.get("ok") is True) else []
        raw_kept: list[dict[str, Any]] = []
        if isinstance(resp, dict) and resp.get("ok") is True:
            for raw_el in raw_uia_list:
                if not isinstance(raw_el, dict) or raw_el.get("is_password") is True:
                    continue
                try:
                    sr_chk = scale_rect_to_frame(
                        float(raw_el.get("x", 0)),
                        float(raw_el.get("y", 0)),
                        float(raw_el.get("w", 0)),
                        float(raw_el.get("h", 0)),
                        mapping,
                    )
                except (TypeError, ValueError):
                    sr_chk = None
                if sr_chk is not None:
                    raw_kept.append(raw_el)
        for idx, entry_el in enumerate(scaled_elements[:120], 1):
            tbl.by_n[idx] = entry_el
            if idx - 1 < len(raw_kept):
                r_el = raw_kept[idx - 1]
                tbl.phys_by_n[idx] = {
                    "x": float(r_el.get("x", 0)),
                    "y": float(r_el.get("y", 0)),
                    "w": float(r_el.get("w", 0)),
                    "h": float(r_el.get("h", 0)),
                    "role": str(entry_el.get("role") or ""),
                    "title": str(entry_el.get("title") or ""),
                    "auto_id": str(r_el.get("id") or ""),
                }
        if tbl.by_n:
            self.element_tables[table_id] = tbl
            self.latest_table_id = table_id
            while len(self.element_tables) > 10:
                oldest_k = next(iter(self.element_tables))
                self.element_tables.pop(oldest_k, None)

        self.last_ax_elements = scaled_elements
        try:
            await self.send_ws(
                "ax.result",
                query_id=query_id,
                table_id=table_id if tbl.by_n else "",
                frame=[frame.width, frame.height],
                windows=scaled_windows,
                elements=scaled_elements,
            )
        except Exception as exc:
            log_err(f"Failed sending ax.result: {exc}")

    async def handle_native_crop(self, d: dict[str, Any]) -> None:
        crop_id = str(d.get("crop_id", ""))
        if not crop_id or self.ws is None:
            return
        try:
            gx = float(d.get("gx", 0.0))
            gy = float(d.get("gy", 0.0))
            w = int(d.get("w", 640))
            h = int(d.get("h", 400))
            disp = pick_display(self.cfg.display)
            disp_bounds = (
                int(disp.x),
                int(disp.y),
                int(max(64, round(disp.width_pt * disp.scale if disp.scale > 1.05 and disp.width_pt < 2000 else disp.width_pt))),
                int(max(64, round(disp.height_pt * disp.scale if disp.scale > 1.05 and disp.height_pt < 1300 else disp.height_pt))),
            )
            # Note: on Windows `list_displays()` already reports physical pixel width_pt/height_pt (`2880x1800`).
            disp_bounds = (int(disp.x), int(disp.y), int(disp.width_pt), int(disp.height_pt))
            grabbed = await asyncio.to_thread(
                _grab_native_crop_jpeg,
                gx,
                gy,
                w,
                h,
                disp_bounds,
                list(self.secure_rects),
                88,
            )
            if grabbed is None:
                await self.send_ws("native.crop.result", crop_id=crop_id, ok=False)
                return
            ox, oy, cw, ch, b64 = grabbed
            await self.send_ws(
                "native.crop.result",
                crop_id=crop_id,
                ok=True,
                origin_x=ox,
                origin_y=oy,
                w=cw,
                h=ch,
                jpeg_b64=b64,
            )
        except Exception as exc:
            log_err(f"handle_native_crop failed: {exc}")
            try:
                await self.send_ws("native.crop.result", crop_id=crop_id, ok=False)
            except Exception:
                pass

    async def _exec_open(self, parsed: Command) -> str | None:
        app_name = extract_open_target(parsed.args)
        if not app_name:
            return "open_not_found"
        self.last_bg_target = None
        resp = await self.uia.request("open", timeout=5.0, text=app_name)
        if isinstance(resp, dict):
            if resp.get("ok") is True:
                return None
            # Try Python resolver fallback before reporting open_not_found
            fallback_err = await asyncio.to_thread(open_windows_app, app_name)
            return fallback_err if fallback_err is None else str(resp.get("error") or fallback_err)
        return await asyncio.to_thread(open_windows_app, app_name)

    async def _exec_copy(self, item: dict[str, Any], parsed: Command, frame: Frame) -> str | None:
        image_obj = item.get("image")
        png_b64 = str(image_obj.get("png") or "") if isinstance(image_obj, dict) else ""
        if not png_b64:
            cropped = crop_png(frame, parsed.args)
            png_b64 = str((cropped or {}).get("png") or "")
        if not png_b64:
            return "bad_command: nothing to copy in that region"
        resp = await self.uia.request("clipboard_png", timeout=4.0, png_b64=png_b64)
        if isinstance(resp, dict) and resp.get("ok") is True:
            return None
        return await asyncio.to_thread(_set_clipboard_png_fallback, png_b64)

    async def _exec_background_command(
        self,
        item: dict[str, Any],
        parsed: Command,
        frame: Frame,
        mapping: Mapping,
        target_global: tuple[float, float] | None,
        step_label: str,
    ) -> str | None:
        """Execute `parsed` in `background` mode without EVER moving the physical OS mouse cursor."""
        verb = parsed.verb
        if verb == "open":
            return await self._exec_open(parsed)
        if verb == "copy":
            return await self._exec_copy(item, parsed, frame)
        if verb == "wait":
            ms = max(0, int(parsed.args.get("ms", 0)))
            ok = await self._interruptible_sleep(ms / 1000.0)
            return None if ok else "stopped by kill switch"
        if verb == "move":
            if target_global is not None:
                self.last_bg_target = (int(round(target_global[0])), int(round(target_global[1])))
            return None
        if verb in ("click", "double"):
            gx, gy = (
                target_global
                if target_global is not None
                else mapping.to_global(float(parsed.args["x"]), float(parsed.args["y"]))
            )
            ix, iy = int(round(gx)), int(round(gy))
            self.last_bg_target = (ix, iy)
            button = str(parsed.args.get("button", "left"))
            count = 2 if verb == "double" else int(parsed.args.get("count", 1))
            resp = await self.uia.request("bg_click", timeout=3.5, x=ix, y=iy, button=button, count=count)
            if isinstance(resp, dict):
                return None if resp.get("ok") is True else str(resp.get("error") or "bg_click_failed")
            return await asyncio.to_thread(_fallback_bg_click, ix, iy, button, count)
        if verb == "type":
            txt = str(parsed.args.get("text", ""))
            params: dict[str, Any] = {"text": txt}
            if self.last_bg_target is not None:
                params["x"], params["y"] = self.last_bg_target
            resp = await self.uia.request("bg_type", timeout=4.0, **params)
            if isinstance(resp, dict):
                return None if resp.get("ok") is True else str(resp.get("error") or "bg_type_failed")
            return await asyncio.to_thread(_fallback_bg_type, txt, self.last_bg_target)
        if verb == "scroll":
            gx, gy = (
                target_global
                if target_global is not None
                else mapping.to_global(float(parsed.args["x"]), float(parsed.args["y"]))
            )
            ix, iy = int(round(gx)), int(round(gy))
            self.last_bg_target = (ix, iy)
            dx = int(parsed.args.get("dx", 0))
            dy = int(parsed.args.get("dy", 0))
            return await asyncio.to_thread(_fallback_bg_scroll, ix, iy, dx, dy)
        if verb == "drag":
            gx1, gy1 = mapping.to_global(float(parsed.args["x1"]), float(parsed.args["y1"]))
            gx2, gy2 = mapping.to_global(float(parsed.args["x2"]), float(parsed.args["y2"]))
            emit_ui("fly", x=gx2, y=gy2, ripple=True, hold_s=0.35, summary=step_label)
            self.last_tip = (gx2, gy2)
            self.last_bg_target = (int(round(gx2)), int(round(gy2)))
            return await asyncio.to_thread(
                _fallback_bg_drag, int(round(gx1)), int(round(gy1)), int(round(gx2)), int(round(gy2))
            )
        if verb in ("hold", "release") and parsed.args.get("key") == "mouse":
            if self.last_bg_target is None:
                cx, cy = cursor_position()
                self.last_bg_target = (int(round(cx)), int(round(cy)))
            if verb == "hold":
                return await asyncio.to_thread(
                    _fallback_bg_click, self.last_bg_target[0], self.last_bg_target[1], str(parsed.args.get("button", "left")), 1
                )
            return None
        if verb in ("press", "hold", "release"):
            # Keyboard-only events do not move the physical mouse cursor.
            exec_res = await self.live_executor.execute(parsed, frame)
            return exec_res.error
        return None

    async def handle_commands(self, cmds: list[dict[str, Any]]) -> None:
        self.active_cmd_ids = [str(c.get("cmd_id", "")) for c in cmds if isinstance(c, dict) and c.get("cmd_id")]
        try:
            await self._execute_commands_batch(cmds)
        finally:
            self.active_cmd_ids = []

    def _normalize_draw_box_topleft(
        self,
        base_v: str,
        raw_args: dict[str, Any],
        batch_centers: list[tuple[float, float]],
    ) -> dict[str, Any]:
        """Auto-correct VLM `box CX CY W H` / `highlight CX CY W H` when `(X, Y)` was written as center instead of top-left."""
        if base_v not in ("box", "highlight", "rect"):
            return raw_args
        if not all(k in raw_args for k in ("x", "y", "w", "h")):
            return raw_args
        try:
            x = float(raw_args["x"])
            y = float(raw_args["y"])
            w = float(raw_args["w"])
            h = float(raw_args["h"])
        except (TypeError, ValueError):
            return raw_args
        if w < 20 or h < 14:
            return raw_args

        # Case 1: `(x, y)` matches a click/move/double point in the same batch -> `(x, y)` is a center point!
        for cx, cy in batch_centers:
            if abs(x - cx) <= 8.0 and abs(y - cy) <= 8.0:
                fixed = dict(raw_args)
                fixed["x"] = max(0.0, x - w * 0.5)
                fixed["y"] = max(0.0, y - h * 0.5)
                return fixed

        # Case 2: `(x, y)` lands on a known foreground UIA element's center (and far from its top-left)
        for el in self.last_ax_elements:
            try:
                ex, ey, ew, eh = float(el["x"]), float(el["y"]), float(el["w"]), float(el["h"])
            except (KeyError, TypeError, ValueError):
                continue
            if ew <= 4 or eh <= 4:
                continue
            ecx, ecy = ex + ew * 0.5, ey + eh * 0.5
            dist_center = math.hypot(x - ecx, y - ecy)
            dist_topleft = math.hypot(x - ex, y - ey)
            if dist_center <= 12.0 and dist_topleft > 16.0 and (0.4 <= w / ew <= 2.4) and (0.4 <= h / eh <= 2.4):
                fixed = dict(raw_args)
                fixed["x"] = max(0.0, x - w * 0.5)
                fixed["y"] = max(0.0, y - h * 0.5)
                return fixed
        return raw_args

    def _table_for_item(self, item: dict[str, Any]) -> _BridgeElementTable | None:
        el_meta = item.get("element")
        if isinstance(el_meta, dict):
            tid = str(el_meta.get("table") or "")
            if tid and tid in self.element_tables:
                return self.element_tables[tid]
        if self.latest_table_id and self.latest_table_id in self.element_tables:
            return self.element_tables[self.latest_table_id]
        return None

    async def _resolve_live_element_phys(
        self,
        item: dict[str, Any],
        parsed: Command,
        mapping: Mapping,
        action: str = "locate",
        text: str = "",
    ) -> tuple[dict[str, Any] | None, str | None]:
        """Re-read `#N` element's live physical coordinates (and optionally execute in `background` mode)."""
        el_meta = item.get("element")
        tid = str((el_meta or {}).get("table") or parsed.args.get("table") or self.latest_table_id)
        n = int((el_meta or {}).get("n") or parsed.args.get("el") or 0)
        tbl = self.element_tables.get(tid) if tid else None
        if tbl is None or n <= 0 or tbl.get(n) is None:
            return None, "stale_element_table"

        phys = tbl.phys_by_n.get(n)
        if phys is None:
            scaled_el = tbl.get(n) or {}
            gx0, gy0 = mapping.to_global(float(scaled_el.get("x", 0)), float(scaled_el.get("y", 0)))
            gw0, gh0 = mapping.scale_delta(float(scaled_el.get("w", 20)), float(scaled_el.get("h", 20)))
            phys = {
                "x": gx0,
                "y": gy0,
                "w": max(4.0, abs(gw0)),
                "h": max(4.0, abs(gh0)),
                "role": str(scaled_el.get("role") or ""),
                "title": str(scaled_el.get("title") or ""),
                "auto_id": str(scaled_el.get("id") or ""),
            }

        ax_only = bool(item.get("ax_only"))
        resp = await self.uia.request(
            "ax_act",
            timeout=1.6,
            lock_timeout=0.45,
            x=phys["x"],
            y=phys["y"],
            w=phys["w"],
            h=phys["h"],
            role=phys["role"],
            title=phys["title"],
            auto_id=phys["auto_id"],
            action=action,
            mode=self.mode,
            text=text,
            ax_only=ax_only,
        )
        if isinstance(resp, dict):
            if resp.get("ok") is not True:
                return None, str(resp.get("error") or "ax_act_failed")
            return resp, None
        if ax_only:
            return None, "ax_focus_failed"
        return {
            "ok": True,
            "found": False,
            "performed": False,
            "method": "cached_phys",
            "x": int(round(phys["x"])),
            "y": int(round(phys["y"])),
            "w": int(round(phys["w"])),
            "h": int(round(phys["h"])),
            "cx": round(phys["x"] + phys["w"] * 0.5, 1),
            "cy": round(phys["y"] + phys["h"] * 0.5, 1),
        }, None

    async def _execute_commands_batch(self, cmds: list[dict[str, Any]]) -> None:
        results: list[dict[str, Any]] = []
        frame: Frame | None = self.ring.newest()
        batch_centers: list[tuple[float, float]] = []
        if frame is not None:
            for pre_item in cmds:
                pre_tbl = self._table_for_item(pre_item)
                pre_parsed = parse_line(
                    str(pre_item.get("line", "")),
                    width=frame.width,
                    height=frame.height,
                    elements=pre_tbl,
                )
                if isinstance(pre_parsed, Command) and pre_parsed.verb in ("click", "double", "move"):
                    if "x" in pre_parsed.args and "y" in pre_parsed.args:
                        try:
                            batch_centers.append((float(pre_parsed.args["x"]), float(pre_parsed.args["y"])))
                        except (TypeError, ValueError):
                            pass
        for item in cmds:
            cmd_id = str(item.get("cmd_id", ""))
            raw_line = str(item.get("line", ""))
            mode = str(item.get("mode") or self.mode)
            if mode in VALID_MODES:
                self.mode = mode
            emit_ui("mode", mode=self.mode)

            if frame is None:
                results.append({"cmd_id": cmd_id, "ok": False, "error": "no_frame", "at": self.clock.now()})
                continue

            mapping = Mapping.for_frame(frame)
            item_tbl = self._table_for_item(item)
            parsed = parse_line(raw_line, width=frame.width, height=frame.height, elements=item_tbl)
            if not isinstance(parsed, Command):
                results.append({"cmd_id": cmd_id, "ok": False, "error": "bad_command", "at": self.clock.now()})
                continue

            step_label = describe_command(parsed)
            emit_ui("step", cmd_id=cmd_id, line=raw_line, summary=step_label, mode=self.mode)

            # 0. Live `#N` Element-Referenced Drawings (`box #N`, `highlight #N`, `circle #N`, `step 1 #N`, ...)
            base_v = draw.base_verb(parsed.verb)
            if parsed.verb in draw.ELEMENT_DRAW_VERBS:
                live_info, el_err = await self._resolve_live_element_phys(item, parsed, mapping, action="locate")
                if el_err is not None or live_info is None:
                    results.append({"cmd_id": cmd_id, "ok": False, "error": el_err or "ax_act_failed", "at": self.clock.now()})
                    continue
                gx, gy = float(live_info["x"]), float(live_info["y"])
                gw, gh = float(live_info["w"]), float(live_info["h"])
                gcx, gcy = float(live_info["cx"]), float(live_info["cy"])
                phys_args = {k: v for k, v in parsed.args.items() if k not in ("el", "element", "table")}
                if base_v in ("box", "highlight", "ellipse"):
                    phys_args.update(x=round(gx, 1), y=round(gy, 1), w=round(gw, 1), h=round(gh, 1))
                elif base_v == "circle":
                    phys_args.update(x=round(gcx, 1), y=round(gcy, 1), r=round(max(gw, gh) * 0.58, 1))
                elif base_v == "arrow":
                    phys_args.update(
                        x1=round(max(12.0, gx - 56.0), 1),
                        y1=round(max(12.0, gcy - 42.0), 1),
                        x2=round(gcx, 1),
                        y2=round(gcy, 1),
                    )
                else:
                    phys_args.update(x=round(gcx, 1), y=round(gcy, 1))
                dur = flight_duration(self.last_tip[0], self.last_tip[1], gcx, gcy)
                emit_ui("fly", x=gcx, y=gcy, ripple=False, hold_s=4.0, summary=step_label)
                self.last_tip = (gcx, gcy)
                await self._interruptible_sleep(min(dur * 0.45, 0.20))
                emit_ui("draw", verb=base_v, args=phys_args)
                if cmd_id:
                    self.last_cmd_id = cmd_id
                results.append({"cmd_id": cmd_id, "ok": True, "at": self.clock.now()})
                continue

            # 0b. Live `#N` Element-Referenced Actions (`press #N`, `type #N "..."`, `focus #N`, `point #N`)
            if parsed.verb in ELEMENT_REF_VERBS:
                act_kind = {
                    "el_press": "press",
                    "el_focus": "focus",
                    "el_type": "set_value",
                    "el_point": "locate",
                }.get(parsed.verb, "locate")
                txt_val = str(parsed.args.get("text") or "")
                live_info, el_err = await self._resolve_live_element_phys(
                    item, parsed, mapping, action=act_kind, text=txt_val
                )
                if el_err is not None or live_info is None:
                    results.append({"cmd_id": cmd_id, "ok": False, "error": el_err or "ax_act_failed", "at": self.clock.now()})
                    continue
                gcx, gcy = float(live_info["cx"]), float(live_info["cy"])
                err_el: str | None = None
                if parsed.verb == "el_point" or self.mode in ("guide", "dry-run"):
                    dur = flight_duration(self.last_tip[0], self.last_tip[1], gcx, gcy)
                    emit_ui("fly", x=gcx, y=gcy, ripple=(self.mode != "guide"), hold_s=1.2, summary=step_label)
                    self.last_tip = (gcx, gcy)
                    await self._interruptible_sleep(min(dur * 0.45, 0.20))
                elif self.mode == "background":
                    self.last_bg_target = (int(round(gcx)), int(round(gcy)))
                    dur = flight_duration(self.last_tip[0], self.last_tip[1], gcx, gcy)
                    emit_ui("fly", x=gcx, y=gcy, ripple=True, hold_s=0.35, summary=step_label)
                    self.last_tip = (gcx, gcy)
                    if not await self._interruptible_sleep(min(dur * 0.45, 0.18)):
                        err_el = "stopped by kill switch"
                elif self.mode == "drive":
                    if live_info.get("performed") is True:
                        emit_ui("fly", x=gcx, y=gcy, ripple=True, hold_s=0.55, summary=step_label)
                        self.last_tip = (gcx, gcy)
                    else:
                        shot_xy = mapping.to_shot(gcx, gcy)
                        fx, fy = shot_xy if shot_xy is not None else (int(frame.width // 2), int(frame.height // 2))
                        already_focused = live_info.get("method") == "uia_focused_for_drive"
                        if not already_focused:
                            x0, y0 = cursor_position()
                            dur = flight_duration(x0, y0, gcx, gcy)
                            emit_ui("fly", x=gcx, y=gcy, ripple=True, hold_s=0.85, summary=step_label)
                            self.last_tip = (gcx, gcy)
                            glided = await self._glide_physical_cursor(gcx, gcy, dur)
                            if not glided:
                                err_el = "stopped by kill switch"
                            else:
                                click_cmd = Command("click", {"x": fx, "y": fy, "button": "left", "count": 1}, f"click {fx} {fy}", 0)
                                c_res = await self.live_executor.execute(click_cmd, frame)
                                err_el = c_res.error
                        if err_el is None and parsed.verb == "el_type" and txt_val:
                            await asyncio.sleep(0.03)
                            type_cmd = Command("type", {"text": txt_val}, f"type {json.dumps(txt_val)}", 0)
                            t_res = await self.live_executor.execute(type_cmd, frame)
                            err_el = t_res.error
                if cmd_id:
                    self.last_cmd_id = cmd_id
                if err_el is None and self.mode in ("drive", "background"):
                    try:
                        await asyncio.wait_for(
                            self._push_client_state_now(target_xy=(int(round(gcx)), int(round(gcy)))),
                            timeout=0.22,
                        )
                    except TimeoutError:
                        pass
                results.append(
                    {
                        "cmd_id": cmd_id,
                        "ok": err_el is None,
                        **({"error": err_el} if err_el else {}),
                        "at": self.clock.now(),
                    }
                )
                continue

            # 1. Fast draw pacing (`box`, `highlight`, `circle`, `arrow`, `step`, `label`, `card`, `answer`, `clear`, `erase`, ...)
            base_v = draw.base_verb(parsed.verb)
            if parsed.verb in draw.ALL_DRAW_VERBS:
                norm_args = self._normalize_draw_box_topleft(base_v, parsed.args, batch_centers)
                scaled_args = scale_draw_args(base_v, norm_args, mapping)
                if "x" in scaled_args and "y" in scaled_args and base_v not in ("clear", "erase", "answer"):
                    tx, ty = float(scaled_args["x"]), float(scaled_args["y"])
                    dur = flight_duration(self.last_tip[0], self.last_tip[1], tx, ty)
                    emit_ui("fly", x=tx, y=ty, ripple=False, hold_s=4.0, summary=step_label)
                    self.last_tip = (tx, ty)
                    await self._interruptible_sleep(min(dur * 0.45, 0.20))
                emit_ui("draw", verb=base_v, args=scaled_args)
                if cmd_id:
                    self.last_cmd_id = cmd_id
                results.append({"cmd_id": cmd_id, "ok": True, "at": self.clock.now()})
                continue

            # 2. Resolve target coordinates in global physical screen space
            tgt = item.get("target")
            if not (isinstance(tgt, dict) and "x" in tgt and "y" in tgt) and isinstance(parsed.args, dict):
                if "x" in parsed.args and "y" in parsed.args:
                    tgt = {"x": parsed.args["x"], "y": parsed.args["y"]}
                elif "x1" in parsed.args and "y1" in parsed.args:
                    tgt = {"x": parsed.args["x1"], "y": parsed.args["y1"]}

            target_global: tuple[float, float] | None = None
            if isinstance(tgt, dict) and "x" in tgt and "y" in tgt and tgt["x"] is not None and tgt["y"] is not None:
                target_global = mapping.to_global(float(tgt["x"]), float(tgt["y"]))

            # 3. Execute according to session mode (`drive`, `background`, `guide`, `dry-run`)
            err: str | None = None
            if self.mode == "drive":
                if parsed.verb in DRIVE_GLIDE_VERBS and target_global is not None:
                    sx, sy = target_global
                    x0, y0 = cursor_position()
                    dur = flight_duration(x0, y0, sx, sy)
                    emit_ui("fly", x=sx, y=sy, ripple=True, hold_s=0.85, summary=step_label)
                    self.last_tip = (sx, sy)
                    glided = await self._glide_physical_cursor(sx, sy, dur)
                    if not glided:
                        err = "stopped by kill switch"
                    else:
                        if parsed.verb == "drag":
                            gx2, gy2 = mapping.to_global(float(parsed.args["x2"]), float(parsed.args["y2"]))
                            emit_ui("fly", x=gx2, y=gy2, ripple=True, hold_s=0.35, summary=step_label)
                            self.last_tip = (gx2, gy2)
                        exec_res = await self.live_executor.execute(parsed, frame)
                        err = exec_res.error
                else:
                    if target_global is not None:
                        sx, sy = target_global
                        dur = flight_duration(self.last_tip[0], self.last_tip[1], sx, sy)
                        emit_ui("fly", x=sx, y=sy, ripple=True, hold_s=0.35, summary=step_label)
                        self.last_tip = (sx, sy)
                        await self._interruptible_sleep(min(dur * 0.45, 0.20))
                    if parsed.verb == "open":
                        err = await self._exec_open(parsed)
                    elif parsed.verb == "copy":
                        err = await self._exec_copy(item, parsed, frame)
                    else:
                        exec_res = await self.live_executor.execute(parsed, frame)
                        err = exec_res.error
            elif self.mode == "background":
                if target_global is not None:
                    sx, sy = target_global
                    dur = flight_duration(self.last_tip[0], self.last_tip[1], sx, sy)
                    emit_ui("fly", x=sx, y=sy, ripple=True, hold_s=0.35, summary=step_label)
                    self.last_tip = (sx, sy)
                    wait_s = min(dur * 0.45, 0.20) if parsed.verb in ("copy", "inspect") else dur
                    if not await self._interruptible_sleep(wait_s):
                        err = "stopped by kill switch"
                if err is None:
                    err = await self._exec_background_command(item, parsed, frame, mapping, target_global, step_label)
            else:
                # dry-run or guide: animate the Manta overlay only, never inject OS input
                if target_global is not None:
                    sx, sy = target_global
                    dur = flight_duration(self.last_tip[0], self.last_tip[1], sx, sy)
                    emit_ui(
                        "fly",
                        x=sx,
                        y=sy,
                        ripple=(self.mode != "guide"),
                        hold_s=1.2 if self.mode == "dry-run" else 0.35,
                        summary=step_label,
                    )
                    self.last_tip = (sx, sy)
                    await self._interruptible_sleep(min(dur * 0.55, 0.28))
                exec_res = await self.dry_executor.execute(parsed, frame)
                err = exec_res.error

            if cmd_id:
                self.last_cmd_id = cmd_id
            if (
                err is None
                and self.mode in ("drive", "background")
                and parsed.verb in ("open", "click", "double", "drag", "press", "wait", "move")
            ):
                if parsed.verb == "open":
                    await asyncio.sleep(0.12)
                elif parsed.verb in ("click", "double", "drag", "press") and self.mode == "drive":
                    await asyncio.sleep(0.025)
                focus_pt: tuple[int, int] | None = None
                if self.mode == "background" and self.last_bg_target is not None:
                    focus_pt = self.last_bg_target
                elif parsed.verb in ("click", "double") and target_global is not None:
                    focus_pt = (int(round(target_global[0])), int(round(target_global[1])))
                if parsed.verb in ("open", "click", "double", "drag"):
                    try:
                        await asyncio.wait_for(self._push_client_state_now(target_xy=focus_pt), timeout=0.22)
                    except TimeoutError:
                        pass
                else:
                    asyncio.create_task(self._push_client_state_now(target_xy=focus_pt))
            results.append(
                {
                    "cmd_id": cmd_id,
                    "ok": err is None,
                    **({"error": err} if err else {}),
                    "at": self.clock.now(),
                }
            )
        await self.send_ws("computer.command.results", results=results)

    async def ws_loop(self) -> None:
        while self.running:
            try:
                if self.brain_proc is not None and self.brain_proc.poll() is not None:
                    log_err(f"Patched brain exited with code {self.brain_proc.returncode}; restarting")
                    self.brain_proc = None
                    self.owner_token = None
                if self.brain_proc is None:
                    proc, actual_port, token = start_bundled_brain(self.preferred_port)
                    self.brain_proc = proc
                    self.port = actual_port
                    self.ws_url = f"ws://127.0.0.1:{self.port}/v1/session"
                    self.owner_token = token
                await self.uia.ensure_started()

                displays_payload = [
                    {
                        "id": int(d.display_id),
                        "width_pt": int(d.width_pt),
                        "height_pt": int(d.height_pt),
                        "scale": float(d.scale),
                        "origin": [int(d.x), int(d.y)],
                    }
                    for d in list_displays()
                ]
                if not displays_payload:
                    displays_payload = [
                        {"id": 1, "width_pt": 1920, "height_pt": 1080, "scale": 1.0, "origin": [0, 0]}
                    ]

                async with ws_connect(self.ws_url, max_size=16 << 20, proxy=None) as ws:
                    self.ws = ws
                    self.last_cmd_id = ""
                    owner_fields: dict[str, Any] = {}
                    owner_nonce = ""
                    if self.owner_token:
                        owner_nonce = secrets.token_hex(24)
                        owner_fields = {
                            "owner_nonce": owner_nonce,
                            "owner_proof": compute_owner_proof(self.owner_token, OWNER_APP_ROLE, owner_nonce),
                        }
                    await self.send_ws(
                        "session.create",
                        client="Freedive.PRISM/0.3.0",
                        platform="windows",
                        mode=self.mode,
                        modes=list(VALID_MODES),
                        drive_consent=True,
                        capabilities=["draw", "ax.query", "ax.elements.win", "native.crop", "routines", "live", "voice.out"],
                        displays=displays_payload,
                        **owner_fields,
                    )
                    pump_task = asyncio.create_task(self.frame_pump())
                    state_task = asyncio.create_task(self.state_pump())
                    try:
                        async for raw in ws:
                            if isinstance(raw, bytes):
                                continue
                            ev = json.loads(raw)
                            kind = ev.get("type", "")
                            d = ev.get("data") or {}
                            if kind == "session.created":
                                if self.owner_token and owner_nonce:
                                    expected_proof = compute_owner_proof(
                                        self.owner_token, OWNER_BRAIN_ROLE, owner_nonce
                                    )
                                    got_proof = str(d.get("owner_proof") or "")
                                    if not hmac.compare_digest(got_proof, expected_proof):
                                        raise RuntimeError("brain owner_proof mismatch on session.created")
                                if self.saved_routines and d.get("routines") is True:
                                    await self.send_ws("routines.set", routines=self.saved_routines)
                                emit_ui(
                                    "connected",
                                    session=d.get("session"),
                                    brain=d.get("brain"),
                                    provider=d.get("provider"),
                                    decider=d.get("decider"),
                                    stt=d.get("stt"),
                                    routines=bool(d.get("routines")),
                                    voice_local=bool(d.get("voice_local")),
                                    port=self.port,
                                    mode=self.mode,
                                )
                            elif kind == "computer.label.updated":
                                emit_ui("label", label=d.get("label", "Listening"), detail=d.get("detail", ""))
                            elif kind == "task.updated":
                                emit_ui(
                                    "task",
                                    task_id=d.get("task_id"),
                                    title=d.get("title", ""),
                                    state=d.get("state", ""),
                                    notes=d.get("notes") or [],
                                    origin=d.get("origin", "user"),
                                    **({"routine": d["routine"]} if isinstance(d.get("routine"), dict) else {}),
                                )
                            elif kind == "computer.safety.started":
                                tgt = d.get("target")
                                frame_now = self.ring.newest()
                                if isinstance(tgt, dict) and "x" in tgt and "y" in tgt and frame_now is not None:
                                    gx, gy = Mapping.for_frame(frame_now).to_global(float(tgt["x"]), float(tgt["y"]))
                                    emit_ui("fly", x=gx, y=gy, ripple=False, hold_s=0.45, summary="Safety check...")
                            elif kind == "computer.safety.finished":
                                if d.get("withdrawn") is True:
                                    cx, cy = cursor_position()
                                    emit_ui("fly", x=cx + 24.0, y=cy + 20.0, ripple=False, hold_s=0.2, summary="")
                            elif kind == "say":
                                emit_ui("say", text=d.get("text", ""))
                            elif kind == "error":
                                emit_ui(
                                    "error",
                                    code=d.get("code", ""),
                                    message=d.get("message", "Task failed"),
                                    speech_fallback=bool(d.get("speech_fallback")),
                                )
                            elif kind == "live.state":
                                emit_ui(
                                    "live_state",
                                    on=bool(d.get("on")),
                                    provider=d.get("provider"),
                                    fps=d.get("fps"),
                                    error=d.get("error", ""),
                                )
                            elif kind == "live.transcript":
                                emit_ui(
                                    "live_transcript",
                                    role=d.get("role", "agent"),
                                    text=d.get("text", ""),
                                    final=bool(d.get("final")),
                                )
                            elif kind == "live.activity":
                                emit_ui(
                                    "live_activity",
                                    who=d.get("who", "agent"),
                                    active=bool(d.get("active")),
                                    interrupted=bool(d.get("interrupted")),
                                )
                            elif kind == "ink.draw":
                                frame = self.ring.newest()
                                params = dict(d.get("params") or {})
                                if frame is not None:
                                    params = scale_draw_args(
                                        str(d.get("shape", "rect")), params, Mapping.for_frame(frame)
                                    )
                                emit_ui(
                                    "draw",
                                    verb=d.get("shape", "rect"),
                                    args={**params, "color": d.get("color", "#7EAFFF")},
                                    ttl_ms=d.get("ttl_ms", 1800),
                                )
                            elif kind == "confirm.request":
                                emit_ui(
                                    "confirm",
                                    confirm_id=d.get("confirm_id", ""),
                                    summary=d.get("summary", "Confirm action"),
                                    countdown_s=float(d.get("countdown_s", 60)),
                                )
                            elif kind == "computer.commands":
                                asyncio.create_task(self.handle_commands(list(d.get("cmds") or [])))
                            elif kind == "ax.query":
                                asyncio.create_task(self.handle_ax_query(str(d.get("query_id", ""))))
                            elif kind == "native.crop":
                                asyncio.create_task(self.handle_native_crop(dict(d)))
                    finally:
                        pump_task.cancel()
                        state_task.cancel()
                        self.ws = None
            except asyncio.CancelledError:
                raise
            except Exception as exc:
                log_err(f"WebSocket session loop error: {type(exc).__name__}: {exc}")
                emit_ui("disconnected", reason=str(exc)[:200])
                await asyncio.sleep(1.2)

    def start_stdin_reader(self, loop: asyncio.AbstractEventLoop) -> None:
        def reader() -> None:
            try:
                for line in sys.stdin:
                    line = line.strip()
                    if not line:
                        continue
                    try:
                        cmd = json.loads(line)
                    except ValueError:
                        continue
                    loop.call_soon_threadsafe(self._stdin_queue.put_nowait, cmd)
            except Exception:
                pass
            loop.call_soon_threadsafe(self._stdin_queue.put_nowait, None)

        threading.Thread(target=reader, name="ui-stdin", daemon=True).start()

    async def ui_command_loop(self) -> None:
        while self.running:
            cmd = await self._stdin_queue.get()
            if cmd is None:
                self.running = False
                break
            op = cmd.get("op")
            try:
                if op == "quit":
                    self.running = False
                    break
                elif op == "ask":
                    text = str(cmd.get("text", "")).strip()
                    if text and self.ws is not None:
                        cx, cy = cursor_position()
                        self.last_tip = (cx + 24.0, cy + 20.0)
                        extra_ask: dict[str, Any] = {}
                        if cmd.get("routine_only") is True:
                            extra_ask["routine_only"] = True
                        elif cmd.get("replay") is True:
                            extra_ask["replay"] = True
                        elif cmd.get("spoken") is True:
                            extra_ask["spoken"] = True
                        else:
                            extra_ask["pointer"] = {"x": cx, "y": cy}
                        await self.send_ws("input.text.append", text=text, **extra_ask)
                elif op == "routines_set":
                    routines_list = cmd.get("routines")
                    if isinstance(routines_list, list):
                        self.saved_routines = routines_list
                        if self.ws is not None:
                            await self.send_ws("routines.set", routines=routines_list)
                elif op == "run_routine":
                    rname = str(cmd.get("name", "")).strip()
                    if rname and self.ws is not None:
                        await self.send_ws("input.text.append", text=rname, routine_only=True)
                elif op == "live_start":
                    if self.ws is not None:
                        prov = cmd.get("provider")
                        payload_live: dict[str, Any] = {"speak": bool(cmd.get("speak", False))}
                        if isinstance(prov, str) and prov.strip():
                            payload_live["provider"] = prov.strip()
                        await self.send_ws("live.start", **payload_live)
                elif op == "live_stop":
                    if self.ws is not None:
                        await self.send_ws("live.stop")
                elif op == "memory_set":
                    if self.ws is not None:
                        await self.send_ws("memory.set", text=str(cmd.get("text", ""))[:2000])
                elif op == "answer_insert":
                    ins_txt = str(cmd.get("text", "")).strip()
                    if ins_txt and self.ws is not None:
                        await self.send_ws("answer.insert", text=ins_txt[:2000])
                elif op == "set_mode":
                    new_mode = str(cmd.get("mode", "dry-run")).strip().lower()
                    if new_mode not in VALID_MODES:
                        raise ValueError(f"Unsupported mode: {new_mode!r}")
                    res = await control_call(self.port, "set_mode", mode=new_mode)
                    self.mode = str((res or {}).get("mode", new_mode))
                    emit_ui("mode", mode=self.mode)
                elif op == "stop":
                    self.live_executor.release_all()
                    await control_call(self.port, "stop")
                    emit_ui("stopped")
                elif op == "confirm":
                    cid = str(cmd.get("confirm_id", ""))
                    approved = bool(cmd.get("approved", False))
                    await self.send_ws("confirm.reply", confirm_id=cid, approved=approved)
                elif op == "set_takeover":
                    self.mouse_takeover_yield = bool(cmd.get("enabled", True))
                elif op == "clear_draw":
                    await self.send_ws("draw.event", kind="cleared", ids=[], by="user")
            except Exception as exc:
                log_err(f"UI command op={op!r} failed: {exc}")
                emit_ui("error", code="bridge", message=str(exc)[:160])

    async def run(self) -> int:
        loop = asyncio.get_running_loop()
        await self.uia.ensure_started()
        self.start_capture_and_hooks(loop)
        self.start_stdin_reader(loop)
        ws_task = asyncio.create_task(self.ws_loop())
        ui_task = asyncio.create_task(self.ui_command_loop())
        try:
            await ui_task
        finally:
            self.running = False
            ws_task.cancel()
            await asyncio.gather(ws_task, return_exceptions=True)
            self.live_executor.release_all()
            await self.uia.close()
            if self.capturer:
                self.capturer.stop()
            if self.monitor:
                self.monitor.stop()
            if self.brain_proc is not None:
                try:
                    if self.brain_proc.stdin:
                        self.brain_proc.stdin.close()
                    self.brain_proc.terminate()
                except Exception:
                    pass
        return 0


def parse_cli_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Freedive PRISM Windows Session Bridge")
    parser.add_argument("--mode", default=None, help="Initial session mode (drive, background, guide, dry-run)")
    parser.add_argument("--port", type=int, default=DEFAULT_PORT, help="Freefall brain WebSocket port")
    args, _ = parser.parse_known_args(argv)
    return args


def main(argv: list[str] | None = None) -> int:
    args = parse_cli_args(argv)
    initial_mode = resolve_initial_mode(args.mode)
    bridge = SkydiveSessionBridge(port=int(args.port), mode=initial_mode)
    return asyncio.run(bridge.run())


if __name__ == "__main__":
    sys.exit(main())
