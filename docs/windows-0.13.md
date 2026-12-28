# Arcane Desktop 0.13.0 for Windows

[Download signed Windows x64 setup](https://github.com/steveseguin/arcane-desktop/releases/download/v0.13.0-preview.1/Arcane-Setup-x64-0.13.0.exe) · [All packages and checksums](https://github.com/steveseguin/arcane-desktop/releases/tag/v0.13.0-preview.1) · [Build from source](../README.md#build)

The combined installer is signed by **Steve Seguin**. Its SHA-256 is `e8ab4975e0f3c7cf9213f027a7d7a548b9480e2a5699630fcaeafaaf52d57254`. The [clean Windows checks](https://github.com/steveseguin/arcane-desktop/actions/runs/52228780103) cover both bundled engine installations and removal.

## Try a project

Start with **Ask about files**. Choose a spreadsheet and a short brief. Check the extracted text and ask the model to compare the figures with your target. Choose **Make → Web page or app** to turn the answer into a dashboard. Reopen the [project](projects.md) with a different model, replace the spreadsheet and ask for an update. Review whether the new dashboard should start fresh or share the earlier version’s browser data.

- **Help me choose** suggests a starting point based on the task and your setup. You can also use the offline starters without loading a model.
- [Import documents or folders](project-documents.md) as text snapshots. Office files use saved values. PDFs need a searchable text layer and the Windows PDF filter. Review excerpts before sending. Line numbers refer to the extracted text.
- [Save a connection](connections.md) to reuse a server address and model. Enter the key again when connecting. Opening a project alone sends nothing to a model.
- [Review selected text](guide.md#work-with-selected-text) from another Windows app and prepare a draft. The optional shortcut is **Ctrl+Alt+Shift+Space**.
- [Delegate a task](paired-work.md#delegate-from-a-project) to a paired computer and import its reply as an unchecked source. Desktop also refreshes pending invitations after an idle chat.

## Changes since 0.12.0

[Automatic compaction](context.md#automatic-compaction) gives long conversations more room by selecting relevant history for each request. The original transcript stays readable. A single reply still has a limit. [Creations](creations.md) gives file requests more space, explains cutoffs and supports scripts, documents and web apps with connected models. You can check a web app in a temporary browser copy and review proposed changes before saving a revision.

### Local models and documents

- New local profiles request a [32K window](context.md#local-context-and-reply-limits). **Engine settings** shows how the reply limit affects room for input. Existing profiles keep their saved size.
- Use **Find lines** to [look up a record](project-documents.md#look-up-a-record-locally) in checked snapshots. Review the numbered excerpts before sending. You can restore the wider selection with one click.
- Desktop shows when the worker is reading a prompt. After a local reply, open **Advanced → Save performance data…** and [compare with ML Bottleneck](benchmarks.md). Check the model, context, prompt reuse and speed. The JSON excludes messages and file paths.
- [TinyASR](../speech/tinyasr/) is an optional CPU microphone pack for English. Whisper remains available for multilingual speech and recorded files.
- The bundled Xe-LPG 0.1.0 engine supports text only. Local Gemma 4 and Muse Glimmer images require a [newer compatible worker](../README.md#images-audio-video-and-tools) and the matching vision projector. A different Desktop build cannot add vision to an older engine.

### Other Windows changes

Use [Navigate with Cylon](guide.md#navigate-with-cylon) with a separate trusted observer pack. Review each proposed action before it runs. Windows also gains automatic software rendering for headless sessions, direct Unicode clipboard copy and a deferred **Save chats** confirmation for accessibility tools.

## Before upgrading

Save drafts and quit Desktop from the tray first. Choose **Desktop only** in combined setup to keep your installed engine. The Desktop-only installer built from source is unsigned. Models, GPU drivers, voice packs, the observer and the optional [headless worker](../agents/README.md) are separate downloads.

Ordinary server conversations are temporary. Use **Projects → Keep current chat** before switching connections to retain a text conversation. Named projects save independently of **Save chats** under your Windows account. Clearing chats leaves projects and files in Creations in place.

This version reads previous local chat files. Long histories and pending web app repairs can use newer formats older versions cannot open. If you expect to switch back, close Desktop and back up your local settings folder first. Keep the backup private.
