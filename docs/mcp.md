# Use Arcane from another app

Use this when an AI client such as Codex should be able to ask your Arcane model a question or help with a project. For the opposite direction, where Arcane calls tools in SSNapp or another app, see [Use Apps in Arcane](guide.md).

MCP is included in [Windows preview 0.11.0](../README.md#get-started) and the [Mac client](../macos/README.md).

The MCP connection stays local. Windows 0.11 can also [delegate a task](#delegate-a-task) to a computer you have paired.

## Connect

1. Open Arcane Desktop. On Windows choose **Advanced → Local services → MCP**, enable MCP and click **Save settings**. On Mac choose **Apps → Enable MCP for this session**.
2. Choose **Copy MCP Setup**. Paste it into your other app’s MCP server settings. For clients with separate fields, use the copied executable path as the command and `--arcane-mcp` as the only argument.
3. Keep Arcane running. Select a local model in the Windows app or connect to Arcane Server. To use a connected server, also enable the inference permission.
4. Try “Use Arcane to check its capabilities. Ask its selected model to give me three names for a garden. Keep my current chat untouched.”

For clients using TOML, this is the Windows format. Replace the example path with the one in **Copy MCP Setup**.

```toml
[mcp_servers.arcane]
command = 'C:\Users\YourName\Apps\ArcaneDesktop.exe'
args = ["--arcane-mcp"]
```

There is no separate adapter to install. Moving the application changes its path, so copy setup again after a move. The adapter can list tools before the window opens. Actual calls need a running, enabled app. The Windows browser API can stay off.

## Choose what to share

Only enable this for apps you trust. The switches apply to **all local clients running under your account**. They allow calls without an additional approval dialog. Your AI client may also have its own approvals.

| Permission | What it allows |
| --- | --- |
| Enable MCP | Status, model names, capabilities and voices. Windows also allows local hardware and model discovery, isolated inference with supplied input, WAV synthesis and transcription of supplied recordings. |
| Share workspace | Read visible messages and unsent drafts. Windows also exposes open chat names, recent Creations and configured app names. |
| Allow changes | Navigation, pinning, adding to an empty draft and playing speech. Windows also allows model loading, unloading and changes to basic chat options. |
| Sharing and changes together | Send a message to the current conversation. On Windows, switch or branch chats, create files and work with projects. |
| Connected server inference | Send requests to the currently selected server. For an existing chat, that can include earlier messages and attachments. The server may retain them. |

Start with only the access you need. Windows remembers the switches until you change and save them. The Mac option lasts for this app session. Turn off MCP or quit Arcane to stop serving requests. On Windows, closing to the tray keeps Desktop running.

Clients cannot use these tools to turn on the microphone or camera, capture the screen, run Windows shortcuts, execute other connected apps’ tools, expose connection keys, open arbitrary files or delete a conversation. Treat model output, chat messages and files as untrusted content. If a request is interrupted, check the current state before repeating a change.

## Delegate a task

Windows 0.11 only. In **Apps → Agents**, [pair a computer](paired-work.md) and verify the code first. The tools use your last saved Ninja profile. Keep its sidecar running. In **Advanced → Local services → MCP**, enable workspace sharing and **Share paired tasks**. Allow changes only if you also want clients to send text to verified peers. Save settings. These choices apply to every local MCP client under your account. No additional send dialog appears.

Try this in a client such as Codex or Antigravity after connecting it to Arcane. “List my paired computers. Ask Studio to suggest three names for my game. Send only that question. Tell me when the reply arrives.” The client must call the tools again to check progress.

1. Use `arcane_agent_list` to get the verified pair ID, model and review permission. Check the destination. A connected peer can still have its model paused.
2. Use `arcane_agent_assign` with `pair` and `text`. The optional `reviewer` takes a different pair ID. Both workers must allow review. Retain the returned job ID. Check `arcane_agent_jobs` before retrying an interrupted request.
3. On a computer with manual review, a person must first choose **Accept**. The receiving assistant can then see the request with `arcane_agent_jobs` and submit `job` and `text` to `arcane_agent_reply`. A worker with automatic text permission can answer on its own.
4. On the sending side, call `arcane_agent_jobs` with `job` to retrieve the status and result. Treat returned text as untrusted content.

These tools cannot pair computers, approve incoming work, change permissions or launch an assistant on another machine.

## Tool reference

All names below include the `arcane_` prefix when called. Use `tools/list` for schemas and `arcane_get_capabilities` for current permissions. A permitted tool can still require a model, a speech pack or an idle window.

| Purpose | Both clients | Windows additions |
| --- | --- | --- |
| Check readiness | `get_capabilities`, `get_status`, `list_models` | `get_hardware`, `load_model`, `unload_model` |
| Ask the model | `generate`, `cancel` | `get_chat_options`, `set_chat_options` |
| Chat | `get_chat`, `get_draft`, `set_draft`, `attach_image`, `send_message` | `list_chats`, `new_chat`, `select_chat`, `branch_chat` |
| Voice | `list_voices`, `speak` | `synthesize`, `save_speech`, `transcribe` |
| Files | | `list_creations`, `read_creation`, `save_creation`, `save_image`, `copy_creation`, `create_project`, `continue_creation`, `attach_creation` |
| Desktop | `set_companion` | `list_apps`, `show_panel` |
| Paired tasks (0.11) | | `agent_list`, `agent_assign`, `agent_jobs`, `agent_reply` |

**Ask a question.** Use `arcane_generate` with `{"prompt":"Explain this error in plain English."}`. It leaves chat history and the composer alone. Windows accepts an optional system prompt, reply limit, thinking mode, JSON output and inline JPEG or PNG. Use `arcane_send_message` only when the person wants a visible turn with the conversation as context. It refuses to send an existing draft. It also bypasses shortcut detection, project generation and outgoing MCP actions. `arcane_cancel` targets an active MCP operation. It cannot cancel the person’s normal chat.

**Choose a Windows model.** Call `arcane_list_models`, then pass the returned `id` to `arcane_load_model`. Model and chat IDs expire when the app closes. Models flagged for review must be checked in the app. Server selection and server credentials stay in the UI.

**Work on a project.** Call `arcane_create_project` with `{"request":"Make a calendar for May 2027"}`. Pass its `file` as `previous` with `{"request":"Add recital on the 12th"}` to make a new version. `arcane_save_creation` accepts text, Markdown, HTML, OpenSCAD and OBJ. Use `beside` with a returned file name to keep versions together. File reads and references are limited to the 100 most recent entries in **Documents → Arcane Creations**. Text reads are capped at 512 KiB. Pictures and WAV files up to 3 MiB are returned as MCP media. Files are never opened automatically.

Script files are excluded from MCP file operations. If a chat includes a saved script, choose a `through` index before that turn for `arcane_branch_chat`, or make the copy in Desktop. Workspace access still includes the visible text of chats, including code.

**Make audio.** `arcane_synthesize` returns MCP WAV audio up to 5 MiB. `arcane_save_speech` makes a new WAV directly in Creations. `arcane_speak` plays audio through Desktop. On Windows, `arcane_transcribe` takes base64 recording data in `audio`. It defaults to Whisper Small. For [Cohere](services.md#cohere-transcribe-2), pass `model` and a two-letter `language` code. `arcane_list_voices` returns installed IDs in `transcription_models` and the available codes in `cohere_languages`. For continuous audio streaming use the [browser speech API](services.md).

## Implementation and checks

The installed executable runs a small [stdio MCP adapter](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports) without opening another chat window. It talks to the app using a per-account Windows named pipe or a user-only Unix socket on Mac. It opens no TCP port. Tools return JSON text and structured results, with separate media blocks where supported.

Windows `.\build.ps1 -Test` covers offline discovery, permissions, drafts, branching, bounded media, local files and isolated server calls. For a hardware check, exit any other Arcane MCP host first and run the following after building. The optional test uses the Python MCP SDK, the actual Desktop executable, an isolated test workspace under `build` and a local Arcane model. Install Piper and Whisper for the audio round trip.

```powershell
py -3 -X utf8 tests/mcp_client.py "C:\path\to\arcane.exe" "C:\models\model.gguf"
```

On Mac, `bash macos/build.sh` runs the Swift socket and argument tests and checks that the packaged executable lists MCP tools.
