# A laptop that can coordinate several computers

**Implementation plan · December 2026.** Start with a person asking two agents the same question from a PC with no model. Build toward a project that a writer and a reviewer can finish together after the laptop goes to sleep. [Design research and WebRTC experiment](agent-teams.md) · [Recovery experiment](paired-computers.md) · [Try the first step](agents.md).

## The experience we are working toward

A parent making a calendar chooses **Ask another agent** on their project. They pick **Make a draft on Studio** and **Check dates on Office**. The preview names both recipients, the two files each can see, what each may do, and when to stop. Both workers acknowledge the plan. The parent closes the laptop. Studio sends its draft directly to Office. Office asks which school district to use. On the next visit the parent sees one question, answers it once, and gets a version of the calendar in Creations.

- Ordinary chat stays the same. Start in **Apps → Agents** for people with Ninja already set up. Move **Ask another agent** into the project menu once someone connects a computer. Never add a permanent operations dashboard to the composer.
- One line per project shows the last confirmed milestone and time. Expand it for participants, receipts, decisions and **Stop**. A single **Needs you** list collects approvals. An offline participant never appears to be making fresh progress.
- Distinguish the computer (where), participant (who) and model (which inference service). A participant may only have an inbox. A model provider can answer requests without gaining any project or tool access.
- Direct sends, fixed workflows, deadlines, routing and reconciliation work with zero local inference. For an open-ended request, ask a named lead to propose steps. The person reviews recipients, data and limits before work starts. Offer Arcane first. Never silently switch providers or send the conversation to a planner.

