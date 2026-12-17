<h1 align="center">
  <img src="assets/spacedive.svg" alt="Spacedive — Mach Drop" width="112">
  <br>
  Spacedive
</h1>

<p align="center">
  <a href="https://github.com/iqsanazhr/spacedive"><img src="https://img.shields.io/badge/Windows_11-x64_Native-0078D4?logo=windows11&logoColor=white" alt="Windows 11 x64 Native"></a>
  <img src="https://img.shields.io/badge/Version-v0.4.0_SOTA-0EA5E9" alt="Spacedive v0.4.0">
  <img src="https://img.shields.io/badge/Overlay-120Hz_Kinetic_Sleep_(~0%25_Idle)-6366F1" alt="120Hz Kinetic Sleep">
  <img src="https://img.shields.io/badge/UIA-CUIAutomation8_0.19ms-10B981" alt="CUIAutomation8 0.19ms">
  <img src="https://img.shields.io/badge/MCP-9_Tools_Flat_Schema-2563EB" alt="9 MCP Tools">
</p>

<p align="center">
  <b>120Hz Native Windows 11 Desktop Computer-Use &amp; Bilingual Voice Companion for Google Antigravity and MCP Agents.</b>
</p>

---

**Spacedive** (`v0.4.0`) is a low-latency, hardware-accelerated Windows 11 `x64` desktop computer-use engine, visual cursor companion, and Model Context Protocol (MCP) server. Built for **Google Antigravity (`agy`)** and local agent workflows, Spacedive pairs a `120Hz` zero-filter Canvas2D Liquid Glass overlay and Apple-style `Alt+Space` Control Center with native COM `CUIAutomation8` accessibility, `<22ms` `Mixed-Omni` Set-of-Mark (`#N`) visual grounding, occlusion-free background window execution with live `120Hz` DWM Picture-in-Picture, and real-time bilingual (Indonesian & English) voice synchronization.

---

## Highlights & v0.4 SOTA Architecture

### 1. Kinetic Sleep `~0%` Idle CPU/GPU 120Hz Canvas2D Overlay
- **Demand-Driven `requestAnimationFrame` Governor:** When the cursor and voice stages settle, Spacedive halts all `rAF` loops completely—dropping settled idle overhead to **`~0.0%` GPU and `<0.08 CPU-s/s`** while waking instantaneously on pointer movement, task flight, or voice activity.
- **Two-Gear Adaptive Cursor Sync (`8ms` ↔ `120ms`):** Polls raw physical-to-DIP coordinates at `125Hz` (`8ms`) exclusively during active motion using cached display bounds (`0` per-tick `getBounds()` syscalls) and downshifts after `220ms` of stillness to a zero-IPC idle check.
- **Zero Per-Frame Shader / FBO Churn:** Eliminates `ctx.filter`, SVG `<feGaussianBlur>`, and `<clipPath>` frame-buffer allocations in favor of one-time pre-baked anisotropic offscreen shadow sprites and four thin `28px` screen-edge aura strips (`<1.5 MB` vs `22+ MB` full-screen box-shadows).
- **Pill-Scoped Desktop-Lockout Fail-Safe:** Uses Win32 `SetWindowRgn` via Koffi N-API so hit-testing is physically restricted to active HUD/confirmation capsules (`WS_EX_TRANSPARENT` everywhere else), automatically restoring `100%` passthrough on renderer hang/crash and binding child daemons to a Win32 Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`).

### 2. `WDA_EXCLUDEFROMCAPTURE` (`0x11`) Zero-Occlusion AI Capture Shield
- **Invisible to AI Screenshots, Crystal-Clear to You:** Both the fullscreen `120Hz` overlay and the `Alt+Space` Control Center install an in-process Win32 `WNDPROC` frameless popup shield (`WS_POPUP | WS_EX_TOOLWINDOW | WS_EX_LAYERED`, stripping `WS_CAPTION` and DWM borders) with `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`.
- **Zero Self-Occlusion:** Hardware `Windows.Graphics.Capture` (WGC) and GDI captures never see Spacedive's cursor mascot, HUD capsules, guidance ink, or Control Center—eliminating visual feedback loops without blinking or hiding UI from your physical display.

### 3. 4-Layer Windows Hybrid Pointer & `<22ms` `Mixed-Omni` Set-of-Mark (`#N`) Grounding
Spacedive resolves natural-language UI targets (e.g., `"tombol Play"`, `"lagu paling atas"`, `"Search input"`) through a deterministic 4-layer cascade before touching an external VLM:

