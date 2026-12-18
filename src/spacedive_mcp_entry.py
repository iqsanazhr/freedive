"""Spacedive MCP server entrypoint on Windows 11 (v0.6.0).

1. Applies `spacedive_win_patch.apply()` so runtime modules use the Spacedive
   config/state paths (`~/.config/spacedive/config.toml`, `~/.spacedive`),
   bounds-clamped `dispatch.stale`, hydrated `2880x1800` `Frame.display`, 4-tier
   `WindowsHybridPointer` (`spacedive-hybrid`), Indonesian & Financial `SafetyGate`,
   `<5ms` Bilingual Instant OS Grammar, and keep-alive `Hub.control`.
2. Auto-attaches to live Spacedive (`~/.spacedive/control-<port>.json`) over a
   persistent keep-alive loopback TCP socket (`0` per-call TCP churn, `<0.3ms`
   round-trip), dynamically re-reading `~/.spacedive/spacedive-active-port.txt`
   inside the `8.0s` cold-boot wait loop and refusing unmasked local fallback.
3. Exposes all 9 standard `spacedive_*` MCP tools plus the 10th unified
   `spacedive_os` Windows 11 Deep OS Symbiosis & 120Hz Canvas gateway with 100%
   flat JSON schemas (`0` `$defs`, `0` `$ref`, `0` `"null"` branches), cached
   `mode` deduping, and `50ms` fast task completion polling.
"""

from __future__ import annotations

import argparse
import asyncio
from contextlib import asynccontextmanager, suppress
import copy
import hmac
import json
import os
from pathlib import Path
import subprocess
import sys
import time
from typing import Any

SRC_DIR = Path(__file__).resolve().parent
if str(SRC_DIR) not in sys.path:
    sys.path.insert(0, str(SRC_DIR))

import spacedive_win_patch

spacedive_win_patch.apply()

from mcp.server.fastmcp import FastMCP
from mcp.server.fastmcp.server import Settings
from mcp.types import ImageContent, TextContent
from starlette.responses import Response

from freefall.mcp import Bridge, Decision, Mode
from freefall.server import socket_path

ROOT_DIR = SRC_DIR.parent
SPACEDIVE_EXE = ROOT_DIR / "bin" / "Spacedive.exe"
DEFAULT_HTTP_PORT = 8776
ATTACH_WAIT_TIMEOUT_S = 8.0
SPAWN_COOLDOWN_S = 6.0
FAST_TASK_POLL_INTERVAL_S = 0.05


class SpacediveLocalHTTP(FastMCP):
    """Streamable HTTP FastMCP server authenticated via `SPACEDIVE_MCP_TOKEN`."""

    def streamable_http_app(self):
        token = os.environ.get("SPACEDIVE_MCP_TOKEN", "")
        if len(token) < 32 or not token.isascii() or not token.isprintable() or " " in token:
            raise ValueError("Set SPACEDIVE_MCP_TOKEN to a random token (32+ printable ASCII characters, no spaces)")
        expected = ("Bearer " + token).encode()
        app = super().streamable_http_app()

        def authenticate(next_app):
            async def handle(scope, receive, send):
                if scope["type"] == "http":
                    values = [v for k, v in scope["headers"] if k.lower() == b"authorization"]
                    if len(values) != 1 or not hmac.compare_digest(values[0], expected):
                        return await Response(status_code=401, headers={"WWW-Authenticate": "Bearer"})(
                            scope, receive, send
                        )
                await next_app(scope, receive, send)

            return handle

        app.add_middleware(authenticate)
        return app


