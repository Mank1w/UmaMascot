# UmaMasCot server (UmaAIChatServerPy)

[简体中文](README-zh.md) | English

## Overview

| Item | Value |
| --- | --- |
| Runtime | Python **3.11** (the release environment is the conda environment named `backend`) |
| Framework | FastAPI + Uvicorn |
| Default listen address | `127.0.0.1:32679` (loopback only by default) |
| Configuration | `server.toml`, one file; `server.toml.example` is the template |
| API documentation | FastAPI's built-in Swagger/ReDoc routes are disabled (`docs_url=None`, `redoc_url=None`) |
| Health identity | `product = "UmaAIChatServerPy"`, `version = "1.0.0"` |
| Persistent long-term memory | SQLite under `%LOCALAPPDATA%\UmaAIChat\` |
| Chat history | Owned by the client, not the server |
| Game data access | None. The client reads game data and sends character/resource identifiers to the server. |

The server proxies OpenAI-compatible LLM calls, assembles prompts, applies action/expression markers, manages short-term context and long-term memory, optionally observes the foreground window for proactive speech, and exposes the legacy TTS endpoints. It has no authentication or TLS and is intended to be reached only from the same machine.

## Run from source

### Setup

```powershell
cd UmaAIChatServerPy
python -m venv .venv
.venv\Scripts\Activate.ps1
pip install -r requirements.txt
Copy-Item server.toml.example server.toml
```

Then edit `server.toml` and fill in at least `[chat].api_url`, `[chat].api_key`, and `[chat].model`. The existing client settings page can also write these values. The three LLM sections (`chat`, `emotion`, `translate`) must use the same endpoint/key/model when the desktop app manages them; the app always sends one `shared` configuration.

Start the server:

```powershell
python entry.py
```

or with explicit settings:

```powershell
python server/main.py --config server.toml --host 127.0.0.1 --port 32679
```

`entry.py` is the PyInstaller entry point and also works directly from source. `main.py` accepts `--config`, `--host`, `--port`, and `--work-dir`; a port of `0` means "use `port` from `server.toml`".

Check it is alive:

```powershell
Invoke-RestMethod http://127.0.0.1:32679/v1/health
```

A packaged server in a release folder is run as `server.exe --config server.toml` from its own directory. The desktop client normally starts it automatically; do not also start a second copy.

### Local configuration generation

`scripts/init_server_config.py` copies the template and can load a key from a local file:

```powershell
python scripts/init_server_config.py --key-file "<your key file>"
```

The script reads the first line beginning with `sk-` and writes it into all three LLM sections. It never prints the key. The generated `server.toml` is ignored by version control; do not commit it.

### Perception kill switch

The desktop client sets `UMA_PET_DISABLE_PERCEPTION=1` when its own perception toggle is off. When the server starts with this environment variable, `server/main.py` turns off a previously enabled `[perception].enabled` **before** the capture loop starts. This prevents a stale `server.toml` from beginning foreground capture when the user has disabled it in the client.

To test this manually:

```powershell
$env:UMA_PET_DISABLE_PERCEPTION = "1"
python entry.py
```

## Configuration reference (`server.toml`)

The server merges the file with built-in defaults in `server/config.py`. Writes made through the API preserve comments and formatting through `tomlkit`. Manual edits take effect after a restart; API updates rebuild LLM clients and propagate the affected feature state immediately.

| Section | Keys | Meaning |
| --- | --- | --- |
| top-level | `port` | Listen port; default `32679` |
| `[chat]` | `api_url`, `api_key`, `model`, `proxy` | Main OpenAI-compatible chat client. The URL may be a base URL or a full `/chat/completions` URL. |
| `[emotion]` | same fields | Fallback client used only when the main reply has no action/expression tag and `[performance].emotion_fallback` is true |
| `[translate]` | same fields | Translation client; used only when the request asks for Chinese or English translation (`language` 1 or 2) |
| `[gpt_sovits]` | `enable`, `path`, `port`, `bind_ip` | Optional GPT-SoVITS process integration; the current client does not use it |
| `[persona]` | `name`, `user_title`, `text`, `memory` | Global custom persona. Empty `name` uses the character name; empty `user_title` avoids a special form of address; empty `text` uses the character default. `memory` is a legacy field imported once and then cleared; new memories live in SQLite. |
| `[performance]` | `selected`, `disabled`, `emotion_fallback` | Action/expression settings page list (`selected`), disabled ids (`disabled`), and the optional emotion fallback. If `selected` is absent, the 12-action + 12-expression default is used; an explicit `[]` means the user removed everything. At most 12 enabled per category. |
| `[memory]` | `context_window`, `reply_reserve`, `safety_margin`, `enabled`, `auto_chat`, `auto_screen` | Short-term context budget in UTF-8 bytes, and the switches for long-term memory and automatic extraction. Budget values are validated as a group; an invalid group falls back to defaults with a warning. `auto_chat` and `auto_screen` default to false. |
| `[perception]` | `enabled`, `sample_interval`, `cooldown_seconds`, `daily_limit`, `stable_count`, `proactive_ttl`, `use_uia`, `use_ocr`, `blacklist` | Screen-perception switches, throttling, and the blacklist. Perception defaults to disabled and OCR defaults to off. |

Notes:

- `[chat]`, `[emotion]`, and `[translate]` are separate tables for compatibility, but `POST /v1/config/llm` accepts only one `shared` object and writes it to all three. Edit all three if you change the endpoint by hand.
- API keys are stored in plain text in `server.toml`. `GET /v1/config` masks them; the server does not print the key.
- `server.toml` is excluded by `.gitignore`. Never put a personal `server.toml` into a release package.
- The budget constraints are `context_window >= 2048`, `reply_reserve >= 128`, `safety_margin >= 128`, and `(context_window - reply_reserve - safety_margin) >= 1024`.

## HTTP API

All routes are under `/v1/` except the readiness route. Most mutations accept JSON; `/v1/chat` and the legacy prompt/TTS routes use form fields.

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/` | Returns `The service is ready.` |
| GET | `/v1/health` | `{status, product, version, port, perception}` |
| POST | `/v1/chat` | Form fields: `prompt`, `emotion`, `language`, `chara` → the reply object described below |
| POST | `/v1/setSystemPrompt` | Form field `prompt`; stores a system-prompt override or resets it when empty, then clears context |
| POST | `/v1/clear` | Clears the current short-term conversation context |
| GET / POST | `/v1/vits-fast` | VITS-fast availability check and WAV generation (legacy TTS) |
| GET / POST | `/v1/gpt-sovits` | GPT-SoVITS availability check and WAV generation (legacy TTS) |
| GET | `/v1/proactive/pull` | Pops the next proactive-speech item; returns `{}` when perception is off or no item is pending |
| POST | `/v1/perception` | Updates a subset of perception settings; JSON |
| GET | `/v1/perception/status` | Current perception-loop status and last reason |
| GET | `/v1/config` | Public configuration with API keys masked |
| POST | `/v1/config/llm` | JSON `{"shared": {"api_url", "api_key", "model", "proxy"}}`; writes all three LLM sections and rebuilds clients |
| GET | `/v1/config/llm/models` | Query flags `api_url`, `api_key`, `proxy`; fetches `{api_url}/models` for the settings-page dropdown |
| POST | `/v1/config/chara` | JSON `{"chara": "name"}`; synchronizes the current character and clears context if it changed |
| GET / POST | `/v1/config/persona` | Query flag `chara`; reads or writes `name`/`user_title`/`text`; `{"reset": true}` restores defaults |
| GET | `/v1/config/actions` | Current action/expression settings items and enabled counts |
| GET | `/v1/config/actions/library` | Paged search: `kind`, `q`, `page`, `size` |
| POST | `/v1/config/actions` | `add`, `remove`, `id` + `enabled`, `disabled`, or `emotion_fallback` |
| GET | `/v1/memory` | Lists long-term memories |
| POST | `/v1/memory/add` | JSON `scope`, `text`, `ttl_days` (`0`, `7`, `30`, or `90`) |
| POST | `/v1/memory/delete` | JSON `id` |
| POST | `/v1/config/memory` | JSON subset of the boolean keys `enabled`, `auto_chat`, `auto_screen` |
| POST | `/v1/shutdown` | Requests a graceful server shutdown |