| Layer | Engine | Typical Latency | What It Solves |
|---|---|---|---|
| **Layer 1** | Native COM `CUIAutomation8` (`SpacediveUia.exe`) | **`0.19ms` warm / `<15ms` cold** | Direct Per-Monitor DPI v2 accessibility tree match with role, name, automation ID, and spatial-rank scoring (*topmost / paling atas*, *bottom-right / kanan bawah*). |
| **Layer 1.5** | Visible Text & Choice Disambiguator | **`<5ms`** | Fuzzy token + spatial rank disambiguation across dense lists, tabs, media track rows, and menu items. |
| **Layer 2** | **`Mixed-Omni` Set-of-Mark (`#N`)** (`src/mixed_omni_som.py`) | **`<22ms` local CPU** | Fuses live UIA interactive bounds with high-speed connected-component & edge contour detection to assign numbered `#N` badges to unlabeled custom-drawn Canvas, Electron, and WebGL icons. |
| **Layer 3** | `1:1` HiDPI Region Crop & Zoom | **Single VLM hop** | Crops a crisp native-resolution Retina patch around ambiguous targets for sub-pixel coordinate grounding on `150%–250%` displays. |

### 4. Native COM `CUIAutomation8` (`0.19ms` Warm) + `SetWinEventHook`
- **Direct Vtable COM Interop:** `SpacediveUia.exe` talks directly to Windows `CUIAutomation8` (`IUIAutomationCacheRequest`) on an MTA thread pool, avoiding the `60–140ms` marshaling overhead of legacy managed `.NET` `System.Windows.Automation`.
- **Event-Driven Cache Invalidation:** Subscribes to `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`, `EVENT_OBJECT_FOCUS`, `EVENT_OBJECT_SHOW`, `EVENT_OBJECT_LOCATIONCHANGE`) so repeated queries against warm windows return in **`0.19ms`**.
- **Post-Action Verification & Escalation:** Automatically checks whether a background or foreground invocation mutated focus, value, or window state, escalating cleanly when custom frameworks ignore synthetic messages.

### 5. Occlusion-Free Per-HWND Background Private Mode + `120Hz` Live DWM PiP
- **Zero Cursor Displacement `(0, 0)`:** In **`background`** mode, Spacedive interacts directly with unfocused or occluded target windows via UIA patterns (`InvokePattern`, `ValuePattern`, `TogglePattern`, `SelectionItemPattern`), targeted Win32 message dispatch (`PostMessageW` / `WM_CHAR`), and per-HWND off-screen frame capture (`PrintWindow(PW_RENDERFULLCONTENT)` + WGC) while you continue working uninterrupted in another app.
- **`0%` CPU `120Hz` Live DWM Picture-in-Picture:** When operating on a background window, the `Alt+Space` Control Center exposes a collapsible **Live `120Hz` DWM Surface** (`DwmRegisterThumbnail` / `DwmUpdateThumbnailProperties`), composited directly by the Windows 11 Desktop Window Manager at `0%` CPU copy cost.

### 6. Bilingual Indonesian / English `<2ms` Instant Grammar & `<1ms` Semantic Skill Memory
- **`<2ms` Bilingual Instant Grammar:** Parses common Indonesian and English desktop commands locally with zero LLM round-trip—launching UWP/Win32 apps (*"buka Spotify"*, *"open Calculator"*), media & system shortcuts, scrolling (*"scroll ke bawah"*), typing, and polite wake phrases (*"hey spacedive"*, *"halo spacedive"*).
- **`<1ms` Parameterized Semantic Skill Cache (`src/semantic_skills.py`):** Compiles successful multi-step trajectories into parameterized skill templates stored in `~/.spacedive/spacedive-skills.json`, replaying recurring workflows in `<1ms` decision overhead and automatically falling back if target UI layout drifts.

### 7. Physical Mouse Takeover Yield, Hardware Kill-Switch & Multi-Layer `SafetyGate`
- **Physical Mouse Takeover Yield:** Every synthetic `SendInput` event is stamped with `OUR_TAG = 0x05C7D1FE`. Moving your physical mouse or pressing keys during **`drive`** mode yields cursor flight immediately and releases any held modifiers.
- **Hardware Kill-Switch (`Esc ×2`):** Double-tapping `Esc` within `1 second` aborts in-flight execution in **`<16ms`**, releases all held keys/mouse buttons, and emits `computer.input.nack`.
- **All-Window `IsPassword` Blackout:** `SpacediveUia.exe` scans visible `IsPassword` controls across **all** desktop windows and blacks out their exact screen rectangles prior to JPEG encoding so credentials never enter VLM or MCP payloads.
- **UIPI Elevation Guard & Bilingual `SafetyGate`:** Detects elevated Administrator foreground windows (`UIPI` integrity boundary) to pause cleanly with an amber `Admin UIPI` indicator rather than dropping silent inputs, and intercepts high-risk bilingual actions (*delete / hapus*, *pay / bayar*, *transfer*, *send / kirim*, *password / kata sandi*, *uninstall*, *format*) behind a `500ms`-settled confirmation capsule.

