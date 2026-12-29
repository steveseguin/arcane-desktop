# Arcane Desktop

A desktop app for the [Arcane inference engine](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane). The Windows app can run local GGUF models offline on Intel graphics. The native [Mac client](macos/README.md) uses a server for inference and macOS for speech. Both connect directly to Arcane Server. The optional Windows browser API is off by default.

**[Download the signed Windows 0.13.0 preview](https://github.com/steveseguin/arcane-desktop/releases/download/v0.13.0-preview.1/Arcane-Setup-x64-0.13.0.exe)** · [Release notes](https://github.com/steveseguin/arcane-desktop/releases/tag/v0.13.0-preview.1) · [Windows guide](https://neural.download/windows/) · [Report GPU compatibility](https://github.com/steveseguin/arcane-desktop/issues/new?template=windows-compatibility.yml)

**[What’s new in Windows Desktop 0.13.0](docs/windows-0.13.md)** · Keep a [project](docs/projects.md) as you change models, ask questions about a folder, [save connections](docs/connections.md), [work with selected text](docs/guide.md#work-with-selected-text) or [delegate a task](docs/paired-work.md#delegate-from-a-project).

[Try the current Windows source build](docs/windows-live-preview.md) · Float voice beside your work, check project progress during a reply and see [voice timing](docs/services.md#check-voice-response-time) with a local model or private B70 server. See the [production roadmap](docs/production-roadmap.md) for the remaining release tests.

**Measuring local performance?** Under a completed reply, use **Advanced → Save performance data…**. [Compare the JSON file with ML Bottleneck](docs/benchmarks.md). You can separate time to first text from decode speed and see how many input tokens were reused.

**New to Desktop?** Start a local chat, interrupt a voice reply or attach a photo when a camera is unavailable. Try the [voice and camera guide](docs/guide.md), [resume a project](docs/creations.md) or ask “Remember that I prefer metric units.” You can [review or forget notes](docs/context.md#memory) on this PC.

Use **Apps → Agents** to [share a local Arcane model](docs/agents.md#share-this-pcs-ai) or [pair two people](docs/agents.md#connect-two-windows-pcs) without a terminal. The requesting PC needs no model. Sharing starts off.

Try [visual guidance and Apps](docs/guide.md). Share one window or a camera view with each spoken question, request a tip when the view changes or ask “Tell me whenever someone asks a question” with local SSNapp enabled.

Windows Desktop 0.13 includes [Navigate with Cylon](docs/guide.md#navigate-with-cylon). Plan locally, [follow a goal](docs/guide.md#follow-a-goal) or [work across two apps](docs/guide.md#work-across-two-apps) with a connected model. The separate v4 observer pack includes an offline practice page, [Windows menus and dialogs](docs/guide.md#work-with-windows-menus-and-dialogs) and optional local recognition of unnamed buttons.

For everyday chat, see [projects and creations](docs/creations.md), [voice chat](docs/services.md#voice-chat) and [context switching](docs/context.md).

**Use Arcane from Codex or another AI client** with the [built-in MCP server](docs/mcp.md). Enable MCP and choose **Copy MCP Setup**. To let Arcane use SSNapp instead, open [Apps](docs/guide.md).

**Optional [headless worker](agents/README.md)** · For an unattended Windows or Linux host, use the separate [worker ZIP](https://github.com/steveseguin/arcane-desktop/releases/download/v0.13.0-preview.1/Arcane-Worker-0.13.0.zip). After acceptance a saved request can finish while your laptop is offline. [Back up a 0.10 worker](agents/README.md#upgrading-from-010) before upgrading. The new worker encrypts saved requests and replies in place. Keep the new key.

[Allow a local MCP client to delegate tasks](docs/mcp.md#delegate-a-task) to verified computers. The [Mac client](macos/README.md#pair-a-computer) also supports pairing, live text and manual replies.

![Making a game in Arcane Desktop](docs/creation.png)

## Get started

The three offline starters work with Desktop alone. Click **Make a game**, **Plan a month** or **Design in 3D**, edit the message and press Enter. Open the result in your browser. Look in **Creations** or `Documents\Arcane Creations` to find it later.

**On Windows Desktop 0.13**, use **Make** beside the message box to request a web app, document, script or 3D design from a local or connected model. Server replies, scripts and proposed repairs require a click to save. [Check a web app](docs/creations.md#check-a-web-app) with sample data or [preview a fix](docs/creations.md#repair-a-web-app) before saving a version.

**Upgrading from an earlier preview?** Exit Desktop, including the tray icon. Run the new installer and choose **Desktop only** to keep your existing engine and preferences. The bundled engine version remains 0.1.0. Save any drafts before exiting.

For local AI chat on Intel graphics, follow these steps.

1. Use x64 Windows with .NET Framework 4.8, the x64 Visual C++ runtime and an Intel graphics driver with Level Zero. See [Windows releases](https://github.com/steveseguin/arcane-desktop/releases) for available preview packages, or build from source below. For signed release builds, check that Windows lists **Steve Seguin** as the verified publisher. Local builds and ordinary CI artifacts are unsigned.
2. Run the combined `Arcane-Setup-x64-0.13.0.exe` installer. Choose **Desktop + Xe-LPG** for the tested iGPU or **Desktop + B70** for an Arc Pro B70. With an existing installation, an unknown GPU, several Intel adapters or no Intel adapter, the default is **Desktop only**. Select an engine manually if needed. Uninstall an existing engine before switching editions.
3. Engine setup opens first if selected. User PATH and GitHub update checks at sign-in default to on for new installs. Upgrades keep your choices. Finish that wizard to continue with Desktop. Open **Arcane Desktop** from Start. Open **Model library → Graphics details** for the Intel adapters, PCI IDs and drivers. If you install an engine later, click **Refresh**. Desktop reads the current user's `ArcaneEngine` registration. For a portable build, choose a trusted `arcane.exe` in **Engine settings**. Keep its staged DLLs next to it. The legacy `b70_engine.exe` name also works.
4. Select **Choose a model** on the welcome screen. Choose **Load** for a local model. On a recognized iGPU or B70, **Try first** highlights a suggested model. If it’s missing, **Download and open** checks the file before loading it. You can also choose a smaller download, such as SmolLM2 135M Instruct. Your draft stays in the composer until you send it.
5. Type a message. Use **Model library** to switch models. The runtime label shows the device reported by the active worker.

## Local services

Use **Advanced → Local services → Start server → Open demo** to try speech, transcription and streamed chat from your browser. Windows voices work with **Desktop only**, without an Intel GPU or Python. In chat, use **Read aloud** or **••• → Save WAV** on the answer.

Under **Local services → Speech**, choose the microphone recognizer separately from the reply voice. For live conversation, try **Live · Nemotron Speech** for English or **Live · X-ASR** for English and Chinese. **Nemotron 3.5** offers experimental multilingual recognition. [Compare the live models and set up interruptions](docs/services.md#live-microphone-models). [TinyASR](speech/tinyasr/) is an optional, locally built CPU pack for English voice chat and dictation on Windows x64. Whisper Small detects the language and remains the API default. In the Windows source preview, choose [Cohere Transcribe 2 or Nano](docs/services.md#cohere-transcribe-2) for local chat, dictation and recordings in 14 languages. Cohere returns text after a pause. Install speech packs from the Speech tab. The Windows preview also offers [Piper Joe and four Kokoro voices](docs/voice-packs.md).

[Setup, JavaScript examples, browser access, tray mode and updates](docs/services.md) · [JavaScript SDK](web/arcane.js)

![Local browser speech demo](docs/studio.png)

## Which engine should I use?

| Intel hardware | Windows engine guidance |
| --- | --- |
| Core Ultra 7 265K iGPU (8086:7D67) | Tested with the experimental Xe-LPG SIMD engine and driver 32.0.101.9261. |
| Arc Pro B70 | Use the B70 G31 build for the optimized path. Physical B70 Windows validation is pending. |
| Other Arc GPUs and iGPUs, including Xe, Xe2 and Xe3 | The experimental Xe-LPG package uses portable SPIR-V and is a candidate for testing. A successful launch depends on the driver, supported GPU operations, model and memory. These cards remain unverified. |

The B70 package targets G31 specifically. For multiple Intel GPUs use the zero-based Level Zero index in **Engine settings**. Windows adapter order can differ from the engine's order. Check the active worker name and use **Test GPU** with each model. [Build guidance and supported targets](https://github.com/steveseguin/b70-optimization-lab/blob/main/docs/windows-port-and-validation-plan.md) live with the engine.

### Model files and privacy

The library looks under the app's model folder, `\models` on your profile drive, `%USERPROFILE%\models`, Downloads (top level), LM Studio's default folder and the Hugging Face hub cache. Discovery skips offline files and reparse points, stops after four levels, 400 directories or 100 models, and never downloads on startup. Use **Choose model** for any other location. **Review** flags known incompatibilities or uncertain metadata before replacing a loaded model. Header checks cannot predict fit or verify model accuracy.

Catalog downloads contact Hugging Face only after a click. Each uses a fixed revision, size and SHA-256 and saves to `%LOCALAPPDATA%\Arcane Desktop\Models`. Cancelling removes the partial file. Existing files stay untouched. **Found locally** matches filename and size, without hashing arbitrary local files. External links open in your browser. The engine's optional sign-in check reads stable releases from the [engine repository](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane/windows) and asks before opening the download page. It does not update Desktop.

Press **Enter** to send, **Shift+Enter** for a new line and **Ctrl+N** for a new chat. **Esc** stops loading or generation. A stopped reply stays visible and the app reloads the model on your next message. **Advanced → Unload** frees the worker and lets you choose another model. Switching models keeps the current conversation, so start a new chat for a fresh context.

Switching chats keeps drafts, cursor position and unsent attachments in memory until you quit or delete the chat. Windows Desktop 0.13 [automatically shortens long chats for the model](docs/context.md#automatic-compaction) while keeping the full conversation visible. A configured ctxkeeper connection manages its own history.

On Windows, **Retry** keeps the previous exchange if you stop it or the connection drops. If an answer hits the reply limit, choose **Change limit**, increase **Reply limit (tokens)** and apply the change before retrying.

If a new message fails before the first response arrives, Desktop restores your original draft, selection and files. Use the **×** on a file to remove just that attachment.

Chats stay in memory by default. **Save chats** opts in to a Windows account-protected file at `%LOCALAPPDATA%\Arcane Desktop\settings.chats` using DPAPI. It keeps up to 30 recent, complete local text conversations within 2 MiB. The snapshot includes eligible open chats. Chats with media, raw turns, tool calls or interrupted replies are skipped. Server sessions, separate reasoning, system prompts and unsent drafts are excluded. A response can still quote sensitive content.

Windows Desktop 0.13 supports 4,096 messages per saved chat. A snapshot containing a chat longer than 512 messages needs a reader that supports version 3 of the file format. Older Desktop builds cannot reopen that snapshot. If a save would exceed the message or size limit, Desktop warns you and leaves the previous file in place.

Reopen a saved chat and choose a model to continue. The next message includes prior visible turns. Turn saving off to delete the file, or use the trash icon to clear the active chat list including saved chats in local mode. Uninstalling leaves user data, models and the separate engine in place. `settings.txt` contains only the engine path, GPU index, context size and reply limit.

## Chat options

Load a model, then open **Advanced → Chat options** in the sidebar. **Automatically compact long chats** is on by default and remembered on this PC. Other chat options apply to the current session. The header shows the active capabilities and context. The memory figure is the local worker's estimate at load when available. Integrated GPUs share system memory. Replies show prompt plus output tokens against the context window when reported.

While a local worker reads the prompt, the status shows its token count. In **Advanced**, look below the reply for **prompt** time, including cache restoration, and **tok/s decode** for generation. The worker predicts the first token while reading the prompt. Decode speed counts the steps after that prediction, including an explicit end-of-turn step. Short answers can give noisy rates. Servers and workers without usable decode timings show **tok/s overall**, which includes prompt processing and any server wait.

- **Chat** includes previous turns and an optional system prompt. **Raw prompt** completes one message without chat formatting. **Token IDs** accepts a comma-separated or space-separated list of vocabulary IDs on the local worker. Raw turns stay out of subsequent chat prompts. You can select raw mode before loading a model by choosing **Back to chat**.
- **Thinking** offers Auto, Off and On for supported templates. Auto keeps the default prompt. Expand **Reasoning** to inspect a model's separate reasoning output. Desktop recognizes leading `<think>` and `<thinking>` blocks, hides empty blocks and uses just the answer for **Copy** and follow-up context. If generation ends during reasoning, increase the reply limit or select Off and click **Retry**. A retry replaces the last exchange.
- **Response format** accepts text, a JSON object or an object schema. In local chat, Desktop adds a short request for a JSON object when neither your message nor the system prompt mentions JSON. Your saved message stays unchanged. For best results, name the fields you want and supply a [supported schema](https://github.com/steveseguin/b70-optimization-lab/blob/main/docs/faq.md#constrained-json). Structured output disables explicit thinking and requires a worker with JSON support. A length limit can still interrupt generation.
- Expand **Sampling settings** for temperature, top P, top K, min P, repetition penalty and optional seed. Custom values reopen this section automatically. Use decimal points. Zero temperature keeps greedy generation. **Model defaults** resets the form to greedy chat with Auto thinking. The suggested reply budget is 1,024 tokens for thinking-capable models with at least 2,048 context, 256 for contexts of 1,024 or less, otherwise 512. Apply to use these settings for this session.
- Completed replies support headings, emphasis, bullets, inline code and fenced code. **Copy code** copies one block. Desktop renders model output as text. You can explicitly open a saved web page in your browser. See [how files and browser previews work](docs/creations.md).

![Qwen3 final answer with reasoning folded](docs/desktop.png)

## Check on work while chatting

In the Windows source preview, **Check in** (Ctrl+Shift+B) shows local projects and the latest known state of paired tasks while a reply runs. Type `/btw` in an idle chat or say “What’s the progress on Orchard?” with Voice. **Voice chat** in paired Live chat can read an answer as it arrives and listen for an interruption. [Try the controls and review what is shared](docs/check-in.md).

## Images, audio, video and tools

**Camera** opens a local preview. Take a photo and review it. Choose **Retake**, **Add to message** to type a question, or **Ask by voice** to speak it. You can also **Save to Creations** in a local chat with no model loaded. The camera stops after capture. Only the selected still is attached. It stays in the draft if you cancel Voice before sending.

**Voice** works with a local model or a connected chat server. Choose **… → Voice settings → Set up voice** to install the optional speech packs. Use **Dictate** to review your words first, or **Start listening** to send when you pause. In a Windows build with speaker support, choose **Test speakers and mic** before starting. Enable **Speak to interrupt** and leave **Echo cancellation for speakers** on. You can talk over a reply even while the model is thinking. In the current Windows source build, [float the voice panel](docs/services.md#voice-beside-your-work), mute the microphone, silence playback or skip the reply independently. [Voice setup, privacy and stopping](docs/services.md#voice-chat).

**Local vision is experimental.** For a supported vision family, Desktop looks beside the model for an exact `mmproj-<model filename>` match, then accepts a unique match with a different quantization suffix. Verify the pairing in **Engine settings**, choose manually or clear the selection for this model. Overrides last for the session and reset on a model switch. In Windows Desktop 0.13, the paperclip also accepts project documents. Image attachments in ordinary chats require a vision-capable model. Drop files on the composer, use the paperclip or paste a screenshot with Ctrl+V. PNG and JPEG work through Windows imaging. WebP needs a compatible Windows codec. Desktop stages packed RGB temporarily for the engine and removes the file after registration. The current pipe requires a temp path without spaces.

**Xe-LPG** users with the bundled 0.1.0 worker can save photos or connect to a vision server. For local Gemma 4 and Muse Glimmer, use the [current Windows source build](https://github.com/steveseguin/b70-optimization-lab/blob/main/docs/windows-port-and-validation-plan.md#xe-lpg-dense-worker) with `-XeLpg -StageRuntime`. Keep `arcane-build-provenance.json` next to `arcane.exe` so Desktop can identify the build. Choose this engine in **Engine settings** or pass `--engine` at startup.

On the Core Ultra 7 265K, direct chat worked with Gemma 4 E4B and 12B Q8_0, and Muse Glimmer 1.5 30B INT4 Q4_K. E4B supports text only. For local images, pair the signed Desktop 0.13.0 preview with a separately built Xe-LPG worker. Place the model and projector in the same directory. The signed app recognized red and blue images with Gemma 4 12B and a 32,768-token context.

| Model | Projector |
| --- | --- |
| `gemma-4-12B-it-Q8_0.gguf` | `mmproj-gemma-4-12B-it-Q8_0.gguf` |
| `Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf` | `mmproj-Muse-Glimmer-1.5-30B-INT4.gguf` |

Both combinations recognized red and blue images in the native chat test. Muse needs a worker whose build manifest includes both `muse_glimmer` and `muse_vision`. Earlier text-only builds do not load the projector automatically. For faster text-only startup, keep the projector in another directory. Initial driver compilation and Muse image processing can take several minutes. Muse uses low reasoning effort by default. Increase the reply limit if reasoning fills the budget before the answer appears.

**Choosing a server model.** If an Arcane daemon lists multiple model IDs, select one and click **Use model**. A model ending in `+ctx` uses the server’s ctxkeeper and may store messages or notes. Desktop checks the selected model’s input types. The primary worker handles standalone transcription.

**Sign-in, other servers and long chats** accepts an optional bearer key for this connection. Use HTTPS outside loopback when sending a key. The optional compatible mode uses `/v1/models` and streaming `/v1/chat/completions`. Enter a base URL with or without the final `/v1`, select a chat model and enable images only if it accepts them. Use the default Arcane mode for automatic capability checks, audio and context controls.

For OpenAI in Windows Desktop 0.13, use compatible mode with `https://api.openai.com/v1`, enter the key for the session and select a chat model. Requests go to OpenAI and may incur API charges. See the [20-project GPT-6 Luna test](docs/creation-benchmark.md) for results, limitations and instructions.

**Connect to server** uses an already running [Arcane server](https://github.com/steveseguin/b70-optimization-lab/blob/main/arcane/README.md#http-and-multimodal-inputs) on this PC or a trusted host. Enter its root URL, for example `http://127.0.0.1:8001`. Desktop checks `/health` and shows the destination under the composer. For a single-model llama.cpp server returning `status=ok`, Desktop reads `/v1/models` and enables images when the server advertises `multimodal`. Use HTTPS on shared networks. Server sessions have separate chat lists and settings. Sending transmits that conversation, including previous attachments, to the selected server. A server can use other helpers and retain data. Disconnecting clears ordinary server chats and leaves the server running. An open [named project](docs/projects.md) stays open. Otherwise Desktop returns to your local chat.

| Server feature | How to use it |
| --- | --- |
| Images and video | A vision model with projector or vision helper accepts image files, SVG and MP4/WebM clips. The server handles sampling frames, optional soundtrack transcription and media dependencies such as FFmpeg. |
| Speech | A configured audio helper accepts WAV, MP3, OGG, FLAC, M4A, AAC and audio WebM. Send audio with a question or click **Transcribe** to put the transcript in your draft. Transcribe sends that recording immediately. |
| Function tools | If the server advertises a tool dialect, paste an OpenAI function tools array under **Chat options → Function tools**. Use Text output. Inspect the requested names and arguments, enter results manually and click **Send results**. Desktop never invokes tools automatically. |

Desktop accepts up to 16 files per message and 32 MiB of media per conversation. Choose a new chat for a fresh media budget. Server and model limits may be lower.

## Build

Use 64-bit Windows PowerShell 5.1 and Visual Studio 2022 or Build Tools with the .NET desktop workload. The script finds Roslyn with `vswhere` and uses the system WPF assemblies. No NuGet restore or Intel SDK is needed to compile the app.

For speaker echo cancellation, install the **Desktop development with C++** workload with Visual Studio 2022. The first build downloads the pinned [WebRTC Windows x64 SDK](https://github.com/crow-misia/libwebrtc-bin/releases/tag/153.8010.1.0) (132 MB), verifies SHA-256 and caches the archive in `build\echo`. The build uses 7-Zip when installed in its default location. Otherwise it needs a Windows tar with LZMA support. Desktop embeds the audio processor and notices. Use `.\build.ps1 -NoEcho` to build offline without that archive. A build without the C++ tools also retains the headphone controls. [Audio details and checks](speech/README.md#speaker-echo-cancellation).

```powershell
.\build.ps1
.\build\ArcaneDesktop.exe
```

When Windows reports no active monitor, Arcane Desktop uses software rendering from startup. This avoids a blank window on headless PCs without capturing the screen. **Services > Diagnostics** shows the rendering mode. If the window is blank on another display setup, run `.\build\ArcaneDesktop.exe --software-rendering`. The model still uses the selected GPU.

New Windows profiles request a [32K context](docs/context.md#local-context-and-reply-limits). Upgrades keep your existing size. Change **Engine settings → Context tokens**, or try `--context 32768` for one launch on a compatible worker. Instructions, sources, history and the reply share this space. For faster lookups, use [Find lines](docs/project-documents.md#look-up-a-record-locally) in the local source preview. You can also pass an engine or model for this launch. Launch options leave saved preferences unchanged.

```powershell
.\build\ArcaneDesktop.exe --engine 'C:\Arcane\arcane.exe' --model 'C:\Models\chat.gguf'
```

For a per-user installer, install NSIS 3.10 or 3.11 and run `.\build.ps1 -Setup`. The unsigned output is `build\ArcaneDesktop-Setup-x64-0.13.0.exe`. It contains the app and uninstaller. The optional `build\Arcane-Worker-0.13.0.zip` contains only the two scripts and their setup guide. Close the app before upgrading. For a combined installer, build both 0.1.0 packages using the [engine packaging scripts](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane/windows/installer), then run the following from this repo.

```powershell
.\build.ps1 -Test -EngineInstallers '..\b70-optimization-lab\arcane\build\installers'
```

Check both printed hashes against the trusted build outputs. Setup embeds the original installers unchanged with their respective licenses and runs only the selected one. Silent combined setup (`/S`) defaults to Desktop alone. Add `/ENGINE=xe-lpg` or `/ENGINE=b70` to include an engine silently with its normal defaults or existing choices. No models or drivers are bundled.

## Compatibility

Desktop uses the engine's [worker protocol](https://github.com/steveseguin/b70-optimization-lab/blob/main/arcane/ARCHITECTURE.md#worker-pipe-protocol). It reads capabilities and the vocabulary at model load, then streams UTF-8 text. It requests native chat formatting with `TC` when advertised. For dense Qwen2, Qwen3 and SmolLM2 Instruct it uses the engine's tokenizer with ChatML controls, keeping user text separate from control tokens. SmolLM2 reports `arch=llama`, so Desktop checks its vocabulary size, EOS and control IDs before applying its default system message. This fallback cannot distinguish every fine-tune that shares the same vocabulary. [Engine template support is tracked upstream](https://github.com/steveseguin/b70-optimization-lab/issues/384).

Direct mode uses one GPU, FP16 KV and greedy generation by default. Desktop 0.3.0 adds experimental formatting for Phi-3, Gemma 4, Qwen3 MoE, Qwen3.5 and Qwen4 where supported by the worker. A compatible server provides additional model templates. If the current message and project alone fill the context, shorten the request or increase the context in **Engine settings**. The reply limit includes any thinking text returned by the model.

### Windows 11 results

Desktop 0.2.0 with [Arcane 13ba0eb5ee](https://github.com/steveseguin/b70-optimization-lab/commit/13ba0eb5ee34aee0d5f9c61b221b726f69d997e8) ran on a Core Ultra 7 265K iGPU (Xe-LPG), driver `32.0.101.9261`. Each passing GGUF loaded in the installed app, produced two replies and unloaded. The two smallest models answered 2 + 2 correctly but missed the follow-up asking them to add one.

| Model | Tested GGUF | Result |
| --- | --- | --- |
| SmolLM2 135M Instruct | [Q8_0](https://huggingface.co/bartowski/SmolLM2-135M-Instruct-GGUF/blob/09816acd5d99df7be770d85ea30822623dab342c/SmolLM2-135M-Instruct-Q8_0.gguf) | Pass |
| SmolLM2 360M Instruct | [Q4_K_M](https://huggingface.co/bartowski/SmolLM2-360M-Instruct-GGUF/blob/7be6f65f1db715fe5dc5a4634c0d459b4eed42ec/SmolLM2-360M-Instruct-Q4_K_M.gguf) | Pass |
| Qwen2 0.5B Instruct | [Q4_K_M](https://huggingface.co/Qwen/Qwen2-0.5B-Instruct-GGUF/blob/198f08841147e5196a6a69bd0053690fb1fd3857/qwen2-0_5b-instruct-q4_k_m.gguf) | Pass |
| Qwen2.5 0.5B Instruct | [Q8_0](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/blob/9217f5db79a29953eb74d5343926648285ec7e67/qwen2.5-0.5b-instruct-q8_0.gguf) | Pass |
| Qwen2.5 Coder 0.5B Instruct | [Q8_0](https://huggingface.co/Qwen/Qwen2.5-Coder-0.5B-Instruct-GGUF/blob/ebb2015119c907b064c512bf053e945850b5875f/qwen2.5-coder-0.5b-instruct-q8_0.gguf) | Pass |
| Qwen3 0.6B | [Q4_K_M](https://huggingface.co/unsloth/Qwen3-0.6B-GGUF/blob/50968a4468ef4233ed78cd7c3de230dd1d61a56b/Qwen3-0.6B-Q4_K_M.gguf) | Pass |
| Qwen2.5 Coder 0.5B Instruct | Q4_K_M | [Q5_0 embeddings fail at the first prompt](https://github.com/steveseguin/b70-optimization-lab/issues/383). Use Q8_0. |
| Gemma 4 E4B and 12B Instruct | Q8_0 | [Excluded by the Xe-LPG engine](https://github.com/steveseguin/b70-optimization-lab/issues/385) |

Desktop 0.3.1, 0.4.0, 0.5.0 and 0.6.0 repeated all six passing cases through the installed app on the same iGPU and driver. Each turn produced a nonempty final answer. Qwen3 also passed thinking on/off, schema-constrained sampling and reset back to plain text. A simulated vision worker checked RGB bytes, image token ranges and cleanup. Physical B70 inference, direct vision on B70 and other GPU families remain unverified.

In 0.6.0, OBS Virtual Camera delivered 1280 × 720 frames. We tested retake, JPEG draft restoration and a reply through a local Gemma 4 12B llama.cpp server. We also passed synthetic Piper speech through Whisper Small, local Qwen2.5 0.5B and WAV output. We tested missing-device feedback. Physical camera capture and live microphone and speaker playback still need testing.

In 0.5.0 the two Qwen2.5 0.5B models saved poems and self-contained web pages. Neither produced a working click counter in a single attempt. The offline starters use built-in templates. Chromium and Firefox ran the game, reloaded an edited calendar and exported a tray with a closed STL mesh. Printer hardware and audible Windows playback were not tested.

For a real server test on this PC, Qwen2.5 0.5B ran on Xe-LPG with a separate Gemma 4 12B vision helper, FFmpeg and CPU Whisper Small. Desktop transcribed synthetic speech, returned a screenshot heading with a targeted prompt and identified red followed by blue in an MP4. A less specific prompt selected the wrong line. Qwen3 0.6B missed the color change in a separate run. The helpers are separate from the Windows package. These are input and output checks, not model quality benchmarks.

![Local Arcane server returning a transcript from a WAV attachment](docs/speech.png)

The installed engine also matched the [Xe-LPG reference test](https://github.com/steveseguin/b70-optimization-lab/blob/main/arcane/tests/check_xe_lpg.py) for all 153 Qwen2.5 and Qwen3 token IDs. Portable engine and model paths with spaces and Unicode worked with oneAPI and Arcane off PATH. Separate clean Windows CI runs verified both installers without oneAPI. Inference on physical B70 hardware and on a clean PC without the SDK remains unverified.

## Test

```powershell
# Render both window sizes, check the controls and test setup in isolation.
.\build.ps1 -Test -Setup

# Exercise the full app with a local worker and two small models.
$test = @{
    Engine = 'C:\Arcane\arcane.exe'
    Model = 'C:\Models\qwen2.5-0.5b-instruct-q8_0.gguf'
    SecondModel = 'C:\Models\Qwen3-0.6B-Q4_K_M.gguf'
}
.\build.ps1 -Test @test

# Check the native chat and image paths with local GGUFs and the current portable worker.
.\build\Smoke.exe --local-chat $test.Engine 'C:\Models\Arcane\Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf'
.\build\Smoke.exe --local-vision $test.Engine 'C:\Models\gemma-4-12B-it-Q8_0.gguf'

# Verify a 32K allocation with a short text or red and blue image check.
.\build\Smoke.exe --local-chat-32k $test.Engine 'C:\Models\gemma-4-E4B-it-Q8_0.gguf'
.\build\Smoke.exe --local-vision-32k $test.Engine 'C:\Models\gemma-4-12B-it-Q8_0.gguf'

# Time first visible text and follow-ups with the model kept in memory.
.\build\Smoke.exe --local-latency $test.Engine 'C:\Models\gemma-4-E4B-it-Q8_0.gguf'
.\build\Smoke.exe --local-image-latency $test.Engine 'C:\Models\gemma-4-12B-it-Q8_0.gguf'

# Stop a streaming answer, then load a second model and verify its answer.
# The second engine can also be a different local worker.
.\build\Smoke.exe --local-handoff $test.Engine $test.Model $test.Engine $test.SecondModel

# After installing both packages, run in an unlocked Windows session.
.\tests\installed.ps1 -Models @($test.Model, $test.SecondModel)
```

The latency checks print model load time separately. Each turn reports the first nonblank answer in Desktop chat history (sampled about every 15 ms), completion time, prompt reuse and the expected answer. These are short greedy checks. Hidden reasoning is excluded from the text, and timing includes the wait for it. The image check uses a generated red square and asks for the color in French on the next turn. For local follow-ups, Desktop uses the image token count measured by the current worker when deciding how much history fits. Images are registered again after reset.

For a text worker with host prompt caching, run `.\build\Smoke.exe --local-context $engine $model` to request 2,048 tokens. The test sends a warehouse log over 1,024 tokens, checks three answers and requires the same worker to reuse the full original prompt on both follow-ups. This test expects the tokenizer to keep the log within the 2,048-token window.

Use `--local-context-32k` in place of `--local-context` to verify the 32,768-token handshake and the same follow-ups with a prompt over 2,052 tokens. This exercises the Qwen4 sparse attention transition without filling the entire window.

Run `.\build\Smoke.exe --local-document $engine $model` with a 32K text worker to compare [focused document lookups](docs/project-documents.md#look-up-a-record-locally) against the broader preview. It uses temporary projects and reports actual prompt tokens and time to visible text for the same question on a 90-row file, then checks two records in a 1,700-row file.

The [installed test](tests/installed.ps1) uses Windows UI Automation to drive the app targeted by the Start menu shortcut. It opens the file picker, invokes **Test GPU**, sends two messages per GGUF, checks for nonempty answers, unloads each model and checks shutdown. It uses your current engine selection. Windows may remember the most recent model folder.

The optional `.\build\Smoke.exe --clipboard` test **replaces your clipboard contents** with sample text. Run it with your remote desktop client connected to check ten real copies, their exact Unicode contents and how long the Copy button takes. The default suite leaves the clipboard alone.

The optional `.\build\Smoke.exe --render-fallback` test briefly shows a real window on top of your other windows. It checks that the window's content reaches the screen, with or without the automatic switch to software rendering, and prints which renderer was used. The default suite checks the decision rules without showing a window.

The [local services tests](tests/Services.cs) start a temporary loopback listener. They check origins, speech, a simulated future native adapter and optional real speech packs when present. With a worker they also check model unloading, automatic reload, streaming and isolation from Desktop drafts.

The [Creations tests](tests/Creations.cs) use a temporary folder in `build`, simulate chats, copies and deletion, check Windows command recognition and write four sample pages. [Server tests](tests/CreationRequests.cs) use a simulated endpoint. After `.\build.ps1 -Test`, run `node tests/creations.cjs` with Playwright, Chromium and Firefox available to check gameplay, calendar edits, print layout, STL mesh geometry, web app storage, exports and errors. Playwright is only used for testing.

For an optional live check, run `build\Smoke.exe --server-creation http://127.0.0.1:11434` with a running single-model server. It requests a counter, saves it and asks for a revision through **Ask for a fix**. Inspect `build\live-creation.html` and `build\live-revision.html` before opening them. The model determines whether the pages work.

The [app test](tests/Smoke.cs) checks engine discovery through a temporary registry key, streaming, follow-up messages, cancellation, recovery, context overflow, model replacement and shutdown. It writes previews under `build`. The [installer test](tests/setup.ps1) redirects setup to `build\test install` and `HKCU\Software\ArcaneDesktopSetupSmoke`, verifies a reinstall and shortcut, then checks that uninstall preserves unrelated files. Neither test changes your installed engine or desktop preferences.

[Feature tests](tests/Parity.cs) cover reasoning boundaries, native image registration, isolated server sessions, media and tool requests, interrupted streams and generation controls. The default suite uses local fixtures. After building with `-Test`, optionally run `.\build\Smoke.exe --server http://127.0.0.1:8001` against a running Arcane server. It sends test prompts to that endpoint.

For the optional voice check, install Piper and Whisper, start a single vision model on `127.0.0.1:11434` and run `.\build\Smoke.exe --voice-check`. This test opens OBS Virtual Camera only if it is the sole camera. It retakes and discards the preview, then sends a generated red image and the transcript of a synthetic question to the local vision model. It synthesizes the answer and tests playback with silence if Windows has an output device.

### Hardware validation

For a physical Arc Pro B70, install the G31 engine, confirm its selection and set the Level Zero index for the B70. Repeat the test using the six passing GGUFs above. Expand the list with any additional dense chat models you want to check. The following command expects a directory containing only the GGUFs under test.

```powershell
$files = (Get-ChildItem 'C:\Models\B70-validation' -File -Filter *.gguf).FullName
.\tests\installed.ps1 -RequireB70 -Models $files
```

`-RequireB70` checks both the Windows adapter list and the worker's active device. For other Arc hardware, omit the flag. Record the GPU, driver, engine edition and revision, GGUF filename and hash, and whether loading, generation and shutdown succeeded. Only describe the specific tested combination as working.

### Continuous integration

[Windows desktop](.github/workflows/windows.yml) builds on pushes to main and pull requests. A fresh Windows runner exercises the per-user setup, app launch and removal without oneAPI and uploads the unsigned desktop files and SHA-256 list. [Companion engine installer](.github/workflows/engine-check.yml) is a separate maintainer-triggered check for a release asset on main. Supply the numeric asset ID and the SHA-256 from the local build. Select combined to check the upgrade from 0.6.0, preservation of preferences, both engine runtimes, app launch and independent removal. The workflow checks the installed SIMD engine, user PATH, sign-in registration, offline update selection, opt-out and uninstall. Neither workflow publishes a release or performs GPU inference. The separate [Windows signing workflow](.github/workflows/windows-sign.yml) signs Desktop and both bundled engine editions and checks the installers and uninstallers on a clean runner. Publish only the verified files from its signed output.
