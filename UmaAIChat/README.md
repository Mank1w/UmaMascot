# UmaMasCot client (UmaAIChat)

[简体中文](README-zh.md) | English

This is the Unity client of [UmaMasCot](../README.md). End-user requirements, how to use the app, the support matrix, and the disclaimer are in the [root README](../README.md). This page covers the client's architecture, build, configuration, and server integration.

## Overview

| Item | Value |
| --- | --- |
| Engine | Unity **2022.3.62f3c1**, Universal Render Pipeline |
| Scripting backend | Mono (`scriptingBackend.Standalone = Mono`) |
| Target | Windows x64 (`BuildTarget.StandaloneWindows64`) |
| Scene | `Assets/Scenes/Version2.unity` (the only enabled scene in `EditorBuildSettings.asset`) |
| Runtime entry | `Assets/DesktopPet/PetRuntime.cs` via `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]` |
| Modes | Desktop pet and Viewer, in one executable |
| Window integration | `Assets/Kirurobo/UniWindowController`, Win32 interop, system tray |
| Runtime configuration | `Config.json` and `pet_config.json` next to the executable (project root in the editor) |
| Server | Local Python FastAPI process, normally started and stopped by the client |

At scene start, `PetRuntime` creates a persistent `[DesktopPet]` object, hides the legacy UmaViewer UI, builds the custom UI, initializes the server process and tray icon, and loads the configured character. The legacy scene is still used for asset loading, cameras, and the underlying UmaViewer builder.

## Runtime architecture

### Modes and character loading

- **Pet mode:** loads the Q-version (`mini`) body when the character has one. The 145-character roster has 138 characters with mini resources; the remaining 7 satellite characters fall back to the normal body in pet mode. The pet window is transparent, borderless, always on top, and draggable.
- **Viewer mode:** loads the normal-proportion body and shows the custom entry bar, chat panel, costume bar, character switcher, and settings page. The window is fixed at 1280×800 or fullscreen.
- `PetMode` switching resizes and repositions the window, swaps the active character resources, and restores the corresponding camera setup. `StartInPetMode` in `pet_config.json` selects the startup mode.
- `PetViewerInteraction` handles viewer-only input: left-drag rotates the model, the wheel zooms within `ViewerZoomMin`/`ViewerZoomMax`, and clicking the model plays an interaction action.
- `PetOverlayLayout` calculates window expansion for bubbles, menus, and the chat panel using the current screen work area; `PetRuntime` applies the resulting Win32 window rectangle. The overlay window expands without changing the character's on-screen size.

### Legacy viewer code

The original UmaViewer scene and scripts remain under `Assets/Scripts/`. The custom UI is created at runtime. `PetRuntime.HideLegacyUI()` disables the scene's `Canvas` components and hides the `Ground` object, so the upstream menus are not exposed.

Consequences for maintainers:

- The underlying asset database, `UmaAssetManager`, and `UmaViewerBuilder` are still used for loading.
- Upstream features that depend on the hidden UI (screenshots, GIF recording, PMX/model export, live audio/lyrics, and live scenes) are not reachable from this project's interface.
- Do not assume the old menus are available in the built player.

### Project/source map

