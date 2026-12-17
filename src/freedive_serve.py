"""Patched Freefall brain server entrypoint for Freedive on Windows 11.

Invoked via:
    "C:\\Program Files\\Freefall\\brain\\python\\python.exe" -B D:\\hermes\\freedive\\src\\freedive_serve.py --host 127.0.0.1 --port 8765
"""

from __future__ import annotations

from pathlib import Path
import sys

SRC_DIR = str(Path(__file__).resolve().parent)
if SRC_DIR not in sys.path:
    sys.path.insert(0, SRC_DIR)

import freefall_win_patch

freefall_win_patch.apply()

from freefall.cli import main as freefall_cli_main


def main(argv: list[str] | None = None) -> int:
    raw_args = list(sys.argv[1:] if argv is None else argv)
    if not raw_args or raw_args[0] != "serve":
        raw_args = ["serve", *raw_args]
    return int(freefall_cli_main(raw_args) or 0)


if __name__ == "__main__":
    sys.exit(main())
