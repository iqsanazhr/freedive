"""Patched Freefall MCP server entrypoint for Freedive PRISM on Windows 11.

1. Applies `freefall_win_patch.apply()` so all Freefall modules use the Windows
   bounds-clamped `dispatch.stale`, Win32 `act.ax`, and Windows `open` / `ctrl+v`
   prompts without touching `C:\\Program Files\\Freefall`.
2. Auto-attaches to live Freedive (`~/.freefall/control-8765.json`): if missing
   or stale/refused, removes the stale endpoint file, launches
   `D:\\hermes\\freedive\\bin\\Freedive.exe --minimized` (without leaking MCP
   stdio handles), and waits up to 5.0s for a live `/v1/session` attachment.
3. Exposes all 9 standard `freefall_*` MCP tools with 100% compatible names and
   schemas, plus an optional `mode` argument on `freefall_act(lines, mode=None)`
   for single-round-trip Antigravity Voice Mode execution.
"""

from __future__ import annotations

import argparse
import asyncio
from contextlib import asynccontextmanager
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import time

SRC_DIR = Path(__file__).resolve().parent
if str(SRC_DIR) not in sys.path:
    sys.path.insert(0, str(SRC_DIR))

import freefall_win_patch

freefall_win_patch.apply()

from typing import Literal
from mcp.server.fastmcp import FastMCP
from mcp.server.fastmcp.server import Settings
from mcp.types import ImageContent, TextContent

from freefall.config import load_config
from freefall.mcp import Bridge, Decision, LocalHTTP, Mode
from freefall.server import Session, socket_path

ROOT_DIR = SRC_DIR.parent
FREEDIVE_EXE = ROOT_DIR / "bin" / "Freedive.exe"
ATTACH_WAIT_TIMEOUT_S = 5.0
SPAWN_COOLDOWN_S = 6.0


class FreediveMcpBridge(Bridge):
    """MCP control bridge that ensures attachment to live Freedive on port 8765."""

    def __init__(self, freedive_exe: Path = FREEDIVE_EXE, wait_timeout_s: float = ATTACH_WAIT_TIMEOUT_S) -> None:
        super().__init__()
        self.freedive_exe = Path(freedive_exe)
        self.wait_timeout_s = float(wait_timeout_s)
        self._last_spawn_mono: float = -999.0
        self._spawn_lock = asyncio.Lock()

    @staticmethod
    async def _open_windows_fast(path: str | Path, timeout_s: float = 1.0):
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
        return reader, writer, token

    async def _maybe_spawn_freedive(self) -> bool:
        if sys.platform != "win32" or not self.freedive_exe.is_file():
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
                    [str(self.freedive_exe), "--minimized"],
                    cwd=str(self.freedive_exe.parent.parent),
                    stdin=subprocess.DEVNULL,
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    close_fds=True,
                    creationflags=creationflags,
                )
                return True
            except OSError as exc:
                sys.stderr.write(f"[freedive-mcp] Failed to auto-spawn Freedive.exe: {exc}\n")
                sys.stderr.flush()
                return False

    async def _send_control_request(self, conn, op: str, args: dict) -> dict:
        reader, writer, token = conn
        request = dict(op=op, **args)
        if token is not None:
            request["token"] = token
        try:
            writer.write(json.dumps(request).encode("utf-8") + b"\n")
            await writer.drain()
            raw = await reader.readline()
            if not raw:
                return {}
            return json.loads(raw)
        finally:
            writer.close()

    def _resolve_control_path(self) -> Path:
        env_port = os.getenv("FREEFALL_PORT", "").strip()
        if env_port.isdigit():
            port = int(env_port)
        else:
            active_file = Path.home() / ".freefall" / "freedive-active-port.txt"
            port = 8765
            try:
                if active_file.is_file():
                    cand = active_file.read_text(encoding="utf-8").strip()
                    if cand.isdigit() and Path(socket_path(int(cand))).is_file():
                        port = int(cand)
            except OSError:
                pass
        return Path(socket_path(port))

    async def prewarm(self) -> None:
        """Non-blocking startup check so Freedive.exe is live without delaying MCP initialize."""
        if sys.platform != "win32" or not self.freedive_exe.is_file():
            return
        try:
            path = self._resolve_control_path()
            conn = await self._open_windows_fast(path, timeout_s=0.35)
            if conn is None:
                if path.exists():
                    try:
                        path.unlink(missing_ok=True)
                    except OSError:
                        pass
                await self._maybe_spawn_freedive()
                return
            resp = await self._send_control_request(conn, "tasks", {})
            if resp.get("error") == "unauthorized":
                try:
                    path.unlink(missing_ok=True)
                except OSError:
                    pass
                await self._maybe_spawn_freedive()
            elif resp.get("offline") is True:
                await self._maybe_spawn_freedive()
        except Exception:
            pass

    async def call(self, op: str, **args):
        path = self._resolve_control_path()

        if sys.platform != "win32":
            return await super().call(op, **args)

        deadline = time.monotonic() + self.wait_timeout_s
        conn = await self._open_windows_fast(path, timeout_s=1.0)
        if conn is None:
            # Endpoint missing or TCP port refused connection: delete stale endpoint and launch Freedive.
            if path.exists():
                try:
                    path.unlink(missing_ok=True)
                except OSError:
                    pass
            if self.freedive_exe.is_file():
                await self._maybe_spawn_freedive()
                while time.monotonic() < deadline:
                    await asyncio.sleep(0.15)
                    conn = await self._open_windows_fast(path, timeout_s=0.75)
                    if conn is not None:
                        break

        while conn is not None:
            response = await self._send_control_request(conn, op, args)
            if response.get("error") == "unauthorized":
                # Stale token from an older run: remove and attempt re-attach within deadline.
                try:
                    path.unlink(missing_ok=True)
                except OSError:
                    pass
                conn = None
            elif response.get("offline") is True:
                # `freedive_serve.py` is listening, waiting for `freedive_bridge.py` /v1/session handshake.
                if self.freedive_exe.is_file():
                    await self._maybe_spawn_freedive()
                if time.monotonic() >= deadline:
                    break
                await asyncio.sleep(0.15)
                conn = await self._open_windows_fast(path, timeout_s=0.75)
                continue
            elif (
                op == "act"
                and args.get("lines")
                and response.get("error") == "need a frame and at least one command"
                and time.monotonic() < deadline
            ):
                # Session connected moments ago; wait briefly for frame #1 from frame_pump.
                await asyncio.sleep(0.15)
                conn = await self._open_windows_fast(path, timeout_s=0.75)
                continue
            elif "error" in response:
                raise ValueError(response["error"])
            elif "value" in response:
                await self.close()
                return response["value"]

            if conn is None and self.freedive_exe.is_file() and time.monotonic() < deadline:
                await self._maybe_spawn_freedive()
                await asyncio.sleep(0.15)
                conn = await self._open_windows_fast(path, timeout_s=0.75)
            else:
                break

        if not self.local:
            self.local = Session(load_config())
        return await self.local.call(op, **args)