class SpacediveMcpBridge(Bridge):
    """Persistent keep-alive MCP control bridge attached to live Spacedive."""

    def __init__(self, spacedive_exe: Path = SPACEDIVE_EXE, wait_timeout_s: float = ATTACH_WAIT_TIMEOUT_S) -> None:
        super().__init__()
        self.spacedive_exe = Path(spacedive_exe)
        self.wait_timeout_s = float(wait_timeout_s)
        self._last_spawn_mono: float = -999.0
        self._spawn_lock = asyncio.Lock()
        self._io_lock = asyncio.Lock()
        self._conn: tuple[asyncio.StreamReader, asyncio.StreamWriter, str, int, Path] | None = None
        self.cached_mode: str | None = None

    async def _drop_persistent_conn(self) -> None:
        conn, self._conn = self._conn, None
        self.cached_mode = None
        if conn is not None:
            _, writer, _, _, _ = conn
            with suppress(Exception):
                writer.close()
                await writer.wait_closed()

    async def close(self) -> None:
        await self._drop_persistent_conn()
        await super().close()

    @staticmethod
    async def _open_windows_fast(
        path: str | Path, timeout_s: float = 1.0
    ) -> tuple[asyncio.StreamReader, asyncio.StreamWriter, str, int, Path] | None:
        try:
            p = Path(path)
            if not p.is_file():
                return None
            endpoint = json.loads(p.read_text(encoding="utf-8"))
            port, token = int(endpoint["port"]), endpoint["token"]
            if not isinstance(token, str) or not (1 <= port <= 65535):
                return None
            reader, writer = await asyncio.wait_for(
                asyncio.open_connection("127.0.0.1", port, limit=16 << 20),
                timeout_s,
            )
        except (OSError, ValueError, KeyError, TypeError, TimeoutError):
            return None
        return reader, writer, token, port, p

    async def _ensure_persistent_conn(
        self, timeout_s: float = 0.85
    ) -> tuple[asyncio.StreamReader, asyncio.StreamWriter, str, int, Path] | None:
        if self._conn is not None:
            reader, writer, _, _, ctrl_path = self._conn
            if not writer.is_closing() and not reader.at_eof() and ctrl_path.is_file():
                return self._conn
            await self._drop_persistent_conn()

        path = self._resolve_control_path()
        opened = await self._open_windows_fast(path, timeout_s=timeout_s)
        if opened is not None:
            self._conn = opened
        return opened

    async def _maybe_spawn_spacedive(self) -> bool:
        if sys.platform != "win32" or not self.spacedive_exe.is_file():
            return False
        async with self._spawn_lock:
            now = time.monotonic()
            if now - self._last_spawn_mono < SPAWN_COOLDOWN_S:
                return False
            self._last_spawn_mono = now
            creationflags = (
                getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
                | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0x00000200)
            )
            try:
                subprocess.Popen(
                    [str(self.spacedive_exe), "--minimized"],
                    cwd=str(self.spacedive_exe.parent.parent),
                    stdin=subprocess.DEVNULL,
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    close_fds=True,
                    creationflags=creationflags,
                )
                return True
            except OSError as exc:
                sys.stderr.write(f"[spacedive-mcp] Failed to auto-spawn Spacedive.exe: {exc}\n")
                sys.stderr.flush()
                return False

    async def _send_control_request(
        self,
        conn: tuple[asyncio.StreamReader, asyncio.StreamWriter, str, int, Path],
        op: str,
        args: dict[str, Any],
    ) -> dict[str, Any] | None:
        """Send one JSON-line request on the persistent socket. Returns `None` on EOF/socket drop."""
        reader, writer, token, _, _ = conn
        request = dict(op=op, **args)
        if token is not None:
            request["token"] = token
        try:
            writer.write(json.dumps(request).encode("utf-8") + b"\n")
            await writer.drain()
            raw = await reader.readline()
            if not raw:
                await self._drop_persistent_conn()
                return None
            return json.loads(raw)
        except (OSError, ValueError):
            await self._drop_persistent_conn()
            return None

    def _resolve_control_path(self) -> Path:
        env_port = os.getenv("SPACEDIVE_PORT", "").strip()
        if env_port.isdigit():
            port = int(env_port)
        else:
            active_file = Path.home() / ".spacedive" / "spacedive-active-port.txt"
            port = 8765
            try:
                if active_file.is_file():
                    cand = active_file.read_text(encoding="utf-8").strip()
                    if cand.isdigit() and Path(socket_path(int(cand))).is_file():
                        port = int(cand)
            except OSError:
                pass
        return Path(socket_path(port))

    def _note_observed_mode(self, op: str, args: dict[str, Any], value: Any) -> None:
        if op == "set_mode" and isinstance(value, dict) and isinstance(value.get("mode"), str):
            self.cached_mode = value["mode"]
        elif op == "observe" and isinstance(value, dict) and isinstance(value.get("mode"), str):
            self.cached_mode = value["mode"]
        elif op == "run_task" and isinstance(args.get("mode"), str) and args["mode"] in VALID_MODES:
            self.cached_mode = args["mode"]
        elif op == "os" and isinstance(args.get("mode"), str) and args["mode"] in VALID_MODES:
            self.cached_mode = args["mode"]

    async def ensure_mode(self, target_mode: str | None) -> None:
        """Switch session mode only when `target_mode` differs from `self.cached_mode`."""
        if target_mode is None:
            return
        if self.cached_mode == target_mode:
            return
        await self.call("set_mode", mode=target_mode)

    async def prewarm(self) -> None:
        """Non-blocking startup check so Spacedive.exe is live and persistent TCP socket is warm."""
        if sys.platform != "win32" or not self.spacedive_exe.is_file():
            return
        try:
            async with self._io_lock:
                path = self._resolve_control_path()
                conn = await self._ensure_persistent_conn(timeout_s=0.35)
                if conn is None:
                    if path.exists():
                        with suppress(OSError):
                            path.unlink(missing_ok=True)
                    await self._maybe_spawn_spacedive()
                    return
                resp = await self._send_control_request(conn, "tasks", {})
                if resp is None:
                    return
                if resp.get("error") == "unauthorized":
                    await self._drop_persistent_conn()
                    with suppress(OSError):
                        path.unlink(missing_ok=True)
                    await self._maybe_spawn_spacedive()
                elif resp.get("offline") is True:
                    await self._maybe_spawn_spacedive()
        except Exception:
            pass

    async def call(self, op: str, **args: Any) -> Any:
        if sys.platform != "win32":
            return await super().call(op, **args)

        async with self._io_lock:
            deadline = time.monotonic() + self.wait_timeout_s
            retried_eof = False

            conn = await self._ensure_persistent_conn(timeout_s=0.90)
            if conn is None:
                path = self._resolve_control_path()
                if path.exists():
                    with suppress(OSError):
                        path.unlink(missing_ok=True)
                if self.spacedive_exe.is_file():
                    await self._maybe_spawn_spacedive()
                    while time.monotonic() < deadline:
                        await asyncio.sleep(0.12)
                        # Dynamically re-read `spacedive-active-port.txt` on every retry iteration!
                        conn = await self._ensure_persistent_conn(timeout_s=0.65)
                        if conn is not None:
                            break

            while conn is not None:
                ctrl_path = conn[4]
                response = await self._send_control_request(conn, op, args)
                if response is None:
                    # Persistent keep-alive socket closed by server (or single-shot legacy control): reconnect once immediately
                    if not retried_eof:
                        retried_eof = True
                        conn = await self._ensure_persistent_conn(timeout_s=0.75)
                        if conn is not None:
                            continue
                    if time.monotonic() >= deadline:
                        break
                    await asyncio.sleep(0.10)
                    conn = await self._ensure_persistent_conn(timeout_s=0.65)
                    continue

                if response.get("error") == "unauthorized":
                    await self._drop_persistent_conn()
                    with suppress(OSError):
                        ctrl_path.unlink(missing_ok=True)
                    conn = None
                elif response.get("offline") is True:
                    if self.spacedive_exe.is_file():
                        await self._maybe_spawn_spacedive()
                    if time.monotonic() >= deadline:
                        break
                    await asyncio.sleep(0.12)
                    conn = await self._ensure_persistent_conn(timeout_s=0.65)
                    continue
                elif (
                    op == "act"
                    and args.get("lines")
                    and response.get("error") == "need a frame and at least one command"
                    and time.monotonic() < deadline
                ):
                    await asyncio.sleep(0.12)
                    conn = await self._ensure_persistent_conn(timeout_s=0.65)
                    continue
                elif "error" in response:
                    self.cached_mode = None
                    raise ValueError(response["error"])
                elif "value" in response:
                    val = response["value"]
                    self._note_observed_mode(op, args, val)
                    return val

                if conn is None and self.spacedive_exe.is_file() and time.monotonic() < deadline:
                    await self._maybe_spawn_spacedive()
                    await asyncio.sleep(0.12)
                    conn = await self._ensure_persistent_conn(timeout_s=0.65)
                else:
                    break

        # Security P0: NEVER fall back to an unmasked in-process `Session(load_config())` on Windows!
        raise RuntimeError(
            "Spacedive desktop session is not connected (timed out after "
            f"{self.wait_timeout_s:.1f}s); ensure Spacedive.exe is running."
        )


