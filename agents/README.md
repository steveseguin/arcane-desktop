# Ask a model on another computer

Use Arcane Desktop on Windows to ask a short question. A second computer runs a local Arcane model and returns one text answer. After the worker accepts a request it can finish with the laptop closed. Keep the worker and model awake. This experimental preview needs a terminal on the second computer. No service starts at sign-in.

## Prepare the two computers

1. On the requesting PC follow [Ninja setup for Desktop](https://github.com/steveseguin/arcane-desktop/blob/main/docs/agents.md#first-setup-for-windows). Use the ID `arcane` and a fresh private test room. Share the room name privately. Leave Ninja running.
2. On the worker computer start a local Arcane model. In Windows Desktop, select a local GGUF, then **Local services → Browser API → Start server**. Keep that app open. On a headless host use an existing local Arcane server with an unauthenticated loopback API. Use a dedicated model with no shared memory, tools or remote forwarding. The server must support `GET /v1/models` and non-streaming `POST /v1/chat/completions`. Keep it bound to loopback.
3. On the worker computer use Node.js 22.19+ or 24 LTS with npm. Extract the worker ZIP into its own folder or use the repository’s `agents` folder. Open a terminal **in that folder**. This installs Ninja P2P and WebRTC locally. Give the worker a dedicated ID and inbox, separate from Desktop and other agents. Skip the start command if that sidecar is already running.

### Windows PowerShell

```powershell
npm.cmd install --prefix . --no-save --ignore-scripts --no-audit --no-fund @vdoninja/ninja-p2p@0.3.1 @roamhq/wrtc@0.10.0
$room = Read-Host 'Private Ninja room'
.\node_modules\.bin\ninja-p2p.cmd start --id studio --room $room
(Invoke-RestMethod http://127.0.0.1:8123/v1/models).data.id
$model = Read-Host 'Exact local model ID from that list'
node.exe worker.cjs --state-dir "$HOME\.ninja-p2p\studio" --model $model
```

### Linux

Use your actual server port in both commands. This example uses 8001.

```bash
npm install --prefix . --no-save --ignore-scripts --no-audit --no-fund @vdoninja/ninja-p2p@0.3.1 @roamhq/wrtc@0.10.0
read -r -p 'Private Ninja room: ' room
./node_modules/.bin/ninja-p2p start --id studio --room "$room"
curl -fsS http://127.0.0.1:8001/v1/models
read -r -p 'Exact local model ID from that list: ' model
node worker.cjs --state-dir "$HOME/.ninja-p2p/studio" --model "$model" --port 8001
```

Use the exact model ID including case. It must start with a letter or digit and contain up to 128 ASCII letters, digits or `._+:/-`. Choose a public-friendly ID since the model name is visible during pairing. The worker opens no inbound port. It makes local HTTP requests only to 127.0.0.1 on the chosen port. Protect that endpoint and the host account. A server that uses the same model ID can answer in its place.

## Pair once, then ask

1. In Desktop 0.9.0 or later open **Apps → Agents → Pair a computer**. Select **studio** and choose **Invite**.
2. At the worker terminal wait for `arcane invite`, then type `pair arcane`. On Desktop choose **Refresh**. Compare all four groups in person or by a trusted call. Check the model name. Cancel on a mismatch.
3. Within ten minutes click **Codes match** in Desktop. At the worker type `confirm arcane` followed by a space and the four matching groups. Refresh Desktop. The paired PC can now request automatic text answers from this model for up to 30 days. Each new computer needs its own confirmation.
4. Under **New request**, select **studio · AI worker**, enter a short question and choose **Ask worker**. Use **Refresh** to check progress. A connected Ninja peer can still have its worker paused or closed. Wait for **Accepted** or **In progress** before disconnecting. When you reconnect, refresh again to collect the reply.

The worker receives one prompt and returns plain text. It has no file, shell, camera, microphone, browser or tool access through this protocol. An ordinary pairing with a person still requires manual review. A message in **Messages** never starts this worker.

## Control it locally

| Terminal input | Effect |
| --- | --- |
| `status` | Show pairings, job IDs and progress. |
| `pause` and `resume` | Suspend or resume new starts. The current job can finish. The setting survives a restart. |
| `stop JOB` | Stop one pending or running request by its displayed ID. The local server may continue computing after the connection closes. |
| `unpair arcane` | Revoke access and cancel outstanding work for that peer. |
| `quit` | Exit this worker. Restart with the same arguments to recover work. Ninja and your model server have separate lifetimes. |

To stop the dedicated Ninja sidecar, run `.\node_modules\.bin\ninja-p2p.cmd stop --id studio` on Windows or `./node_modules/.bin/ninja-p2p stop --id studio` on Linux.

## Limits and privacy

- One active job and up to three more accepted at once. Further requests wait for capacity. A profile holds up to 64 retained jobs. Each prompt and answer is limited to 2,000 characters. A generation gets 256 tokens and two minutes including recovery. Incomplete answers fail. Try a shorter question or a small instruction model.
- A request expires after 24 hours or at pairing expiry, whichever is earlier. Remote stop and revocation need a connection to arrive. An interrupted generation may run once more within its original time limit. A saved answer is reused.
- **The worker’s SQLite journal is unencrypted.** It contains pairing keys, prompts and results. Keep it private, outside sync folders and separate from Ninja. The default is `%LOCALAPPDATA%\Arcane Worker\<profile>\worker.sqlite` on Windows or `~/Arcane Worker/<profile>/worker.sqlite` on Linux. Use `--data-dir` to choose a private directory (mode 0700 on Linux). Use the same inbox, room, port and model on restart. To change models, unpair first and use a fresh data directory.
- The worker removes old job records on its first check seven days after the deadline. Ninja and the model server manage their own logs. Unpairing leaves saved replies on both computers. To retire a worker, unpair each requester, quit and remove only that worker’s private data directory and extracted files. Stop the dedicated sidecar before removing its program files.
- Use non-sensitive test data. [Protocol details and tests](https://github.com/steveseguin/arcane-desktop/blob/main/docs/paired-work.md) cover local recovery. Trials on separate physical networks and an independent review remain open.
