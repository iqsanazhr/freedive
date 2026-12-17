<h1 align="center">
  <img src="assets/spacedive.svg" alt="Spacedive — Mach Drop" width="112">
  <br>
  Spacedive
</h1>

<p align="center">
  <a href="https://github.com/iqsanazhr/spacedive"><img src="https://img.shields.io/badge/Windows_11-x64_Native-0078D4?logo=windows11&logoColor=white" alt="Windows 11 x64 Native"></a>
  <img src="https://img.shields.io/badge/Version-v0.5.0_SOTA-0EA5E9" alt="Spacedive v0.5.0">
  <img src="https://img.shields.io/badge/OS_Symbiosis-8_Domains_%7C_%3C1--16ms-10B981" alt="Windows 11 Deep OS Symbiosis">
  <img src="https://img.shields.io/badge/Overlay-120Hz_Kinetic_Sleep_(0.00%25_Idle)-6366F1" alt="120Hz Kinetic Sleep">
  <img src="https://img.shields.io/badge/UIA-CUIAutomation8_0.19ms-14B8A6" alt="CUIAutomation8 0.19ms">
  <img src="https://img.shields.io/badge/MCP-10_Tools_Flat_Schema-2563EB" alt="10 MCP Tools">
</p>

<p align="center">
  <b>120Hz Native Windows 11 Desktop Computer-Use, Deep OS Symbiosis, Creative Canvas / CapCut NLE / TradingView Precision &amp; Bilingual Voice Companion for Google Antigravity and MCP Agents.</b>
</p>

---

**Spacedive** (`v0.5.0`) is a low-latency, hardware-accelerated Windows 11 `x64` desktop computer-use engine, Deep OS Symbiosis bridge, visual cursor companion, and Model Context Protocol (MCP) server. Built for **Google Antigravity (`agy`)** and local multi-agent workflows, Spacedive pairs a `120Hz` zero-filter Canvas2D Liquid Glass overlay and Apple-style `Alt+Space` Control Center with `<1–16ms` zero-mouse-steal Windows 11 OS control (`spacedive_os`), `120Hz` Live Canvas vector & spline drawing (`draw_path`), CapCut Desktop v9.5 Hybrid NLE workflows, TradingView `1:1` HiDPI Price-Axis calibration & 2-click CAD placement, native COM `CUIAutomation8` (`0.19ms` warm) accessibility, `<22ms` `Mixed-Omni` Set-of-Mark (`#N`) visual grounding, occlusion-free background window execution with live `120Hz` DWM Picture-in-Picture, and real-time bilingual (Indonesian & English) voice synchronization.

---

## Live Windows 11 Build 26300 Empirical Benchmarks

Measured live on **Windows 11 `x64` Build 26300 (`2880×1800` @ `200%` HiDPI)** over end-to-end MCP `stdio` JSON-RPC and native IPC:

| Subsystem / Capability | Native / Engine Latency | End-to-End MCP `stdio` | Verified Mechanism & Notes |
|---|---|---|---|
| **Bilingual Instant OS Grammar** | **`0.04–0.06 ms`** | **`<25 ms` total act** | Local ID/EN parser (`0` VLM tokens) for media, master/per-app volume, brightness, theme, DWM snap/split/pin/focus, & `ms-settings:`. |
| **Native `CUIAutomation8` `ax_query`** | **`0.19 ms` warm** | **`<5 ms`** | Persistent `x64` COM accessibility tree cache with `SetWinEventHook` invalidation & Per-Monitor DPI v2 coordinates. |
| **All-Window `IsPassword` Scan** | **`<1 ms`** | *(Pre-frame hook)* | Z-order occlusion-culled password field blackout across all desktop windows prior to JPEG / crop encoding. |
| **WinRT `GSMTC` Media Control** | **`0–1 ms`** | **`2.8 ms` warm** | Zero-SDK WinRT `GlobalSystemMediaTransportControlsSessionManager` (`status`, `play`, `pause`, `toggle`, `next`, `prev`) with zero focus steal. |
| **1-Call Desktop Context Snapshot** | **`4–5 ms`** | **`8.2 ms` warm** | Foreground `HWND`/IL/desktop, active Win11 Tabbed Explorer folder + selected files, scrubbed URL, Office selection, GSMTC, audio/battery, & lock-free clipboard. |
| **Hybrid `SystemIndex` + RAM File Search** | **`11–13 ms`** | **`15.8 ms` warm** | Parallel `Search.CollatorDSO` (`SystemIndex` OLEDB SQL) + bounded local workspace directory indexer + STA Tabbed Explorer `SelectItem`. |
| **DWM Border-Compensated Window Snap** | **`0 px` (`[0,0,0,0]`)** | **`<18 ms`** | Compensates `DWMWA_EXTENDED_FRAME_BOUNDS` invisible resize borders at `200%` DPI (`[1440, 0, 2880, 1704]` vs `rcWork [0, 0, 2880, 1704]`, `0 px` seam/taskbar error). |
| **MSIX / Win32 `shell:AppsFolder` Catalog** | **`<1 ms` (`0–1 ms`)** | **`<5 ms`** | Pre-indexed `FOLDERID_AppsFolder` catalog (**219+** sanitized Win32/MSIX/UWP/PWA apps) activated via `IApplicationActivationManager`. |
| **Zero-PIA Office 2021 `OBJID_NATIVEOM`** | **`1.0 ms` gate** | **`6.3 ms` warm** | `<0.01ms` visible-HWND gate (`XLMAIN`, `OpusApp`, `PPTFrameClass`, immune to `-Embedding` ROT ghosts) + `AccessibleObjectFromWindow` `ComScope`. |
| **CapCut v9.5 `draft_content.json` Inspector** | **`0.78–1.12 ms`** | **`6.5 ms` warm** | Direct read-only inspection of `root_meta_info.json` & `draft_content.json` (canvas resolution, FPS, duration, track/clip/text counts). |
| **TradingView `1:1` HiDPI `chart_crop`** | **`~38 ms`** | **`45.8 ms` warm** | Native `240×1800` physical right-edge price-axis strip stamped with `spacedive_observe` `Y` ruler ticks (`phys_per_frame_y = 1.5`) & zero overlay occlusion. |
| **Settled 9-Process Tree Idle Overhead** | **`0.00%` Kinetic Sleep** | **`0.034–0.053 CPU-s/s`** | `requestAnimationFrame` halts completely when settled (`overlayWin = 0.000`, `gpu-process = 0.000`, `SpacediveUia.exe = 0.000`, `spacedive_bridge.py = 0.000`). |

