# Check on work without stopping it

Windows source preview, December 28, 2026. These controls require a build containing the Check in button. Your chat model and microphone model remain separate choices.

## Try a conversation

1. In **Voice settings**, select a [live microphone model](services.md#live-microphone-models). Start with Nemotron Speech for English. In **Voice**, try **Test speakers and mic** at your normal listening volume.
2. For local chat, open **Voice** and select **Speak to interrupt**. For a paired worker, choose **Apps → Agents → Paired work → Live chat**. Open the chat, clear unsent text or photos, choose **Voice chat** and confirm the destination.
3. Ask a question. Talk over the answer when you want to change direction. With speakers, keep **Echo cancellation** on. Arcane uses a local copy of its own playback to help distinguish your voice from the reply, including during spoken progress updates. The recognizer then distinguishes a replacement question from a local control. Use headphones if you turn this off or the option is missing.

| Try saying | What happens |
| --- | --- |
| “Stop talking”, “Hold on”, “Hang on”, “Wait” or “Pause” | Silences playback. Generation can continue. Use the phrase on its own. “Pause the build” remains a chat request. |
| “How’s it going?”, “Any updates?” or “What’s running?” | Reads local activity and paired status. You can interrupt this update too. |
| “What needs my attention?” | Lists open incoming requests. |
| “List projects” or “Progress on Orchard” | Lists saved projects or gives a summary for an exact project name. |
| “Switch to Orchard” | Opens a matching local project when idle. A restored draft ends hands-free sending so you can review it. A busy model, a connected server, pending media or a paired chat keeps its current context. |
| “Stop listening” | Ends the listening session. |
| A new question | Replaces the current live reply. It cannot stop a saved job. |

Voice controls use English phrase matching. Treat other speech as a message to the selected model. In paired voice chat, each pause can send a transcript plus one previous completed exchange from that voice session if they fit together. Use **Dictate** for a draft or if you want to review each send. The two-thousand-character limit applies to a paired live message including its previous exchange. The local engine context is configured separately. **Stop** in the paired chat stops the live turn. **Back** or minimizing turns off the mic and stops playback. Closing Agents clears temporary chats.

## Check in by keyboard or voice

- Even during a reply, choose **Check in** or press **Ctrl+Shift+B**. Type `/btw Orchard` in the panel to see matching local progress as you type. You can also type a project name and press Enter. In an idle chat, `/btw`, `/btw what needs me?` and `/btw Orchard` open the same panel. These lookups stay out of chat history and use no LLM.
- **All activity** shows ongoing and completed paired work. **Needs you** counts open incoming requests. Check the direction, computer and last known state, then open **Paired work** to respond. Neither view sends anything or cancels a running job.
- Choose a project for its last saved reply excerpt, draft indicator, selected source count and linked jobs. The excerpt stays on screen. **Open project** becomes available when the current turn finishes and pending edits and media are clear.
- A lookup needs one exact name. If two names match, use the save time and short ID in the picker to choose. A manual choice follows that project through a rename. A deleted project loses its selection. Desktop checks again before opening or reviewing a task.
- Select a project and type a task or use **Ask by voice** to draft it. **Review task…** opens the normal recipient and text review. Nothing is sent until you select the computer and confirm the request. The task is a bounded paired text request. It grants no repository, shell or file access.
- **Refresh** in Check in rereads local projects and the mailbox independently. A slow mailbox won’t hold up a local lookup. The panel also refreshes every five seconds. The displayed time is when Desktop read the local mailbox. Offline statuses are last known. Use **Refresh** in Paired work for a new remote receipt. Closing Check in stops its timer and audio.

The scope is this Windows account’s named Arcane projects and jobs known to the configured Ninja profile. A temporary chat can also report its own live progress. Other computers’ private project lists and unrelated Codex or Claude sessions are outside that scope.

## Engineering checks

The optional Windows connection pack uses the outbox notification change from [ninja-p2p 7a4c42d](https://github.com/steveseguin/ninja-p2p/commit/7a4c42d). For the exact pinned 0.3.1 CLI, Desktop writes a separate copy matching the upstream build’s SHA-256. Both the old and new file digests are checked. Unknown versions and read-only installations use their original CLI. The regular heartbeat remains a fallback. Independently installed Ninja processes keep their own version.

On the Core Ultra 7 265K, three local relay turns with two test peers took 1,526, 863 and 1,401 ms to first remote text with the stock CLI. Repeating with the outbox watcher on both peers took 364, 220 and 411 ms. These small loopback samples measure the text path with Qwen2.5 0.5B. Actual remote voice also includes endpoint detection, recognition, network conditions, generation and synthesis. The tests did not measure a physical headset or a WAN.

Run the Windows test build, then use `build\Smoke.exe --engagement` for interruption, project, mailbox and draft checks, and [the optional speech replay](../speech/README.md) for model testing. `node tests/work.cjs` checks the read-only mailbox. `node tests/worker.cjs` checks early phrase delivery and cancellation. The [pairing checks](agents.md) use isolated profiles and a local relay. The worker integration harness accepts `--measure` for timing and `--collaborate` for concurrent chats, disconnection and recovery.
