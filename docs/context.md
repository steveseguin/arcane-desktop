# Switching chats in Arcane Desktop

For everyday use, stay in local chat. You can switch chats without starting a second model. Use **Advanced** to see how many prompt tokens the worker reused on a reply. You can leave it closed during ordinary use.

| What you want | What to do | What survives |
| --- | --- | --- |
| Return to an unfinished message | Open another chat or press Ctrl+N | Draft text, caret and pending files stay with the original chat in this Desktop session, even before the first send. |
| Get a faster follow-up | Keep the same worker loaded | Arcane can reuse matching tokens in memory across chats. Unloading, stopping generation or changing models releases that worker. |
| Reopen a conversation after quitting | Enable **Save chats** | Eligible completed local text chats are protected by your Windows account. The model reads the conversation again on the next turn. |
| Keep one project across models | Open [Projects](projects.md) on Windows | A named project keeps its text conversation, draft, instructions and imported sources across restarts, even with **Save chats** off. |
| Keep a finished file | Open **Creations** | The files remain in Documents independently of the chat and worker. |
| Continue a long chat | Leave automatic compaction on | Desktop can send a shorter history and draw on different older messages for later questions. |
| Use a proxy with searchable archives | Connect through an existing ctxkeeper proxy | The proxy can maintain notes and search older turns. Its files and retention settings are separate from Desktop. |

## Local context and reply limits

A new Windows profile requests **32,768 tokens**. Desktop keeps your previous context size on upgrade. Select **Engine settings → Context tokens** to change it, or launch with `--context 32768` to try 32K once. This setting applies to local workers. A connected server controls its own context.

The reply shares the window with instructions, documents, chat history and attachments. Engine settings shows the space left if the reply uses its full limit. The running worker reports its actual window in the context indicator. Check the tooltip if the worker reports a different size. A larger window uses more memory. If loading fails, try a smaller size and load the model again.

