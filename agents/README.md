# Ask a model on another computer

Use Arcane Desktop on Windows to ask a short question. A second computer runs a local Arcane model and returns one text answer. After the worker accepts a request it can finish with the laptop closed. Keep the worker and model awake. This experimental preview needs a terminal on the second computer. No service starts at sign-in.

## Upgrading from 0.10

Quit the worker before replacing it. Extract the new ZIP into its own folder. To locate your data before the first run, use the new script with the same `--state-dir` and any custom folder options. On Windows, for example, run `node.exe worker.cjs --paths --state-dir "$HOME\.ninja-p2p\studio"`. This only prints the two folder locations. It works before installing Ninja in the new folder.

Back up the old worker data folder privately. The first 0.11 launch encrypts the saved requests and pairing keys in place. Keep the same Ninja profile, model ID and port. After migration, stop the worker before backing up **both folders**. Keep the key separate. Windows needs the original Windows account to unlock it. An older worker cannot read the upgraded journal. See [Limits and privacy](#limits-and-privacy).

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

**0.11 preview.** On Windows, choose **Apps → Agents → Pair a computer** or **Paired work**. Select **studio** and choose **Invite**. In **Pairing a worker?** choose the permissions, then **Copy invite**. On the Mac client use **Apps → Paired computers**. Paste the short invitation into the running worker after it sees the invite. Check the requester and permissions on the worker. Compare all four groups over a trusted call or in person. If they match, choose **Codes match** in Desktop and enter the four groups on the worker. If several confirmations are pending, use the full confirmation command below. The invitation only selects a pending request in the same room. Never send the comparison code through Ninja.

For older versions or manual setup, follow these steps.

1. In Desktop 0.9.0 or later open **Apps → Agents → Pair a computer**. If **Paired work** appears instead, use it. Select **studio** and choose **Invite**. In 0.10.0, **Pairing a worker?** shows the exact command for the requester’s Ninja ID. The worker owner chooses permissions.
2. At the worker terminal wait for `arcane invite`, then type `pair arcane`. On Desktop choose **Refresh**. Compare all four groups in person or by a trusted call. Check the model name. Cancel on a mismatch.
3. Within ten minutes click **Codes match** in Desktop. At the worker type `confirm arcane` followed by a space and the four matching groups. Refresh Desktop. The paired PC can now request automatic text answers from this model for up to 30 days. Each new computer needs its own confirmation.
4. Under **New request**, select **studio · AI worker**, enter a short question and choose **Ask worker**. Use **Refresh** to check progress. A connected Ninja peer can still have its worker paused or closed. Wait for **Accepted** or **In progress** before disconnecting. When you reconnect, refresh again to collect the reply.

Saved requests contain text, including any creation text the requester chooses to add. The worker returns text. Only a live pairing with the separate `vision` permission can receive a photo. It needs a local streaming model that understands inline JPEG images. The worker has no direct file, shell, camera, microphone, browser or tool access through this protocol. An ordinary pairing with a person still requires manual review. A message in **Messages** never starts this worker.

## Optional modes

Use Desktop and worker 0.10.0 or later. Choose one of these commands **in place of** `pair arcane` during setup. Check every permission shown with the comparison code. Existing pairings keep their original permissions. To change them, finish outstanding jobs, unpair and invite again.

| Worker command | What the requesting computer can do |
| --- | --- |
| `pair arcane` | Send a saved text request and return later. |
| `pair arcane live` | Also ask for a live text stream when the model is free. |
| `pair arcane team` | Also select this worker to write or review with a second worker of the requester’s choice. |
| `pair arcane both` | Allow live text and team review. |
| `pair arcane vision` | In 0.11, allow live chat with a single previewed JPEG per question. Requires a vision-capable local API. |

**Live chat** uses your local model’s streaming chat API. A requester can include the last completed exchange with this same worker in a follow-up. The whole input still has to fit within 2,000 characters. Keep both sides connected and the requesting PC in **Agents**. The first request reserves the model briefly. A busy or paused worker declines new live turns. The worker sends text updates and stops on cancellation, loss of contact or timeout. A stopped stream never becomes a background job. Live text stays out of the Arcane job journal. Ninja may retain encrypted packets and the local model server can keep logs.

**Draft and review** needs two separate worker IDs in the same room. Pair both with the requester using `team` or `both`. Each receives the original question, the other worker’s ID and a key for that job. The writer sends one draft directly to the reviewer. The reviewer sends feedback to the writer and the requester. The writer returns one revision to the requester. Both must accept before the controller can leave. Keep the workers, their sidecars and their models running. A failed or stopped role asks the other to stop too. Drafts and feedback are stored in local journals.

## Control it locally

| Terminal input | Effect |
| --- | --- |
| `status` | Show pairings, job IDs and progress. |
| `pause` and `resume` | Suspend or resume new starts. The current job can finish. The setting survives a restart. |
| `stop live` | Interrupt the current live turn on this worker. |
| `stop JOB` | Stop one pending or running request by its displayed ID. The local server may continue computing after the connection closes. |
| `unpair arcane` | Revoke access and cancel outstanding work for that peer. |
| `quit` | Exit this worker. Restart with the same arguments to recover work. Ninja and your model server have separate lifetimes. |

To stop the dedicated Ninja sidecar, run `.\node_modules\.bin\ninja-p2p.cmd stop --id studio` on Windows or `./node_modules/.bin/ninja-p2p stop --id studio` on Linux.

## Limits and privacy

- One active job and up to three more accepted at once. Further requests wait for capacity. A profile holds up to 64 retained jobs. Each prompt and answer is limited to 2,000 characters. Each model call gets 256 tokens and two minutes including recovery. A team task can use three calls in total, with one recovery attempt per interrupted step. Live turns never retry. Incomplete answers fail. Try a shorter question or a small instruction model.
- A request expires after 24 hours or at pairing expiry, whichever is earlier. Remote stop and revocation need a connection to arrive. An interrupted background generation may run once more within its original time limit. A saved answer is reused.
- **The published 0.10.0 journal is unencrypted.** The 0.11 worker encrypts pairing keys, prompts and results with AES-256-GCM. It migrates old state on first use. Profile paths, model, pause status and timing metadata remain readable. Keep a private backup before upgrading. Older workers cannot reopen migrated data. Earlier backups may contain plaintext. Keep it private, outside sync folders and separate from Ninja. The default is `%LOCALAPPDATA%\Arcane Worker\<profile>\worker.sqlite` on Windows or `~/Arcane Worker/<profile>/worker.sqlite` on Linux. Use `--data-dir` to choose a private directory (mode 0700 on Linux). Use the same inbox, room, port and model on restart. To change models, unpair first and use a fresh data directory.
- **Keep the key.** The new worker uses `~/.arcane-worker-keys/<hash of absolute data path>/journal.key` or the private folder you specify with `--key-dir`. Windows also binds the key to the account with DPAPI. Linux uses a mode 0600 key in a private directory. Anyone with access to the account and both files can read the content. Restore the original key and profile together. Never share either file.
- The worker removes old job records on its first check seven days after the deadline. Ninja and the model server manage their own logs. Unpairing leaves saved replies on both computers. To retire a worker, unpair each requester, quit and remove only that worker’s private data directory and extracted files. Stop the dedicated sidecar before removing its program files.
- Use non-sensitive test data. [Protocol details and tests](https://github.com/steveseguin/arcane-desktop/blob/main/docs/paired-work.md) cover local recovery. Trials on separate physical networks and an independent review remain open.
