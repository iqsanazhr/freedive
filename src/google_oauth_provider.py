"""Google OAuth (Plan Ultra) provider for Spacedive via official Antigravity (`agy acp`) stdio JSON-RPC.

Runs the user's own authenticated `agy` CLI in locked-down ACP stdio mode
(`agy acp --stdio --sandbox --include-default-customizations=false`).

Security & architecture guarantees:
- Never reads, copies, or forwards Google OAuth tokens or credential files.
- Reuses one persistent `agy acp` subprocess per event loop for low latency.
- Every `stream()` call runs an ephemeral session in an empty temp directory with
  `mcpServers: []` and cancels any tool permission request so the model acts
  strictly as a pure multimodal vision-to-DSL planner.
- Streams inline JPEG screenshots (`type: "image"`) natively and yields text
  chunks live into Spacedive's LineParser and SafetyGate.
"""

from __future__ import annotations

import asyncio
import atexit
from contextlib import suppress
import json
import os
from pathlib import Path
import shutil
import tempfile
import weakref
from typing import Any, AsyncIterator, Sequence

from freefall.providers.base import Frame, Message, ProviderError, StreamTiming, ToolSpec

DEFAULT_MODEL = "gemini-4-hydrogen-low"
READ_TIMEOUT_S = 120.0
INIT_TIMEOUT_S = 25.0
SESSION_TIMEOUT_S = 25.0

ACP_PLANNER_PREAMBLE = (
    "You are acting strictly as Spacedive's vision-to-command planner.\n"
    "CRITICAL RULES:\n"
    "- Do NOT call any tools, shell commands, file readers, web searches, or MCP tools.\n"
    "- Do NOT explain your reasoning outside the requested format.\n"
    "- Output ONLY the exact response or Spacedive DSL command lines requested below.\n"
    "- WAJIB berbahasa Indonesia yang natural, ramah, dan ringkas pada setiap isi `say \"...\"`, `done \"...\"`, dan `answer \"...\"` (kecuali pengguna secara eksplisit meminta bahasa lain). Tetap gunakan verb DSL berbahasa Inggris (`click`, `press`, `type`, `open`, `say`, `done`, dll.).\n"
)

MINIMAL_THINKING_DIRECTIVE = (
    "- THINKING MODE = MINIMAL: Respond immediately with minimal internal reasoning, "
    "zero chain-of-thought preamble, and direct concise DSL commands.\n"
)


def find_agy_bin() -> str | None:
    """Locate the installed `agy` CLI binary without modifying or installing anything."""
    env_bin = os.environ.get("SPACEDIVE_AGY_BIN", "").strip()
    if env_bin:
        p = Path(env_bin)
        if p.is_absolute() and p.is_file():
            return str(p)

    which_bin = shutil.which("agy")
    if which_bin and Path(which_bin).is_file():
        return which_bin

    local_app = os.environ.get("LOCALAPPDATA", "").strip()
    if local_app:
        cand = Path(local_app) / "agy" / "bin" / "agy.exe"
        if cand.is_file():
            return str(cand)

    fallback = Path.home() / "AppData" / "Local" / "agy" / "bin" / "agy.exe"
    if fallback.is_file():
        return str(fallback)
    return None


def is_google_oauth_available() -> bool:
    """Return True if the `agy` CLI binary is installed locally."""
    return find_agy_bin() is not None


def _format_messages(messages: list[Message], *, minimal_thinking: bool = False) -> str:
    preamble = ACP_PLANNER_PREAMBLE + (MINIMAL_THINKING_DIRECTIVE if minimal_thinking else "")
    parts: list[str] = [preamble]
    system_blocks = [m.content.strip() for m in messages if m.role == "system" and m.content.strip()]
    if system_blocks:
        parts.append("=== SYSTEM INSTRUCTIONS ===\n" + "\n\n".join(system_blocks))

    conv_lines: list[str] = []
    for m in messages:
        if m.role == "system":
            continue
        role_label = "ASSISTANT" if m.role == "assistant" else "USER"
        conv_lines.append(f"[{role_label}]\n{m.content}")
    if conv_lines:
        parts.append("=== CONVERSATION ===\n" + "\n\n".join(conv_lines))

    return "\n\n".join(parts)