| File | Responsibility |
| --- | --- |
| `Assets/DesktopPet/PetRuntime.cs` | Runtime injection, mode switching, character loading, window/camera layout, chat submission, overlay behavior, server lifecycle, tray callbacks, and `PetLog` |
| `Assets/DesktopPet/PetUI.cs` | Dynamic creation of bubbles, chat, menu, viewer entry bar, character panel, settings page, costume bar, and Toast messages |
| `Assets/DesktopPet/PetCharaCatalog.cs` | Builds the 145-character catalog, filters the roster, discovers/validates costumes, and picks defaults |
| `Assets/DesktopPet/PetCharaNames.cs` | Authoritative names, aliases, Japanese names, and playable/satellite classification |
| `Assets/DesktopPet/PetChatService.cs` | `IChatService`, local stub, and `RemoteChatService` HTTP implementation and contract comments |
| `Assets/DesktopPet/PetChatHistory.cs` | Local JSONL display history, timestamps, and token fields |
| `Assets/DesktopPet/PetModelPerformance.cs` | Applies server-returned action/expression asset keys to the normal or mini model and restores idle |
| `Assets/DesktopPet/PetSettingsService.cs` | HTTP coroutine wrappers for settings, memory, perception, actions, and chat endpoints; config data classes |
| `Assets/DesktopPet/PetServerProcess.cs` | Health check, server discovery, process launch/reuse, and graceful shutdown |
| `Assets/DesktopPet/PetLocalHttp.cs` | Loopback HTTP helper using `HttpWebRequest` with `Proxy = null` (see the proxy note below) |
| `Assets/DesktopPet/PetConfig.cs` | Reads and writes `pet_config.json` |
| `Assets/DesktopPet/PetWindowStyle.cs` | Win32 window styles, fixed-size viewer, taskbar presence, main-window visibility/hide |
| `Assets/DesktopPet/PetTrayIcon.cs` | Tray message window, icon extraction from the executable, left/right-click events |
| `Assets/DesktopPet/PetAutoStart.cs` | HKCU Run registry value management |
| `Assets/DesktopPet/PetOverlayLayout.cs` | Work-area-aware placement and expansion calculations |
| `Assets/DesktopPet/PetTheme.cs` | Colors, generated rounded sprites, Chinese font, and UI factories |
| `Assets/DesktopPet/PetTextScrollArea.cs` | Multi-line input content measurement, scrollbar visibility, and wheel forwarding |
| `Assets/DesktopPet/PetScrollInputField.cs` | Custom `InputField` subclass for the multi-line scrollable fields |
| `Assets/DesktopPet/PetViewerInteraction.cs` | Viewer rotation, zoom, and click interactions |
| `Assets/DesktopPet/PetDualPrototype.cs`, `PetDualActor.cs`, `PetDualRegion.cs`, `PetDualProbe.cs` | Experimental P0 two-pet build |
| `Assets/DesktopPet/Editor/PetBuild.cs` | `DesktopPet/Build Win64` and `DesktopPet/Build Dual Pet P0` |
| `Assets/DesktopPet/Editor/PetDiagnostics.cs` | Read-only asset/character/performance catalog dumps |
| `Assets/DesktopPet/Editor/Pet*Probe.cs` | Editor probes for UI, scrolling, history, chat time, and layout regressions |
| `Assets/Scripts/...` | Upstream UmaViewer core and vendored libraries |
| `UmaAIChat_legacy/` | Archived old AI implementation, outside `Assets`; not compiled by Unity |

### Windows integration and local HTTP

- `PetWindowStyle` removes `WS_THICKFRAME` and `WS_MAXIMIZEBOX` for both the pet and the fixed viewer window, gives pet mode `WS_EX_TOOLWINDOW` (no taskbar button), and restores the taskbar presence in Viewer mode. `PetWindowStyle` also caches the main window handle and provides show/hide operations for tray minimize.
- `PetTrayIcon` creates a hidden top-level thread window owned by the main window, registers the tray icon (extracted from `UmaDesktopPet.exe`), and posts left/right-click actions to `PetRuntime.Update` through a locked queue.
- `PetAutoStart` reads and writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\UmaDesktopPet`. The registry is the source of truth; `AutoStartEnabled` in `pet_config.json` is a mirror.
- All local HTTP calls go through `PetLocalHttp`. It uses `HttpWebRequest` with `Proxy = null` so system proxy settings cannot send `127.0.0.1` requests to a proxy. Do not reintroduce `UnityWebRequest` for loopback calls; this was the cause of a startup/health-check regression when a system proxy was enabled.
- Logs from the client go to `pet_runtime.log` next to the executable through `PetLog`.

### Server process lifecycle

- `PetServerProcess.Ensure()` is skipped in the Unity editor. In a player, it first performs `GET /v1/health`. If a matching server is already healthy, it reuses it. Otherwise it launches a server and polls health for up to 30 × 0.35 s.
- **Release layout:** if `server\server.exe` exists next to the executable, the client runs it with `--config server.toml` and working directory `server\`. Development fields in `pet_config.json` are ignored.
- **Development layout:** with no packaged `server\server.exe`, the client uses `ServerExecutable`, `ServerArgs`, and `ServerWorkDir`. The repository ships `ServerExecutable` blank, so configure it for your local Python interpreter or run the server yourself.
- If `PerceptionEnabled` is false, the client sets `UMA_PET_DISABLE_PERCEPTION=1` in the child process environment. The server also clears a previously enabled perception state before starting its capture loop when it sees this variable.
- `PetServerProcess.Shutdown()` is called from `PetRuntime.OnApplicationQuit()`. It sends `POST /v1/shutdown` and waits three seconds before killing **the process it launched**. A server that was already running and was reused is left running.
- The HTTP base URL is derived from `ChatEndpoint` by taking the part before `/v1/`, so `http://127.0.0.1:32679/v1/chat` becomes `http://127.0.0.1:32679`.

## Build

### Prerequisites

- Unity Hub and **Unity 2022.3.62f3c1** with Windows Build Support. The project uses Mono; IL2CPP support is not required.
- A complete repository checkout: the client resolves some paths relative to its own location, and the character roster lives in `PetCharaNames.cs`.
- Game data is needed at runtime but not to compile or build.
- A Python 3.11 environment is needed only to build or run the server, not to build the client.

### Open and try in the editor

1. Open `UmaAIChat/` as a Unity project.
2. Open `Assets/Scenes/Version2`.
3. Press Play.