Borrow the named team and shared milestones from [Antigravity Swarm](https://antigravity.google/docs/swarm/) and the ability to connect independent environments from [T3 Code](https://t3.codes/docs/remote-access). Use the board for decisions and outcomes. Keep working conversations private to the participants that need them.

## Who owns what

| Component | Responsibility |
| --- | --- |
| Arcane Desktop | Project and device choices, local consent, selected context, activity, reconciliation and importing results. Keep the normal Windows download free of extra runtimes. |
| Optional Arcane worker, initially in this repository | A separate process on each participating host. Own accepted work, local policy, execution, durable progress, approvals, result retention and the local Arcane connection. Keep the protocol independent of WPF so a future Mac client can join. |
| [Ninja P2P](https://github.com/steveseguin/ninja-p2p) | Use existing discovery, targeted handoffs, inbox, transport retries and receipts. Let Ninja use the VDO.Ninja SDK for live WebRTC. Use the existing optional relay where appropriate. A relay or an open channel is never the only copy of an accepted job. |
| [Ninja MCP](https://github.com/steveseguin/ninjamcp) | The common mailbox interface for Desktop, Codex, Antigravity and other clients. Preserve generic peers and their plain text requests. A connected MCP client may require a human to start its next turn. |
| Arcane inference engine | Local inference over its existing API. Keep pairing, orchestration, optional WebRTC and OS integration outside the Linux performance lab. [Issue 438](https://github.com/steveseguin/b70-optimization-lab/issues/438) tracks capacity controls for future sharing. |

Use the existing Ninja packages first. Request a small, backwards compatible change there only when shared behavior is missing. Two candidates to test are lookup by a caller-supplied idempotency key after a lost queue response and a bounded batch receipt lookup for large inboxes. Keep project semantics in Arcane. No changes to VDO.Ninja or its SDK are required.

## Delivery order and exit tests

### 1. Send text and see replies — first Desktop increment

1. Connect explicitly to one existing local Ninja sidecar through the installed stdio adapter. Limit the dedicated screen to identity, peers, handoff and receipt calls. Keep it independent of general chat tools.
2. Show connected, handoff-capable peer IDs. Require manual selection and an explicit send. Only the typed text travels. Keep a short encrypted list of request references under the current Windows account, scoped to the sidecar and room. Leave message storage to Ninja.
3. Reopen to check each response. Distinguish queued, stored, expired, failed and conflicting reports. On uncertain delivery, stop and surface the affected recipient. Never replay the batch automatically.

**Exit test** — Drive the Windows controls against local sidecars, close the window, answer while it is closed, reopen and match each reply to its own request. Check a failed reply, stale peers, changed room, partial sends, duplicate refresh and empty model library. Ship as an advanced source preview until pairing is easy.

### 2. Give each job an identity and each participant a scope

**Windows preview available.** [Paired work](paired-work.md) implements these steps for one manually reviewed text request and one reply. The protocol and offline restart tests run locally. Independent review and physical cross-network tests remain open.

1. Define a versioned optional capability for Arcane jobs. A plain Ninja peer continues to receive text only. Pair two machines with a short-lived invitation and confirmation on both ends. Bind the permission to a verified device key and local profile. A room name or advertised peer ID alone cannot authorize a job. Support rename, expiry and revocation.
2. Agree on the smallest job record. Include project ID, stable job ID, parent step, sender, named recipient, approved operation, input digests, deadline, budget and protocol version. Persist the outbound intent before delivery. Map transport request IDs separately. Reusing a job ID with different inputs is a conflict.
3. At the recipient, validate the grant and commit the input and acceptance together before reporting **Accepted**. Index by originating device and job ID. Keep monotonic event numbers and a current snapshot. Record **Running**, **Needs you**, **Finished**, **Failed** or **Stopped** with result references. Distinguish sidecar storage from worker acceptance.
4. On reconnect, request events since the last confirmed number. Use a snapshot if the event history expired. Duplicate delivery returns the previous state. A crash during an ambiguous external action requires review. Never promise exactly-once execution.

**Exit test** — Drop the connection before and after each write, restart both processes and replay messages out of order. Verify one accepted job, one result, no repeated side effect and no visibility from another project. Reject expired grants, changed identities, scope escalation and stale approvals.

### 3. Finish one real task on a headless Windows or Linux computer

**Foreground text worker available.** [Set up the worker](../agents/README.md) and [reproduce the local disconnect test](paired-work.md#reproduce-the-checks). Desktop 0.9.0 supports automatic answers for one selected model per worker. Project transfer, service installation and the physical two-machine test below remain open.

- Start with a foreground worker under the owner's account, a dedicated inbox, a local transactional journal and one allowed operation, generating text through a configured local Arcane endpoint. Accept no command strings, remote paths or inbound tool settings. Bind the model choice locally. Default to one active job with explicit time, output and queue limits.
- Save the prompt before acceptance and the result before notification. Resume from the last safe step after restart. Allow status, pause, stop and removal locally. A remote stop stays **Stop requested** until acknowledged. Local deadlines still apply offline.
- Then add a visible project folder, selected input copies, size and digest checks, resumable transfer and a separate result version in Creations. Reject paths outside the project. Require a person to open returned content. Deleting a chat, deleting its files and cancelling a job remain separate decisions.
- Once recovery works, offer an optional per-user background install and uninstall. Start with a visible setup command on the target. Consider SSH-assisted setup only with explicit approval of host, verified package and changes. Use the host's existing SSH client. No credential collection or standing shell channel in Desktop.

**Exit test** — Use a real Windows client and a separate Linux host. Disconnect the laptop and relay after acceptance. Finish on the host, reboot it, reconnect, import once and compare the result. Repeat in the other direction. Test disk full, model missing, cancellation during output, revocation and uninstall.

### 4. Let agents collaborate directly

**[Draft and review](paired-work.md#live-answers-and-draft-and-review) is available on main.** Two paired workers exchange text directly over Ninja and return one revision after the controller leaves. The current local test uses two processes and one real model. Separate hosts and third-party agent harnesses remain open.

Design goals for this recipe follow. Get both workers' acceptance before showing that it can continue without Desktop. Authorize just the writer → reviewer draft and reviewer → writer feedback for that job. Permit one revision, then return unresolved questions to the person. Give each participant a time and turn limit. Add a lead agent only after the fixed recipe is reliable.

Windows 0.11 source builds expose [four opt-in MCP tools](mcp.md#delegate-a-task) for verified peers. A connected assistant can check tasks, delegate a question or reply after manual acceptance. For automatic turns, evaluate an owner-enabled [Codex App Server](https://developers.openai.com/codex/app-server/) or [Antigravity ACP](https://antigravity.google/docs/cli/acp/) adapter on the worker. Preserve the host's native approvals. Never interpret incoming text as approval. Receiving a task confers no right to recruit a third party.

**Exit test** — Three independently running hosts, two different agent clients, one offline controller. Verify a direct review round, an approval that pauses safely, a bounded loop, selective revocation and a single final version. Measure message volume as idle machines are added. Connect only the pairs that need to communicate.

### 5. Share inference and keep live interaction responsive

**[Live chat](paired-work.md#live-answers-and-draft-and-review) is available on main.** The requester uses an explicitly paired worker’s loopback API through Ninja, with one interruptible text stream per worker. The Windows app can switch between temporary chats with different workers. Each has a separate draft and an optional one-exchange follow-up. The integration check compares first visible text with a warm local API call on the same computer. When idle, the worker offers an interactive request the slot before starting another saved job. A busy model declines. There is no general HTTP endpoint or automatic fallback. Windows 0.11 adds local dictation and readback, one optional photo on a vision pairing and [short file requests](paired-work.md#try-the-011-source-build). Mac can pair and use one text stream with local speech. Multi-slot routing, continuous media and cross-network latency measurements remain open.

For broader sharing, expose an explicitly enabled Arcane model through a scoped worker proxy. Advertise availability, queue and permitted models separately from agent capabilities. Keep the engine endpoint local. Start with text streaming, cancellation, fair per-device limits and a reserved interactive slot. Drop an interrupted live stream visibly. Never silently turn a voice turn into a durable job.

Add speech and camera only with per-session consent, an always-visible destination and an immediate stop control. Measure first token, first audible audio, interruption delay, memory and idle traffic on a consumer Intel Arc laptop, with concurrent background work. Compare against the same machine running local chat. Keep engine performance and B70 tuning in the engine repository.

**Exit test** — Measure direct and relayed connections on different networks, including weak Wi-Fi. Verify bounded queues, prompt cancellation, no fallback to a paid service, isolation between users and unchanged ordinary chat when sharing is off.

## What survives a disconnect

| Last confirmed event | What the person can rely on |
| --- | --- |
| Queue reply missing | Delivery is uncertain. Check the outbox and receipts before deciding to send again. |
| Queued locally | The sender's sidecar must run to deliver. Closing Desktop alone leaves an independently running sidecar alone. |
| Stored at peer | The message reached its inbox. A person or worker still needs to act. |
| Accepted by a text worker | It can continue with saved inputs and locally available dependencies. Missing approval, remote inference or a disconnected reviewer pauses the affected step. |
| Result saved on worker | The owner can retrieve it within the agreed retention period. Reconnection can restore status even if live updates were lost. |

Before unattended release, specify retention and deletion on both devices, test recovery after expiry and make it clear which copies remain. Test with two physical computers before claiming cross-network support. The current local fixtures cover only their documented cases.