A 32K window doesn’t mean every question needs a 32K prompt. For a large document, [look up a record](project-documents.md#look-up-a-record-locally) and check the numbered lines before sending. A shorter prompt can get you to the first word much sooner.

## Automatic compaction

Windows builds from source enable **Advanced → Chat options → Automatically compact long chats** by default. This works in Desktop chat with local workers and connected models, including direct OpenAI chat. The setting is remembered on this PC. Turn it off to send the original history even if that may fill the context.

When the conversation gets close to the limit, Desktop gives the model a shorter view. It keeps your system instructions and current request. For a file edit it also keeps the latest complete answer for that file type from the chat. When space allows, it includes recent exchanges and excerpts of older messages selected for relevance to your question, the opening request and preferences. Desktop uses spare room to restore selected user messages in full. Tool calls and their results stay together. Older attachments can drop out of the model’s view.

A note below the answer tells you when Desktop shortened the history. You can still read all the original messages. Each request starts from that transcript, so asking about an earlier topic can bring different excerpts back. The selection can miss details. Repeat critical requirements or names. Desktop makes no extra model call to summarize and creates no separate archive. This works with **Save chats** and **Memory** turned off.

The model’s context includes both input and output. Desktop starts shortening around 80% full, or earlier to leave space for the requested reply. It aims to keep about 60% of the window or less as input when possible. For local text chat it checks the formatted prompt with the worker’s tokenizer. Media and remote requests use estimates. If the server doesn’t report a context size, **Auto** plans for 32,768 tokens on direct OpenAI connections and 8,192 elsewhere. You can enter a different estimate for the current connection. It never changes the server’s actual capacity.

If a server explicitly rejects the input as too long before streaming starts, Desktop can try once with a smaller view. It never retries a broken stream automatically. A single oversized request or complete project can still require a larger context. Compaction cannot extend the output limit of a reply already in progress.

Raw prompts, token IDs, external API requests and MCP requests keep their existing behavior. For a standalone ctxkeeper proxy or a daemon model ending in `+ctx`, Desktop sends the full chat so the proxy can recognize and manage its own archive.

### Checking long chats

The regular Windows test suite uses a local pipe fixture and a simulated server. For an optional live check, supply a process-local API key through standard input. This test sends synthetic conversations to OpenAI and incurs API charges.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --context-benchmark gpt-6-luna
```

The test sets Desktop’s planning window to 4,096 tokens, asks for two earlier facts and requests a change to an older web app. It checks the heading and save action and prints the path to the revision for inspection. This exercises selection and recall on short test data. The hosted model may have a much larger context.

The [Orchard Shift test](revision-benchmark.md) follows one project through 25 edits. It checks which instructions reach the model and tests saved versions in Chromium and Firefox.

## Memory

In local chat, type or say “Remember that I prefer metric units” or “Remember for this project that the tray needs a lid.” Check the proposed note and click **Save**. Ask “What do you remember about me?” to review it. “Forget everything about this project” opens a confirmation for the project note. Forgetting leaves your files and existing chats in place.

You can also open **Memory** beside **Save chats**. Choose **All local chats** for a preference like “Use metric units.” Open a creation and choose its project for a note like “The tray has to fit a 180 mm print bed.” Each note has room for 500 characters. Only notes you explicitly save become memory. The model cannot write notes.

Open **Memory** to inspect, edit or **Forget** a note. The Windows account protects `%LOCALAPPDATA%\Arcane Desktop\settings.memory` with DPAPI. You can keep notes with chat saving turned off. Clearing chats keeps notes. A new project copy starts without the original project note. Moving the last chat’s project folder to Removed through Desktop forgets that project’s note.

Desktop adds applicable notes to the system prompt for ordinary local chat and voice. App results, connected inference servers, browser API and MCP requests, automatic tips, structured output and raw prompts skip this feature. A visible answer can repeat a preference. Forgetting a note leaves existing chat text unchanged.

Long chats initially show about 12 messages. Click **Show earlier messages** for older turns. This changes what Desktop draws independently of the history sent to the model.

For a local recall check after building with `-Test`, run `build\Smoke.exe --memory-check <arcane.exe> <model.gguf>`. It uses a temporary profile, restarts the chat window, asks about a saved preference in two new conversations and forgets it before a third. The answer depends on the model.

## How local reuse works

Desktop formats the selected conversation on each turn. A worker can match a previous prefix after the sequence reset. Desktop reports `restored` only when the worker’s `@@FED` receipt accounts for the entire prompt with `restored + eval`. A missing counter means no verified figure is available. Cache admission, size and eviction depend on the engine.

**Advanced → Local services → Desktop** controls idle unloading. The default is 15 minutes. Zero keeps the worker loaded until you stop it, change models or exit. This holds memory. Local Desktop workers use in-memory reuse.

## Optional server checkpoints

In Windows preview 0.8.1, connect to a trusted Arcane server and open **Advanced → Chat options**. **Speed up returning to text chats** appears only when the selected single-slot worker reports [checkpoint support](https://github.com/steveseguin/b70-optimization-lab/issues/416) and a configured cache directory. It starts off. When enabled, each chat gets a separate random `X-Arcane-Session` ID. The server can reuse matching prompt tokens after unloading and reloading a model. Advanced view shows reuse when the server confirms the session and token count.

This setting applies to ordinary text chats for this connection. Media, raw completions, structured output, tools and ctxkeeper skip it. The server may keep model state on disk after you turn it off, delete a chat or disconnect. Desktop discards the IDs on disconnect. Manage stored state on the server.

If a daemon offers a model ending in `+ctx`, selecting it uses its configured ctxkeeper with a separate chat ID. The checkbox below is for connecting to a standalone proxy.

In one Windows test with Qwen2.5 0.5B Instruct Q8_0 on a Core Ultra 7 265K iGPU, the first chat took 3.5 seconds for a long prompt and short answer. After another chat, selecting the first took about 1 ms in the app, excluding painting. A short follow-up reused 548 tokens and finished in 187 ms. These were different prompts on one machine. Results vary by prompt, worker and hardware.

## Optional ctxkeeper setup

If you run the proxy from current lab source, `--fit-reply` can reserve extra space for longer requests such as a file revision. It can raise the configured reserve up to half the proxy budget. Set that budget to fit the upstream model’s actual context. Check that your version lists the option in `--help`.

[ctxkeeper](https://github.com/steveseguin/b70-optimization-lab/tree/main/tools/ctxkeeper) runs separately. When you enable it, Desktop adds a random `X-Ctx-Session` ID per ordinary chat, reuses the ID when you return and skips it for raw completions. Named projects use a fresh session for each send so the proxy starts with the context you reviewed. Local chat and ordinary server connections require no proxy. Use a model that can write notes and reliably call the proxy’s recall tool.

1. Start a trusted Arcane or single-model llama.cpp server. In this example the server already listens on port 11434.
2. From a checkout of the optimization lab with Python 3.10 or newer, run the following in PowerShell. Port 18200 is the proxy. The small budget exercises compaction on short test chats.

```powershell
py -3 .\tools\ctxkeeper\ctxkeeper.py --host 127.0.0.1 --port 18200 `
  --upstream http://127.0.0.1:11434 --recipe agent --budget 4096 --inplace-fit `
  --state-dir "$env:LOCALAPPDATA\Arcane Desktop\ctxkeeper"
```

3. In Desktop choose **Connect to server** and check **Use an existing ctxkeeper proxy for long chats**. Verify the address is `http://127.0.0.1:18200` before connecting. Desktop checks for a successful JSON response at `/ctxkeeper/status` before enabling session IDs. You start and configure the proxy yourself.
4. Give two chats different facts and switch back. To check session separation locally, open `http://127.0.0.1:18200/ctxkeeper/status`. A growing `cut` and `notes_chars` indicate compaction. For normal use allow enough model context for the budget plus the answer. The upstream default view is 32K. Leave out the small test budget if the server has room.

On Windows with ctxkeeper 1.3.0 and a local Gemma 4 12B server, two chats received distinct IDs. With the 4,096-token test budget, after six inventory messages and a switch between chats, the model recalled the booth name and signup date from the first chat. The proxy reported `cut=12` and 116 characters of notes for that chat. In a different run with repeated requests to answer “OK”, the model continued answering “OK” to a recall question. Verify important details.

**Privacy.** Treat the proxy state directory as sensitive. The proxy can write archives and notes in plain text. The optional `--save-conversations` journal is off in this example. Turning off Desktop history, deleting a chat or disconnecting does not remove proxy files. Desktop discards server chats and their IDs on disconnect. It cannot reopen a proxy journal. Stop the proxy with Ctrl+C when finished and manage retained files separately. See [upstream conversation storage](https://github.com/steveseguin/b70-optimization-lab/blob/main/tools/ctxkeeper/CONVERSATIONS.md).
