# Send a message to several agents

See [Windows 0.11 invitations, files, local voice and snapshots](paired-work.md#new-in-011), [MCP task sharing](mcp.md#delegate-a-task) and [Mac pairing](../macos/README.md#pair-a-computer).

**Windows 0.11.0 preview.** Open **Apps → Agents** beside your message. No model, Arcane engine, API key or Desktop MCP server is needed. Use a dedicated Ninja inbox.

## Connect two Windows PCs

**Windows 0.12 source builds on both PCs.** Each person can send and review requests without a terminal or a local model. For the published 0.11 preview, a Mac, or an automatic [AI worker](../agents/README.md), use the [existing Ninja setup](#if-you-already-use-ninja).

1. Open **Apps → Agents** on both computers. On the first PC choose **Create invite**, then **Copy private invite**. Send it privately to the other person. Leave **Paired work** open.
2. On the second PC expand **Join with an invite**, paste it and choose **Join and compare codes**. A computer invite begins with `arcane:join/`. A worker’s `arcane:pair/` shortcut belongs in the worker.
3. On the first PC choose **Compare codes**. Compare all four groups in person or on a trusted call. If they differ, cancel. If they match, both people choose **Codes match**. Use **Refresh** if needed.
4. [Send a request and answer it](paired-work.md#ask-accept-and-reply). Each person chooses which requests to accept. For another computer, open **Manage computers** and copy a private invite. If you both reconnected before finishing, look under **Already in the room?** to invite the other ID again.

The first **Create** or **Join** downloads Node.js and the [pinned Ninja and WebRTC packages](../agents/connection-pack.txt) from nodejs.org and the npm registry. Desktop checks each download before unpacking it with Windows `tar.exe`. These tools use about 105 MB in `%LOCALAPPDATA%\Arcane Desktop\Connections`. There is no system installation or PATH change. Opening Agents alone starts nothing.

**Keep the invite private.** Desktop uses VDO.Ninja to find peers over the internet. Anyone with the invite can return to the room, see IDs and use ordinary messaging. Only **Paired work** compares codes. The code exchange expires after ten minutes. The room invite is reusable. Unpairing leaves the invite usable. If it leaks, forget the room and create a new one. Remove copied invites from your clipboard history.

**To stop or return**, go back to **Agents → Disconnect** or quit Desktop. Closing the Apps window keeps the connection running. After restarting, choose **Reconnect**. Desktop saves one managed room per Windows profile, protects the invite with Windows account encryption and keeps the Ninja inbox locally. **Forget this room** removes the local room, its inbox, saved requests and pairings. The tools and other computers’ copies remain.

## If you already use Ninja

For existing manual profiles, the connection settings stay in place. On a fresh 0.12 build expand **Use an existing Ninja setup** for these steps.

1. Start your [Ninja P2P](https://github.com/steveseguin/ninja-p2p#start-two-agents) sidecar in a private room. A sidecar is the helper that keeps your connection and inbox available when Desktop closes. Use one ID and state folder per room and agent.
2. Check this PC’s Ninja ID. Desktop fills in a single saved ID or offers a list when it finds several. For a custom state folder, browse to its `session.json`. In **Connection settings**, check the full paths to Node.js and [Ninja MCP](https://steveseguin.github.io/ninjamcp/ninja-p2p.html) before choosing **Connect**. The adapter runs as your Windows user. Choose only software you trust.
3. Under **Messages**, check the sender and select up to four connected recipients. Confirm their IDs privately with their owners. Anyone who knows a room name may be able to join. **IDs are unverified. Use non-sensitive text.**
4. Type a message of up to 4,000 characters and choose **Send**. Each recipient gets a separate copy. Your chat, unsent draft, notes, attachments and other recipients’ replies stay out of the message.
5. Choose **Refresh** to check the replies. You can close Desktop and reconnect later using the same settings. Keep the sidecar running to deliver messages while Desktop is closed.

A human or an active agent must read the message and answer it. Connecting a mailbox alone never starts a model turn. For an exchange between two Arcane users, switch to [**Paired work**](paired-work.md). Both people verify a code and the recipient reviews each request. To request an automatic reply from a local model on another machine, [set up the separate worker](../agents/README.md) and choose **Pair a computer**. In 0.10.0 and later use **Paired work** to return to a saved connection. [Live chat](paired-work.md#live-answers-and-draft-and-review) lets you talk to several paired workers in separate temporary threads. Switching between the two tabs keeps their drafts separate while the window is open. The back arrow returns to connection settings. See the [next stages](agent-roadmap.md).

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

For a manually configured Ninja session, **Forget** on the connection screen removes this PC’s saved paths, tracking references, pairing keys and saved jobs across profiles. Desktop protects the last 16 ordinary request references across connections in `%LOCALAPPDATA%\Arcane Desktop\settings.agents` with Windows account encryption. It saves a room-specific fingerprint, peer ID, time and request ID when available. It reads replies from Ninja without consuming mail. Ninja manages its own message files. Forgetting or closing Desktop leaves those files and ongoing deliveries in place. Never move an existing sidecar folder into another room with pending work.

## Test Windows invites

From the repository root on Windows x64, run the following in PowerShell. The second step downloads the test tools under `build\Connections`. The last step uses a loopback relay and two isolated Desktop profiles.

```powershell
.\build.ps1 -Test
.\build\Smoke.exe --connection-tools
.\build\Connections\tools-1\node.exe tests\quick-pair.cjs
```

Optionally run `.\build\Smoke.exe --quick-webrtc` to exercise the default internet signaling and WebRTC connection with two test profiles on the same PC. Both tests exchange a synthetic question and reply. They check cancellation, both approvals, reconnecting, stopping the helpers and forgetting a room.

## Reproduce the local test

On Windows with Python 3.11+, the Python MCP package and Node 20+, run from the Desktop repository. The test uses three real Ninja processes and an isolated loopback HTTP relay. No public room, pre-existing sidecar, GPU or remote computer is required.

```powershell
.\build.ps1 -Test
npm.cmd install --prefix .\build\ninja-check --ignore-scripts --omit=optional --no-audit --no-fund @vdoninja/ninja-p2p@0.3.1 @vdoninja/mcp@0.4.4
py -3 -B -X utf8 tests/peer_desktop.py
```

The test drives the WPF controls, sends a Unicode message to two recipients, exits, receives one reply and one error, restarts and refreshes twice. It verifies both inboxes still contain one copy and switches rooms. In a second run, a test adapter drops the second queue confirmation. Desktop must stop before sending to a third recipient and remember the uncertain send after restart. Separate tests cover [paired work](paired-work.md#reproduce-the-checks), [direct WebRTC with scripted participants](agent-teams.md#reproduce-the-webrtc-test) and [offline model work](paired-computers.md#reproduce-the-disconnect-test). Cross-network pairing and unattended execution remain untested product goals.
