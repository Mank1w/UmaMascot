# UmaMasCot

[简体中文](README-zh.md) | English

UmaMasCot is a secondary development built on top of [UmaAIChat](https://github.com/KLXLjun/UmaAIChat), which itself is based on [UmaViewer](https://github.com/katboi01/UmaViewer). Thanks to their developers and contributors.

Additional third-party libraries: [UniWindowController](https://github.com/kirurobo/UniWindowController) and [UnityWav](https://github.com/deadlyfingers/UnityWav). Thanks to their authors as well.

UmaMasCot renders 3D Uma Musume models (loaded from your local game data) as an interactive **desktop pet** or a full **model viewer**, and lets you talk to them through an OpenAI-compatible LLM.

### Highlights

- **Desktop pet** — transparent, borderless, always-on-top and draggable; right-click menu; autonomous walking / running with a "wander" toggle; minimize to system tray and start with Windows.
- **Memory & perception** — long/short-term memory, optional screen awareness with proactive speech and a privacy blacklist.

### Requirements / Installation (end users)

1. Install your region's version of **Uma Musume: Pretty Derby** and download **all** game data with the in-game **Download All** button. The bundled UmaViewer supports:

   | Version | Supported |
   | ------- | --------- |
   | JP (DMM) | ✓ |
   | JP (Steam) | ✓ |
   | KR | ✓ |
   | Global (EN) | ✓ |

2. Depending on the version and how it was installed, the game data can live in **different places**:

   - **DMM / Steam, older installs:** `C:\Users\<you>\AppData\LocalLow\Cygames\umamusume(?)\`
   - **DMM / Steam, newer installs:** `...\<Umamusume install dir>\Umamusume_Data\Persistent(?)\`

   Either way, the target folder should contain:

   ```text
   <data folder>\
   ├── meta
   ├── master\
   │   └── master.mdb
   └── dat\
       ├── 2A\...
       ├── 2B\...
       └── ...\...
   ```

   On Windows, the app checks `MainPath` in `Config.json` first. If it cannot load the game data there, it checks the current user's LocalLow cache, DMM installation records, Steam libraries and common install folders. It saves the first working path. If none works, select the install or data folder at startup and click **保存并继续** (Save and continue).

   To change the path later, open **Viewer → Settings → 游戏资源路径** (Game data path). Paste a path, browse for a folder or run detection again. Changes take effect on the next launch.

   > **Global / KR users:** region and work-mode switches are **not** exposed in UmaMasCot's own Settings page (those dropdowns belong to the original UmaViewer UI). Set them in `Config.json`: `Region` = `0` for Global, `1` for Japan; keep `WorkMode` = `0` (Default). Changes take effect after a restart.

3. Grab a release build, [UmaAIChat_DesktopPet_Release.zip](https://github.com/Mank1w/UmaMascot/releases)
4. Run `UmaDesktopPet.exe`. Right-click the pet to open the menu; switch to Viewer mode from there.
5. Open Settings → LLM, fill in the API URL / key / model, then start chatting. Configuration is saved to `server.toml` next to the server.

### For developers / contributors

1. [Unity Hub](https://unity3d.com/get-unity/download) with **Unity 2022.3.62f3c1** (see `UmaAIChat/ProjectSettings/ProjectVersion.txt`); newer 2022.3.x versions should also work.
2. Open `UmaAIChat/` as the Unity project, then open the `Assets/Scenes/Version2` scene and press Play.
   - If the console reports errors, [JSON .NET For Unity](https://assetstore.unity.com/packages/tools/input-management/json-net-for-unity-11347) may be required.
3. The Python server lives in `UmaAIChatServerPy/` (conda env `backend`): `pip install -r requirements.txt`, copy `server.toml.example` to `server.toml` and fill in your credentials, then run `python entry.py` (or use the packaged `server.exe`).
4. Build scripts are under `UmaAIChatServerPy/scripts/` — `build_server.py` (PyInstaller onedir → `UmaAIChat/Builds/Win64/DesktopPet/server`), plus the persona and performance library builders.
   - `init_server_config.py` generates a local `server.toml` from a key file. Pass your own key file with `--key-file PATH`; no key file is bundled.
5. **Local server path settings:** a release build always uses the bundled `server/server.exe` and ignores these. For a development build without that bundled server, `pet_config.json` carries `ServerExecutable` (left blank — set it to *your* Python interpreter), `ServerWorkDir` (`../UmaAIChatServerPy`, relative to the app's data folder parent — the project folder in the editor) and `ServerArgs` (`server/main.py --config server.toml`, relative to the work dir). Fill in the interpreter for your own machine; none is hardcoded.

### Desktop members(developing)

### Repository layout

| Path | Purpose |
| ---- | ------- |
| `UmaAIChat/` | Unity client (UmaViewer-based) and built Windows app |
| `UmaAIChatServerPy/` | Python FastAPI server and build scripts |
| `AGENTS.md` | In-depth handover notes (Chinese) |

### Feature status

| ✓ Working | / Incomplete | x Unsupported |
| -------- | ------------ | ------------- |

| Feature | Status |
| ------- | ------ |
| Viewing character models / animations / chibi models | ✓ |
| Swapping costumes and animations between characters | ✓ |
| Desktop pet (transparent window, tray, startup, autonomous walking) | ✓ |
| AI dialogue with OpenAI-compatible LLMs | ✓ |
| Customizable prompts / personas / per-character defaults | ✓ |
| Emotion recognition driving actions and expressions | ✓ |
| Customizable actions and expressions (searchable library) | ✓ |
| Memory, screen perception and proactive speech | ✓ |
| Better interface layout and interaction | ✓ |
| Support for additional Uma Musume | / |
| Single pet speech playback and dictation (external services) | / |
| Single pet custom 3D models (Win64 AssetBundle) | ✓ |

### Single pet interfaces

The viewer settings in `UmaDesktopPet.exe` use the adjacent `pet_config.json`. All three interfaces are off by default. Users supply their own models, voices and services.

| Field | Contract |
| --- | --- |
| `TtsEndpoint` | HTTP(S) POST form fields `text`, `id`, `index`, `language`. Returns PCM16 WAV, mono or stereo, 8–192 kHz, up to 16 MiB. Accepts the full URL of the existing `/v1/gpt-sovits` or `/v1/vits-fast` route. |
| `TtsVoice`, `TtsLanguage` | The voice sets `id`, defaulting to the current character ID. A nonnegative integer voice also sets `index`, otherwise 0. Language defaults to `1`. |
| `AsrEndpoint` | HTTP(S) POST `audio/wav` with PCM16 audio. Returns UTF-8 JSON `{"text":"…"}`. Manually finishing a recording submits it. The 30-second timeout cancels it. Text is appended to the draft. |
| `CustomModelPath` | Trusted local file, absolute or relative to the executable. Self-contained Unity 2022.3 URP Win64 AssetBundle with one prefab, meshes and materials, facing +Z. Keeps the current persona. Empty selects the built-in model. |

Optional Animator parameters include `Click`, `Walk`, `Run`, `Idle`, triggers named after the reply's `Action` and `Face` values, and a `Speaking` boolean set during playback.
