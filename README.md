# Arcane Desktop

A native Windows chat app for the [Arcane inference engine](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane). Find local GGUF models, check your Intel GPU and stream replies. Local chat runs offline through a child process with no listening port. You can also connect to a running Arcane server.

![Arcane Desktop model library on an Intel iGPU](docs/library.png)

## Get started

1. Use x64 Windows with .NET Framework 4.8, the x64 Visual C++ runtime and an Intel graphics driver with Level Zero. See [Windows releases](https://github.com/steveseguin/arcane-desktop/releases) for available preview packages, or build from source below. The installers are unsigned.
2. Install Desktop for your account and open **Arcane Desktop** from Start. **Model library** shows the Intel display adapters reported by Windows, their PCI device IDs and driver versions. Use the engine guidance below. The companion engine has its own installer and version. It offers optional user PATH and sign-in update checks, both enabled by default. Desktop needs neither option.
3. After installing the engine, click **Refresh**. Desktop reads the current user's `ArcaneEngine` registration. For a portable build, choose a trusted `arcane.exe` in **Engine settings**. Keep its staged DLLs next to it. The legacy `b70_engine.exe` name also works.
4. Click **Load** beside a local model or **Choose model** to browse. For a small first download, use SmolLM2 135M Instruct. Qwen2.5 0.5B Instruct was more reliable on follow-up questions here. Click **Test GPU** when ready. It sends one short request outside the chat and checks for one generated token. The driver may take a while to compile kernels for the first prompt.
5. Type a message. Use **Model library** to switch models. The runtime label shows the device reported by the active worker.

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

Press **Enter** to send, **Shift+Enter** for a new line and **Ctrl+N** for a new chat. **Esc** stops loading or generation. A stopped reply stays visible and the app reloads the model on your next message. **Unload** frees the worker and lets you choose another model. Switching models keeps the current conversation, so start a new chat for a fresh context.

Chats stay in memory until you clear them or exit. Saving settings writes only the engine path, GPU index, context size and reply limit to `%LOCALAPPDATA%\Arcane Desktop\settings.txt`. Uninstalling Desktop leaves those preferences, the engine and your models in place.

## Chat options

Load a model, then open **Chat options** below the message box. These settings apply to the current session. The model and the active engine determine which controls are available.

- **Chat** includes previous turns and an optional system prompt. **Raw prompt** completes one message without chat formatting. **Token IDs** accepts a comma-separated or space-separated list of vocabulary IDs on the local worker. Raw turns stay out of subsequent chat prompts. You can select raw mode before loading a model by choosing **Back to chat**.
- **Thinking** offers Auto, Off and On for supported templates. Auto keeps the default prompt. Expand **Reasoning** to inspect a model's separate reasoning output. Desktop recognizes leading `<think>` and `<thinking>` blocks, hides empty blocks and uses just the answer for **Copy** and follow-up context. If generation ends during reasoning, increase the reply limit or select Off and click **Retry**. A retry replaces the last exchange.
- **Response format** accepts text, a JSON object or an object schema. Ask for JSON in the prompt and supply a [supported schema](https://github.com/steveseguin/b70-optimization-lab/blob/main/docs/faq.md#constrained-json). Structured output disables explicit thinking and requires a worker with JSON support. A length limit can still interrupt generation.
- **Sampling** includes temperature, top P, top K, min P, repetition penalty and optional seed. Use decimal points. Zero temperature keeps greedy generation. **Reset defaults** restores the preset values when you apply the form.
- Completed replies support headings, emphasis, bullets, inline code and fenced code. **Copy code** copies one block. Desktop displays model output as text and never executes it.

![Qwen3 final answer with reasoning folded](docs/desktop.png)

## Images, audio, video and tools

**Local vision is experimental.** In **Engine settings**, choose the matching vision projector GGUF before loading a supported vision model. The paperclip appears only when the worker advertises vision on a supported chat path. Drop files on the composer, use the paperclip or paste a screenshot with Ctrl+V. PNG and JPEG work through Windows imaging. WebP needs a compatible Windows codec. Desktop stages packed RGB temporarily for the engine and removes the file after registration. The current pipe requires a temp path without spaces. The Xe-LPG engine is text only.

**Connect to server** uses an already running [Arcane server](https://github.com/steveseguin/b70-optimization-lab/blob/main/arcane/README.md#http-and-multimodal-inputs) on this PC or a trusted host. Enter its root URL, for example `http://127.0.0.1:8001`. Desktop checks `/health` and shows the destination under the composer. Use HTTPS on shared networks. Server sessions have separate chat lists and settings. Sending transmits that conversation, including previous attachments, to the selected server. A server can use other helpers and retain data. Disconnecting clears the server chat list in Desktop, restores your local draft and leaves the server running.

| Server feature | How to use it |
| --- | --- |
| Images and video | A vision model with projector or vision helper accepts image files, SVG and MP4/WebM clips. The server handles sampling frames, optional soundtrack transcription and media dependencies such as FFmpeg. |
| Speech | A configured audio helper accepts WAV, MP3, OGG, FLAC, M4A, AAC and audio WebM. Send audio with a question or click **Transcribe** to put the transcript in your draft. Transcribe sends that recording immediately. |
| Function tools | If the server advertises a tool dialect, paste an OpenAI function tools array under **Chat options → Function tools**. Use Text output. Inspect the requested names and arguments, enter results manually and click **Send results**. Desktop never invokes tools automatically. |

Desktop accepts up to 16 files per message and 32 MiB of media per conversation. Choose a new chat for a fresh media budget. Server and model limits may be lower.

## Build

Use 64-bit Windows PowerShell 5.1 and Visual Studio 2022 or Build Tools with the .NET desktop workload. The script finds Roslyn with `vswhere` and uses the system WPF assemblies. No NuGet restore or Intel SDK is needed to compile the app.

```powershell
.\build.ps1
.\build\ArcaneDesktop.exe
```

Optionally pass an engine, a model, or both for this launch.

```powershell
.\build\ArcaneDesktop.exe --engine 'C:\Arcane\arcane.exe' --model 'C:\Models\chat.gguf'
```

For a per-user installer, install NSIS 3.10 or 3.11 and run `.\build.ps1 -Setup`. The unsigned output is `build\ArcaneDesktop-Setup-x64-0.3.0.exe`. It contains the app and uninstaller. Close the app before upgrading. Building a package leaves installation and publication to the operator.

## Compatibility

Desktop uses the engine's [worker protocol](https://github.com/steveseguin/b70-optimization-lab/blob/main/arcane/ARCHITECTURE.md#worker-pipe-protocol). It reads capabilities and the vocabulary at model load, then streams UTF-8 text. It requests native chat formatting with `TC` when advertised. For dense Qwen2, Qwen3 and SmolLM2 Instruct it uses the engine's tokenizer with ChatML controls, keeping user text separate from control tokens. SmolLM2 reports `arch=llama`, so Desktop checks its vocabulary size, EOS and control IDs before applying its default system message. This fallback cannot distinguish every fine-tune that shares the same vocabulary. [Engine template support is tracked upstream](https://github.com/steveseguin/b70-optimization-lab/issues/384).

Direct mode uses one GPU, FP16 KV and greedy generation by default. Desktop 0.3.0 adds experimental formatting for Phi-3, Gemma 4, Qwen3 MoE, Qwen3.5 and Qwen4 where supported by the worker. A compatible server provides additional model templates. The app sends the current conversation on each turn. If the prompt fills the context, start a new chat or increase the context in **Engine settings**. The reply limit includes any thinking text returned by the model.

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

Desktop 0.3.0 repeated all six passing tests on the same iGPU and driver. Each turn produced a nonempty final answer. Qwen3 also passed thinking on/off, schema-constrained sampling and reset back to plain text. A local Arcane server with Qwen2.5 exercised streaming chat, raw completion and JSON Schema. Media tests used real PNG, MP4 and WAV input with simulated caption and speech helpers. A simulated vision worker checked RGB bytes, image token ranges and file cleanup. These checks leave physical B70 inference, real vision and speech models, and other GPU families pending.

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

# After installing both packages, run in an unlocked Windows session.
.\tests\installed.ps1 -Models @($test.Model, $test.SecondModel)
```

The [installed test](tests/installed.ps1) uses Windows UI Automation to drive the app targeted by the Start menu shortcut. It opens the file picker, invokes **Test GPU**, sends two messages per GGUF, checks for nonempty answers, unloads each model and checks shutdown. It uses your current engine selection. Windows may remember the most recent model folder.

The [app test](tests/Smoke.cs) checks engine discovery through a temporary registry key, streaming, follow-up messages, cancellation, recovery, context overflow, model replacement and shutdown. It writes previews under `build`. The [installer test](tests/setup.ps1) redirects setup to `build\test install` and `HKCU\Software\ArcaneDesktopSetupSmoke`, verifies a reinstall and shortcut, then checks that uninstall preserves unrelated files. Neither test changes your installed engine or desktop preferences.

[Feature tests](tests/Parity.cs) cover reasoning boundaries, native image registration, isolated server sessions, media and tool requests, interrupted streams and generation controls. The default suite uses local fixtures. After building with `-Test`, optionally run `.\build\Smoke.exe --server http://127.0.0.1:8001` against a running Arcane server. It sends test prompts to that endpoint.

### Hardware validation

For a physical Arc Pro B70, install the G31 engine, confirm its selection and set the Level Zero index for the B70. Repeat the test using the six passing GGUFs above. Expand the list with any additional dense chat models you want to check. The following command expects a directory containing only the GGUFs under test.

```powershell
$files = (Get-ChildItem 'C:\Models\B70-validation' -File -Filter *.gguf).FullName
.\tests\installed.ps1 -RequireB70 -Models $files
```

`-RequireB70` checks both the Windows adapter list and the worker's active device. For other Arc hardware, omit the flag. Record the GPU, driver, engine edition and revision, GGUF filename and hash, and whether loading, generation and shutdown succeeded. Only describe the specific tested combination as working.

### Continuous integration

[Windows desktop](.github/workflows/windows.yml) builds on pushes to main and pull requests. A fresh Windows runner exercises the per-user setup, app launch and removal without oneAPI and uploads the unsigned desktop files and SHA-256 list. [Companion engine installer](.github/workflows/engine-check.yml) is a separate maintainer-triggered check for a release asset on main. Supply the numeric asset ID and the SHA-256 from the local build. It checks the installed SIMD engine, user PATH, sign-in registration, offline update selection, opt-out and uninstall. Neither workflow publishes a release or performs GPU inference.