The editor skips transparent-window integration and **does not start the server automatically**. To test chat in Play mode, start the server manually and keep `ChatEndpoint` pointing at it. Use the built Windows player to test transparency, tray behavior, autostart, and server process management.

### Build commands

From the Unity menu: **DesktopPet → Build Win64**.

From the command line:

```powershell
& "<Unity Editor path>\Unity.exe" -quit -batchmode `
  -projectPath "<repo>\UmaAIChat" `
  -executeMethod DesktopPet.Editor.PetBuild.BuildWin64 `
  -logFile "<path>\client-build.log"
```

Outputs:

- `UmaAIChat/Builds/Win64/DesktopPet/UmaDesktopPet.exe`
- The build script copies project-root `Config.json` and `pet_config.json` next to the executable.
- The build script does **not** build or copy the Python server. Build it with `UmaAIChatServerPy/scripts/build_server.py` so that `server\server.exe` and `server\_internal` sit next to the client.

A complete runnable folder needs the client, its `_Data` folder, both JSON configs, and the `server` folder. `Builds/` is excluded from version control.

### Dual-pet prototype

`DesktopPet → Build Dual Pet P0` (or `DesktopPet.Editor.PetBuild.BuildDualPet`) builds `Builds/Win64/DualPet/UmaDualPet.exe` with the `PET_DUAL_P0` define. It is an experimental two-character prototype using the local stub; it is not the standard `BuildWin64` output and is not covered by the user-facing documentation. It ships with `-dualProbe` and `-dualInteractiveProbe` command-line self-tests; see `PetDualPrototype.cs` and `PetDualProbe.cs` before extending it.

### Packaging checklist

1. Build the client with `BuildWin64`.
2. Build the server into `UmaAIChat/Builds/Win64/DesktopPet/server`.
3. Replace `server\server.exe` whenever Python server code changes. The server's `PYZ` is embedded in the executable; copying only `_internal` is not enough for code changes.
4. Check `Config.json`: it must not contain a developer's personal `MainPath`.
5. Check `server\server.toml`: it must not ship an API key. Prefer shipping the example and letting the user enter credentials in the app.
6. Keep the license files for bundled third-party components.

## Configuration

### `Config.json`

`Config.json` is read from the project root in the editor and from the folder next to the player executable in a build.

| Field | Meaning |
| --- | --- |
| `MainPath` | Absolute path to the game data folder containing `meta`, `master\master.mdb`, and `dat` |
| `Region` | `0` = Global, `1` = Japan. The enum in the client has those two values. |
| `WorkMode` | Must remain `0` (Default). The fork does not support another work mode. |
| `RegionDetectionPassed` | When `true`, startup skips the region-detection prompt. Set the correct `Region` first. |
| `DownloadMissingResources` | Keep `false` to prevent writes/downloads into the game data folder |
| Database key fields | Bundled decryption keys used by the SQLite3MC reader. Do not edit these. |

In Default mode on Windows, the client tries `MainPath` first, then checks local caches, DMM install records, Steam libraries and common install folders. If no path works, the folder picker opens at startup. To change it later, use **Settings → 游戏资源路径** in the viewer, save and restart.

Game data is read-only. The database layer first tries the plain `meta`, then falls back to reading the encrypted database through `Sqlite3MC`; it never writes to the game folder when `DownloadMissingResources` is false.

### `pet_config.json`

| Group | Keys and effect |
| --- | --- |
| Startup and character | `StartInPetMode`, `CharaId`, `CharacterName` |
| Window and overlays | `PetWindowWidth/Height`, `PetExpandedWidth/Height`, `PetOverlayGap`, margins, `MenuOverlay*`, `BubbleOverlay*`, `ChatOverlay*`, `Topmost`, `TransparentMode` (`Alpha` or `ColorKey`) |
| Viewer | `ViewerWindowWidth/Height`, `ViewerReferenceWidth/Height` (1280/800), `ViewerFullscreen`, `ViewerCameraX`, zoom limits/speed, yaw settings, `CharaScrollSensitivity`, `SettingsScrollSensitivity` |
| Camera | `CameraMiniY/Z`, `CameraNormalY/Z`, `CameraFov`, `ViewerFaceY` |
| Chat | `ChatEndpoint`, `EnableRemoteChat`, `ChatTimeoutSeconds`, `ChatEmotionCsv`; set `EnableRemoteChat=false` to use the local stub |
| Server process | `ServerExecutable`, `ServerArgs`, `ServerWorkDir`; ignored when a packaged `server\server.exe` is present |
| Proactive/bubbles | `BubbleDelaySeconds`, minimum/maximum bubble duration and interval, `ProactiveLines`, `StubReplies` |
| Interaction | `ClickActionSeconds`, `ClickActionKeywords`, `PerformanceActionSeconds`, `PerformanceFaceSeconds` |
| Wander | `WanderEnabled`, `WanderMoveWindow`, interval, run chance, walk/run speed, maximum distance, screen margin, side yaw, and asset lists |
| Perception/autostart | `PerceptionEnabled`, `AutoStartEnabled` (mirrors the registry state) |
| UI labels | `ViewerEntryNames` and other menu label settings |
| Costumes | `CurrentCostumeId`, `CharaCostumes` (per-character costume choices) |

The UI saves changes back to `pet_config.json`. Most window, camera, and server values are read at startup, so quit and relaunch after manual edits. The menu toggles for wander, perception, and autostart are also persisted here.

### Server connection

The default local endpoint is `http://127.0.0.1:32679/v1/chat`. The port must match `port` in `server\server.toml`. The client uses `GET /v1/health` to verify a server before reusing or launching one, and it expects the health response to identify the Python service. See the [server README](../UmaAIChatServerPy/README.md) for every endpoint and its payload.

