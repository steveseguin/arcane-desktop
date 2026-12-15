# One project across several agents

**Proposal for Arcane Desktop, reviewed December 14, 2026.** [Paired computers](paired-computers.md) covers device setup and recovery. The [WebRTC test](#reproduce-the-webrtc-test) below is an experiment. Desktop 0.9.0 supports individual requests. The team interface remains a proposal.

In **Apps → Agents** you can [send messages](agents.md) or [ask a paired text worker](../agents/README.md). The [implementation plan](agent-roadmap.md) separates this step from pairing, unattended work, collaboration and shared inference.

## Start with the project

A parent wants a printable game night invitation. In the existing chat they choose **Ask another agent**, pick **Writer on Studio PC** and add **Reviewer on Office PC**. They select **Review the draft** and share just the event details. The laptop running Desktop has no model loaded.

> **Game night invitation**
>
> Writer on Studio PC · Draft ready
>
> Reviewer on Office PC · Checking dates
>
> **View activity** · **Stop**

The writer sends a question or draft straight to the reviewer. Both agents can answer each other even after Desktop closes, if their machines and required services stay available. On return the parent finds the reviewed file in Creations. Only exceptions need attention, such as a missing date or permission to share a photo. Show those in a single **Needs you** list across projects. Leave agent controls out of ordinary chats until someone adds a participant.

## What can work without a local model?

| Choice | Who decides what to do next? |
| --- | --- |
| Pick one or more recipients | Desktop delivers the selected message and tracks each reply. |
| Pick **Review the draft** | Both workers accept the agreed steps before Desktop disconnects. The writer sends the draft to the named reviewer. The reviewer returns feedback to the writer. After one revision, unresolved questions come back to the person. |
| Ask “Figure out how to make this and divide the work” | A selected lead agent proposes the assignments. It can run on another computer. Desktop shows the plan and tracks progress. Each worker enforces its own approved limits. |
| Pick **Qwen on Studio PC** | The provider shares inference. It gains no right to direct other agents. |

Routing, status, approvals, cancellation, duplicate detection and reconnects need no inference. Understanding an open-ended goal or synthesizing conflicting answers needs a person or a capable agent. Prefer Arcane when the owner offers it. A small device can still coordinate a team with no model of its own.

## What to borrow

| Product | Design lesson |
| --- | --- |
| [Antigravity Remote Control](https://antigravity.google/docs/learn/working-remotely/) and [Swarm](https://antigravity.google/docs/swarm/) | Its remote experience switches between machines. Its agent teams use a coordinator and a shared board. Give the person one conversation and let them address a participant directly. |
| [T3 Code linked environments](https://t3.codes/docs/remote-access) and [delegation](https://t3.codes/docs/subagents) | T3 already supports cross-machine messaging and delegation across providers. Adopt its explicit directional links. Let an agent talk to an approved collaborator without inheriting access to that collaborator’s other connections. |
| [Claude Code teams](https://code.claude.com/docs/en/agent-teams) | Use direct messages for questions between teammates. Keep milestones and decisions visible to the whole project. Avoid copying every conversation into every participant’s context. |
| [Agent2Agent](https://a2a-protocol.org/latest/topics/streaming-and-async/) | Keep the identity of a task independent of the stream showing its progress. A client can ask for current state after a disconnect. |

## Connect the tools people already run

Treat a computer, an agent and a model as separate choices. A computer can host several agents and one shared model. Give each participant a distinct identity and inbox. Show **Can receive messages**, **Can run tasks** and **Shares a model** separately. Only advertise a capability the host has enabled and verified.

1. **Existing Ninja agents.** Use the [Ninja MCP sidecar adapter](https://steveseguin.github.io/ninjamcp/ninja-p2p.html) for inboxes, handoffs and receipts. A session in [Codex](https://developers.openai.com/codex/mcp/) or [Antigravity](https://antigravity.google/docs/cli/mcp/) can use MCP tools. Giving a session an inbox does not start a turn when a message arrives. Show **Delivered** until a worker actually accepts the job.
2. **Unattended work.** Start with the existing [Ninja mailbox workers](https://github.com/steveseguin/ninja-p2p/blob/ae7d95608d9c192074ade70294416c917451c9da/docs/workers.md) for people already using Codex or OpenCode with hosted tasks. For an owner-managed local worker, use [Codex App Server](https://developers.openai.com/codex/app-server/) or [Antigravity ACP](https://antigravity.google/docs/cli/acp/) on the worker machine. Both can surface approvals. A [T3 MCP connection](https://t3.codes/docs/outside-agents) could reach existing threads later, subject to T3 permissions.
3. **Live collaboration.** Use the [VDO.Ninja SDK](https://github.com/steveseguin/ninjasdk/blob/c0f326583b96de8278f8ce0d60f2898af7945cd8/docs/data-messaging.md) under Ninja for targeted WebRTC updates, questions and status snapshots. Use direct SDK requests only between workers that advertise that extension. Ordinary Ninja peers keep their native messages. Keep durable jobs, results and retry state in the worker journal. Reserve optional media channels for explicit sharing.
4. **Larger teams.** Connect Desktop to active workers and open an agent-to-agent connection only for an approved collaboration. Avoid a room where every machine connects to every other machine. Grant individual participants access to a project, selected files and a finite number of exchanges. Sending a question never grants permission to launch another agent, use a new tool or approve an action. Stop at the agreed deadline or budget.

## Reproduce the WebRTC test

The [three-peer test](../tests/peer_team.cjs) creates separate SDK instances for a controller, writer and reviewer. A loopback WebSocket handles signaling only. Data travels over real WebRTC channels with external STUN and TURN disabled. Scripted participants use Ninja P2P event envelopes, local inbox storage and the Ninja MCP adapter’s read-only `p2p_read` implementation. After the controller disconnects, the workers exchange a draft and a review. A new controller requests each result and checks that an unrelated project receives no result.

From this repository on Windows with Node 20+ run the following. Dependencies stay in the ignored build folder.

```powershell
npm.cmd install --prefix .\build\ninja-check --ignore-scripts --include=optional --no-audit --no-fund @vdoninja/ninja-p2p@0.3.1 @vdoninja/mcp@0.4.4 @vdoninja/sdk@1.6.2 @roamhq/wrtc@0.10.0 ws@8.21.0
node.exe tests/peer_team.cjs
```

Ten consecutive runs passed on one Windows PC. This fixture uses one Node process. It verifies transport and message handling with fixed roles. It does not launch Codex or Antigravity, exercise production pairing, or prove cross-network connectivity. The [separate relay test](paired-computers.md#reproduce-the-disconnect-test) checks persistent job recovery with real sidecar processes and local Arcane inference.