---

## v0.5.0 Architecture & Feature Highlights

### 1. Windows 11 Deep OS Symbiosis (`spacedive_os` & `SpacediveOsBridge.cs` — 8 Domains, Zero Mouse Steal)
Instead of bloating every MCP turn with 20+ granular OS tool schemas—or wasting seconds on screenshots and synthetic clicks for native OS state—Spacedive `v0.5.0` exposes **one flat-schema gateway tool (`spacedive_os`)** backed by direct `.NET 4.x` / WinRT / Win32 COM interop inside `SpacediveUia.exe` (`0` NuGet/SDK/PIA dependencies):

| Domain | Actions | Architecture & Capability Details |
|---|---|---|
| **`context`** | `snapshot` | **`8.2 ms` warm** 1-call situational snapshot: foreground window (`hwnd`, `app`, `title`, `rect`, `high_il`, `on_current_desktop`), active Win11 Tabbed Explorer folder + `selected_files`, cached browser URL (secret tokens scrubbed), IDE workspace title, visible Office selection summary, GSMTC Now Playing, volume/mute/brightness/theme/battery, lock-free clipboard metadata (`GetClipboardSequenceNumber` + `CF_HDROP` files + password-manager exclusion without `OpenClipboard` text stalls), and top-level windows. |
| **`media`** | `status`, `play`, `pause`, `toggle`, `next`, `prev` | **`2.8 ms` warm** pre-warmed WinRT `GlobalSystemMediaTransportControlsSessionManager` with idempotent playback state checks, optional per-app `target` filter (e.g., `"spotify"`), zero focus steal, and `VK_MEDIA_*` fallback when no sessions exist. |
| **`system`** | `status`, `volume`, `mute`, `brightness`, `theme`, `settings` | Direct CoreAudio `IAudioEndpointVolume` master control (`0.04 ms` warm) + `ISimpleAudioVolume` per-app audio mixer (`target="Spotify"`), WMI `WmiMonitorBrightness` / named-parameter `WmiSetBrightness` (`3s` TTL cache), `Personalize` Dark/Light theme (`WM_SETTINGCHANGE` `ImmersiveColorSet`), battery & WinRT `Radio` status, and **44 verified Windows 11 Build 26300 `ms-settings:` deep-link routes** (`network-wifi`, `quiethours`, `bluetooth`, `sound`, `apps-volume`, `display`, `nightlight`, etc.). |
| **`files`** | `search`, `explorer_selected`, `explorer_select` | **`15.8 ms` parallel hybrid file search** (persistent `Search.CollatorDSO` `SystemIndex` OLEDB SQL query + fast bounded workspace/user-directory RAM scan) and bounded `RunOnStaWorker` STA `IShellWindows` integration matching Win11's active `ShellTabWindowClass` tab to read `selected_files` or reuse open Explorer tabs via `SelectItem` (`5.6 ms`) without spawning duplicate windows. |
| **`window`** | `list`, `snap`, `split`, `pin`, `focus_mode`, `close` | Public `IVirtualDesktopManager` filtering, DWM `DWMWA_EXTENDED_FRAME_BOUNDS`-compensated **`0 px` `[0,0,0,0]` window snapping** (`SW_RESTORE` pre-measurement + post-move residual compensation across halves, quadrants, center, max/min/restore), atomic 2-window **`BeginDeferWindowPos(2)` split tiling (`0 px` seam)**, `HWND_TOPMOST` `pin`, reversible `focus_mode` (`LastFocusMinimizedHwnds`), and `SafetyGate`-guarded `WM_CLOSE`. |
| **`app`** | `catalog`, `launch`, `open_uri`, `ide_goto` | **`<1 ms`** background-indexed `FOLDERID_AppsFolder` catalog (`~/.spacedive/apps_catalog.json`, 219+ sanitized Win32/MSIX/UWP/PWA apps activated via `IApplicationActivationManager` or `shell:AppsFolder`), hardened URI deep-link allowlist (`spotify:`, `tradingview:`, `figma:`, `ms-settings:`, `vscode:`, `antigravity-ide:`, `cursor:`, `windsurf:`, `ms-clock:`, `ms-screenclip:`, `calculator:`, `msnweather:`, `whatsapp:`, `tg:`, `discord:`, `mailto:` without `attach=`; hard-blocking `ms-msdt:`, `search-ms:`, `ms-appinstaller:`, `ms-officecmd:`, `file:`, `capcut:`, UNC `\\`, and `--` flag injection), and zero-prompt `--reuse-window --goto` IDE line navigation. |
| **`office`** | `status`, `read`, `write`, `undo` | **`6.3 ms` warm** zero-PIA COM automation via `<0.01 ms` visible-HWND gate (`XLMAIN`, `OpusApp`, `PPTFrameClass`) + `oleacc.dll!AccessibleObjectFromWindow(OBJID_NATIVEOM)` `ComScope` (`CultureInfo(1033)`, reverse `FinalReleaseComObject`) for **Excel**, **Word**, and **PowerPoint**. Enforces `50×26` (`200×52` max) `.Value2` caps, formula/DDE/UNC/SSRF blocklists, 16-slot `OfficeUndoRing`, `office_busy_editing` guard, zero macro/`Save`/`Open` paths, and `120Hz` Manta flight + Liquid Glass `highlight` to exact cell screen bounds (`rect_phys`). |
| **`canvas`** | `draw_path`, `two_point`, `tv_timeframe`, `chart_crop`, `capcut_drafts`, `capcut_action` | **`120Hz` (`8.33 ms`) Live Vector/Spline Drawing**, **CapCut Desktop v9.5 Hybrid NLE**, and **TradingView Multi-Agent Precision CAD & `1:1` HiDPI Price-Axis Calibration**. |