VALID_MODES: tuple[str, ...] = ("dry-run", "background", "drive", "guide")
VALID_OS_DOMAINS: tuple[str, ...] = (
    "context",
    "media",
    "system",
    "files",
    "window",
    "app",
    "office",
    "canvas",
)


def _normalize_mode(mode: str | None) -> Mode | None:
    if mode is None:
        return None
    cleaned = str(mode).strip().lower()
    if not cleaned or cleaned in ("none", "null", "current", "default"):
        return None
    if cleaned not in VALID_MODES:
        raise ValueError(f"Unsupported mode {mode!r}; expected one of {VALID_MODES}")
    return cleaned  # type: ignore[return-value]


def _normalize_opt_str(val: str | None) -> str | None:
    if val is None:
        return None
    cleaned = str(val).strip()
    return cleaned if cleaned else None


def _normalize_lines(lines: list[str] | str) -> list[str]:
    if isinstance(lines, str):
        raw = lines.strip()
        if not raw:
            return []
        if raw.startswith("["):
            try:
                parsed = json.loads(raw)
                if isinstance(parsed, list):
                    return [str(item).strip() for item in parsed if str(item).strip()]
            except ValueError:
                pass
        return [ln.strip() for ln in lines.splitlines() if ln.strip()]
    return [str(ln).strip() for ln in lines if str(ln).strip()]


