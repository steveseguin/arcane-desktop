# Pair computers and exchange a task

**Windows 0.9.0 preview.** Pair two people for a manual exchange, or [pair with an optional text worker](../agents/README.md) on Windows or Linux. Only the worker needs a model. An ordinary pairing always asks a person to review the request. Files and computer controls stay private.

## Pair once

1. For two people, open Desktop 0.9.0 or later on both computers. Follow [Ninja setup](agents.md#first-setup-for-windows) on each. Use a separate Ninja ID and state folder for each participant in the same private room. Both need Node.js 20+, Ninja P2P and the Ninja MCP adapter. Keep the room name private.
2. On each PC, open **Apps → Agents → Pair a computer**. You only need to use the connection fields on the first visit. Use **Refresh** to get new messages. There is no background monitor.
3. On one PC, select the other person's ID and choose **Invite**. On the other PC, choose **Refresh** and **Compare codes**. Refresh the first PC. If a computer is already paired, look under **Manage computers** to invite another one.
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

## Ask a worker

[Start the separate worker](../agents/README.md) on the machine with the model and confirm the code on both ends. Check the computer and model in **New request**, then choose **Ask worker**. **Received by worker** means the prompt is saved. Wait for **Accepted** or **In progress** before closing the requesting laptop. Keep the other computer awake with the worker and its local model running. Use **Refresh** on return to collect its answer. If the generation fails, check the local model and try a shorter request.

The worker can accept questions from multiple paired computers. It processes one at a time, with up to three more accepted. This is an asynchronous question and answer, with no live audio, streaming, project files or automatic delegation. The worker’s private journal is **unencrypted**. Use test data only.

## Manage a pairing

- Use **Manage computers → Rename** for a nickname on this PC. The original Ninja ID stays visible.
- **Unpair** removes the local pairing key, disables further work on that link and queues a notice for the other computer. Existing results remain available locally. A pairing lasts 30 days from the invitation. After expiry, pair again.
- Windows protects the journal in `%LOCALAPPDATA%\Arcane Desktop\settings.jobs` with the current account's DPAPI encryption. Each profile has separate keys and jobs. Saved requests and results are removed on the first visit to that profile seven days after the job deadline. Keys and replay records expire separately. There is no background cleanup.
- **Forget** on the Agents connection screen removes all local agent profiles, keys and jobs. It cannot retract messages already queued in Ninja or erase the other person's copies. Unpair first if you want to notify them. Ninja keeps its own delivery records, including public pairing messages and encrypted job packets.

## Implementation notes

[Arcane Work v1](../agents/work.cjs) is a small protocol carried inside targeted Ninja handoffs. The Windows [host](../src/AgentWork.cs) starts it only in Paired work. It uses the existing Ninja P2P library beside the selected adapter to read pending mail without consuming it, including mail beyond the MCP reader's first 50 messages. Use a dedicated inbox. Another application claiming these messages can prevent delivery. No new port, startup program or installer dependency is added.

Each invitation creates a fresh [X25519 key pair](https://www.rfc-editor.org/rfc/rfc7748.html#section-6.1) on each side. [HKDF-SHA-256](https://www.rfc-editor.org/rfc/rfc5869.html) derives separate comparison and directional keys bound to the protocol, room fingerprint, both IDs, both public keys, invitation ID, issue time and allowed operation. After both people compare the 64-bit code, encrypted confirmation messages exchange fresh grants. [AES-256-GCM](https://csrc.nist.gov/pubs/sp/800/38/d/final) protects job contents with random 96-bit nonces. The routing IDs, packet sizes, pairing identifiers and timing can remain visible. This protocol has no independent security audit, hardware identity attestation or key rotation within a grant. A compromised device or trusted local installation can expose its own stored data.

A job binds the pairing, sender, recipient, unique project and job IDs, input hash, budget and deadline. A human pairing allows `review-text`. A worker’s response to the invitation includes a visible model ID. Its comparison code and keys bind `generate-text`, that ID and a 256-token budget. Only the requester can send jobs on this link. Changing a manual pairing into an automatic one requires a new invitation and confirmation. Each new request starts its own project scope with no parent. The receiver checks the entire specification and the current revision before accepting a local action. Reusing an ID with different inputs is a conflict.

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
py -3 -B -X utf8 tests/worker_e2e.py "C:\path\arcane.exe" "C:\models\qwen2.5-0.5b-instruct-q8_0.gguf"
```

The second test uses a real local Desktop API and a controlled loopback connection. It terminates the worker at the first model readiness check, stops the controller, both Ninja processes and the relay, then restarts the worker. It checks for one inference request and retrieves the result twice after the model stops. These tests use one physical PC. Cross-network use and an independent security review remain open.