---

## Creative & Pro Workflows (`domain="canvas"` & `#osToastPill` HUD)

### 1. `120Hz` Live Vector & Spline Canvas Drawing (`canvas.draw_path`)
- **SVG & Catmull-Rom Multi-Stroke Engine:** Streams continuous arc-length-resampled SVG path data (`M`, `L`, `H`, `V`, `Q`, `C`, `Z` plus relative commands) or smooth Catmull-Rom JSON waypoint arrays (`[[[x, y], ...]]`, up to **64 strokes / 4,096 samples** per call) directly into **Paint**, **Figma**, **Microsoft Whiteboard**, or **Excalidraw** at `120Hz` (`8.33 ms` per sample).
- **`<8.5 ms` Guaranteed `MOUSEEVENTF_LEFTUP` Safety:** Checks `Esc ×2` and UIPI-immune `GetCursorPos` physical mouse takeover (`>= 110 px`) on every `8.33 ms` tick, wrapping pen contact inside a strict `try / finally` block so `MOUSEEVENTF_LEFTUP` is **always** guaranteed within `<8.5 ms` on abort or takeover.
- **Non-Destructive `guide` & `dry-run` Previews:** Renders animated `120Hz` Liquid Glass vector ink previews on the click-through overlay without touching the canvas when invoked in `mode="guide"` or `mode="dry-run"`.

### 2. CapCut Desktop v9.5 Hybrid NLE Control (`capcut_drafts` + `capcut_action`)
- **`6.5 ms` Draft Metadata & Timeline Inspector (`capcut_drafts`):** Inspects `%LOCALAPPDATA%\CapCut\User Data\Projects\com.lveditor.draft\root_meta_info.json` and active `draft_content.json` in `<1.2 ms` native (`6.5 ms` MCP warm), surfacing project names, canvas aspect ratio/resolution, FPS, microsecond duration, and video/audio/text track summaries—designed to pair seamlessly with offline draft JSON tooling alongside live timeline editing.
- **Zero-Latency Live Qt Timeline Actions (`capcut_action`):** Focuses the running CapCut Desktop NLE timeline and dispatches studio editing primitives (`play_pause` `Space`, `split` `Ctrl+B`, `split_all` `Ctrl+Shift+B`, `ripple_trim_left` `Q`, `ripple_trim_right` `W`, `step_frame` `Left`/`Right`, `prev_cut`/`next_cut` `Up`/`Down`, `zoom_in`/`zoom_out`/`zoom_fit` `Shift+Z`, `marker` `M`, `undo` `Ctrl+Z`, and smooth `120Hz` playhead `scrub`).