class _AgyAcpClient:
    """Persistent `agy acp --stdio` process shared per asyncio event loop."""

    def __init__(self, agy_bin: str) -> None:
        self.agy_bin = agy_bin
        self._proc: asyncio.subprocess.Process | None = None
        self._lock = asyncio.Lock()
        self._req_id = 0
        self._initialized = False
        self._tmpdir = tempfile.mkdtemp(prefix="spacedive_agy_acp_")

    def _next_id(self) -> int:
        self._req_id += 1
        return self._req_id

    async def _ensure_started(self) -> None:
        if self._proc is not None and self._proc.returncode is None and self._initialized:
            return
        await self.close()

        creationflags = 0x08000000 if os.name == "nt" else 0  # CREATE_NO_WINDOW
        try:
            self._proc = await asyncio.create_subprocess_exec(
                self.agy_bin,
                "acp",
                "--stdio",
                "--sandbox",
                "--include-default-customizations=false",
                stdin=asyncio.subprocess.PIPE,
                stdout=asyncio.subprocess.PIPE,
                stderr=asyncio.subprocess.PIPE,
                cwd=self._tmpdir,
                limit=16 * 1024 * 1024,
                creationflags=creationflags,
            )
        except Exception as exc:
            raise ProviderError(f"Failed to start agy ACP server ({self.agy_bin}): {exc}") from exc

        init_id = self._next_id()
        await self._send(
            {
                "jsonrpc": "2.0",
                "id": init_id,
                "method": "initialize",
                "params": {"protocolVersion": 1, "clientCapabilities": {}},
            }
        )
        resp = await self._read_until_id(init_id, timeout=INIT_TIMEOUT_S)
        if "error" in resp:
            err_msg = resp["error"].get("message", str(resp["error"]))
            await self.close()
            raise ProviderError(f"agy ACP initialize failed: {err_msg}")
        self._initialized = True

    async def _send(self, payload: dict[str, Any]) -> None:
        proc = self._proc
        if proc is None or proc.stdin is None or proc.returncode is not None:
            raise ProviderError("agy ACP process is not running")
        line = (json.dumps(payload, separators=(",", ":")) + "\n").encode("utf-8")
        proc.stdin.write(line)
        await proc.stdin.drain()

    async def _readline(self, timeout: float) -> dict[str, Any]:
        proc = self._proc
        if proc is None or proc.stdout is None:
            raise ProviderError("agy ACP stdout unavailable")
        while True:
            try:
                raw = await asyncio.wait_for(proc.stdout.readline(), timeout=timeout)
            except asyncio.TimeoutError as exc:
                raise ProviderError(f"agy ACP timed out after {timeout:.0f}s") from exc
            if not raw:
                stderr_hint = ""
                if proc.stderr is not None:
                    with suppress(Exception):
                        err_bytes = await asyncio.wait_for(proc.stderr.read(2048), timeout=0.5)
                        stderr_hint = err_bytes.decode("utf-8", errors="replace").strip()
                raise ProviderError(
                    f"agy ACP exited unexpectedly (code={proc.returncode})"
                    + (f": {stderr_hint}" if stderr_hint else "")
                )
            text = raw.decode("utf-8", errors="replace").strip()
            if not text:
                continue
            try:
                msg = json.loads(text)
            except json.JSONDecodeError:
                continue
            if isinstance(msg, dict):
                return msg

    async def _handle_server_request(self, msg: dict[str, Any]) -> None:
        """Deny any tool permission request so ACP stays pure text-DSL."""
        method = msg.get("method")
        req_id = msg.get("id")
        if req_id is None:
            return
        if method == "session/request_permission":
            await self._send(
                {
                    "jsonrpc": "2.0",
                    "id": req_id,
                    "result": {"outcome": {"outcome": "cancelled"}},
                }
            )
        else:
            await self._send(
                {
                    "jsonrpc": "2.0",
                    "id": req_id,
                    "error": {"code": -32601, "message": f"Method not supported by Spacedive: {method}"},
                }
            )

    async def _read_until_id(self, target_id: int, timeout: float) -> dict[str, Any]:
        while True:
            msg = await self._readline(timeout)
            if "method" in msg and "id" in msg:
                await self._handle_server_request(msg)
                continue
            if msg.get("id") == target_id:
                return msg

    async def stream_turn(
        self,
        model: str,
        messages: list[Message],
        images: Sequence[Frame],
        timing: StreamTiming,
    ) -> AsyncIterator[str]:
        async with self._lock:
            await self._ensure_started()

            # 1. Create ephemeral session with zero MCP servers
            new_id = self._next_id()
            await self._send(
                {
                    "jsonrpc": "2.0",
                    "id": new_id,
                    "method": "session/new",
                    "params": {"cwd": self._tmpdir, "mcpServers": []},
                }
            )
            new_resp = await self._read_until_id(new_id, timeout=SESSION_TIMEOUT_S)
            if "error" in new_resp:
                err_msg = new_resp["error"].get("message", str(new_resp["error"]))
                if "auth" in err_msg.lower() or "login" in err_msg.lower() or "401" in err_msg:
                    raise ProviderError(
                        "Google OAuth belum login di agy CLI. Jalankan `agy login` di terminal lalu coba lagi."
                    )
                raise ProviderError(f"agy ACP session/new failed: {err_msg}")

            session_id = str((new_resp.get("result") or {}).get("sessionId") or "")
            if not session_id:
                raise ProviderError("agy ACP session/new returned no sessionId")

            try:
                # 2. Switch to requested Google OAuth Plan Ultra model
                #    Supports `gemini-helium-minimal` natively when exposed by backend,
                #    gracefully falling back to `gemini-helium-low` + minimal thinking directive otherwise.
                minimal_mode = bool(model and model.lower().endswith("-minimal"))
                if model:
                    set_id = self._next_id()
                    await self._send(
                        {
                            "jsonrpc": "2.0",
                            "id": set_id,
                            "method": "session/set_model",
                            "params": {"sessionId": session_id, "modelId": model},
                        }
                    )
                    set_resp = await self._read_until_id(set_id, timeout=SESSION_TIMEOUT_S)
                    if "error" in set_resp:
                        err_msg = set_resp["error"].get("message", str(set_resp["error"]))
                        if minimal_mode and "unknown model" in err_msg.lower():
                            fallback_model = model[:-8] + "-low"
                            fb_id = self._next_id()
                            await self._send(
                                {
                                    "jsonrpc": "2.0",
                                    "id": fb_id,
                                    "method": "session/set_model",
                                    "params": {"sessionId": session_id, "modelId": fallback_model},
                                }
                            )
                            fb_resp = await self._read_until_id(fb_id, timeout=SESSION_TIMEOUT_S)
                            if "error" in fb_resp:
                                fb_err = fb_resp["error"].get("message", str(fb_resp["error"]))
                                raise ProviderError(f"agy ACP set_model({fallback_model!r}) failed: {fb_err}")
                        else:
                            raise ProviderError(f"agy ACP set_model({model!r}) failed: {err_msg}")

                # 3. Build multimodal prompt (images + formatted messages)
                prompt_blocks: list[dict[str, Any]] = []
                for frame in images:
                    prompt_blocks.append(
                        {
                            "type": "image",
                            "data": frame.b64(),
                            "mimeType": frame.mime,
                        }
                    )
                prompt_blocks.append(
                    {"type": "text", "text": _format_messages(messages, minimal_thinking=minimal_mode)}
                )

                prompt_id = self._next_id()
                await self._send(
                    {
                        "jsonrpc": "2.0",
                        "id": prompt_id,
                        "method": "session/prompt",
                        "params": {
                            "sessionId": session_id,
                            "prompt": prompt_blocks,
                        },
                    }
                )

                # 4. Stream text chunks until prompt response arrives
                while True:
                    msg = await self._readline(timeout=READ_TIMEOUT_S)
                    if "method" in msg and "id" in msg:
                        await self._handle_server_request(msg)
                        continue
                    if msg.get("method") == "session/update":
                        params = msg.get("params") or {}
                        if params.get("sessionId") != session_id:
                            continue
                        update = params.get("update") or {}
                        if update.get("sessionUpdate") == "agent_message_chunk":
                            content = update.get("content") or {}
                            if content.get("type") == "text":
                                chunk = content.get("text") or ""
                                if chunk:
                                    timing.mark_token()
                                    yield chunk
                        continue
                    if msg.get("id") == prompt_id:
                        if "error" in msg:
                            err_msg = msg["error"].get("message", str(msg["error"]))
                            raise ProviderError(f"agy ACP prompt error: {err_msg}")
                        usage = (msg.get("result") or {}).get("usage") or {}
                        if isinstance(usage, dict):
                            if "inputTokens" in usage:
                                timing.input_tokens = usage.get("inputTokens")
                            if "outputTokens" in usage:
                                timing.output_tokens = usage.get("outputTokens")
                        timing.mark_done()
                        return
            finally:
                # 5. Close ephemeral session cleanly
                with suppress(Exception):
                    close_id = self._next_id()
                    await self._send(
                        {
                            "jsonrpc": "2.0",
                            "id": close_id,
                            "method": "session/close",
                            "params": {"sessionId": session_id},
                        }
                    )
                    await self._read_until_id(close_id, timeout=5.0)

    async def close(self) -> None:
        self._initialized = False
        proc = self._proc
        self._proc = None
        if proc is not None and proc.returncode is None:
            with suppress(Exception):
                proc.terminate()
            with suppress(Exception):
                await asyncio.wait_for(proc.wait(), timeout=2.0)
            if proc.returncode is None:
                with suppress(Exception):
                    proc.kill()

    def close_sync(self) -> None:
        self._initialized = False
        proc = self._proc
        self._proc = None
        if proc is not None:
            if proc.returncode is None:
                with suppress(Exception):
                    proc.terminate()
            transport = getattr(proc, "_transport", None)
            if transport is not None:
                with suppress(Exception):
                    transport.close()
        with suppress(Exception):
            shutil.rmtree(self._tmpdir, ignore_errors=True)