### `POST /v1/chat` contract

Request (`application/x-www-form-urlencoded`):

| Field | Meaning |
| --- | --- |
| `prompt` | The user's message |
| `emotion` | Comma-separated candidate emotion labels; used only when the emotion fallback runs |
| `language` | `0` = no translation, `1` = Chinese, `2` = English. The current desktop client sends `0`. |
| `chara` | The current character's display name; used to resolve the default persona and memory scope |

Response JSON:

| Field | Meaning |
| --- | --- |
| `Message` | The assistant's reply with action/expression marker lines removed |
| `Emotion` | The selected action name or a fallback label |
| `Translate` | Translation of `Message`, when the request asked for one |
| `Action`, `Face` | Selected catalog names; may be empty |
| `ActionAsset`, `ActionMiniAsset`, `FaceAsset`, `FaceMiniAsset` | Resource keys the client uses on normal/mini models |
| `Tokens`, `PromptTokens`, `CompletionTokens` | This turn's total usage, including the main chat, emotion fallback, and translation |
| `SessionTokens` | Cumulative usage since the server process started |
| `Code`, `Error` | Structured error fields; `Code` is empty on success |

Request errors use these codes: `PERSONA_TOO_LONG`, `INPUT_TOO_LONG`, `CONTEXT_LIMIT`, `UPSTREAM_FAILED`, `EMPTY_REPLY`, and `CANCELLED`. The client displays `Error` when `Code` is non-empty and does not apply an action or show token usage for that turn.