### 3. TradingView Multi-Agent Precision Analysis (`tv_timeframe` + `chart_crop` + `two_point` + `SafetyGate`)
- **Safe Interval Switching (`tv_timeframe`):** Switches chart timeframes (`1`, `5`, `15`, `1H`, `4H`, `1D`, `1W`) only after verifying keyboard focus is outside order tickets, search modals, and text inputs.
- **`45.8 ms` `1:1` HiDPI Price-Axis `chart_crop`:** Captures the right-edge price scale at full native **`1:1` HiDPI physical resolution** (`240×1800` JPEG strip on a `2880×1800` display, with `secure_rects` blacked out and zero overlay self-occlusion) stamped with horizontal ruler ticks in `spacedive_observe` `Y` coordinates (`Y=50, 100, 150...`). High-reasoning planner/subagent workflows map exact `(price_high, price_low)` Supply/Demand zones, Order Blocks, and Fibonacci levels to sub-pixel `(Y_high, Y_low)` screen coordinates without downscaled VLM guesswork.
- **Zero-Pan `two_point` CAD Tool Placement:** TradingView drawing tools (Rectangle, Trend Line, Fib Retracement, Long/Short Position) pan the chart if dragged with left button held. `two_point` executes `click (X1, Y1)` → smooth `120Hz` hover glide to `(X2, Y2)` **with `0` mouse buttons pressed** → `45 ms` settle → `click (X2, Y2)`.
- **Mandatory `risk >= 0.95` Hard Financial `SafetyGate`:** Every English and Indonesian live order execution verb (*Buy / Sell*, *Buy Market / Sell Market*, *Limit / Stop Order*, *Place Order*, *Close Position*, *Flatten*, *Beli / Jual Pasar*, *Pasang / Eksekusi Order*, *Tutup Posisi*, *Likuidasi*) triggers mandatory `risk >= 0.95` human confirmation via a `500 ms`-settled confirmation capsule—while keeping chart analysis shortcuts (`15`, `1H`, `4H`, `Alt+H`, `Alt+T`, `Alt+F`, `/`) at `0 ms` zero friction.

### 4. `#osToastPill` 120Hz Click-Through Liquid Glass HUD & `0.00%` Kinetic Sleep
- **`#osToastPill` Liquid Glass Telemetry Capsule:** Every `spacedive_os` media, volume, brightness, theme, or window snap action surfaces a hardware-composited, click-through (`pointer-events: none`) macOS-style Liquid Glass capsule animating exclusively on `transform` and `opacity` (`180 ms` `cubic-bezier(0.23, 1, 0.32, 1)` from `scale(0.95)`, smooth `0..100%` liquid meter fill, `@media (prefers-reduced-motion: reduce)` compliant).
- **Deterministic Kinetic Sleep (`0.00%` Idle GPU / Overlay CPU):** `#osToastPill` auto-dismisses after `1.6 s` and standalone `fly` / `#hudPill` animations carry bounded `autoResetSec` timers, halting all `requestAnimationFrame` ticks completely so `overlayWin` and `gpu-process` drop back to **`0.00000 CPU-s/s`**.
- **`WDA_EXCLUDEFROMCAPTURE` (`0x11`) Zero-Occlusion Capture Shield:** Both the fullscreen `120Hz` overlay and the `Alt+Space` Control Center apply `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, keeping the cursor mascot, `#osToastPill`, guidance ink, and Control Center crystal-clear to your eyes while 100% invisible to WGC/GDI screenshots and `chart_crop`.

---

## Core Grounding, Modes & Safety Architecture

### 4-Layer Windows Hybrid Pointer & `<22ms` `Mixed-Omni` Set-of-Mark (`#N`) Grounding
Spacedive resolves natural-language UI targets (e.g., `"tombol Play"`, `"lagu paling atas"`, `"Search input"`) through a deterministic 4-layer cascade before touching an external VLM:

