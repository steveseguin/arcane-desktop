# Arcane Desktop production roadmap for Windows

Product and UX review · December 28, 2026 · **Proposed scope and release criteria**

**[Windows implementation checkpoint](windows-live-preview.md)** · See the working first-run screen, floating voice controls, local and paired check-ins, session timing, Xe1 model measurements and remaining limitations. This review describes the earlier baseline. The checklist tracks complete release criteria, including physical tests.

**Build a companion that stays beside the work.** From an editor, browser or desktop app, press one shortcut, ask by voice or text, see what Arcane means, let it perform a bounded task, interrupt it, and inspect the result. Keep the same experience with a model on this PC or a B70 on the private network. The user decides what each computer can see and do.

The useful reference is [OpenAI Skydive](https://openai.com/index/meet-skydive/). It combines speech, typing, on-screen guidance, observable actions and mid-task corrections. Its [Windows and Mac guide](https://help.openai.com/en/articles/20001745-using-skydive-on-mac-and-windows) distinguishes muting from stopping and describes how user input affects control. Adopt the continuous session. For Arcane, make takeover stick until the user resumes. Add two reasons to choose Arcane specifically — offline or private LAN inference, and a reliable way to check several projects without disturbing them.

This is a review of [Desktop source](https://github.com/steveseguin/arcane-desktop/tree/c59cd7d98f47c45ce81745abf450731cad47f310), Windows smoke screenshots, tests, [the signed preview](windows-0.13.md) and [the lab server contract](https://github.com/steveseguin/b70-optimization-lab/tree/6aa3b77c7a78da399639315c2ddff961ed8cd510). Tasks and thresholds below are proposals. A source feature, a signed download and a successful physical device test each need their own evidence.

**[Try the interactive concept](live-companion.html)** by opening the HTML file locally in a browser. Choose **Studio B70**, review the selection, approve the simulated fix, then use **/btw Orchard** while the test runs. Try Escape before and after approval. All data and actions are simulated. The page runs offline.

![Proposed Arcane live session beside a failed editor test, with the model location, microphone, sharing and stop controls visible](live-companion.png)

## The experience to ship

1. In the Harbor project editor, summon Arcane without losing the selection. Say “Show me why this build failed.” Choose the current window or selected text. Arcane shows exactly what it will read, where it will go and which project is active.
2. See the relevant line highlighted and hear a short explanation. Type a correction in the same session. Say “Fix just this project and run the failing test.” Review the proposed change and command. Use a project tool for a patch and test, or show instructions when that capability is unavailable.
3. Interrupt with “Wait, just show the diff.” Speech cuts out, pending actions pause, and Arcane reports anything that already happened. The user can edit, reject, approve or resume. A late model response cannot restart the old plan.
4. While an approved test runs, ask “By the way, what’s blocked on Orchard on Studio?” Get a timestamped answer from the permitted status feed. The test continues. Visit Orchard, then return with the original draft, diff, job and approvals intact.
5. Finish with a change summary, test result and a link to the evidence. Disconnect Studio mid-turn and repeat. No lost drafts, duplicate work, silent destination changes or invented success.

Ship the first **guided** task sooner. Use the offline practice page and a disposable Windows app to demonstrate “show me → do it → wait → resume → verify” on both compute routes. Add repository writes only after the separate project permissions and recovery tests pass.

## Gaps at the time of review

| Surface | Original baseline | Change for the user |
| --- | --- | --- |
| Home | Clean typography, clear chat composer, offline starter examples and a setup action | Put **Run on this PC** and **Connect to my B70** together. After setup, replace the game, planning and 3D examples with Resume, Talk and Help with this window. Keep examples in Creations. |
| Companion | Pinning keeps the chat and draft. [Shortcuts](../src/Companion.cs#L56-L61) exist for chat, selection and navigation. | The compact window still feels like a smaller chat window. Offer one discoverable, remappable shortcut, a small movable strip and an expandable transcript. Preserve selection and focus. |
| Voice | Local recognition, speech, a speaker test, optional interruption and echo cancellation in newer builds | The modal obscures work and the “listens again after each reply” hint can contradict live mode. Show what is actually listening, transcribing, thinking or speaking. Explain unavailable controls inline. |
| Screen help | [Visual guidance and Cylon](guide.md#navigate-with-cylon) support selected views, structured controls, review and bounded actions. | Bring inspection, pointing and action into the conversation. Label exactly which window, pixels or control names are shared. Don’t make a user find a second tool under Apps to say “do that.” |
| Models and computers | [Saved connections](connections.md), local files and server capability discovery | The B70 path is easy to miss. Lead with computer name, available models, readiness and privacy. Move raw URL, API mode, key and context overrides under manual setup. Keep a direct LAN setup independent of internet pairing. |
| Projects and Agents | [Named projects](projects.md), saved text, selected sources, [paired requests](paired-work.md) and [Check in](check-in.md) | Show work in progress, what needs attention and when each computer was last seen. Separate running a model, asking a peer and granting project access in the copy. |

Use **Live**, **Projects**, **Activity** and **Models & computers** as the main destinations. Keep Apps, Creations, integrations, diagnostics and local services accessible without putting setup controls in every conversation. Keep ordinary private chat a first-class option with the mic and screen off.

### A proposed compact session

~~~text
Harbor   /  VS Code on This PC                 Model on Studio B70
Mic on · local     Sharing this window     Actions paused
I found the failing assertion in parser.test.ts.     [Show diff]
[ Type or talk … ]                  [Mute] [Resume] [Stop task]
2 jobs running · 1 needs you                           [Activity]
~~~

Show a persistent sharing indicator even when collapsed. Include a one-click stop-sharing control. A review card names the destination, action, affected content, scope, expiry and available recovery. Use explicit verbs such as **Apply this patch**. No default approval on Enter while typing elsewhere.

### Which computer does what?

| Responsibility | This PC, offline | Windows client with a private B70 |
| --- | --- | --- |
| Conversation and guidance | Local worker with a verified model | Selected model on the server. No local LLM required. |
| Microphone, speech and stopping playback | Local | Local by default, even if the server is busy |
| Reading the screen | Only the selected window or text | Capture on the PC. Share only approved labels, excerpts or images with the selected server. |
| Mouse, keyboard and project edits | Local executor with scoped grants | Same local executor. A separately authorized remote worker is required to edit a remote project. |
| Project state and recovery | Local project and receipts | Keep the local project. Reconcile remote jobs against the last confirmed receipt. |

## P0 — prerequisites for a dependable local and LAN companion

### 1. Make both setups self-explanatory

- [ ] **This PC.** Identify the active GPU and driver, match the worker, check RAM, GPU memory, disk and context budget, and run a small real inference. Offer an existing GGUF or a verified download. Show size, license, expected speed range and tested capabilities. Make missing dependencies repairable without a shell. Never silently change the user's model.
- [ ] **My B70.** On the host, provide a readiness check and an explicit private-network setup that presents a trusted address and short pairing flow. On Desktop, allow manual or opt-in discovery, verify the host identity, choose a loaded model, send a harmless test and save the profile. Make reconnect, credential rotation and revocation straightforward. Keep loopback safe by default. Require authenticated encrypted transport for the private LAN experience. No public port or internet relay should be necessary.
- [ ] **Separate authority.** Display the selected model host, the computer running actions, the project and what leaves the PC. A B70 inference connection grants no desktop, filesystem or repository access. Keep recognition, synthesis, echo processing, window capture and action enforcement local by default. Obtain separate permission for remote audio, images, text, files and tools.
- [ ] **Test offline.** After installation with the chosen packs, disconnect the internet. Demonstrate local inference with all network access disabled and B70 inference with only the private LAN. Include no-mic, text-only, missing GPU, insufficient memory, unknown model and untrusted or changed server cases. Preserve useful functionality in each case.

The existing [Arcane client](../src/ArcaneServer.cs#L83-L134) already discovers capabilities and routed models. Extend it against the [B70 CLI](https://github.com/steveseguin/b70-optimization-lab/blob/6aa3b77c7a78da399639315c2ddff961ed8cd510/cli/README.md#browser-chat-and-speech) and [server](https://github.com/steveseguin/b70-optimization-lab/blob/6aa3b77c7a78da399639315c2ddff961ed8cd510/arcane/README.md#limit-running-and-queued-requests). Keep [paired work](paired-work.md) optional.

### 2. Make conversation and interruption trustworthy

- [ ] Build one session shared by the main window, companion, voice, visual guidance and actions. Switch input modes without restarting, resending attachments or losing the draft. Show partial transcripts, final text, pending work and a short transcript of spoken output. Include push-to-talk, hands-free, dictate for review, text-only, headphones and speakers.
- [ ] Run a short, skippable preflight for mic, output, echo and permissions. Remember safe device preferences, identify the active recognizer and voice, handle device changes, and explain when push-to-talk is safer. Never reopen the mic silently after a crash, lock or a revoked grant.
- [ ] Stop sound locally on interruption. Keep enough leading audio to retain “wait” or “don't.” Partial speech can prepare read-only context. Only settled intent may start a change. Invalidate old generations, stale transcripts, speech buffers and queued actions by session and turn. Ignore delayed replies after stop or switch.
- [ ] Meet the [interruption replay goal](../speech/README.md#compare-requested-commands) on the tuning mix and a separate set of generated replies. Aim for 211/234 correct in each, zero wrong routes and zero missed interruptions. Preserve every previously recognized stop and pause. Check [negations and quotations](../speech/README.md#check-for-unintended-voice-commands) separately. A December 29 replay lost “don't” from “Don't pause” and recognized a pause request. Repeat with real speakers and microphones before release.
- [ ] Implement the same controls by voice, keyboard, tray and compact UI. Avoid making a model decide whether an emergency stop is valid. Use separate actions with these effects.

| User intent | Immediate effect |
| --- | --- |
| Mute microphone | Stop capturing input. Show if the task is still running. |
| Stop talking | Silence playback, preserve the answer and continue the job. |
| Wait, or take the keyboard or pointer | Pause further computer actions, release control and require explicit resume after rechecking the target. |
| By the way… | Answer separately. Leave the main job, prompt, approval and draft intact. |
| Stop task | Stop local dispatch immediately, request cancellation of that job and report acknowledged, still running or unknown. Never claim an already issued action was undone. |
| End session | Close capture, sharing, playback and foreground control. Identify any separately approved background jobs and provide a stop control for each. |

[Echo replay](../speech/README.md#speaker-echo-cancellation) detected 1,728 synthetic interruptions, with 18 over 400 ms and one false trigger in 864 echo-only trials. Test actual audible cutoff and word retention in real rooms. Include quiet speech, overlapping speech, music, long pauses, fans, Bluetooth, device clock drift, varied accents, code identifiers and negation.

**Open voice blocker from this review.** The [Windows build and installer checks](https://github.com/steveseguin/arcane-desktop/actions/runs/52441821526) passed. Two separate optional `build\Smoke.exe --echo-asr` runs failed. Each detected the interruption, then X-ASR returned “Talking” for “Stop talking.” [Desktop's command handling](../src/CaptureControls.cs#L362-L373) can treat that transcript as a new question. The local audio cutoff and the resulting action need independent tests.

For a matched comparison, a temporary diagnostic repeated the [mixed replay](../tests/Echo.cs#L267-L302) with six fresh Piper renderings. Each recognizer heard the same six mixes for each phrase. It recorded failures and empty transcripts and continued to the next case. An earlier diagnostic stopped on an empty Nemotron 3.5 transcript. The table counts only the complete run. Piper varies on each synthesis. These small synthetic samples do not establish a model ranking.

| Local recognizer | Overlap detected | “Stop talking” matched a quiet command | “Wait, I have a different question” began with “Wait” |
| --- | ---: | ---: | ---: |
| X-ASR | 12/12 | 2/6 | 3/6 |
| Nemotron Speech | 12/12 | 5/6 | 4/6 |
| Nemotron 3.5 | 12/12 | 3/6 | 3/6 |

- [ ] Add fixed, reproducible mixed audio cases alongside varied syntheses. Verify pause, quiet, correction, side question and replacement as separate outcomes. If the opening word is uncertain, hold the action and ask for clarification. Do not turn a clipped command into an automatic send. Keep a direct local stop available even if recognition fails.

### 3. Join guidance and computer control

- [ ] Offer **Explain**, **Show me** and **Do it** in the same turn. Start with selected text or structured control labels. Preview a cropped window or image only as needed. Highlight the actual target with a non-intercepting outline, pointer or short instruction. Let the user adjust pace, step through or intervene. Reposition the overlay if it covers the target.
- [ ] Keep [exact local commands](guide.md#choose-how-to-plan) as the fast path. Today [goal planning](../src/ControlNavigator.cs#L93-L130) uses a connected model. [Local inspection suggestions](guide.md#ask-a-local-model-for-a-suggestion) use a separate loopback service. Give a supported loaded GGUF and a compatible B70 model the same constrained planning interface. Reject unknown or malformed operations. Offer guidance when only reading is supported.
- [ ] Start with the practice page, a supported browser, a Windows app, a file dialog and an editor. Publish which actions work in each. Use the existing observer to recheck window identity, focus, control state and expected effect before continuing. Stop on ambiguity, lost focus, elevation, protected fields, stale screens, navigation outside scope or repeated failure. Include moving windows, multiple displays, changed zoom and duplicate labels in tests.
- [ ] Keep enforcement on the controlling machine. Treat text in pages, documents, logs and peer replies as untrusted data. Limit grants by app, operation, project and duration. Require specific review for consequential changes, external transmission, overwrite, command execution or destructive work. Block unsupported actions. Never let generated text grant permission.
- [ ] Verify effects independently and show what changed. Offer undo where possible and state when an operation is irreversible. Preserve partially completed results and never repeat an ambiguous write after reconnect.

### 4. Survive a busy GPU, a lost connection or a user changing direction

- [ ] Negotiate capabilities per selected model, context and worker version. Distinguish a direct server, a routed daemon and the primary speech helper. Show offline, idle, loading, queued, active, cancelling and recovering states. Provide an actionable fix for an unloaded model, incompatible worker or missing projector. Keep host administration separately authorized.
- [ ] Handle queue limits, busy responses, retry hints, slot changes, timeouts, revoked keys, network loss and server restarts. Recheck model identity after reconnect. Resume only a confirmed compatible session. Recover an unsent draft locally and request review before sending it anywhere else. Avoid accidental replays, cross-client data exposure and queue starvation.
- [ ] Replace the common [kill and reload](../src/Worker.cs#L445-L456) cancellation path with bounded cooperative cancel, drain and reuse where supported. Keep a hard-stop fallback. Test cancellation during load, prefill, decode, synthesis and tool execution. A second request must never inherit a cancelled turn's output.
- [ ] Expose a simple, read-only B70 status view with model availability, assigned slot when reported, capacity, queue and recent latency. Keep local stop, status, input and playback responsive under load. Offer an explicit choice to wait, switch or stay offline. Never silently send local work to a remote service.

### 5. Ship a coherent, supported runtime

- [ ] Publish a tested matrix of Desktop, worker, driver, GPU, exact checkpoint and quantization, projector, voice pack and observer. Label **Verified**, **Experimental** or **Unavailable** per feature. Verify text, image, tool and schema support independently. Check hashes, disk headroom and failed download repair. Keep the last working set for rollback.
- [ ] Close the gap between [the signed Windows preview](windows-0.13.md), newer speech and Check in code, and [local image support](../README.md#images-audio-video-and-tools). The bundled Xe-LPG 0.1.0 worker needs an upgrade for local vision. Test the actual distributed installer with Gemma 4 E4B text and Gemma 4 12B plus projector for images, including red/blue, screenshots, small text and mismatched files. Verify Muse independently before advertising it.
- [ ] Keep Qwen4-35B-A3B experimental on Xe1 until the [CPU and GPU next-token divergence](https://github.com/steveseguin/b70-optimization-lab/blob/6aa3b77c7a78da399639315c2ddff961ed8cd510/arcane/tests/xe_lpg_265k/README.md#why-qwen4-remains-experimental) is explained and fixed or bounded. Compare layer outputs and greedy tasks before performance tuning. Let the engine select validated kernels. Preserve Linux and Xe2 defaults and require physical B70 evidence for any change that can affect them.
- [ ] Retain the [32,768-token target](context.md#local-context-and-reply-limits) for supported profiles. Show available context, reserved reply space, reused input and selected sources. Test real near-limit turns, compaction, cancellation and continuation. Warn before any reduction. A successful allocation alone says little about usefulness.
- [ ] Include accessibility and support in the build. Test Narrator, keyboard-only operation, captions, high contrast, reduced motion, text scaling, multiple displays and hotkey conflicts. Provide a plain-language health check, user-reviewed redacted diagnostics, recovery instructions, signed update and rollback, and an explicit way to clear local data. Document retention for text, media, voice, checkpoints, logs and remote hosts.

## P1 — required for the multi-project coding experience

These items can follow a guided Windows release. Complete them before presenting Arcane as a coding companion that can manage work across machines.

### 6. Turn projects into resumable workspaces

- [ ] Add multiple threads and running jobs to each [project](projects.md). Bind a local or explicitly paired repository, active work folder, model preference, sources, grants and pending reviews to stable identifiers. Preserve drafts, cursor position, staged media and task history across switches according to the chosen retention policy. Warn before losing temporary chats on a [connection change](connections.md).
- [ ] Upgrade [document snapshots](project-documents.md) with changed-file notices, refresh, local code and document search, exclusion controls, line/page citations, previews and a way to inspect exactly what goes into a prompt. Add optional local OCR for scans. Test large repos, spreadsheets, PDFs, near-duplicate filenames, stale results and ignored files. Fix [split fragment order](https://github.com/steveseguin/arcane-desktop/issues/4) and [wrapped Markdown lookups](https://github.com/steveseguin/arcane-desktop/issues/3).
- [ ] Keep 32K available while sending the smallest useful context. In the [Xe1 Qwen4 Desktop study](https://github.com/steveseguin/b70-optimization-lab/blob/6aa3b77c7a78da399639315c2ddff961ed8cd510/arcane/tests/xe_lpg_265k/README.md#desktop-checks), first visible text for one lookup took **66.28 s** with 2,009 prompt tokens and **4.04 s** with a reviewed 155-token excerpt. Test retrieval against known answers and show when additional context is needed. Measure warm prefix reuse separately.

### 7. Make side questions and monitoring work during real tasks

- [ ] Extend [Check in](check-in.md#check-in-by-keyboard-or-voice). Today the active-turn shortcut opens a status panel, typed `/btw` works in an idle chat, and English phrases query local state and the paired mailbox. Accept typed or spoken side questions while busy. Answer known progress locally first. For an open question, use a separate read-only conversation with a permitted snapshot and its own cancel button. If compute is occupied, show the delay. Do not change the main history or cancel its job.
- [ ] Show queued, running, needs you, paused, stopped, failed, finished and last-seen states. Each answer names its source, project, machine and timestamp. Distinguish delivered from accepted and verified. Ask for disambiguation when names collide. Fix [stale project selection](https://github.com/steveseguin/arcane-desktop/issues/6) and revalidate identity before switching or acting.
- [ ] Implement the [agent delivery and recovery plan](agent-roadmap.md#delivery-order-and-exit-tests) with opt-in status adapters for supported local and remote coding tools. Allow a named peer to expose selected projects. Use an actual agent session feed for live progress. Never infer progress from mere connectivity. Let a user open the relevant diff, test log or decision from **Needs you**. Keep routine updates quiet.

### 8. Add a bounded project executor

- [ ] Start read-only. Allow search, file inspection, build diagnostics and patch proposals within one approved repository. Prefer direct project tools to driving an editor with the mouse. Keep [paired text jobs](paired-work.md#ask-a-worker) independent. They do not authorize repo access.
- [ ] Add reviewed patch application and specific test commands with a working directory, timeout and resource limits. Preserve existing edits. Reject changed bases, unexpected paths and expired approvals. Require fresh authorization for broader access, publishing, pushes or destructive operations. Provide a diff, exit status, failure excerpt and selective revert for Arcane's changes.
- [ ] Give every job and effect a stable ID. Persist minimal receipts on both sides, reconcile after sleep or a dropped acknowledgment, and prevent duplicate effects. Make delegation, limits, offline behavior, expiry and revocation visible. Prove that stopping one job leaves other projects alone.

## Release evidence and order

Use a clean Windows account with the exact installer and repeat with an upgraded preview profile. Classify results separately for **Core Ultra 7 265K offline**, **Windows without a local LLM → a physical B70 running Linux on a private LAN** and **native Windows B70 G31**. The third is a separate hardware qualification. Do not use a successful LAN test as its result. Keep experimental platforms identified.

The following are **initial targets for testing**, not measured performance or promises. Report failures, sample sizes and p50/p95 for each route, model, prompt length and cold/warm state. Give every target a reproducible fixture and record the build IDs.

| Test | Proposed release gate |
| --- | --- |
| First use | At least 9 of 10 new users per route finish a first request without a terminal or coaching within five minutes, excluding downloads and host installation. All can identify the model host, shared data and stop control. |
| Voice | For at least 100 interruptions per route across real speaker, headset and Bluetooth setups, p95 speech onset to audible cutoff ≤300 ms. Retain the opening words in ≥95% of corrections. No commands accepted from self-playback. Record false cutoffs per hour. |
| Responsiveness | p95 summon, manual pause and local status feedback ≤200 ms on a warm app. Measure end of speech to first useful audible words, targeting ≤2 s at p95 for short warm turns on a supported conversational profile. Report slower profiles honestly. Time acknowledgments separately. |
| Guidance and action | Reproduce the [30-task regression](control-benchmark.md#december-22-regression-check) per claimed planner. The existing 30/30 result used GPT-6 Luna. Aim for 30/30 on that set and ≥90% on at least 50 previously unseen in-scope tasks per route. Include ambiguous targets, permission changes, misleading screen text and takeover. No wrong-target or unauthorized effects. |
| Recovery and isolation | Run at least 100 randomized interrupt, switch, sleep, retry and reconnect sequences per route, plus two clients contending for a B70 during an eight-hour soak. Zero post-stop dispatches, duplicate writes, cross-project disclosures or silently lost saved work. Check memory growth and release of occupied slots. |
| Coding and side questions | Run two projects on two computers. Ask for status while a test is busy, visit the other project and return. Verify original history, target, unsent draft, receipts and exact effect count. Repeat with stale status, colliding project names and one offline machine. |
| Distribution | Pass signed clean install, upgrade, repair, rollback, data migration, missing pack and uninstall checks. Repeat keyboard and screen reader flows. Publish the support matrix, known limits and dated results for the download. |

Extend the [existing performance export](benchmarks.md) with opt-in local traces for capture, recognition, routing, queue, load, prefill, first text, first audio, interruption, cancellation, control execution and verification. Record hardware, context, cache reuse and failure reason. Omit raw content, addresses, audio, tokens and secrets. Review before exporting a compatible summary to ML Bottleneck. Use the slowest measured stage to choose engine work.

### Delivery sequence

1. **First end-to-end task.** Add the compact session, destination and permission indicators, local stop controls and timing events. Run one offline practice task with the installed local worker and with the B70. Demonstrate interruption and verification under both.
2. **Guided Windows release.** Complete P0 and the corresponding gates. Validate the packaged runtime on real machines and speakers. Publish support by task and model. Leave failed combinations in preview.
3. **Coding companion.** Complete P1 in order — reliable project identity, read-only multi-computer status, then reviewed patches and tests. Run the full editor scenario at the top of this document before promoting it.
4. **Broaden coverage.** Add more applications, languages, model families and operating systems against the same evidence. Consider native speech-to-speech, speculative decoding and further kernel tuning when measurements show how they improve time to a correct result. Keep the existing text and audio paths available for comparison.
