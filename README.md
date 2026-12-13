# Arcane Desktop

A native Windows chat app for the [Arcane inference engine](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane). Pick a local GGUF, stream replies and switch conversations. The app talks to one Arcane child process over standard input and output. It opens no listening port and needs no network connection.

![Arcane Desktop with a Qwen2.5 model ready on Xe-LPG](docs/desktop.png)

## Get started

1. Use x64 Windows with .NET Framework 4.8 and a compatible Intel GPU and driver. Follow the [engine build and validation guide](https://github.com/steveseguin/b70-optimization-lab/blob/main/docs/windows-port-and-validation-plan.md) for your GPU. Install the matching [Windows engine package](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane/windows) or keep a portable build with its staged runtime DLLs.
2. Build the desktop app below. Run `build\ArcaneDesktop.exe` directly or run the optional desktop installer. The app and engine have separate installers and versions. The desktop installer adds a Start menu shortcut for your account. The engine installer owns PATH and update preferences.
3. The app finds `arcane.exe` through the current user's `ArcaneEngine` uninstall entry, even with PATH disabled. For a portable build, open **Engine settings**, browse to a trusted `arcane.exe` and save. The legacy `b70_engine.exe` name also works. GPU index is the Intel Level Zero device number, starting at zero.
4. Click **Choose model** or press **Ctrl+O**. For the experimental Xe-LPG build, start with [Qwen2.5-0.5B-Instruct Q8_0](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/blob/9217f5db79a29953eb74d5343926648285ec7e67/qwen2.5-0.5b-instruct-q8_0.gguf). Keep model files outside either installation folder. The first reply can take longer while the driver compiles kernels.

Press **Enter** to send, **Shift+Enter** for a new line and **Ctrl+N** for a new chat. **Esc** stops loading or generation. A stopped reply stays visible and the app reloads the model on your next message. **Unload** frees the worker and lets you choose another model. Switching models keeps the current conversation, so start a new chat for a fresh context.

Chats stay in memory until you clear them or exit. Saving settings writes only the engine path, GPU index, context size and reply limit to `%LOCALAPPDATA%\Arcane Desktop\settings.txt`. Uninstalling Desktop leaves those preferences, the engine and your models in place.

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

For a per-user installer, install NSIS 3.11 and run `.\build.ps1 -Setup`. The unsigned output is `build\ArcaneDesktop-Setup-x64-0.1.0.exe`. It contains the app and uninstaller. Close the app before upgrading. Building a package leaves installation and publication to the operator.

## Compatibility

Desktop uses the engine's [worker protocol](https://github.com/steveseguin/b70-optimization-lab/blob/main/arcane/ARCHITECTURE.md#worker-pipe-protocol). It reads capabilities and the vocabulary at model load, then streams UTF-8 text. It requests native chat formatting with `TC` when advertised. For dense Qwen2 and Qwen3 it uses the engine's tokenizer with ChatML controls, keeping user text separate from control tokens. Other families without a native template produce a diagnostic.

This version uses one GPU, FP16 KV and greedy text generation. The app sends the current conversation on each turn. If the prompt fills the context, start a new chat or increase the context in **Engine settings**. The reply limit includes any thinking text returned by the model.

**Windows 11 validation** used the Core Ultra 7 265K iGPU (Xe-LPG), Intel driver `32.0.101.9261` and [Arcane 13ba0eb5ee](https://github.com/steveseguin/b70-optimization-lab/commit/13ba0eb5ee34aee0d5f9c61b221b726f69d997e8) with Qwen2.5-0.5B-Instruct Q8_0 and Qwen3-0.6B Q4_K_M. Paths with spaces and Unicode worked with the engine and oneAPI directories off PATH. Physical B70 inference, other model families and a clean Windows account without oneAPI remain unverified.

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
```

The [app test](tests/Smoke.cs) checks engine discovery through a temporary registry key, streaming, follow-up messages, cancellation, recovery, context overflow, model replacement and shutdown. It writes previews under `build`. The [installer test](tests/setup.ps1) redirects setup to `build\test install` and `HKCU\Software\ArcaneDesktopSetupSmoke`, verifies a reinstall and shortcut, then checks that uninstall preserves unrelated files. Neither test changes your installed engine or desktop preferences.