---

## Execution Modes

Switch modes live from the **`Alt+Space`** Control Center, system tray menu, CLI `--mode`, or MCP `spacedive_set_mode`. Persisted in `spacedive_settings.json`.

| Mode | Behavior | Physical Pointer | On Physical Mouse / Keyboard Input |
|---|---|---|---|
| **`dry-run`** | Plans steps, previews targets, and flies the visual mascot without injecting OS input. | Untouched | Current preview halts |
| **`background`** | Executes inside target `HWND` via UIA patterns & Win32 messages + Live `120Hz` DWM PiP. | Never moves `(0, 0)` | Keep working freely in other apps |
| **`drive`** *(default)* | Glides the real Windows cursor along smooth quadratic-Bezier arcs (`SendInput`, `0x05C7D1FE`). | Moves smoothly | **Takeover Yield** pauses flight & releases held keys |
| **`guide`** | Draws translucent Liquid Glass highlights, callouts, and vector arrows so you stay in control. | Never moves | Follow along at your own pace |

---

## 120Hz Cursor Skins, Palettes & Alice Voice Orb

All four cursor skins render on a crisp HiDPI Canvas2D stage at `120Hz` with **zero per-frame `ctx.filter`** and full 6-state choreography (`idle`, `dive`, `sonar`, `hold`, `done`, `error`):

| Skin | `--skin` ID | Visual Signature |
|---|---|---|
| **Mach Drop** *(default)* | `mach_drop` | Finless liquid-crystal teardrop capsule, suspended pulsing 4-point Gemini starlight core, and iridescent supersonic Mach vapor shock-cone. |
| **Aero-Dart** | `aero_dart` | Beveled liquid-crystal delta arrow with stepped stabilizer fins, nose starlight jewel, and trailing ribbed pilot drogue chute (expands into an amber air-brake on `hold`). |
| **Para-Wing** | `parawing` | Sculpted stealth origami para-wing glider with pearlescent facets, dynamic roll banking, and braided twin wingtip vortex ribbons. |
| **Pelagic Manta** | `manta` | Bioluminescent pelagic manta ray with 3-stage traveling-wave wing camber, exact `0.00px` affine tail-wake alignment, and 3D rostral sonar sweeps. |

- **6 Liquid Gemini Palettes (`--color`):** `cyan` (*Sapphire Cyan*), `violet` (*Amethyst Iris*), `emerald` (*Emerald Jade*), `rose` (*Coral Rose*), `amber` (*Solar Topaz*), and `graphite` (*Titanium Obsidian*).
- **Alice Top-Center Liquid Voice Sphere (`SpacediveVoiceSync.exe`):** On-demand WASAPI 3-band audio analyzer + MTA UIA live transcript reader displaying smooth Catmull-Rom harmonic waves and real-time bilingual `YOU` & `ALICE` captions.

---

## MCP Tools Reference (`spacedive`)

`src/spacedive_mcp_entry.py` exposes **9 flat-schema MCP tools** (`0` `$defs`, `0` `$ref`, `0` nullable `anyOf` branches) over `stdio` or Streamable HTTP (`127.0.0.1:8776`). It maintains a persistent `<0.3ms` keep-alive loopback control socket to the live desktop session and auto-spawns `Spacedive.exe --minimized` if not yet running.