def _flatten_json_schema(raw_schema: dict) -> dict:
    """Inline $defs/$ref and strip nullable anyOf branches for clean MCP host validation."""
    defs = copy.deepcopy(raw_schema.get("$defs") or {})

    def _transform(node):
        if not isinstance(node, dict):
            return node
        if "$ref" in node:
            ref = node["$ref"]
            prefix = "#/$defs/"
            if isinstance(ref, str) and ref.startswith(prefix):
                ref_name = ref[len(prefix):]
                if ref_name in defs:
                    merged = copy.deepcopy(defs[ref_name])
                    for k, v in node.items():
                        if k != "$ref":
                            merged[k] = v
                    return _transform(merged)
        out = {}
        for k, v in node.items():
            if k == "$defs":
                continue
            if isinstance(v, dict):
                out[k] = _transform(v)
            elif isinstance(v, list):
                out[k] = [_transform(item) for item in v]
            else:
                out[k] = v

        if "anyOf" in out and isinstance(out["anyOf"], list):
            non_null = [
                branch
                for branch in out["anyOf"]
                if not (isinstance(branch, dict) and branch.get("type") == "null")
            ]
            had_null = len(non_null) < len(out["anyOf"])
            if len(non_null) == 1:
                chosen = copy.deepcopy(non_null[0])
                del out["anyOf"]
                if had_null and out.get("default") is None:
                    out.pop("default", None)
                for bk, bv in chosen.items():
                    out.setdefault(bk, bv)
            elif len(non_null) > 1:
                out["anyOf"] = non_null
                if had_null and out.get("default") is None:
                    out.pop("default", None)
        return out

    return _transform(copy.deepcopy(raw_schema))


