# Send a message to several agents

For the next release, see [Windows 0.11 invitations, files, local voice and snapshots](paired-work.md#try-the-011-source-build), [MCP task sharing](mcp.md#delegate-a-task) and [Mac pairing](../macos/README.md#pair-a-computer). These features are in source builds.

**Windows 0.10.0 preview.** Open **Apps → Agents** beside your message. No model, Arcane engine, API key or Desktop MCP server is needed. Use a dedicated Ninja inbox.

## If you already use Ninja

1. Start your [Ninja P2P](https://github.com/steveseguin/ninja-p2p#start-two-agents) sidecar in a private room. A sidecar is the helper that keeps your connection and inbox available when Desktop closes. Use one ID and state folder per room and agent.
2. Check this PC’s Ninja ID. Desktop fills in a single saved ID or offers a list when it finds several. For a custom state folder, browse to its `session.json`. In **Connection settings**, check the full paths to Node.js and [Ninja MCP](https://steveseguin.github.io/ninjamcp/ninja-p2p.html) before choosing **Connect**. The adapter runs as your Windows user. Choose only software you trust.
3. Under **Messages**, check the sender and select up to four connected recipients. Confirm their IDs privately with their owners. Anyone who knows a room name may be able to join. **IDs are unverified. Use non-sensitive text.**
4. Type a message of up to 4,000 characters and choose **Send**. Each recipient gets a separate copy. Your chat, unsent draft, notes, attachments and other recipients’ replies stay out of the message.
5. Choose **Refresh** to check the replies. You can close Desktop and reconnect later using the same settings. Keep the sidecar running to deliver messages while Desktop is closed.

A human or an active agent must read the message and answer it. Connecting a mailbox alone never starts a model turn. For an exchange between two Arcane users, switch to [**Paired work**](paired-work.md). Both people verify a code and the recipient reviews each request. To request an automatic reply from a local model on another machine, [set up the separate worker](../agents/README.md) and choose **Pair a computer**. In 0.10.0 use **Paired work** to return to a saved connection. [Live chat](paired-work.md#live-answers-and-draft-and-review) lets you talk to several paired workers in separate temporary threads. Switching between the two tabs keeps their drafts separate while the window is open. The back arrow returns to connection settings. See the [next stages](agent-roadmap.md).

## First setup for Windows

This optional integration uses Node.js 20 or later. Install the packages together on the Desktop machine if you need them. These examples use PowerShell with the default npm global directory.

```powershell
npm.cmd install -g @vdoninja/ninja-p2p@0.3.1 @vdoninja/mcp@0.4.4 @roamhq/wrtc@0.10.0
ninja-p2p.cmd start --id arcane
ninja-p2p.cmd room --id arcane
```

Share the generated room name privately with the other operator. Keep it out of chat and screenshots. On a second Windows machine with Ninja installed, choose a different ID. Use a private test room without shared folders or automatic actions. [Ninja’s security guide](https://github.com/steveseguin/ninja-p2p/blob/main/docs/security.md) describes the room and transport settings.

```powershell
$room = Read-Host 'Private Ninja room'
ninja-p2p.cmd start --id reviewer --room $room
```

On the first machine, use `arcane` as your ID and select **reviewer**. If the adapter is missing, run `npm.cmd root -g` to find the global modules directory and browse to `@vdoninja\mcp\scripts\vdo-mcp-p2p.js` inside it. Both Ninja packages must be accessible from that installation.

Try sending “Which day works for game night?” On the other machine, the reviewer can use Ninja MCP’s `p2p_read` and `p2p_respond` with the original sender and handoff ID. For a manual check, inspect the message and use its ID to reply.

```powershell
ninja-p2p.cmd read --id reviewer --take 10
$request = Read-Host 'Handoff ID from arcane'
ninja-p2p.cmd respond --id reviewer arcane $request 'Friday'
```

Stop a test sidecar on its own machine with `ninja-p2p.cmd stop --id reviewer` or `ninja-p2p.cmd stop --id arcane`. Desktop opens a local adapter for each operation and leaves the sidecar under your control.

## What a status means

| What you see | What happened |
| --- | --- |
| Queued or waiting for delivery | Ninja is handling delivery. Give it time to retry the same request. |
| In their inbox | The other side saved the message. They may still need to start a turn. |
| Replied or reported an error | This is the recipient’s report. Verify it before relying on it. Replies are displayed as plain text, shortened after 8,000 characters. |
| Expired, unconfirmed or conflicting | Check Ninja before deciding what to do. Hover over a request heading to see its ID when available. |
| Send uncertain | Desktop lost confirmation. A message may already have gone out. Check the sender’s outbox, history and the recipient before sending again. A batch stops at the first failed send. |

**Forget** on the connection screen removes this PC’s saved paths, tracking references, pairing keys and saved jobs across profiles. Desktop protects the last 16 ordinary request references across connections in `%LOCALAPPDATA%\Arcane Desktop\settings.agents` with Windows account encryption. It saves a room-specific fingerprint, peer ID, time and request ID when available. It reads replies from Ninja without consuming mail. Ninja manages its own message files. Forgetting or closing Desktop leaves those files and ongoing deliveries in place. Never move an existing sidecar folder into another room with pending work.

## Reproduce the local test

On Windows with Python 3.11+, the Python MCP package and Node 20+, run from the Desktop repository. The test uses three real Ninja processes and an isolated loopback HTTP relay. No public room, pre-existing sidecar, GPU or remote computer is required.

```powershell
.\build.ps1 -Test
npm.cmd install --prefix .\build\ninja-check --ignore-scripts --omit=optional --no-audit --no-fund @vdoninja/ninja-p2p@0.3.1 @vdoninja/mcp@0.4.4
py -3 -B -X utf8 tests/peer_desktop.py
```

The test drives the WPF controls, sends a Unicode message to two recipients, exits, receives one reply and one error, restarts and refreshes twice. It verifies both inboxes still contain one copy and switches rooms. In a second run, a test adapter drops the second queue confirmation. Desktop must stop before sending to a third recipient and remember the uncertain send after restart. Separate tests cover [paired work](paired-work.md#reproduce-the-checks), [direct WebRTC with scripted participants](agent-teams.md#reproduce-the-webrtc-test) and [offline model work](paired-computers.md#reproduce-the-disconnect-test). Cross-network pairing and unattended execution remain untested product goals.