| MCP Tool | Parameters | Description |
|---|---|---|
| **`spacedive_observe`** | *(none)* | Returns the latest `IsPassword`-masked & `WDA_EXCLUDEFROMCAPTURE`-clean desktop JPEG (`ImageContent`) plus JSON metadata (`seq`, `display`, `mode`, `label`, active tasks). |
| **`spacedive_point`** | `instruction: str`, `action: "click" \| "double" \| "right" \| "move" = "click"`, `mode?: str` | Resolves and acts on a named UI element via the 4-Layer Windows Hybrid Pointer (`CUIAutomation8` → Text Choice → `Mixed-Omni` `#N` SoM → `1:1` HiDPI Zoom). Pass `action="double"` for media tracks/files and `mode="drive"` for single-call Voice Mode execution. |
| **`spacedive_act`** | `lines: list[str] \| str`, `mode?: str` | Runs validated action DSL lines in sequence through `SafetyGate` (auto-switching `mode` if idle). Supports `click`, `double_click`, `right_click`, `move`, `drag`, `type`, `key`, `scroll`, `open`, `point`, and `wait`. |
| **`spacedive_run_task`** | `text: str`, `mode?: str`, `provider?: str`, `decider?: str`, `wait_seconds: float = 0.0` | Dispatches a full autonomous or instant-grammar desktop task. Pass `wait_seconds` (up to `90.0`, polled at `50ms`) to await completion in a single Voice Mode turn. |
| **`spacedive_task_status`** | `id?: int \| str`, `task_id?: int \| str` | Queries live state, step telemetry notes, and `outcome` (`"completed"`, `"needs_input"`, `"stopped"`, or `null` while running) for a task ID. |
| **`spacedive_tasks`** | *(none)* | Lists active, queued, completed, and stopped tasks in the current Spacedive session. |
| **`spacedive_decide`** | `questions: list[Decision]` | Evaluates screen-grounded predicate, multiple-choice (`options`), or scored (`levels`) visual questions without injecting input. |
| **`spacedive_set_mode`** | `mode: "dry-run" \| "background" \| "drive" \| "guide"` | Switches the active session execution mode while idle and synchronizes the Control Center UI. |
| **`spacedive_stop`** | *(none)* | Immediately cancels active tasks and pending input queues (`<16ms`), requiring a fresh frame before resuming. |

### Registering Spacedive in MCP Clients (`mcp_config.json`)

```json
{
  "mcpServers": {
    "spacedive": {
      "command": "python",
      "args": ["-B", "D:\\hermes\\spacedive\\src\\spacedive_mcp_entry.py"],
      "cwd": "D:\\hermes\\spacedive"
    }
  }
}
```

---

## Architecture & Module Map

```mermaid
flowchart LR
    U["User: Alt+Space / Voice / Esc x2"] --> APP["Electron 120Hz Overlay & Control Center<br/>Kinetic Sleep + Koffi Win32 Shield + DWM PiP"]
    VS["SpacediveVoiceSync.exe<br/>WASAPI 3-Band + Live Captions"] --> APP
    MCP["Antigravity / MCP Host<br/>spacedive_mcp_entry.py (9 Tools)"] <-->|"Keep-Alive TCP <0.3ms"| BR["spacedive_bridge.py<br/>HMAC Auth + Bilingual Grammar + Skill Cache"]
    APP <-->|"JSON-Lines IPC"| BR
    BR <--> SOM["Mixed-Omni SoM + WGC Capture<br/>mixed_omni_som.py / wgc_capture.py"]
    BR <--> UIA["SpacediveUia.exe<br/>Native COM CUIAutomation8 (0.19ms) + SetWinEventHook"]
    UIA --> WIN["Windows 11 Desktop & Per-HWND Background Targets"]
```

| Layer | Files | Responsibility |
|---|---|---|
| **Windowless Native Launcher** | `src/Launcher.cs` → `bin/Spacedive.exe` | Zero-console `x64` native launcher (`0 MB` idle exit after spawning GPU Electron host). |
| **120Hz Overlay, Physics & Skins** | `app/overlay.html`, `app/overlay.js`, `app/physics.js`, `app/skins/*.js` | Demand-driven `120Hz` Canvas2D mascot skins, analytical critically-damped springs, Alice Liquid Sphere, HUD & `SafetyGate` capsules. |
| **Control Center & Win32 Interop** | `app/main.js`, `app/win32.js`, `app/popover.html`, `app/popover.js`, `app/preload.js` | `Alt+Space` Liquid Glass flyout, Koffi `WNDPROC` non-client shield, `WDA_EXCLUDEFROMCAPTURE`, `SetWindowRgn` lockout guard, `120Hz` DWM Thumbnail PiP, Job Object lifecycle. |
| **Native COM UIA Daemon** | `src/SpacediveUiaServer.cs` → `bin/SpacediveUia.exe` | `0.19ms` warm `CUIAutomation8` queries, `SetWinEventHook` cache invalidation, all-window `IsPassword` rects, silent per-HWND background actions, UWP/Win32 app launcher. |
| **Voice Sync Sensor** | `src/VoiceSyncDaemon.cs` → `bin/SpacediveVoiceSync.exe` | On-demand WASAPI 3-band voice energy analyzer + live `YOU` & `ALICE` caption synchronization. |
| **Hybrid Grounding & Capture** | `src/mixed_omni_som.py`, `src/wgc_capture.py`, `src/semantic_skills.py` | `<22ms` `Mixed-Omni` Set-of-Mark (`#N`) detector, `Windows.Graphics.Capture` frame pipeline, `<1ms` parameterized semantic skill memory. |
| **Session Bridge & MCP Server** | `src/spacedive_bridge.py`, `src/spacedive_win_patch.py`, `src/spacedive_mcp_entry.py`, `src/spacedive_serve.py` | HMAC-SHA256 owner handshake, 4-Layer Windows Hybrid Pointer, bilingual `<2ms` instant grammar, Indonesian/English `SafetyGate`, 9-tool FastMCP server. |