The server also cancels an in-flight request if the HTTP client disconnects.

### Settings and action endpoints

- `GET /v1/config/persona` returns the stored custom persona, the current character's default text, the resolved display name, and whether a default persona was found.
- `POST /v1/config/persona` with text identical to the character default stores an empty text, so the character default remains active without pinning a copy. `{"reset": true}` restores empty name/text and the default form of address.
- `POST /v1/config/actions` supports:
  - `{"add": "<id>"}`: add a library entry to the settings page, initially disabled.
  - `{"remove": "<id>"}`: remove an entry, including a default entry; it remains available in the library.
  - `{"id": "<id>", "enabled": true|false}`: toggle an entry. Enabling fails once a category already has 12 enabled entries.
  - `{"disabled": ["<id>", ...]}`: replace the disabled set.
  - `{"emotion_fallback": true|false}`: set the fallback switch.
- `GET /v1/config/llm/models` uses the supplied key, or the stored key when the supplied value is empty or masked. Some providers do not expose `/models`; the settings page then accepts a manually entered model name.

## Runtime behavior

### Prompt assembly and reply parsing

`server/prompt.py` assembles the system prompt from, in order:

1. The common template from `server/persona/template.md`
2. The character-specific persona text (or the global custom text when set)
3. Current identity settings (character name and the user's preferred form of address)
4. The reply format, including only the enabled action and expression names
5. A digest of earlier conversation excerpts, when present
6. Retrieved long-term memories, when present
7. Proactive-speech instructions for proactive requests

The current question is sent as a separate user message; screen context may be added as a `【背景】` section for proactive speech. The model is asked to emit one `[动作:名称][表情:名称]` line, which is stripped from the displayed reply after parsing. The server resolves names only within the enabled catalog.

The desktop client's `language` value is `0`, so its normal replies are not translated. The translation client remains available for other callers or for a future UI.

### Short-term context

- Short-term conversation state is kept in memory, not in SQLite or in a server-side history file. It is cleared when the server restarts, when the character actually changes, and when the context is explicitly cleared or the persona/system prompt is changed. LLM, memory, and perception configuration changes invalidate pending memory-extraction samples (by revision) without clearing the current short-term conversation.
- The context budget is measured in conservative UTF-8 bytes, not provider token counts. Rotation happens when the configured budget no longer fits or after six hours of inactivity. Older material can be compressed into a digest.
- `GET /v1/clear` clears the current short-term context; the client's display history is separate.

### Long-term memory

- The store is one SQLite database at `%LOCALAPPDATA%\UmaAIChat\memory.sqlite3` for a frozen/packaged server, or `memory-dev.sqlite3` for a source run.
- The hard limit is 99 entries. Entries are isolated by character scope or the global scope `*`, deduplicated, and can carry a TTL. Manual TTL choices are `0`, `7`, `30`, and `90` days. Automatic chat/screen extraction writes are disabled by default and are controlled by `[memory].auto_chat` and `[memory].auto_screen`.
- Retrieval is local lexical/feature matching over at most 99 rows; there is no embedding model, vector database, or tokenizer service.
- The legacy `[persona].memory` value is imported once into the store and then cleared from `server.toml`. The long-term memory store is also exposed through `/v1/memory*`.

### Screen perception and proactive speech

- The default path captures only the foreground window's title and process name, plus Windows UI Automation text when `use_uia` is enabled. L3 OCR is optional and requires extra packages (for example `rapidocr-onnxruntime` with its Pillow/numpy dependencies); it is off by default.
- The server ignores its own client/server processes and any process name or window title containing a blacklist entry (case-insensitive substring match). Captured text exists only in memory; no screenshots or pixels are persisted.
- `[perception]` controls the sampling interval, cooldown, daily limit, stability count, and proactive item TTL. `GET /v1/proactive/pull` returns pending items to the client; it returns `{}` while perception is disabled.
- Proactive requests never include chat history. They use the character persona, the screen summary, and allowed long-term memory. The client shows the returned text as a bubble and can apply action/expression markers.
- When the desktop client turns perception off, it also sets `UMA_PET_DISABLE_PERCEPTION=1` for the server process, as described above.

### Legacy TTS

The server retains the Go-compatible HTTP surface for VITS-fast and GPT-SoVITS. VITS-fast is probed at the fixed local Gradio address `http://127.0.0.1:7860`. GPT-SoVITS, when enabled, expects an installed runtime under `[gpt_sovits].path` and starts its `api_v2.py`. The current desktop client has no voice playback code, so these endpoints are useful only to external callers or future client work. TTS settings are not returned by `GET /v1/config`.

## Data files and generation scripts

Committed data:

- `server/data/persona_library.json`: 145 character entries keyed by mainstream Chinese name, with Japanese names/aliases used for resolution. The fallback body is `server/persona/default.md`; `server/persona/template.md` is the common prompt; `server/persona/samples_1001.md` holds Special Week examples.
- `server/data/performance_library.json`: 3,103 actions and 115 expressions, used by the settings-page library.
- `server/catalog.py`: the default 24-item selection (12 actions + 12 expressions).

Generation scripts:

- `scripts/build_persona_library.py` reads the local, untracked `效果演示\赛马娘官方设定_中文翻译.md` and the client roster, and writes the persona library.
- `scripts/build_performance_library.py` reads the local, untracked `UmaAIChat\UmaViewer_docs\verification\performance_catalog_dump.txt` and writes the performance library.
- Both input locations are excluded from the published repository. The generated JSON files are committed; a fresh clone cannot regenerate them until the maintainer supplies the source dumps/translations.
- `scripts/init_server_config.py` is described above.

The persona and performance data are derived from game content; see the root disclaimer for the applicable rights.

## Tests

Run the suite from this directory with Python 3.11:

```powershell
python -m pytest -q
```

There are 38 test functions across `tests/` covering context budgets, prompt/persona handling, LLM usage aggregation, memory storage/retrieval/extraction, and the perception/proactive gate. The tests do not call a real LLM or require game data. A fresh `pytest` cache may be created in the directory; it is ignored by version control.

## Packaging

```powershell
cd UmaAIChatServerPy
python scripts/build_server.py
```

What the script does:

- Runs PyInstaller in `--onedir` mode with `entry.py` as the entry point and hidden imports for Uvicorn and the Windows capture libraries.
- Includes `server/persona` and `server/data` as data files.
- Runs the output into a unique `build\dist\<timestamp>\server` directory, then copies it to `UmaAIChat\Builds\Win64\DesktopPet\server`.
- Copies the conda `ffi.dll`, `liblzma.dll`, `libexpat.dll`, and `sqlite3.dll` when available. This build is written for the project's conda `backend` environment; verify the executable when using a different environment.
- Copies `server.toml.example`; creates `server.toml` from it only if one does not already exist, so an existing local config is preserved.

The resulting folder contains `server.exe`, `_internal\`, `server.toml`, and `server.toml.example` (plus any runtime-created `gpt-sovits` directories). The client's `PetBuild.BuildWin64` does not create this folder, so build the server separately when assembling a release.

Important packaging notes:

- A Python code change requires rebuilding and replacing `server.exe`; the `PYZ` is embedded in that executable. Copying only `_internal\` is not sufficient.
- Do not distribute `server.toml` if it contains a real API key. The settings page and `scripts/init_server_config.py` are the intended ways to create a local config.
- `build/` and `gpt-sovits/` are excluded by `.gitignore`.
- After the build, smoke-test `/v1/health` from the packaged executable before packaging the desktop client.

## Security and privacy notes

- The server is a local helper. It has no authentication, no TLS, and no CORS configuration; keep it bound to loopback. Do not expose port 32679 to a LAN or the internet.
- API keys are stored in plain text in `server.toml`. `GET /v1/config` masks them, but the file and its backups are sensitive.
- When screen perception is enabled, window titles, process names, and UI text can be read and sent to the configured LLM as part of a proactive request. Use the blacklist and the off switch; disable perception when you do not want this behavior.
- Chat content and memory-extraction samples can be sent to the configured LLM. There is no project-operated cloud service or account system.
- Server logs go to stdout (`[request] ...`, `[config] ...`, `[server] ...`). When the desktop client launches the server, there is no console window; run the server manually when you need to see its logs.

## Known limitations

- Screen observation and TTS are Windows-oriented; on a non-Windows machine the capture paths degrade to unavailable. The product as a whole is supported only on Windows x64.
- OCR support is optional and needs extra packages beyond `requirements.txt`.
- `language` translation is not used by the current desktop client, and the legacy TTS endpoints have no client playback.
- Long-term memory is a small lexical store capped at 99 entries; there is no vector search.
- Chat responses are returned in one JSON response, not streamed.
- The generation scripts depend on local untracked inputs, as noted above.
- Manual `server.toml` edits require a restart; use the client settings page for live changes.
- The API has no authentication. It is designed for loopback use only.