| Layer | Engine | Verified Latency | What It Solves |
|---|---|---|---|
| **Layer 1** | Native COM `CUIAutomation8` (`SpacediveUia.exe`) | **`0.19 ms` warm / `<15 ms` cold** | Direct Per-Monitor DPI v2 accessibility tree match with role, name, automation ID, and spatial-rank scoring (*topmost / paling atas*, *bottom-right / kanan bawah*). |
| **Layer 1.5** | Visible Text & Choice Disambiguator | **`<5 ms`** | `0`-image fuzzy token + spatial rank disambiguation across dense lists, tabs, media track rows, and menu items. |
| **Layer 2** | **`Mixed-Omni` Set-of-Mark (`#N`)** (`src/mixed_omni_som.py`) | **`<22 ms` local CPU** | Fuses live UIA interactive bounds with high-speed connected-component & edge contour detection to assign numbered `#N` badges to unlabeled custom-drawn Canvas, Electron, Qt, and WebGL icons. |
| **Layer 3** | `1:1` HiDPI Region Crop & Zoom | **Single VLM hop** | Crops a crisp native-resolution Retina patch around ambiguous targets for sub-pixel coordinate grounding on `150%–250%` displays. |

### Execution Modes & `120Hz` Live DWM PiP

Switch modes live from the **`Alt+Space`** Control Center, system tray menu, CLI `--mode`, or MCP `spacedive_set_mode` (persisted in `spacedive_settings.json`):

| Mode | Behavior | Physical Pointer | On Physical Mouse / Keyboard Input |
|---|---|---|---|
| **`dry-run`** | Plans steps, previews targets/canvas paths, and flies the visual mascot without injecting OS input. | Untouched | Current preview halts |
| **`background`** | Executes inside target `HWND` via UIA patterns, `PostMessageW`, & `PrintWindow` + **`0%` CPU `120Hz` Live DWM Thumbnail PiP**. | Never moves `(0, 0)` | Keep working freely in other apps |
| **`drive`** | Glides the real Windows cursor along smooth `120Hz` Bezier & Catmull-Rom arcs (`SendInput`, `OUR_TAG = 0x05C7D1FE`). | Moves smoothly | **Takeover Yield (`>= 110 px`)** pauses flight & releases held buttons/keys |
| **`guide`** | Draws translucent Liquid Glass highlights, callouts, vector arrows, and `draw_path` previews so you stay in control. | Never moves | Follow along at your own pace |

### 120Hz Cursor Skins, Palettes & Alice Voice Orb

All four cursor skins render on a crisp HiDPI Canvas2D stage at `120Hz` with **zero per-frame `ctx.filter`** (pre-baked anisotropic offscreen sprites) and full 6-state choreography (`idle`, `dive`, `sonar`, `hold`, `done`, `error`):

| Skin | `--skin` ID | Visual Signature |
|---|---|---|
| **Mach Drop** *(default)* | `mach_drop` | Finless liquid-crystal teardrop capsule, suspended pulsing 4-point Gemini starlight core, and iridescent supersonic Mach vapor shock-cone. |
| **Aero-Dart** | `aero_dart` | Beveled liquid-crystal delta arrow with stepped stabilizer fins, nose starlight jewel, and trailing ribbed pilot drogue chute (expands into an amber air-brake on `hold`). |
| **Para-Wing** | `parawing` | Sculpted stealth origami para-wing glider with pearlescent facets, dynamic roll banking, and braided twin wingtip vortex ribbons. |
| **Pelagic Manta** | `manta` | Bioluminescent pelagic manta ray with 3-stage traveling-wave wing camber, exact `0.00 px` affine tail-wake alignment, and 3D rostral sonar sweeps. |

- **6 Liquid Gemini Palettes (`--color`):** `cyan` (*Sapphire Cyan*), `violet` (*Amethyst Iris*), `emerald` (*Emerald Jade*), `rose` (*Coral Rose*), `amber` (*Solar Topaz*), and `graphite` (*Titanium Obsidian*).
- **Alice Top-Center Liquid Voice Sphere (`SpacediveVoiceSync.exe`):** On-demand WASAPI 3-band audio analyzer + MTA UIA live transcript reader displaying smooth Catmull-Rom harmonic waves and real-time bilingual `YOU` & `ALICE` captions.

---

## MCP Tools Reference (`spacedive` — 10 Flat-Schema Tools)

`src/spacedive_mcp_entry.py` exposes **10 flat-schema MCP tools** (`0` `$defs`, `0` `$ref`, `0` nullable `anyOf` branches) over `stdio` or Streamable HTTP (`127.0.0.1:8776`). It maintains a persistent `<0.3 ms` keep-alive loopback control socket to the live desktop session and auto-spawns `Spacedive.exe --minimized` if not yet running.