---

## Build, Self-Test & Quickstart

### Prerequisites
- **OS:** Windows 11 `x64` (22H2 or newer recommended for `WDA_EXCLUDEFROMCAPTURE` & WGC)
- **Compiler:** .NET Framework 4.x `x64` C# compiler (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, built into Windows)
- **Runtime:** Node.js `18+` (with `npm install` for `electron` & `koffi`) and Python `3.11+` (`SPACEDIVE_PYTHON` optional override)

### Build & Run Isolated Self-Tests

```powershell
# 1. Compile bin\Spacedive.exe, bin\SpacediveVoiceSync.exe, and bin\SpacediveUia.exe (x64, 0 errors)
powershell -NoProfile -ExecutionPolicy Bypass -File "D:\hermes\spacedive\build.ps1"

# 2. Run native C# and 120Hz physics / Win32 interop self-tests
& "D:\hermes\spacedive\bin\SpacediveUia.exe" --selftest
& "D:\hermes\spacedive\bin\SpacediveVoiceSync.exe" --selftest
node "D:\hermes\spacedive\app\selftest.js"

# 3. Launch Spacedive quietly in the system tray (press Alt+Space for Control Center)
& "D:\hermes\spacedive\bin\Spacedive.exe" --minimized
```

### CLI Flags

| Flag | Example | Description |
|---|---|---|
| `--minimized` / `--tray` | `Spacedive.exe --minimized` | Starts quietly in the system tray with the `120Hz` overlay armed in Kinetic Sleep. |
| `--mode <mode>` | `Spacedive.exe --mode background` | Overrides starting execution mode (`dry-run`, `background`, `drive`, `guide`). |
| `--skin <id>` | `Spacedive.exe --skin mach_drop` | Overrides active cursor mascot skin (`mach_drop`, `aero_dart`, `parawing`, `manta`). |
| `--color <id>` | `Spacedive.exe --color violet` | Overrides active Liquid Gemini palette (`cyan`, `violet`, `emerald`, `rose`, `amber`, `graphite`). |
| `--demo` | `Spacedive.exe --demo` | Plays the interactive `120Hz` 3D Sonar & Touchdown showcase on launch. |

---

## Configuration & Keyboard Shortcuts

### Engine Configuration (`~/.config/spacedive/config.toml`)

Spacedive reads model provider settings and runtime paths from `~/.config/spacedive/config.toml` (`C:\Users\<user>\.config\spacedive\config.toml`). API keys should always be supplied via environment variables rather than committed to source control:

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
| `SPACEDIVE_DEFAULT_MODE` | Persisted mode (`drive`) | Initial execution mode passed from the Electron host to `spacedive_bridge.py`. |

### Keyboard Shortcuts

| Shortcut | Scope | Action |
|---|---|---|
| **`Alt + Space`** | Global (Windows 11) | Show / hide the Spacedive Control Center flyout (auto-blocked while an active `drive` task is injecting keys). |
| **`Ctrl + Shift + Space`** | Global (Windows 11) | Secondary global hotkey for the Control Center (leaves `Ctrl+Space` untouched for IDE autocomplete). |
| **`Esc` `×2`** *(within 1s)* | Global Hardware Hook | **Emergency Kill-Switch:** aborts active flight/tasks in `<16ms` and releases all held keys & mouse buttons. |
| **`Enter`** | Control Center | Submit natural-language command (or trigger the `120Hz` Dive Showcase when empty). |
| **`Ctrl + R`** / **`Ctrl + Q`** | Control Center | Run `120Hz` Dive Showcase / Quit Spacedive cleanly. |

---

## State & Diagnostics Paths

- **UI & Mascot Preferences:** `D:\hermes\spacedive\spacedive_settings.json`
- **Engine Configuration:** `~/.config/spacedive/config.toml`
- **Rotated Session Bridge Log (`512 KB` cap):** `~/.spacedive/spacedive-bridge.log`
- **Active Control Endpoint & Port Discovery:** `~/.spacedive/control-8765.json` & `~/.spacedive/spacedive-active-port.txt`
- **Parameterized Semantic Skill Memory:** `~/.spacedive/spacedive-skills.json`
