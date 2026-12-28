# TinyASR for Arcane Desktop

This optional Windows x64 pack recognizes spoken English for voice chat and dictation. It runs on the CPU and requires no Python or Whisper installation. Installing the pack leaves your selected recognizer unchanged.

## Install for the current Windows account

Use the Windows Desktop source tree with an x64 Rust compiler supporting edition 2024 (MSVC target), Visual Studio C++ Build Tools with the Windows SDK, and Windows curl. The compiler and build tools are only needed for setup. The standard Desktop build and installer include no TinyASR binaries or models.

From the repository root, run the following in PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\speech\tinyasr\install.ps1
```

Supply `-Rustc 'C:\path\to\rustc.exe'` if the compiler is outside your PATH. The script checks SHA-256 digests of source files from GitHub and about 34 MiB of compressed model files from Hugging Face. It compiles the worker and checks model loading before moving the pack into `%LOCALAPPDATA%\Arcane Desktop\Speech\tinyasr`. Setup refuses to overwrite an existing pack.

1. Open or reopen **Advanced → Local services → Speech** in a Desktop build with TinyASR support.
2. Under **Microphone recognition**, choose **TinyASR · English chat and dictation** and click **Save settings**.
3. In chat, choose **Voice → Dictate** to review a draft before sending. **Start listening** sends your words at pauses. If you use a remote chat server, it receives the transcript and chat context. Microphone audio stays on the PC.

To switch back, choose a Whisper option and save. To remove or replace the pack, close Desktop and move only the `tinyasr` folder out of `Speech`. Reopen Desktop to check the selection. Leave the other speech packs in place.

## What the worker accepts

Desktop sends 16 kHz mono PCM16 microphone WAV frames over its local speech pipe. The worker uses four CPU threads, English and a beam width of four. It decodes each preview or completed phrase independently. Silence produces an empty result. Desktop can reuse a preview at the last pause. Microphone recognition and reply synthesis are separate choices. Imported audio, the browser API and MCP still use Whisper Small.

## Test

After `build.ps1 -Test`, run `.\build\Smoke.exe --tinyasr` with an English Windows speech voice installed. It uses synthetic speech, isolated preferences and the actual worker. It leaves the physical microphone and speakers closed. For an additional voice turn with a local engine supporting 32K context, pass the engine and GGUF paths after `--tinyasr`.

## Sources

The worker adapter is GPL-3.0-or-later. The [pinned TinyASR library](https://github.com/dkaraush/tinyasr/tree/39021c5372df3d311c9968583c60331e03ab097b) and [English recognition model](https://huggingface.co/TelegramMessenger/TinyASR/tree/7a22af6ecb5b28aab96afb92be6b528b079a4d7d/models) use the [upstream GPL license](https://github.com/dkaraush/tinyasr/blob/39021c5372df3d311c9968583c60331e03ab097b/LICENSE). [Silero VAD](https://github.com/snakers4/silero-vad) uses the MIT license. Setup retains the upstream license, README and adapter source locally. Review the upstream license and corresponding source requirements before redistributing builds or models.