| # | MCP Tool | Parameters | Description |
|---|---|---|---|
| 1 | **`spacedive_os`** | `domain: str`, `action: str = "status"`, `target: str = ""`, `target2: str = ""`, `value: str = ""`, `amount: float = -1.0`, `limit: int = 15`, `mode: str = ""` | Unified `<1–46 ms` Windows 11 Deep OS Symbiosis & Creative Canvas gateway across all 8 domains: `context`, `media`, `system`, `files`, `window`, `app`, `office`, and `canvas` (returns JSON `dict`, or `[TextContent, ImageContent]` for `canvas.chart_crop`). |
| 2 | **`spacedive_observe`** | *(none)* | Returns the latest `IsPassword`-masked & `WDA_EXCLUDEFROMCAPTURE`-clean desktop JPEG (`ImageContent`) plus JSON metadata (`seq`, `display`, `mode`, `label`, active tasks). |
| 3 | **`spacedive_point`** | `instruction: str`, `action: "click" \| "double" \| "right" \| "move" = "click"`, `mode: str = ""` | Resolves and acts on a named UI element via the 4-Layer Windows Hybrid Pointer (`CUIAutomation8` → Text Choice → `Mixed-Omni` `#N` SoM → `1:1` HiDPI Zoom). Pass `action="double"` for media tracks/files and `mode="drive"` for single-call Voice Mode execution. |
| 4 | **`spacedive_act`** | `lines: list[str] \| str`, `mode: str = ""` | Runs validated action DSL lines in sequence through `SafetyGate` (auto-switching `mode` if idle). Supports `click`, `double`, `right_click`, `move`, `drag`, `type`, `press`, `scroll`, `open`, `point`, `copy`, `draw_path`, `two_point`, and `wait`. |
| 5 | **`spacedive_run_task`** | `text: str`, `mode: str = ""`, `provider: str = ""`, `decider: str = ""`, `wait_seconds: float = 0.0` | Dispatches an autonomous or `0.04–0.06 ms` Bilingual Instant OS Grammar desktop task with Fenced `<<<UNTRUSTED UIA DATA>>>` Live OS Context Hint & `<1 ms` Semantic Skill Memory. Pass `wait_seconds` (up to `90.0`, polled at `50 ms`) to await completion in a single Voice Mode turn. |
| 6 | **`spacedive_task_status`** | `id: int \| str`, `task_id: int \| str` | Queries live state, step telemetry notes, and `outcome` (`"completed"`, `"needs_input"`, `"stopped"`, or `null` while running) for a task ID. |
| 7 | **`spacedive_tasks`** | *(none)* | Lists active, queued, completed, and stopped tasks in the current Spacedive session. |
| 8 | **`spacedive_decide`** | `questions: list[Decision]` | Evaluates screen-grounded predicate, multiple-choice (`options`), or scored (`levels`) visual questions without injecting input. |
| 9 | **`spacedive_set_mode`** | `mode: "dry-run" \| "background" \| "drive" \| "guide"` | Switches the active session execution mode while idle and synchronizes the Control Center UI. |
| 10 | **`spacedive_stop`** | *(none)* | Immediately cancels active tasks, canvas paths, and pending input queues (`<16 ms`), releasing held buttons/keys and requiring a fresh frame before resuming. |

### Registering Spacedive in MCP Clients (`mcp_config.json`)

```json
{
  "mcpServers": {
    "spacedive": {
      "command": "python",
      "args": ["-B", "D:\\Projects\\spacedive\\src\\spacedive_mcp_entry.py"],
      "cwd": "D:\\Projects\\spacedive"
    }
  }
}
```

---

## System Architecture & Module Map

```mermaid
flowchart LR
    U["User: Alt+Space / Voice / Esc x2"] --> APP["Electron 120Hz Overlay & Control Center<br/>Kinetic Sleep + #osToastPill + Koffi Shield + DWM PiP"]
    VS["SpacediveVoiceSync.exe<br/>WASAPI 3-Band + Live Captions"] --> APP
    MCP["Antigravity / MCP Host<br/>spacedive_mcp_entry.py (10 Flat Tools)"] <-->|"Keep-Alive TCP <0.3ms"| BR["spacedive_bridge.py & spacedive_win_patch.py<br/>0.05ms OS Grammar + 120Hz Canvas/NLE/TV + SafetyGate"]
    APP <-->|"JSON-Lines / WS IPC"| BR
    BR <--> SOM["Mixed-Omni SoM + WGC & 1:1 HiDPI Crop<br/>mixed_omni_som.py / wgc_capture.py"]
    BR <--> UIA["SpacediveUia.exe<br/>CUIAutomation8 (0.19ms) + SpacediveOsBridge (WinRT/CoreAudio/DWM/Office)"]
    UIA --> WIN["Windows 11 OS Subsystems, Office COM & Per-HWND Targets"]
```

