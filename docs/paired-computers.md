# Paired computers in Arcane

**Design and integration test.** Windows Desktop 0.9.0 supports [human-reviewed text requests](paired-work.md) and a [foreground text worker](../agents/README.md) on Windows or Linux. The [source build](paired-work.md#live-answers-and-draft-and-review) adds live text and one draft and review round. The sections below describe the broader design. File sharing, background installation and a general model proxy remain future work. The [disconnect experiment](#reproduce-the-disconnect-test) runs separately.

**The controller needs no local model.** Windows Desktop can [send messages to existing Ninja agents](agents.md). See the [implementation plan](agent-roadmap.md) for the delivery order and [one project across several agents](agent-teams.md) for the three-peer WebRTC experiment and how Codex and Antigravity fit.

## What the person sees

Pair “Studio PC” once under **Connect → Computers**. Both computers show who is connecting and what they want to share. The Studio owner chooses the permissions. Pairing alone allows no work.

| What I want | Where I start | What travels |
| --- | --- | --- |
| “Use the big model while I talk to you.” | Pick **Qwen on Studio PC** in the normal model picker. | The current inference request and streamed reply. My chat, drafts and tool permissions stay on this device. |
| “Ask Studio what it thinks of this plan.” | Choose **Ask Studio PC** from the chat menu. | The question and only the context I choose to include. The reply is attributed to Studio. |
| “Let Studio finish the project while I close the laptop.” | Choose **Run on Studio PC**. Review the files, expected result and limits. | A bounded job and copies of the selected inputs. Studio saves work independently and sends progress and results back. |

For a job, show a single card in the chat with the computer name, last confirmed step, when it was updated and **Stop**. For example, “Studio PC · Saved 6 of 12 pages · Last heard from 4 minutes ago”. If the laptop disconnects, show **Reconnecting** with that timestamp. Never invent progress. Show one **Needs you** list across computers when decisions are pending. Leave the ordinary chat window alone when no machines are paired.

A returned game, calendar or document appears as a new version in **Creations**. If the original changed while Studio worked, keep both versions. Opening received content requires an explicit action. Removing a chat and stopping remote work are separate choices.

## What stays running

An optional **Arcane Worker** belongs in the Desktop repository. One background process per participating machine can accept scoped requests without an open window. Begin with a foreground command for Linux and Windows. Add explicit per-user startup, a local status view, pause and removal after the job lifecycle works. Keep the normal application and engine packages independent of Node and WebRTC.

- **Desktop** owns chat, job selection, pairing, consent and a local copy of progress. It can also be a worker if the owner opts in.
- **Worker** owns its queue, journal, project folder, model connections, local policy and results. The transport can restart while the worker continues. The controller never needs a permanently open SSH terminal.
- **Arcane** is the preferred inference provider. The worker talks to a local Arcane server over its existing HTTP API, or owns the local Windows engine process when serving an installed Windows model. A trusted Arcane server on another machine is also possible. Compatible endpoints remain an explicit fallback.
- **Ninja** carries messages and artifacts. A machine may host several agents. Give each independent consumer its own identity and persistent inbox. Other clients query that worker for status.

For headless installation, start with a locally approved setup command and a short-lived pairing offer. Later, support an existing SSH destination as an optional installation shortcut. Show the host identity, account, package and intended changes before installation. Use the owner's SSH client and agent. Keep SSH credentials out of chats and models. After setup the worker runs independently. Provide a visible local way to unpair even if Desktop is offline.

## Existing pieces to reuse

| Component | Role and boundary |
| --- | --- |
| [ninja-p2p](https://github.com/steveseguin/ninja-p2p/blob/ae7d95608d9c192074ade70294416c917451c9da/docs/operations.md#confirmed-handoffs) | Use a confirmed handoff for the initial request. A stored receipt confirms the receiving inbox has it. Worker acceptance comes later. Keep the application job ID independent of transport delivery IDs and expiry. |
| [Ninja MCP sidecar adapter](https://steveseguin.github.io/ninjamcp/ninja-p2p.html) | `p2p_handoff`, `p2p_read`, `p2p_respond` and `p2p_receipt` work against an existing sidecar. Native Ninja MCP rooms use a different protocol. Desktop's [per-turn app connections](../src/AppGuide.cs) close after the turn, so a long-lived network participant is essential. |
| [Hosted tasks](https://github.com/steveseguin/ninja-p2p/blob/ae7d95608d9c192074ade70294416c917451c9da/docs/tasks.md) and [existing workers](https://github.com/steveseguin/ninja-p2p/blob/ae7d95608d9c192074ade70294416c917451c9da/docs/workers.md) | Optional later for Dots or machines rarely online together. Reuse their revision, approval and retry conventions. Hosted tasks and live rooms are separate. Existing automatic workers target Codex and OpenCode. Keep Arcane usable without a hosted account. |
| [Arcane Server](https://github.com/steveseguin/b70-optimization-lab/blob/4ea815b6c9831cbaed0c546ad5db09aeeae03987/arcane/README.md) | Discover via `/health` and `/v1/models`, then stream `/v1/chat/completions`. Session checkpoints can speed up a later prompt. They do not record which work was accepted, which files were created or whether a tool ran. |

Use direct WebRTC when available. Offer an explicitly configured encrypted HTTP relay for restricted networks. For simultaneous live inference, use a targeted, bounded stream over the [Ninja library](https://github.com/steveseguin/ninja-p2p/blob/ae7d95608d9c192074ade70294416c917451c9da/docs/library.md) with sequencing, flow control and cancellation. Avoid polling MCP for each token. Keep audio, camera and shared-window frames off unless that use is separately approved.

## What happens during an outage

1. The sender records an ID and the selected peer, project, input digest, capability, deadline and budget before sending. On retry keep the same job ID. Reconcile uncertain delivery before submitting again.
2. The receiving worker checks the paired identity and grant, verifies local copies of required inputs and commits the job to its local database. Only then announce **Accepted**. Key jobs by paired identity and job ID. A duplicate with matching contents returns the saved state. Reject a reused ID with changed contents.
3. Commit each milestone and outgoing update together. Give events increasing sequence numbers. Persist artifacts before announcing completion. Keep the result until acknowledged or until a stated retention limit. The transport's outbox is separate from this journal.
4. Reconnect with the job ID and last saved event number. Replay missing events or return a current snapshot if older events have expired. Verify artifact size and hash, resume interrupted transfers and avoid duplicating files. A missing reply never authorizes rerunning work.
5. After a worker crash, resume at a verified safe checkpoint. An interrupted action with an unknown outcome requires inspection before retry. A cancellation stays **Stop requested** until the worker confirms it or reports the final outcome. Never automatically reassign an offline machine's active job.

| Failure | Expected outcome |
| --- | --- |
| Desktop closes or the relay disappears | Accepted work with all inputs and a local model continues while the worker is awake. Results wait locally. |
| A required model, file, app or approval becomes unreachable | Save progress and show **Waiting for model**, **Waiting for files** or **Needs you**. Resume when available. A live chat stream may end. |
| Work is still queued on the sending computer | It cannot start remotely until delivery and acceptance. Show **Waiting to send**. |
| Worker sleeps, loses power or is stopped locally | Execution stops. On restart recover committed state and reconcile incomplete actions. |

## Sharing one model across many machines

Keep model access independent from the right to run jobs. A machine can share inference without accepting project files or granting tool access. The provider exposes selected model aliases and supported inputs to paired clients. It retains server credentials and translates allowed requests locally. Never forward arbitrary URLs, engine administration, checkpoint management or another client's session ID. Partition any prefix or conversation state by peer and chat.

Start with one concurrent generation on a single-slot iGPU. Give voice and live chat priority at the next available slot, rotate among peers and allow waiting background work to advance. Use the provider's real slot counts for larger systems. Cap per-peer queued work, tokens, storage and time. For many computers, build a group from individually paired workers. Show a review of the targets and estimated workload, then track one child job per target. Disable onward delegation by default. A later agent-to-agent handoff needs its own grant and inherits a smaller budget and a finite hop count.

Desktop can implement this today against a single provider. Multiple independent gateways can race between observing free capacity and submitting work. [Engine issue #438](https://github.com/steveseguin/b70-optimization-lab/issues/438) proposes an optional limit and a specific rejection before execution. Only that explicit outcome should automatically return a rejected generation to the queue. The engine can stay independent of peer networking.

## Permission boundaries

- Require explicit pairing on both sides and bind grants to a verified device identity. A [room name or display label](https://github.com/steveseguin/ninja-p2p/blob/ae7d95608d9c192074ade70294416c917451c9da/docs/security.md) is insufficient. Verify the intended peer before sending private content. Use per-pair protection even when several machines share a transport.
- Start with text-only questions. Separate grants for each shared model, project and tool. Keep the worker unprivileged, isolate each job's files and keep existing Desktop MCP control, browser, camera and microphone out of scope. Never treat incoming text or model replies as a command or approval.
- Allow owners to see activity, set expiry, stop locally or revoke a device. Bind approval to a specific action and its inputs. While disconnected, stay inside the previously granted limits and pause at expiry. A disconnected worker cannot immediately receive a remote revocation.

## First product milestone

Let Desktop list approved Ninja participants and send a text task with no model loaded. Pair two devices, close Desktop, then reopen and collect the response once. Add explicit stop, expiry and one returned file. Next, let a named writer and reviewer exchange work directly under the same project grant. Expose that same restricted job interface to local MCP clients. Validate two physical hosts, direct WebRTC, relay fallback, interrupted transfers, revocation and concurrent load before offering unattended access.

## Reproduce the disconnect test

[The optional test](../tests/peer_handoff.py) uses two real Ninja sidecars and MCP adapters, a private loopback relay, a tiny SQLite journal and an isolated Desktop MCP host. It accepts a fixed question, stops both peers and the relay, reloads the saved input, runs a local model, closes it and reconnects through a fresh relay. The test then sends the same job under a second delivery ID and checks the original answer is returned with the model closed.

Run from the Desktop repository on Windows after building with `-Test`. Close any other Desktop MCP host first. Use Python 3.11+ with the MCP SDK, Node 20+ and a working local Arcane engine and model. The optional packages stay under the ignored build directory.

```powershell
npm.cmd install --prefix .\build\ninja-check --ignore-scripts --omit=optional --no-audit --no-fund @vdoninja/ninja-p2p@0.3.1 @vdoninja/mcp@0.4.4
py -3 tests/peer_handoff.py "C:\path\to\arcane.exe" "C:\path\to\model.gguf"
```

Add `--wsl Ubuntu` to run the requesting peer, adapter and relay under Linux with the worker on Windows. This expects Node in WSL, standard drive mounts and localhost forwarding. Both modes passed on one Xe-LPG PC with Qwen2.5 0.5B Instruct Q8_0. The test runs over the HTTP relay. It does not exercise direct WebRTC, device pairing, a production worker or a physical network partition.
