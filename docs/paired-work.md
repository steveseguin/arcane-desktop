# Pair computers and exchange a task

**Windows preview.** Pair two people for a manual exchange, or [pair with an optional text worker](../agents/README.md) on Windows or Linux. Only the worker needs a model. An ordinary pairing always asks a person to review the request. Files and computer controls stay private.

**Using Desktop 0.12 or 0.13?** On two Windows PCs you can [share a local model for automatic answers](agents.md#share-this-pcs-ai) or [pair two people for manual review](agents.md#connect-two-windows-pcs) without running commands. For a manual exchange, confirm the code and skip to [Ask, accept and reply](#ask-accept-and-reply).

## New in 0.11

[Back up the previous worker](../agents/README.md#upgrading-from-010) before starting 0.11. The [Mac client](../macos/README.md#pair-a-computer) supports pairing, saved tasks, draft and review, live text, dictation and reading aloud. The steps below describe Windows.

- **Invite a worker.** Once Ninja is connected on both computers, choose **Invite → Pairing a worker?**. Pick what to allow and **Copy invite**. Paste it into the running 0.11 worker. Both owners must still check the computer, permissions and all four code groups. Confirm on Desktop and enter the four groups at the worker. For an older worker, expand **Use a pairing command**.
- **Make a file.** Under **New request** select a worker, **Make a file** and Document, Web page or 3D design. Optionally use **Add text from a creation…** to put a copy in the editable request. The worker gets the visible text and a format instruction, up to 2,000 characters together. Wait for acceptance before disconnecting. Refresh on return, inspect the reply and choose **Save** to make a new file in Arcane Creations. Nothing opens automatically. A small model or the 256-token reply limit may leave a design incomplete. Replies without recognizable HTML or OpenSCAD save as text.
- **Talk in Live chat.** Use **Dictate** for a draft you can review. For conversation, check **Echo cancellation** when using speakers, then choose **Voice chat**. See [voice and progress controls](check-in.md).
- **Show a photo.** Invite with **Also allow live chat with photos** and use a local model server on the worker that accepts JPEG input in streaming chat. The bundled Xe-LPG text model path cannot interpret photos. Choose **Camera**, review a snapshot, add a question and choose **Send photo**. You can remove it or retake it before sending. Only one small JPEG goes with that turn, up to 320 pixels on its longest side. The next turn can include previous text only. Earlier grants including `both` never enable photos.
- **Use another assistant.** Optionally [allow a local MCP client to delegate saved text tasks](mcp.md#delegate-a-task). This permission starts off.

## Pair once

1. For two people, open Desktop 0.9.0 or later on both computers. Follow [Ninja setup](agents.md#first-setup-for-windows) on each. Use a separate Ninja ID and state folder for each participant in the same private room. Both need Node.js 20+, Ninja P2P and the Ninja MCP adapter. Keep the room name private.
2. On each PC, open **Apps → Agents → Pair a computer**. On 0.10.0 and later, choose **Paired work** if you’ve already saved a connection. Check the connection fields on the first visit.
3. On one PC, select the other person's ID and choose **Invite**. On the other PC, choose **Refresh** and **Compare codes**. Refresh the first PC. A waiting invitation can update automatically while this page is open. On Windows Desktop 0.13 you can return from an idle live chat and keep its text and draft while waiting. During a live reply or while editing the paired request, use **Refresh** to check manually. Look under **Manage computers** to invite more people.
4. Compare **all four groups** on the screens in person or over a trusted call. Never rely on a code sent through the room itself. If the codes differ, cancel. When they match, choose **Codes match** on both computers and refresh. Invitations expire after ten minutes. Keep the PC clocks in sync.

Pairing is specific to these profiles and this room. The confirmation compares keys generated for this pairing. A familiar ID alone cannot prove who is at the other end. A changed key requires a new pairing. The regular **Agents** message box continues to send ordinary Ninja text. Use **Paired work** for the verified exchange.

## Ask, accept and reply

| Person | What to do |
| --- | --- |
| Requester | Under **New request**, check the selected computer. Type a question and choose **Send request**. Only the typed request and job metadata travel. Your conversation, files, camera, microphone and tools stay out of it. |
| Recipient | Choose **Refresh** and review the exact request. Choose **Decline** or **Accept**. **Mark in progress** lets the requester know you’ve started. Type your answer and choose **Send reply**. Use **•••** to stop or report that you can’t finish. |
| Requester | Choose **Refresh** for the latest confirmed state. **Awaiting acceptance** means the other app has the request. **Accepted** requires the other person's decision. **Finished** shows the answer they reported. Verify it before relying on it. |

Each request has one reply, up to 2,000 characters each way, and a deadline of 24 hours or the end of the pairing, whichever comes first. Up to 24 invitations and pairings and 64 retained jobs fit in a profile. Use only test data during this preview.

**Offline work** — Once accepted, a request is saved locally. You can reopen the same profile and submit your answer with both sidecars stopped if their session files still exist. Restart Ninja in the same room and refresh on both devices to deliver and collect outstanding work. An unsent reply draft lasts only while that window is open. If delivery is uncertain, refresh before sending again. A fresh **Send request** creates a separate job.

**Request stop** — A requester sees **Stop requested** until the other computer processes the request. It may have already finished. A disconnected PC cannot receive a stop immediately. Expired work cannot be accepted or answered. The receiving PC reconciles deadlines when it next opens or refreshes the screen.

Active requests appear first. Expand **Past requests** to read earlier replies. You can switch to **Messages** and back without losing an unsent reply. Refreshing also preserves the text. If the other person stops the request while you’re writing, your unsent reply stays on this PC at the top of **Paired work**. Copy what you want to keep before leaving the window.

## Delegate from a project

In Windows Desktop 0.13, start from a project to keep a link between a request and its destination on this PC.

1. Type a draft, click the project name above the message box and choose **Delegate…**. Choose whether to include source excerpts. Choose a paired computer, even if only one is available. For two eligible workers you can choose **Draft and review** and select a reviewer too.
2. Read the text in **New request**. Shorten it if needed to fit 2,000 characters. Any text you include from a document is shared. The local project name, its ID, the rest of your files and unselected messages stay private unless you include them in that text. Sending requires a click. Wait for acceptance before closing Desktop.
3. Return through **Apps → Agents → Paired work** with the same connection. While the page is open it checks for updates to active outgoing requests. You can also use **Refresh**. A paused check leaves drafts intact.
4. Look for the project name and read the reply under **Finished**. Choose **Import into project** to keep it. Returning to a different project first does not redirect the import. If the original project is gone, you can still save a separate copy in Creations. Imported copies remain with the project when the paired job expires.

The project link stays in the local jobs journal. The worker receives a new job reference for each request. If you enabled [Share paired tasks](mcp.md#delegate-a-task), local MCP clients can read the request text and reply. If a connection drops during sending, refresh to check for the saved request before creating another one. Starting a fresh task always creates a new request.

## Ask a worker

[Start the separate worker](../agents/README.md) on the machine with the model and confirm the code on both ends. Check the computer and model in **New request**, then choose **Ask worker**. **Received by worker** means the prompt is saved. Wait for **Accepted** or **In progress** before closing the requesting laptop. Keep the other computer awake with the worker and its local model running. Use **Refresh** on return to collect its answer. If the generation fails, check the local model and try a shorter request.

The worker can accept questions from multiple paired computers. It processes one at a time, with up to three more accepted. The 0.9.0 download supports saved questions. Live chat and Draft and review require 0.10.0 or later. The published 0.10.0 worker journal is **unencrypted**. The 0.11 worker migrates it on first use. [Back up the previous journal and keep the new key](../agents/README.md#limits-and-privacy). Use test data only.

## Live answers and draft and review

These choices require the **0.10.0 preview or later** on the requesting PC and the corresponding [worker scripts](../agents/README.md#optional-modes). A 0.9.0 pairing keeps its original access. To enable a new mode, unpair after finishing current work and check a new code on each end. The owner chooses the allowed modes at the worker terminal.

After **Invite**, open **Pairing a worker?**. It starts with saved requests only. Choose the extra permissions you need, then **Copy invite**. For 0.10 workers, expand **Use a pairing command** and choose **Copy command**. The other owner reviews it and enters it at the running worker’s prompt. Check the code privately and confirm on both devices.

**Ask and come back later** is the default for a worker. Workers also offer **Make a file**. Live chat and review appear only with the corresponding permissions.

**Live chat** works with an available worker that allows `live` or `both`. Choose the computer, then **Live chat → Open chat**. Check the name and model above your messages. Enter sends a question and Shift+Enter adds a line.

- Each typed question goes to the selected worker on its own. For a follow-up, tick **Include last exchange** to send the last complete question and answer from this chat with your new message. This resets after each successful reply. The combined text must fit in 2,000 characters.
- **Voice chat** requires an empty draft and no photo. Confirm the named worker. Each pause sends the new transcript and, when it fits within 2,000 characters, up to one previous complete exchange from that voice session. The microphone stays on during replies. Test your speaker setup in **Voice → Test speakers and mic** before starting. Use headphones if echo cancellation is unavailable or off. “Stop talking” mutes speech, “Stop listening” ends the microphone session and a new question can replace the current live reply. Saved jobs continue independently.
- In the Windows source preview, you can interrupt with “I meant…” or “Actually…” to correct an unfinished question. The same worker receives the interrupted question and the correction, without a partial answer. If they exceed the message limit, Desktop leaves the correction in the composer for review. Start a question with “New topic” to omit prior context. [Check in](check-in.md) can also show a particular computer’s open work while a reply continues.
- **Read replies** starts playback at a phrase boundary during generation. **Mute reply** leaves the worker running. In the Windows source build, **Mute mic** discards unfinished speech while the answer continues. **Resume mic** starts listening afresh. **Check in** accepts typed questions even during paired voice chat. Its own microphone and read-aloud controls stay unavailable until voice chat ends. Audio stays local.
- **Back** ends listening and playback and keeps a stream or draft open inside Agents. Open a second computer to ask it something else, then use the first computer’s name to switch back. Each worker handles one live turn at a time. A busy worker declines the question.
- **Stop** or Esc interrupts the current answer. If you lose the connection, partial text stays marked and your question returns to the composer. There’s no automatic retry or fallback. Check your connection before sending again.
- **End chat** clears the selected thread. Leaving Agents clears all temporary threads. Copy anything you want to keep first. Your regular chats, saved requests and local notes are separate.

**Draft and review** works with two workers in the same private room. Both must allow `team` or `both`.

1. In **New request**, choose the writer, then **Draft and review** and a different reviewer. Read the destinations and model names. Click **Send to both** to share the same question with both.
2. Choose **Refresh**. Wait for **Both accepted** before closing Desktop. Keep both workers and their Ninja connections running. They exchange a draft and feedback directly, then the writer revises once. There is no onward delegation.
3. Return to the same profile and refresh. Read **Revised answer** and optionally expand the reviewer’s feedback. Check the facts yourself, especially with small models. **Request stop** applies to both roles. A disconnected participant learns of a stop only when delivery resumes.

A team uses two saved job slots. One shared deadline ends at 24 hours or the earlier pairing expiry. Each generation has a 256-token limit. There is no file transfer, audio, tool access or system control in either mode.

## Manage a pairing

- Use **Manage computers → Rename** for a nickname on this PC. The original Ninja ID stays visible.
- **Unpair** removes the local pairing key, disables further work on that link and queues a notice for the other computer. Existing results remain available locally. A pairing lasts 30 days from the invitation. After expiry, pair again.
- Windows protects the journal in `%LOCALAPPDATA%\Arcane Desktop\settings.jobs` with the current account's DPAPI encryption. Each profile has separate keys and jobs. Saved requests and results are removed on the first visit to that profile seven days after the job deadline. Keys and replay records expire separately. There is no background cleanup.
- **Forget** on the Agents connection screen removes all local agent profiles, keys and jobs. It cannot retract messages already queued in Ninja or erase the other person's copies. Unpair first if you want to notify them. Ninja keeps its own delivery records, including public pairing messages and encrypted job packets.

## Implementation notes

[Arcane Work v1](../agents/work.cjs) is a small protocol carried inside targeted Ninja handoffs. The Windows [host](../src/AgentWork.cs) starts it only in Paired work. It uses the existing Ninja P2P library beside the selected adapter to read pending mail without consuming it, including mail beyond the MCP reader's first 50 messages. Use a dedicated inbox. Another application claiming these messages can prevent delivery. No new port, startup program or installer dependency is added.

Each invitation creates a fresh [X25519 key pair](https://www.rfc-editor.org/rfc/rfc7748.html#section-6.1) on each side. [HKDF-SHA-256](https://www.rfc-editor.org/rfc/rfc5869.html) derives separate comparison and directional keys bound to the protocol, room fingerprint, both IDs, both public keys, invitation ID, issue time and allowed operation. After both people compare the 64-bit code, encrypted confirmation messages exchange fresh grants. [AES-256-GCM](https://csrc.nist.gov/pubs/sp/800/38/d/final) protects job contents with random 96-bit nonces. The routing IDs, packet sizes, pairing identifiers and timing can remain visible. This protocol has no independent security audit, hardware identity attestation or key rotation within a grant. A compromised device or trusted local installation can expose its own stored data.

A job binds the pairing, sender, recipient, unique project and job IDs, input hash, budget and deadline. A human pairing allows `review-text`. A worker’s response to the invitation includes a visible model ID. Its comparison code and keys bind `generate-text`, that ID and a 256-token budget. Only the requester can send jobs on this link. Changing a manual pairing into an automatic one requires a new invitation and confirmation. Each new request starts its own project scope with no parent. The receiver checks the entire specification and the current revision before accepting a local action. Reusing an ID with different inputs is a conflict.

Optional grants also bind the allowed modes to the comparison code. A team assignment commits both requests together. They share a project ID, job ID, deadline and random secret delivered through the two existing encrypted pairings. Separate sender keys bind the room, participants, clock and prompt digest. A worker accepts a direct packet only for its own active assignment and named partner. A saved draft or review cannot be replaced by redelivery. The writer waits for the reviewer’s acceptance before drafting. A saved review can be resent without another model turn.

For a live answer Desktop sends a short-lived invitation first. The worker must return a fresh challenge before Desktop sends the prompt. Live traffic has separate directional keys, cumulative text updates and a heartbeat. Arcane uses local handoff directory notifications to wake a waiting helper, with timed checks as a fallback. The worker releases the slot after about 6.5 seconds without a keepalive. Desktop allows about 8.5 seconds without a response. Keep clocks synchronized. Neither Arcane job journal includes live text. Ninja can store encrypted packets, and model servers can log requests. Closing the connection cannot guarantee immediate GPU cancellation.

Desktop opens its protected journal under an exclusive lock and atomically replaces it before publication. The worker holds an exclusive SQLite journal for its lifetime and commits the same protocol state before publication. The sender records Ninja delivery IDs separately. An interruption can repeat a packet. The recipient reconciles the same logical job and preserves its single terminal result. A refresh after at least a minute requests missing updates for unfinished outgoing jobs, including the last known sequence. The last three changes are retained and the newest includes the complete state. A stale update cannot undo a later result.

## Reproduce the checks

Run the dependency-free protocol checks with Node 20+.

```powershell
node.exe tests/work.cjs
```

For the Windows integration test, use the [local test prerequisites](agents.md#reproduce-the-local-test), including Python with the MCP package, then run the following from the Desktop repository.

```powershell
.\build.ps1 -Test
py -3 -B -X utf8 tests/paired_work.py
```

The test launches separate WPF test processes for the two profiles, compares their codes, sends a request and records acceptance on a loopback relay. It stops both real Ninja sidecars and the relay, saves an answer, restarts transport and checks the answer twice in fresh processes. For the optional worker, run these additional tests with Node 22.19+ and a local Qwen2.5 0.5B Instruct GGUF. Substitute the installed engine and model paths.

```powershell
node.exe tests/worker.cjs
node.exe tests/paired-client.cjs
node.exe tests/collaboration.cjs
py -3 -B -X utf8 tests/worker_e2e.py "C:\path\arcane.exe" "C:\models\qwen2.5-0.5b-instruct-q8_0.gguf"
py -3 -B -X utf8 tests/worker_e2e.py "C:\path\arcane.exe" "C:\models\qwen2.5-0.5b-instruct-q8_0.gguf" --collaborate
```

To test migration, run `.\build.ps1 -Test -Setup` and download the [0.10.0 worker](https://github.com/steveseguin/arcane-desktop/releases/download/v0.10.0-preview.1/Arcane-Worker-0.10.0.zip). Replace `--collaborate` with `--upgrade "C:\path\Arcane-Worker-0.10.0.zip"`. The test verifies the previous archive digest, interrupts a saved request and moves that isolated profile to the new ZIP. It checks backup discovery, encryption and recovery with one model call.

Run the same Python command with `--photo` in place of `--collaborate` to exercise preview, discard, retake and one delivery to a simulated vision API. It requires OBS Virtual Camera as the sole camera. Use `--measure` for three unpaced live requests and direct API comparisons. To compare the installed Ninja package with a local build, repeat with `ARCANE_TEST_NINJA` set to the absolute path of the built Ninja P2P checkout. The change to wake Ninja when messages arrive in its outbox is [in source](https://github.com/steveseguin/ninja-p2p/commit/7a4c42d42c02a51fc47b9226942f793e74768a25). The setup instructions still install 0.3.1.

The first Python worker test uses a real local Desktop API and a controlled loopback connection. It terminates the worker at the first model readiness check, stops the controller, both Ninja processes and the relay, then restarts the worker. It checks for one inference request and retrieves the result twice after the model stops. The `--collaborate` test pairs two independent worker processes to a Windows controller using an isolated Ninja relay and one real model. It checks live completion, opt-in context, a mid-answer stop, loss of the controller connection and no replay. It reports elapsed time to the first visible text, completion and local stop. The direct comparison sends the same prompt to the warm loopback API. Only the uninterrupted single question is timed without pacing. It then disconnects the controller sidecar between acceptance and inference and verifies that exactly three model calls produce one revision with feedback. Finally it holds back one generated reply so the second worker can answer before the first stream ends. That checks overlapping conversations on one model slot. These tests use one physical PC. Cross-network use and an independent security review remain open.