| Layer | Files | Responsibility |
|---|---|---|
| **Windowless Native Launcher** | `src/Launcher.cs` → `bin/Spacedive.exe` | Zero-console `x64` native launcher (`~103 KB`, `0 MB` idle exit after spawning GPU Electron host). |
| **120Hz Overlay, HUD, Physics & Skins** | `app/overlay.html`, `app/overlay.js`, `app/physics.js`, `app/skins/*.js` | Demand-driven `120Hz` Canvas2D mascot skins, analytical critically-damped springs, Alice Liquid Sphere, click-through `#osToastPill` meter, bounded `autoResetSec` Kinetic Sleep governor, HUD & `SafetyGate` capsules. |
| **Control Center & Win32 Interop** | `app/main.js`, `app/win32.js`, `app/popover.html`, `app/popover.js`, `app/preload.js` | `Alt+Space` Liquid Glass flyout (`v0.5` step telemetry), Koffi `WNDPROC` non-client shield, `WDA_EXCLUDEFROMCAPTURE`, `SetWindowRgn` lockout guard, `120Hz` DWM Thumbnail PiP, Win32 Job Object lifecycle. |
| **Native COM UIA & OS Symbiosis Daemon** | `src/SpacediveUiaServer.cs`, `src/SpacediveOsBridge.cs` → `bin/SpacediveUia.exe` | `0.19 ms` warm `CUIAutomation8` queries, `SetWinEventHook` cache invalidation, Z-order occlusion-culled `IsPassword` rects, WinRT GSMTC media, CoreAudio master/per-app mixer, WMI OLED brightness, STA Tabbed Explorer & `15.8 ms` hybrid search, `0 px` DWM window snap/split/pin/focus, `AppsFolder` + hardened URI launcher, and zero-PIA `OBJID_NATIVEOM` `ComScope` Excel/Word/PowerPoint bridge (`~228 KB`). |
| **Voice Sync Sensor** | `src/VoiceSyncDaemon.cs` → `bin/SpacediveVoiceSync.exe` | On-demand WASAPI 3-band voice energy analyzer + live `YOU` & `ALICE` caption synchronization (`~35 KB`). |
| **Hybrid Grounding & Capture** | `src/mixed_omni_som.py`, `src/wgc_capture.py`, `src/semantic_skills.py` | `<22 ms` `Mixed-Omni` Set-of-Mark (`#N`) detector, `Windows.Graphics.Capture` & `1:1` HiDPI native patch pipeline, `<1 ms` parameterized semantic skill memory. |
| **Session Bridge & 10-Tool MCP Server** | `src/spacedive_bridge.py`, `src/spacedive_win_patch.py`, `src/spacedive_mcp_entry.py`, `src/spacedive_serve.py` | HMAC-SHA256 owner handshake, 4-Layer Windows Hybrid Pointer, `0.04–0.06 ms` Bilingual Instant OS Grammar, Fenced Live OS Context Hint, `120Hz` `draw_path` / TradingView `two_point` & `chart_crop` / CapCut v9.5 NLE engine, hard Financial & OS `SafetyGate`, 10-tool flat-schema FastMCP server. |

---

## Zero-SDK Build Instructions (`.\build.ps1`), Self-Test & Quickstart

### How the Zero-SDK Native `x64` Build Works
Spacedive requires **zero NuGet packages, zero Visual Studio / Windows 10–11 SDK installations, and zero Microsoft Office Primary Interop Assemblies (PIAs)**. `.\build.ps1` invokes the inbox Windows `.NET Framework 4.x` `x64` compiler (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) and links directly against the operating system's built-in WinRT metadata and WPF UIA assemblies:

- **Inbox OS WinRT `.winmd` Contracts:** Links `C:\Windows\System32\WinMetadata\Windows.{Foundation,Media,Storage,Devices}.winmd` alongside inbox `.NET 4.x` `System.Runtime.dll` and `System.Runtime.InteropServices.WindowsRuntime.dll` for WinRT `GSMTC` media transport and `Radio` state—avoiding legacy `System.Runtime.WindowsRuntime.dll` SDK dependencies.
- **Inbox Win32 / COM / OLEDB / WMI Assemblies:** Links `System.Data.dll` (`Search.CollatorDSO` `SystemIndex` SQL), `System.Management.dll` (WMI monitor brightness), WPF `UIAutomationClient.dll` / `UIAutomationTypes.dll` / `WindowsBase.dll`, and raw P/Invoke (`oleacc.dll!AccessibleObjectFromWindow(OBJID_NATIVEOM)` `IDispatch` reflection for zero-PIA Office COM, `dwmapi.dll`, `user32.dll`, CoreAudio `IMMDeviceEnumerator` vtables).
- **Compact `x64` Footprint (`0` Errors, `0` Warnings):** Compiles `bin\Spacedive.exe` (`~103 KB`), `bin\SpacediveVoiceSync.exe` (`~35 KB`), and `bin\SpacediveUia.exe` (`~228 KB`) in `<3 seconds`.

