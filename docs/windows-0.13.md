# Arcane Desktop 0.13.0 for Windows

This is a preview candidate you can [build from source](../README.md#build). The [signed 0.12.0 preview](https://github.com/steveseguin/arcane-desktop/releases/tag/v0.12.0-preview.1) remains available separately.

## Try a project

Start with **Ask about files**. Choose a spreadsheet and a short brief. Check the extracted text and ask the model to compare the figures with your target. Choose **Make → Web page or app** to turn the answer into a dashboard. Reopen the [project](projects.md) with a different model, replace the spreadsheet and ask for an update. Review whether the new dashboard should start fresh or share the earlier version’s browser data.

- **Help me choose** suggests a starting point based on the task and your setup. You can also use the offline starters without loading a model.
- [Import documents or folders](project-documents.md) as text snapshots. Office files use saved values. PDFs need a searchable text layer and the Windows PDF filter. Review excerpts before sending. Line numbers refer to the extracted text.
- [Save a connection](connections.md) to reuse a server address and model. Enter the key again when connecting. Opening a project alone sends nothing to a model.
- [Review selected text](guide.md#work-with-selected-text) from another Windows app and prepare a draft. The optional shortcut is **Ctrl+Alt+Shift+Space**.
- [Delegate a task](paired-work.md#delegate-from-a-project) to a paired computer and import its reply as an unchecked source. Desktop also refreshes pending invitations after an idle chat.

## Changes since 0.12.0

[Automatic compaction](context.md#automatic-compaction) gives long conversations more room by selecting relevant history for each request. The original transcript stays readable. A single reply still has a limit. [Creations](creations.md) gives file requests more space, explains cutoffs and supports scripts, documents and web apps with connected models. You can check a web app in a temporary browser copy and review proposed changes before saving a revision.

Windows also gains automatic software rendering for headless sessions, a direct Unicode clipboard copy path and a deferred **Save chats** confirmation for accessibility tools.

## Before upgrading

Close Desktop first. The unsigned per-user installer built here includes Desktop alone. Keep your existing engine installation if you use local models. The optional headless worker is packaged separately.

Ordinary server conversations are temporary. Use **Projects → Keep current chat** before switching connections to retain a text conversation. Named projects save independently of **Save chats** under your Windows account. Clearing chats leaves projects and files in Creations in place.

This version reads previous local chat files. Long histories and pending web app repairs can use newer formats older versions cannot open. If you expect to switch back, close Desktop and back up your local settings folder first. Keep the backup private.
