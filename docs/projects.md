# Windows projects in Arcane Desktop 0.13.0

These features are available in Windows builds from source. A project keeps one text conversation, a text draft, instructions, selected document copies and links to files in Creations. You can open it with a different model tomorrow.

![Arcane Desktop with Projects and Help me choose](projects-welcome.png)

## Start with a task

- **Help me choose** offers examples and checks what the current setup can use. Describe the task, review the suggestion and prepare a draft. For simple offline projects, the three starter cards work without a model.
- **Ask about files** lets you review documents and start a project. You can also drop files or a folder onto the message box. Use **View** to check the extracted text, choose what to keep, then **Import selected**.
- **Projects → New project** starts an empty conversation. To bring an existing text chat or draft into a project, enter a name and choose **Keep current chat**. The original chat stays separate.
- **[Work with text](guide.md#work-with-selected-text)** opens a fresh draft from a selection or pasted text. You can keep that draft in a project too.

## Review files and update a result

1. Open the project name above the message box. Add a spreadsheet and a document describing a target. Put stable requirements in **Instructions**, for example “Show both the total and the difference from the target.”
2. Choose a model. Ask “Compare Monday and Tuesday to the goal. Give the source file and cell references.” Review the source text and the destination. Check the model’s citations against **View**.
3. Choose **Make → Web page or app**. Ask for an offline dashboard with both numbers. [Preview and check](creations.md#repair-a-web-app) a server result before saving.
4. Reopen the project. Import a newer spreadsheet with the same displayed name. Check the **replace** label and the new values. Ask the model to recalculate using the current spreadsheet. Check the format below the message box. If you saved a report in between, “Update the dashboard with the latest spreadsheet” selects the web app. **Make** lets you choose the format explicitly.

When the selected documents change, **Start this version with fresh browser data** is checked in the web app review. Leave it checked to prevent a previous visit’s saved values from overriding the new figures. Clear it to keep sharing browser data, for example when adding instructions to an existing task tracker. Desktop also offers this choice for pages that lack a record of their previous sources. Earlier files and their data stay intact when you start fresh.

Edits using the same selected documents normally share browser data. A completed reply in a named project stays available for review and saving after you disconnect or restart Desktop.

![Reviewing the files and instructions in an existing project](projects-import.png)

Project sources are snapshots. Desktop does not watch a folder for new files. Uncheck a source to leave it out of future excerpts or remove it to delete the local text copy. A previous answer may still contain its data. For supported types and limits, see [document import](project-documents.md).

When full text would be too long, Desktop looks for passages matching the words in your question, giving each checked source a chance to contribute. The review shows source names, extracted line numbers and whether the selection is partial. A model might miss a detail or calculate incorrectly. For exhaustive comparisons, use smaller inputs and verify the totals.

## Change models and share only what you intend

While a project is open, use **Model library**, **Connect to server**, the connected model name or **Disconnect**. [Saved connections](connections.md) remember your endpoint and model when you opt in. Keys last for one connection. Connecting checks the server without uploading the project.

Before each project message to a server, review the destination, prompt, project instructions, selected excerpts and any earlier conversation. You can omit earlier messages for ordinary questions. Full-page repairs require the page context. **Edit lines** uses the numbered source or relevant script and skips document excerpts. Long inputs can be [shortened](context.md#automatic-compaction). A server or proxy may store what you send and a hosted service may charge for usage.

Use plain text chat in named projects. Keep photos, media, tool calls, raw prompts and structured replies in ordinary chats. **Memory** notes remain local. Project instructions are separate and available for review with a server request. Workspace and control tools in MCP pause while a named project is active.

To send a task to another computer, write the request as a draft, select the project name and choose **Delegate…**. You decide whether to include excerpts. Choose the recipient and review the exact text. [Paired work](paired-work.md#delegate-from-a-project) supports up to 2,000 characters. After the worker accepts the task, you can close Desktop. Reopen Paired work to import the result as an unchecked source.

## Where the project lives

**Projects** has its own storage independent of **Save chats**. Desktop uses Windows account protection for each file under `%LOCALAPPDATA%\Arcane Desktop\settings.projects`. It saves text drafts after a short pause and when leaving the project. Each project can hold 64 source copies totaling up to 2,097,152 characters and a serialized snapshot of up to 12 MiB. The project list searches names, instructions, messages and filenames.

**Save a copy** makes a new project with independent text, drafts and source copies. Both projects refer to the same existing files in Creations. Use this to recover unsaved work if another window changed a project. Use **Projects → ••• → Delete project** to remove a project. Clearing ordinary chats or turning off **Save chats** leaves projects alone.

The originals, files in Documents, paired jobs and any provider records have separate lifetimes. Removing a project leaves those intact. Uninstalling the app also leaves user data on the PC.
