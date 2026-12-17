# Freedive PRISM — 120Hz Windows 11 Computer-Use & Antigravity Voice Companion

120 FPS hardware GPU-accelerated Windows 11 x64 desktop companion for **Google Antigravity (`agy`)** and **Hermes (`D:\hermes`)**, bridging **Freefall (`v0.3.0`)** on `ws://127.0.0.1:8765/v1/session` with full native Windows UI Automation, smooth curved Bezier cursor driving, secure password-field masking, and zero-bleed AI screen capture.

## Architecture

- **120Hz Chromium/Skia GPU Overlay (`app/overlay.html`, `app/overlay.js`, `app/physics.js`, `app/win32.js`):**
  - Renders **Pelagic Manta** bioluminescent shaders, 3D Rostral Sonar, Surfaced Checkmark Bubble, and **Alice Top-Center 120Hz Liquid Voice Sphere + Live Voice Transcript**.
  - **Zero-White-Bar & Flicker-Free DirectComposition Overlay:** Keeps Chromium's native `WM_NCCALCSIZE` zero-caption frameless style with `WDA_NONE (0x0)` (preventing Windows 11 `udwm.dll`'s physical-swapchain white top bar) and static `setIgnoreMouseEvents(true)` without `{ forward: true }` polling (preventing `WM_SETCURSOR` cursor flicker), paired with smart `dispatch.stale` tolerance (`mean_diff >= 24.0`) so overlay graphics never trigger false-positive `stale_target`.
- **Apple Liquid Glass Flyout (`app/popover.html`, `app/popover.js`, `Alt+Space`):**
  - Mode selector (`Dry-run`, `Background`, `Drive`, `Guide`) persisted across restarts in `freedive_settings.json` (`defaultMode: "drive"`), 6 Manta palettes, and live step telemetry.
- **Native x64 Windows UIA, App Switcher & STA Clipboard Daemon (`src/FreediveUiaServer.cs` -> `bin/FreediveUia.exe`):**
  - Per-Monitor DPI v2 native x64 JSON-lines daemon providing `state` (`frontmost_app`, `ax_focus` with `after_cmd` & dialog context, `secure_rects`), `element_at`, `ax_query` (`<80ms`, `IsPassword` filtering + `layer`/`dialog` priority ordering for open menus, popovers, and modal dialogs), silent non-cursor-stealing `bg_click` (`InvokePattern` / `TogglePattern` / `SelectionItemPattern` / `PostMessageW`) & `bg_type` (`WM_CHAR`), `open` (restores/switches to existing windows including UWP apps inside `ApplicationFrameHost`, opens validated `http`/`https`/`mailto` links, or launches aliases, `App Paths`, and Start Menu `.lnk` shortcuts), and `clipboard_png` (`copy X Y W H`).
- **Native x64 Voice Mode Sensor (`src/VoiceSyncDaemon.cs` -> `bin/FreediveVoiceSync.exe`):**
  - Per-process WASAPI 3-band audio analyzer + Windows UIA reader for Antigravity's `Voice mode` dock (`YOU` & `ALICE` live captions), plus live transcript forwarding from Freefall `v0.3.0`'s `gemini-live-1` & full-duplex `gemini-live-duplex-1`.
- **Session Bridge & User-Space Freefall v0.3.0 Windows Port Patches (`src/freedive_bridge.py`, `src/freefall_win_patch.py`, `src/freedive_serve.py`, `src/freedive_mcp_entry.py`):**
  - Runs 100% in user-space against `D:\freefall\src` (`Freefall v0.3.0`) with automatic fallback to `C:\Program Files\Freefall`, without modifying `Program Files`.
  - **Cryptographic Owner Handshake & Privacy Masking:** Proves `FREEFALL_OWNER_TOKEN` via HMAC-SHA256 (`owner_nonce` / `owner_proof`), auto-shifts ports (`8765..8774`) if a foreign app occupies `8765`, blacks out visible `IsPassword` fields on JPEG frames before transmission, and stamps `media.frame.meta.captured` for fast post-action frame verification.
  - **`drive` mode:** Smoothly glides the physical Windows cursor (`SendInput` tagged with `OUR_TAG = 0x05C7D1FE`) along the exact quadratic Bezier arc of the Pelagic Manta (`Esc x2` within 1s halts mid-flight in `<16ms` and reports `computer.input.nack` with `cmd_ids` and `released` keys), paired with Freefall `v0.3.0`'s native `15ms` per-character `SendInput` pacing and `VK_TAB` dispatch.
  - **`background` mode:** Routes clicks and typing through `FreediveUia.exe` with `(0, 0)` physical cursor displacement.
  - **Smart `dispatch.stale`, Post-Command `ax_focus` Sync & Saved Routines:** Prevents false-positive `stale_target` on minor hover/clock pixel noise (`mean_diff < 24.0`) while catching real popup occlusions, pushes post-command `client.state` (`after_cmd`, `pointer`) FIFO before command results, and supports `v0.3.0` `routines` (`routines.set` / `routine_only`) and `gemini-decision-2` safety decider.
  - **Single-Call Voice Mode MCP (`freedive_mcp_entry.py`):** Auto-heals stale `control-8765.json` endpoints, auto-starts `Freedive.exe --minimized`, surfaces `v0.3.0` task `outcome` (`completed`, `stopped`, `needs_input`), and extends `freefall_act(lines, mode="drive")` for 1-turn Antigravity Voice Mode execution.

## Build, Self-Test & Run

```powershell
# Compile Freedive.exe, FreediveVoiceSync.exe, and FreediveUia.exe (x64, 0 warnings)
powershell -NoProfile -ExecutionPolicy Bypass -File "D:\hermes\freedive\build.ps1"

# Run isolated self-tests
& "D:\hermes\freedive\bin\FreediveVoiceSync.exe" --selftest
& "D:\hermes\freedive\bin\FreediveUia.exe" --selftest
node "D:\hermes\freedive\app\selftest.js"

# Launch Freedive PRISM daemon (minimized to tray, Alt+Space toggles Popover)
D:\hermes\freedive\bin\Freedive.exe --minimized
```

## Diagnostics

- Bridge stderr & lifecycle log (512 KB rotated): `C:\Users\zbook\.freefall\freedive-bridge.log`
- Active control token file: `C:\Users\zbook\.freefall\control-8765.json`