## Feature implementation notes

- **Chat:** `PetRuntime` uses `RemoteChatService` when `EnableRemoteChat` is true, otherwise it uses `StubChatService`. The remote form fields are `prompt`, `emotion`, `language`, and `chara`. The server returns `Message`, `Emotion`, `Translate`, action/expression names and asset keys, token counts, and optional structured errors.
- **History:** `PetChatHistory` stores the display history as JSONL under `%LOCALAPPDATA%\UmaAIChat\chat-history.jsonl` (or `chat-history-dev.jsonl` in the editor). The history is loaded for display and is not resent to the server after a restart.
- **Persona:** the server owns the 145 per-character default persona texts and the global custom settings. The client sends the current character with the persona and chat requests so the server can resolve the default. The multiline persona editor is a custom scrollable `InputField`.
- **Actions and expressions:** the server returns the selected action/expression catalog keys. `PetModelPerformance` resolves the normal and mini resource keys and returns the model to idle after the configured hold time.
- **Memory and perception:** the UI reads/writes server settings through `PetSettingsService`. Local perception toggling is serialized and confirmed against the server; the client also drops stale proactive replies after an off/on change. `UMA_PET_DISABLE_PERCEPTION` is described above.
- **Tray and startup:** the tray icon is extracted from the current executable; the taskbar icon and tray icon use the bundled app image. Autostart writes only the current user's Run key.
- **Wander:** when enabled, the runtime periodically plays a walking or running loop, moves the transparent window, turns the model sideways while moving, and restores idle and the front facing when done. It yields to open overlays, dragging, and loading.
- **Missing features:** there is no TTS playback code in this client. Custom 3D models are a placeholder in Settings. Multi-pet support is only the P0 prototype described above.

## Verification and diagnostics

| Tool | Command or output |
| --- | --- |
| Runtime log | `pet_runtime.log` next to the executable (or project root in the editor) |
| Build | `-executeMethod DesktopPet.Editor.PetBuild.BuildWin64` |
| Compile check (no player) | `Unity.exe -quit -batchmode -projectPath "<repo>\UmaAIChat" -logFile "<log>"` |
| Character asset dump | `DesktopPet/Dump Character Assets` or `DesktopPet.Editor.PetDiagnostics.DumpCharacterAssets` |
| Character catalog dump | `DesktopPet/Dump Chara Catalog` or `DesktopPet.Editor.PetDiagnostics.DumpCharaCatalog` |
| Performance catalog dump | `DesktopPet/Dump Performance Catalog` or `DesktopPet.Editor.PetDiagnostics.DumpPerformanceCatalog` |
| UI layout regression | `-executeMethod DesktopPet.Editor.PetUiLayoutProbe.RunRegression` |
| Persona scroll probe | `-executeMethod DesktopPet.Editor.PetUiScrollProbe.Run` |
| Chat time probe | `-executeMethod DesktopPet.Editor.PetChatTimeProbe.Run` |
| History probe | `-executeMethod DesktopPet.Editor.PetHistoryProbe.Run` |
| UI interface probe | `-executeMethod DesktopPet.Editor.PetUiProbe.Probe` |

The diagnostics write under `UmaViewer_docs/verification/`, which is ignored by version control and may not exist in a fresh clone. Create that folder if a dump reports a missing path. Builds and verification logs are also ignored and are not part of the published repository.

## Third-party components and licenses

The client includes or vendors UmaViewer and several libraries. Their own license files remain authoritative, for example `Assets/Kirurobo/UniWindowController/LICENSE.md`, `Assets/Plugins/Lame-For-Unity/LICENSE`, and `Assets/Scripts/uGIF/LICENSE.txt`. A few bundled libraries have separate license files next to their code; check those directories before redistributing. Game-derived artwork and translated character text remain subject to the rights holders described in the [root disclaimer](../README.md#disclaimer).
