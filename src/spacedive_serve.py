"""Spacedive brain server entrypoint on Windows 11.

Invoked via:
    "C:\\Program Files\\Freefall\\brain\\python\\python.exe" -B D:\\hermes\\spacedive\\src\\spacedive_serve.py --host 127.0.0.1 --port 8765

Also hosts an in-process Streamable HTTP MCP endpoint (`spacedive_mcp_entry.build(http=True, port=8776)`)
on `127.0.0.1:8776` (non-fatal if port `8776` is already in use) for ultra-low-latency local MCP callers.
"""

from __future__ import annotations

import asyncio
from contextlib import suppress
import json
import os
from pathlib import Path
import secrets
import socket
import sys
import threading

SRC_DIR = str(Path(__file__).resolve().parent)
if SRC_DIR not in sys.path:
    sys.path.insert(0, SRC_DIR)

import spacedive_win_patch

spacedive_win_patch.apply()

from freefall.cli import main as engine_cli_main

MCP_HTTP_HOST = "127.0.0.1"
MCP_HTTP_PORT = int(os.environ.get("SPACEDIVE_MCP_HTTP_PORT", "8776"))
MCP_HTTP_ENDPOINT_FILE = Path.home() / ".spacedive" / f"mcp-http-{MCP_HTTP_PORT}.json"


def _port_is_busy(host: str, port: int) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.settimeout(0.15)
        return sock.connect_ex((host, port)) == 0


def _start_background_http_mcp(host: str = MCP_HTTP_HOST, port: int = MCP_HTTP_PORT) -> None:
    """Start `spacedive_mcp_entry.build(http=True, port=8776)` on a daemon thread (non-fatal if port busy)."""
    if os.environ.get("SPACEDIVE_DISABLE_HTTP_MCP") == "1":
        return
    if not (1 <= port <= 65535) or _port_is_busy(host, port):
        return

    token = os.environ.get("SPACEDIVE_MCP_TOKEN", "").strip()
    if len(token) < 32 or not token.isascii() or not token.isprintable() or " " in token:
        token = secrets.token_hex(24)
        os.environ["SPACEDIVE_MCP_TOKEN"] = token

    def _runner() -> None:
        try:
            import uvicorn
            import spacedive_mcp_entry

            bridge = spacedive_mcp_entry.SpacediveMcpBridge()
            mcp_server = spacedive_mcp_entry.build(bridge=bridge, host=host, port=port, http=True)
            starlette_app = mcp_server.streamable_http_app()

            with suppress(OSError):
                MCP_HTTP_ENDPOINT_FILE.parent.mkdir(parents=True, exist_ok=True)
                MCP_HTTP_ENDPOINT_FILE.write_text(
                    json.dumps({"host": host, "port": port, "url": f"http://{host}:{port}/mcp", "token": token}),
                    encoding="utf-8",
                )

            async def _serve() -> None:
                cfg = uvicorn.Config(
                    starlette_app,
                    host=host,
                    port=port,
                    log_level="error",
                    access_log=False,
                )
                srv = uvicorn.Server(cfg)
                srv.install_signal_handlers = lambda: None  # preserve main-thread SIGINT shutdown
                try:
                    await srv.serve()
                finally:
                    await bridge.close()

            asyncio.run(_serve())
        except (OSError, SystemExit, Exception):
            # Non-fatal if port 8776 is busy or HTTP dependencies are unavailable
            pass

    threading.Thread(target=_runner, name="spacedive-http-mcp", daemon=True).start()


def main(argv: list[str] | None = None) -> int:
    raw_args = list(sys.argv[1:] if argv is None else argv)
    if not raw_args or raw_args[0] != "serve":
        raw_args = ["serve", *raw_args]
    if raw_args and raw_args[0] == "serve":
        if os.environ.get("SPACEDIVE_EXIT_WITH_APP") == "1":
            spacedive_win_patch._win32_exit_with_app()
        _start_background_http_mcp()
    return int(engine_cli_main(raw_args) or 0)


if __name__ == "__main__":
    sys.exit(main())