def build(
    bridge: Bridge | None = None,
    host: str = "127.0.0.1",
    port: int = DEFAULT_HTTP_PORT,
    *,
    http: bool = False,
):
    bridge = bridge or SpacediveMcpBridge()

    @asynccontextmanager
    async def lifespan(server):
        prewarm_task = None
        if isinstance(bridge, SpacediveMcpBridge):
            prewarm_task = asyncio.create_task(bridge.prewarm())
        try:
            yield {}
        finally:
            if prewarm_task is not None and not prewarm_task.done():
                prewarm_task.cancel()
            await bridge.close()

    Settings.model_rebuild()
    server_cls = SpacediveLocalHTTP if http else FastMCP
    m = server_cls(
        "spacedive",
        host=host,
        port=port,
        stateless_http=http,
        lifespan=None if http else lifespan,
    )

    @m.tool()
    async def spacedive_observe():
        """Return the latest JPEG, frame sequence, mode, label and task states."""
        data = await bridge.call("observe")
        jpeg = data.pop("jpeg")
        return [
            TextContent(type="text", text=json.dumps(data)),
            ImageContent(type="image", data=jpeg, mimeType="image/jpeg"),
        ]

    @m.tool()
    async def spacedive_run_task(
        text: str,
        mode: str | None = None,
        provider: str | None = None,
        decider: str | None = None,
        wait_seconds: float = 0.0,
    ) -> dict:
        """Start a task in `mode`, or in the app's current mode (Background by default; dry-run
        without the app). Pass `wait_seconds` (e.g. 25) in Voice Mode to wait until completion before
        announcing success, or poll spacedive_task_status with `id` / `task_id`."""
        clean_mode = _normalize_mode(mode)
        clean_provider = _normalize_opt_str(provider)
        clean_decider = _normalize_opt_str(decider)
        res = await bridge.call(
            "run_task",
            text=text,
            mode=clean_mode,
            provider=clean_provider,
            decider=clean_decider,
        )
        tid = res.get("task_id") if isinstance(res, dict) else None
        if isinstance(res, dict) and tid is not None:
            res["task_id_str"] = str(tid)
        wait_cap = min(max(0.0, float(wait_seconds or 0.0)), 90.0)
        if wait_cap > 0.0 and isinstance(tid, int) and isinstance(res, dict):
            deadline = time.monotonic() + wait_cap
            while res.get("state") not in ("done", "stopped") and time.monotonic() < deadline:
                await asyncio.sleep(FAST_TASK_POLL_INTERVAL_S)
                latest = await bridge.call("task_status", id=tid)
                if isinstance(latest, dict):
                    latest["task_id_str"] = str(latest.get("task_id", tid))
                    res = latest
        return res

    @m.tool()
    async def spacedive_task_status(
        id: int | str | None = None,
        task_id: int | str | None = None,
    ) -> dict:
        """Look up one task by the numeric `id` (or `task_id`) spacedive_run_task returned: its state,
        notes and outcome ("needs_input" when it ended on a question for the user,
        "completed", "stopped", or null while running)."""
        raw_id = id if id is not None else task_id
        if raw_id is None or str(raw_id).strip() == "":
            raise ValueError("Provide `id` (or `task_id`) from spacedive_run_task")
        parsed_id = int(str(raw_id).strip())
        try:
            res = await bridge.call("task_status", id=parsed_id)
        except ValueError as exc:
            # Recover gracefully if an LLM rounded trailing digits of a 16-digit session task ID to 0
            if "unknown task" in str(exc) and parsed_id > 10_000 and parsed_id % 100 == 0:
                tasks = await bridge.call("tasks")
                prefix = parsed_id // 1000
                matches = [
                    t
                    for t in (tasks or [])
                    if isinstance(t, dict) and isinstance(t.get("task_id"), int) and t["task_id"] // 1000 == prefix
                ]
                if matches:
                    res = matches[-1]
                else:
                    raise
            else:
                raise
        if isinstance(res, dict) and "task_id" in res:
            res["task_id_str"] = str(res["task_id"])
        return res

    @m.tool()
    async def spacedive_tasks() -> list[dict]:
        """List this session's active, queued, done and stopped tasks, including `outcome`
        ("needs_input", "completed", "stopped", or null while active/queued)."""
        return await bridge.call("tasks")

    @m.tool()
    async def spacedive_act(
        lines: list[str] | str,
        mode: str | None = None,
        verify: bool = False,
    ):
        """Run validated command lines in order through safety in `mode` (switching mode automatically
        if provided while idle) or in the session's current mode. Coordinates are JPEG pixels.
        Defaults to fast `verify=False` (zero settle pause, ideal for batched utility/UIA input such as
        `lines=["press escape", 'type "248*35="']`). Returns `[BEFORE | AFTER + 100px Grid]` visual echo JPEG +
        `temporal_verify` when `verify=True` or automatically for `draw_path`/`two_point`/canvas `drag`."""
        clean_mode = _normalize_mode(mode)
        clean_lines = _normalize_lines(lines)
        if clean_mode is not None:
            if isinstance(bridge, SpacediveMcpBridge):
                await bridge.ensure_mode(clean_mode)
            else:
                await bridge.call("set_mode", mode=clean_mode)
        act_kwargs: dict[str, Any] = {"lines": clean_lines}
        if verify:
            act_kwargs["verify"] = True
        res = await bridge.call("act", **act_kwargs)
        if isinstance(res, dict) and res.get("jpeg_b64"):
            strip_jpeg_b64 = str(res["jpeg_b64"])
            text_payload: dict[str, Any] = {
                "results": res.get("results"),
                "temporal_verify": res.get("temporal_verify") or {},
            }
            if isinstance(res.get("strip_meta"), dict):
                text_payload["strip_meta"] = res["strip_meta"]
            return [
                TextContent(type="text", text=json.dumps(text_payload)),
                ImageContent(type="image", data=strip_jpeg_b64, mimeType="image/jpeg"),
            ]
        if isinstance(res, dict) and "results" in res:
            return res["results"]
        return res

    @m.tool()
    async def spacedive_point(
        instruction: str,
        action: str = "click",
        mode: str | None = None,
        verify: bool = False,
    ):
        """Resolve and act on one named UI target (e.g. 'lagu Everything You Are paling atas',
        'tombol Play', 'kolom pencarian', 'kali', 'sama dengan') via Spacedive's 4-Tier Windows Hybrid Pointer
        (Tier 1: SpacediveUia <15ms -> Tier 1.5: Text Choice -> Tier 2: Mixed-Omni Set-of-Mark #N -> Tier 3: 1:1 HiDPI Zoom).
        Set `action="double"` for media track rows or file items, `mode="drive"` for single-call Voice Mode,
        and `verify=True` only when `[BEFORE | AFTER + Grid]` post-click visual verification is needed (default `verify=False` for instant <15ms UIA clicks)."""
        clean_mode = _normalize_mode(mode)
        if clean_mode is not None:
            if isinstance(bridge, SpacediveMcpBridge):
                await bridge.ensure_mode(clean_mode)
            else:
                await bridge.call("set_mode", mode=clean_mode)
        act_raw = (action or "click").strip().lower().replace("-", "_")
        act_alias = {
            "click": "click",
            "left": "click",
            "left_click": "click",
            "double": "double",
            "double_click": "double",
            "doubleclick": "double",
            "right": "right",
            "right_click": "right",
            "rightclick": "right",
            "move": "move",
            "hover": "move",
        }
        if act_raw not in act_alias:
            raise ValueError(f"Unsupported action {action!r}; expected click, double, right, or move")
        act_clean = act_alias[act_raw]
        prefix = {
            "double": "double click: ",
            "right": "right click: ",
            "move": "move to: ",
        }.get(act_clean, "")
        full_inst = prefix + instruction.strip()
        quoted = full_inst.replace("\\", "\\\\").replace('"', '\\"')
        act_kwargs: dict[str, Any] = {"lines": [f'point "{quoted}"']}
        if verify:
            act_kwargs["verify"] = True
        res = await bridge.call("act", **act_kwargs)
        if verify and isinstance(res, dict) and res.get("jpeg_b64"):
            strip_jpeg_b64 = str(res["jpeg_b64"])
            text_payload = {
                "results": res.get("results"),
                "temporal_verify": res.get("temporal_verify") or {},
            }
            if isinstance(res.get("strip_meta"), dict):
                text_payload["strip_meta"] = res["strip_meta"]
            return [
                TextContent(type="text", text=json.dumps(text_payload)),
                ImageContent(type="image", data=strip_jpeg_b64, mimeType="image/jpeg"),
            ]
        if isinstance(res, dict) and "results" in res:
            return res["results"]
        return res

    @m.tool()
    async def spacedive_decide(questions: list[Decision]) -> list[dict]:
        """Ask predicate, choice (options) or score (levels) questions about the screen without acting."""
        return await bridge.call("decide", questions=[q.model_dump() for q in questions])

    @m.tool()
    async def spacedive_stop() -> dict:
        """Cancel the current task and pending commands. A fresh frame is required to resume."""
        return await bridge.call("stop")

    @m.tool()
    async def spacedive_set_mode(mode: str) -> dict:
        """Select a supported input mode while idle. Only the app can grant drive consent."""
        clean_mode = _normalize_mode(mode)
        if clean_mode is None:
            raise ValueError(f"Provide a valid mode: {VALID_MODES}")
        return await bridge.call("set_mode", mode=clean_mode)

    @m.tool()
    async def spacedive_os(
        domain: str,
        action: str = "status",
        target: str = "",
        target2: str = "",
        value: str = "",
        amount: float = -1.0,
        limit: int = 15,
        mode: str = "",
    ):
        """Unified Windows 11 Deep OS Symbiosis, Productivity COM & 120Hz Canvas/TradingView/CapCut gateway (<5-35ms).
        Domains:
        - `context`: `action="snapshot"` -> foreground window, active Explorer tab folder + `selected_files`, scrubbed browser URL, IDE title, active Office selection, GSMTC Now Playing, volume/brightness/theme/battery, clipboard metadata.
        - `media`: `status` | `play` | `pause` | `toggle` | `next` | `prev` (optional `target` app filter e.g. "spotify").
        - `system`: `status` | `volume` (`amount=0..100` or `value="+10"`/`"-10"`, optional `target` app mixer) | `mute` (`value="on"|"off"|"toggle"`, optional `target` app) | `brightness` (`amount=0..100` or `value="+15"`) | `theme` (`value="dark"|"light"|"toggle"`) | `settings` (`target` slug e.g. "bluetooth", "wifi", "sound", "focus").
        - `files`: `search` (`target` query, optional `target2` scope/ext, `limit`) | `explorer_selected` | `explorer_select` (`target` path).
        - `window`: `list` | `snap` (`target` app/fg, `value` in left|right|top|bottom|top-left|top-right|bottom-left|bottom-right|center|maximize|minimize|restore) | `split` (`target` App A, `target2` App B, `amount=0.5`) | `pin` (`value="on"|"off"|"toggle"`) | `focus_mode` (`value="on"|"restore"`) | `desktop` (`value="1"|"2"|"next"|"prev"|"new"|"close"|"status"` to swipe/switch Windows 11 Virtual Desktops—auto-creates Desktop N+1 if needed—or pass `target` app name to move that window via `IVirtualDesktopManager`) | `close` (`SafetyGate` confirm).
        - `app`: `catalog` (`target` filter) | `launch` (`target` Win32/MSIX/UWP/PWA name or AUMID) | `open_uri` (`target` allowlisted URI e.g. "spotify:search:...") | `calculate` (`value` math expression e.g. "248*35" -> atomic <40ms Windows Calculator burst + <5ms UIA `CalculatorResults` readback) | `ide_goto` (`target` local path, `value="line:col"`, `target2="code"|"antigravity"|"cursor"`).
        - `office`: `status` | `read` (`target` range/"selection"/"used_range"/"outline", `target2` sheet/slide) | `write` (`target` cell/range/shape, `value` plain text or `=FORMULA`) | `undo` (flies 120Hz Manta + Liquid Glass `highlight` to `rect_phys`).
        - `canvas`: `inspect_menu` (`target`="auto"|"top"|"left"|"right"|"popup"|"all", optional `target2` app filter -> returns 1:1 HiDPI `#N` + `★ ACTIVE` ribbon/popup JPEG + `HelpText`/`AutomationId` + `frame_center`) | `hover_probe` (`value`="X,Y" frame px or `#N` or `target` button description -> glides cursor 360ms, reads live tooltip + 1:1 `560x320` crop JPEG) | `verify_canvas` (optional `value`="X,Y,W,H" -> AI-only `100px` coordinate grid JPEG) | `draw_path` (`value` SVG M/L/H/V/Q/C/Z or JSON `[[[x,y],...]]` 120Hz cursor vector drawing with Auto-Canvas Focus Guard + `[BEFORE | AFTER + Grid]` visual echo) | `two_point` (`value="X1,Y1,X2,Y2"`, optional `target`="rectangle"|"trendline"|"fib" 2-click CAD placement + `[BEFORE | AFTER + Grid]` visual echo) | `tv_timeframe` (`value`="1"|"5"|"15"|"1H"|"4H"|"1D"|"1W") | `chart_crop` (returns 1:1 HiDPI Price-Axis JPEG strip stamped with `Y=` frame ruler ticks) | `capcut_drafts` (`target` optional draft name) | `capcut_action` (`target`="play_pause"|"split"|"split_all"|"ripple_trim_left"|"ripple_trim_right"|"step_frame"|"prev_cut"|"next_cut"|"zoom_in"|"zoom_out"|"zoom_fit"|"marker"|"undo"|"scrub")."""
        clean_domain = str(domain or "").strip().lower()
        if clean_domain not in VALID_OS_DOMAINS:
            raise ValueError(f"Unsupported domain {domain!r}; expected one of {VALID_OS_DOMAINS}")
        raw_act = str(action or "").strip().lower().replace("-", "_")
        if not raw_act:
            clean_action = "snapshot" if clean_domain == "context" else "status"
        elif clean_domain == "context" and raw_act == "status":
            clean_action = "snapshot"
        else:
            clean_action = raw_act
        clean_mode = _normalize_mode(mode)
        clean_limit = max(1, min(100, int(limit if limit is not None else 15)))
        clean_amount = float(amount if amount is not None else -1.0)
        if not (clean_amount == clean_amount and abs(clean_amount) != float("inf")):
            raise ValueError("`amount` must be a finite number")

        res = await bridge.call(
            "os",
            domain=clean_domain,
            action=clean_action,
            target=str(target or "").strip(),
            target2=str(target2 or "").strip(),
            value=str(value or ""),
            amount=clean_amount,
            limit=clean_limit,
            mode=clean_mode or "",
        )
        if (
            clean_domain == "canvas"
            and clean_action
            in (
                "chart_crop",
                "inspect_menu",
                "inspect_toolbar",
                "hover_probe",
                "verify_canvas",
                "draw_path",
                "two_point",
            )
            and isinstance(res, dict)
            and res.get("jpeg_b64")
        ):
            meta = dict(res)
            jpeg_b64 = str(meta.pop("jpeg_b64"))
            return [
                TextContent(type="text", text=json.dumps(meta)),
                ImageContent(type="image", data=jpeg_b64, mimeType="image/jpeg"),
            ]
        return res

    for tool in m._tool_manager.list_tools():
        flat = _flatten_json_schema(tool.parameters)
        props = flat.get("properties")
        if isinstance(props, dict):
            if tool.name == "spacedive_act" and "lines" in props:
                props["lines"] = {
                    "items": {"type": "string"},
                    "title": "Lines",
                    "type": "array",
                }
            if "mode" in props and isinstance(props["mode"], dict):
                if tool.name == "spacedive_os":
                    props["mode"]["enum"] = ["", *VALID_MODES]
                else:
                    props["mode"]["enum"] = list(VALID_MODES)
                props["mode"]["type"] = "string"
            if tool.name == "spacedive_point" and "action" in props and isinstance(props["action"], dict):
                props["action"]["enum"] = ["click", "double", "right", "move"]
                props["action"]["type"] = "string"
            if tool.name == "spacedive_os" and "domain" in props and isinstance(props["domain"], dict):
                props["domain"]["enum"] = list(VALID_OS_DOMAINS)
                props["domain"]["type"] = "string"
        tool.parameters = flat

    return m


def run(http: str | None = None) -> None:
    if not http:
        build().run()
        return
    host, port = http.rsplit(":", 1)
    if host != "127.0.0.1":
        raise ValueError("MCP HTTP requires 127.0.0.1")

    async def serve_http() -> None:
        bridge = SpacediveMcpBridge()
        try:
            await build(bridge, host, int(port), http=True).run_streamable_http_async()
        finally:
            await bridge.close()

    asyncio.run(serve_http())


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Spacedive MCP Server Entrypoint")
    parser.add_argument(
        "--http",
        default=None,
        metavar=f"127.0.0.1:{DEFAULT_HTTP_PORT}",
        help="Serve Streamable HTTP instead of stdio",
    )
    args, _ = parser.parse_known_args(argv)
    run(args.http)
    return 0


if __name__ == "__main__":
    sys.exit(main())