_LOOP_CLIENTS: "weakref.WeakKeyDictionary[asyncio.AbstractEventLoop, dict[str, _AgyAcpClient]]" = (
    weakref.WeakKeyDictionary()
)
_ALL_CLIENTS: list[_AgyAcpClient] = []


def _cleanup_all_clients() -> None:
    for client in list(_ALL_CLIENTS):
        client.close_sync()
    _ALL_CLIENTS.clear()


atexit.register(_cleanup_all_clients)


def _get_client(agy_bin: str) -> _AgyAcpClient:
    loop = asyncio.get_running_loop()
    by_bin = _LOOP_CLIENTS.get(loop)
    if by_bin is None:
        by_bin = {}
        _LOOP_CLIENTS[loop] = by_bin
    client = by_bin.get(agy_bin)
    if client is None:
        client = _AgyAcpClient(agy_bin)
        by_bin[agy_bin] = client
        _ALL_CLIENTS.append(client)
    return client


class GoogleOAuthAcpProvider:
    """Spacedive Provider backed by the user's Google OAuth Plan Ultra via `agy acp`."""

    supports_images = True
    supports_audio_in = False
    coordinate_space = "norm1000"

    def __init__(self, model: str, agy_bin: str | None = None) -> None:
        self.model = (model or DEFAULT_MODEL).strip() or DEFAULT_MODEL
        self.name = f"google-oauth:{self.model}"
        self._agy_bin = agy_bin or find_agy_bin()
        self.timing = StreamTiming()

    async def stream(
        self,
        messages: list[Message],
        *,
        images: Sequence[Frame] = (),
        tools: Sequence[ToolSpec] = (),
        max_tokens: int = 800,
    ) -> AsyncIterator[str]:
        if not self._agy_bin:
            raise ProviderError(
                "Antigravity CLI (`agy`) tidak ditemukan. Pastikan `agy` terpasang dan sudah login (`agy login`)."
            )
        self.timing = StreamTiming()
        client = _get_client(self._agy_bin)
        async for chunk in client.stream_turn(self.model, messages, images, self.timing):
            yield chunk


def create(model: str, config: Any = None) -> GoogleOAuthAcpProvider:
    return GoogleOAuthAcpProvider(model)