### Prerequisites
- **OS:** Windows 11 `x64` (22H2 / Build 26300+ recommended for `WDA_EXCLUDEFROMCAPTURE`, inbox `C:\Windows\System32\WinMetadata\*.winmd`, & WGC)
- **Compiler:** Inbox `.NET Framework 4.x` `x64` `csc.exe` (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, pre-installed on Windows 11)
- **Runtime:** Node.js `18+` (`npm install` for `electron` & `koffi`) and Python `3.11+` (`SPACEDIVE_PYTHON` optional override)

### Build, Verify & Launch

```powershell
Set-Location "D:\Projects\spacedive"

# 1. Install Electron + Koffi runtime dependencies (first time only)
npm install

# 2. Zero-SDK x64 compile: bin\Spacedive.exe, bin\SpacediveVoiceSync.exe, bin\SpacediveUia.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 3. Run isolated native C# (UIA + OS_BRIDGE=True) and 120Hz physics / Win32 interop self-tests
.\bin\SpacediveUia.exe --selftest
.\bin\SpacediveVoiceSync.exe --selftest
node .\app\selftest.js

# 4. Launch Spacedive quietly in the system tray (press Alt+Space for Control Center)
.\bin\Spacedive.exe --minimized
```

### CLI Flags

| Flag | Example | Description |
|---|---|---|
| `--minimized` / `--tray` | `.\bin\Spacedive.exe --minimized` | Starts quietly in the system tray with the `120Hz` overlay armed in Kinetic Sleep. |
| `--mode <mode>` | `.\bin\Spacedive.exe --mode background` | Overrides starting execution mode (`dry-run`, `background`, `drive`, `guide`). |
| `--skin <id>` | `.\bin\Spacedive.exe --skin mach_drop` | Overrides active cursor mascot skin (`mach_drop`, `aero_dart`, `parawing`, `manta`). |
| `--color <id>` | `.\bin\Spacedive.exe --color violet` | Overrides active Liquid Gemini palette (`cyan`, `violet`, `emerald`, `rose`, `amber`, `graphite`). |
| `--demo` | `.\bin\Spacedive.exe --demo` | Plays the interactive `120Hz` 3D Sonar & Touchdown showcase on launch. |

---

## Configuration & Keyboard Shortcuts

### Engine Configuration (`~/.config/spacedive/config.toml`)

Spacedive reads model provider settings and runtime paths from `~/.config/spacedive/config.toml` (`C:\Users\<USER>\.config\spacedive\config.toml`). Always supply API keys via environment variables (`env:...`) rather than committing secrets to source control:

```toml
default_provider = "google"
default_decider  = "local"
runs_dir         = "~/.spacedive/runs"

[providers.google]
model   = "gemini-2.5-flash"
api_key = "env:GEMINI_API_KEY"
```

### Environment Variables

| Variable | Default | Purpose |
|---|---|---|
| `SPACEDIVE_PYTHON` | System Python `3.12` | Overrides the Python interpreter spawned by Electron and CLI wrappers. |
| `SPACEDIVE_PORT` | `8765` (auto-shifts `8765–8774`) | Preferred local WebSocket / control session port on `127.0.0.1`. |
| `SPACEDIVE_DEFAULT_MODE` | Persisted mode (`spacedive_settings.json`) | Initial execution mode passed from the Electron host to `spacedive_bridge.py`. |

### Keyboard Shortcuts

| Shortcut | Scope | Action |
|---|---|---|
| **`Alt + Space`** | Global (Windows 11) | Show / hide the Spacedive Control Center flyout (auto-blocked while an active `drive` task is injecting keys). |
| **`Ctrl + Shift + Space`** | Global (Windows 11) | Secondary global hotkey for the Control Center (leaves `Ctrl+Space` untouched for IDE autocomplete). |
| **`Esc` `×2`** *(within 1s)* | Global Hardware Hook | **Emergency Kill-Switch:** aborts active flight, canvas strokes, and tasks in `<16 ms` and releases all held keys & mouse buttons. |
| **`Enter`** | Control Center | Submit natural-language command (or trigger the `120Hz` Dive Showcase when empty). |
| **`Ctrl + R`** / **`Ctrl + Q`** | Control Center | Run `120Hz` Dive Showcase / Quit Spacedive cleanly. |

---

## State & Diagnostics Paths

- **UI & Mascot Preferences:** `<repo>\spacedive_settings.json`
- **Engine Configuration:** `~/.config/spacedive/config.toml`
- **Rotated Session Bridge Log (`512 KB` cap):** `~/.spacedive/spacedive-bridge.log`
- **Active Control Endpoint & Port Discovery:** `~/.spacedive/control-8765.json` & `~/.spacedive/spacedive-active-port.txt`
- **Sanitized Windows 11 Apps Catalog (`shell:AppsFolder`):** `~/.spacedive/apps_catalog.json`
- **Parameterized Semantic Skill Memory:** `~/.spacedive/spacedive-skills.json`