VALID_MODES: tuple[str, ...] = ("dry-run", "background", "drive", "guide")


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


def build(bridge: Bridge | None = None, host: str = "127.0.0.1", port: int = 8766, *, http: bool = False):
    bridge = bridge or FreediveMcpBridge()

    @asynccontextmanager
    async def lifespan(server):
        prewarm_task = None
        if isinstance(bridge, FreediveMcpBridge):
            prewarm_task = asyncio.create_task(bridge.prewarm())
        try:
            yield {}
        finally:
            if prewarm_task is not None and not prewarm_task.done():
                prewarm_task.cancel()
            await bridge.close()

    Settings.model_rebuild()
    server_cls = LocalHTTP if http else FastMCP
    m = server_cls(
        "freefall",
        host=host,
        port=port,
        stateless_http=http,
        lifespan=None if http else lifespan,
    )

    @m.tool()
    async def freefall_observe():
        """Return the latest JPEG, frame sequence, mode, label and task states."""
        data = await bridge.call("observe")
        jpeg = data.pop("jpeg")
        return [
            TextContent(type="text", text=json.dumps(data)),
            ImageContent(type="image", data=jpeg, mimeType="image/jpeg"),
        ]

    @m.tool()
    async def freefall_run_task(
        text: str,
        mode: str | None = None,
        provider: str | None = None,
        decider: str | None = None,
        wait_seconds: float = 0.0,
    ) -> dict:
        """Start a task in `mode`, or in the app's current mode (Background by default; dry-run
        without the app). Pass `wait_seconds` (e.g. 25) in Voice Mode to wait until completion before
        announcing success, or poll freefall_task_status with `id` / `task_id`."""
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
                await asyncio.sleep(0.4)
                latest = await bridge.call("task_status", id=tid)
                if isinstance(latest, dict):
                    latest["task_id_str"] = str(latest.get("task_id", tid))
                    res = latest
        return res

    @m.tool()
    async def freefall_task_status(
        id: int | str | None = None,
        task_id: int | str | None = None,
    ) -> dict:
        """Look up one task by the numeric `id` (or `task_id`) freefall_run_task returned: its state,
        notes and outcome ("needs_input" when it ended on a question for the user,
        "completed", "stopped", or null while running)."""
        raw_id = id if id is not None else task_id
        if raw_id is None or str(raw_id).strip() == "":
            raise ValueError("Provide `id` (or `task_id`) from freefall_run_task")
        parsed_id = int(str(raw_id).strip())
        try:
            res = await bridge.call("task_status", id=parsed_id)
        except ValueError as exc:
            # Recover gracefully if an LLM rounded trailing digits of a 16-digit session task ID to 0
            if "unknown task" in str(exc) and parsed_id > 10_000 and parsed_id % 100 == 0:
                tasks = await bridge.call("tasks")
                prefix = parsed_id // 1000
                matches = [
                    t for t in (tasks or []) if isinstance(t, dict) and isinstance(t.get("task_id"), int) and t["task_id"] // 1000 == prefix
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
    async def freefall_tasks() -> list[dict]:
        """List this session's active, queued, done and stopped tasks, including `outcome`
        ("needs_input", "completed", "stopped", or null while active/queued)."""
        return await bridge.call("tasks")

    @m.tool()
    async def freefall_act(lines: list[str] | str, mode: str | None = None) -> list[str]:
        """Run validated command lines in order through safety in `mode` (switching mode automatically
        if provided while idle) or in the session's current mode. Coordinates are JPEG pixels."""
        clean_mode = _normalize_mode(mode)
        clean_lines = _normalize_lines(lines)
        if clean_mode is not None:
            await bridge.call("set_mode", mode=clean_mode)
        return await bridge.call("act", lines=clean_lines)

    @m.tool()
    async def freefall_point(
        instruction: str,
        action: str = "click",
        mode: str | None = None,
    ) -> list[str]:
        """Resolve and act on one named UI target (e.g. 'lagu Everything You Are paling atas',
        'tombol Play', 'kolom pencarian') via Freedive's 3-Tier Windows Hybrid Pointer
        (Tier 1: FreediveUia <15ms -> Tier 2: Foreground-cropped gemini-computer-use -> Tier 3: 1:1 HiDPI Zoom).
        Set `action="double"` for media track rows or file items, and `mode="drive"` for single-call Voice Mode."""
        clean_mode = _normalize_mode(mode)
        if clean_mode is not None:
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
        return await bridge.call("act", lines=[f'point "{quoted}"'])

    @m.tool()
    async def freefall_decide(questions: list[Decision]) -> list[dict]:
        """Ask predicate, choice (options) or score (levels) questions about the screen without acting."""
        return await bridge.call("decide", questions=[q.model_dump() for q in questions])

    @m.tool()
    async def freefall_stop() -> dict:
        """Cancel the current task and pending commands. A fresh frame is required to resume."""
        return await bridge.call("stop")

    @m.tool()
    async def freefall_set_mode(mode: str) -> dict:
        """Select a supported input mode while idle. Only the app can grant drive consent."""
        clean_mode = _normalize_mode(mode)
        if clean_mode is None:
            raise ValueError(f"Provide a valid mode: {VALID_MODES}")
        return await bridge.call("set_mode", mode=clean_mode)

    for tool in m._tool_manager.list_tools():
        flat = _flatten_json_schema(tool.parameters)
        props = flat.get("properties")
        if isinstance(props, dict):
            if tool.name == "freefall_act" and "lines" in props:
                props["lines"] = {
                    "items": {"type": "string"},
                    "title": "Lines",
                    "type": "array",
                }
            if "mode" in props and isinstance(props["mode"], dict):
                props["mode"]["enum"] = list(VALID_MODES)
                props["mode"]["type"] = "string"
            if tool.name == "freefall_point" and "action" in props and isinstance(props["action"], dict):
                props["action"]["enum"] = ["click", "double", "right", "move"]
                props["action"]["type"] = "string"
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
        bridge = FreediveMcpBridge()
        try:
            await build(bridge, host, int(port), http=True).run_streamable_http_async()
        finally:
            await bridge.close()

    asyncio.run(serve_http())


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Freedive PRISM MCP Server Entrypoint")
    parser.add_argument("--http", default=None, metavar="127.0.0.1:8766", help="Serve Streamable HTTP instead of stdio")
    args, _ = parser.parse_known_args(argv)
    run(args.http)
    return 0


if __name__ == "__main__":
    sys.exit(main())
