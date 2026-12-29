# Arcane Live on Windows

December 29, 2026 · Windows source preview · [Release criteria](production-roadmap.md) · [Signed build and limits](windows-0.13.md)

The pictures here are from the WPF test build. The [interactive concept](live-companion.html) shows a longer-term design. Build from source for the new controls. The signed download has its own feature list.

![First run showing the choices to run on this PC or connect to a B70](windows-live-home.png)

## Try a session

1. **Choose where the model runs.** Open a compatible GGUF on this PC or connect to the native Arcane server on your B70. Confirm the selected model and destination. The server receives the chat and the materials you submit. Remote model access alone grants no control over either computer.
2. **Try a live turn.** Choose a [streaming recognizer](services.md#live-microphone-models) for partial text or [Cohere Transcribe 2](services.md#cohere-transcribe-2) for a transcript after each pause. For Cohere, choose the spoken language and save settings. For more detail, open **Advanced** first. Select **Voice**, try **Test speakers and mic**, then turn on **Speak to interrupt**. With speakers, keep echo cancellation enabled. Select **Start listening** when ready to send a question at each pause.
3. **Stay in your editor.** Choose **Float**. **Mute mic** discards unfinished input. **Silence** mutes an answer while its text continues. **Skip reply** ends the foreground reply. **Stop voice chat** ends the session. [Shortcuts, timing and stopping](services.md#voice-beside-your-work) cover Windows session changes and the optional global stop shortcut.
4. **Check on a different project.** Use **Check in** or Ctrl+Shift+B. Try `/btw Orchard` with a saved project name, or choose **Needs you**. Say “What’s running on Studio?” to check a paired computer by name. “Return to the previous project” works while idle. Ambiguous or replaced projects require a fresh selection. Switching while idle and sending a reviewed request are separate actions. [Paired work](paired-work.md) reports activity known to this computer. A check-in cannot inspect arbitrary remote coding sessions.
5. **Try one reviewed action.** In [Navigate with Cylon](guide.md#navigate-with-cylon), use **Plan locally** for supported commands. A loaded local chat model can suggest one step from a preview of eligible labels. Review the proposed action before running it. Continuous model-directed goals still require a compatible connection. A repository patch and test executor is future work.

![Floating voice panel with microphone paused and controls to resume or stop](windows-live-muted.png)

## What we measured

This PC used the Core Ultra 7 265K integrated GPU, the Windows Xe-LPG vision worker, one loaded model at a time and a worker-confirmed 32,768-token context. Short prompts exercise the allocation. They do not measure the cost of filling it. All profiles used locally generated test inputs.

### How soon did reply audio arrive?

The [three-question replay](../speech/README.md#testing-and-implementation) used Windows English speech synthesis as input, Nemotron Speech for recognition and Piper for output. The timer starts at the last voiced frame and stops at the first generated PCM block. It includes pause detection and excludes speaker hardware and model loading. These small samples describe responsiveness. They do not rank the quality of the answers.

| Chat model | Setting and sample | Time to first generated audio |
| --- | --- | --- |
| Qwen2.5 0.5B Instruct Q8_0 | Standard prompt, three questions, 128 reply tokens | 0.80–0.85 s |
| Gemma 4 E4B Q8_0 | Standard prompt, six questions across two runs | 2.92 s median |
| Gemma 4 E4B Q8_0 | Short voice prompt, six questions across two runs | 2.54 s median |
| Gemma 4 12B Q8_0 | Standard prompt, three questions, 512 reply tokens | 7.05–7.59 s |
| Gemma 4 12B Q8_0 | Short voice prompt, three questions, 128 reply tokens | 6.46–7.11 s |

**What helped on E4B.** The default, short prompt and short prompt with smaller speech chunks ran in one order and then the reverse, each in a fresh process with the same three questions. The short prompt saved about 380 ms at the median. It changes wording, so [try it per session](services.md#check-voice-response-time). The more aggressive chunk split reached 2.24 s but sometimes left one word in a separate chunk or split a phrase after “because of”. We kept the existing speech boundaries.

**Why 12B needs separate attention.** The original prompt reached the 128-token reply limit on the first question. Repeating at 512 completed all three. The short prompt completed all three at 128. Compare settings at matched budgets before attributing a speed change to the prompt. In the 512-token run, the largest estimated gap between available audio blocks was 6.4 seconds, despite a fast first synthesis. The replay models an ideal output queue. Device playback and speech quality still need testing. Try E4B for a conversation on this GPU and compare 12B for images.

### Which checks passed?

- **Voice response time.** On the Core Ultra 7 265K with a small Xe1 chat model and warm Piper, both Cohere sizes reached about 660 ms median to the first reply audio in paced tests. [Read the measurements](../speech/README.md#spoken-response-time-on-windows) for trial counts, slower cases and the inconclusive physical speaker check.

- **Local chat and images.** Gemma E4B returned the expected answer to an arithmetic question. Gemma 12B and Muse Glimmer 1.5 INT4 Q4_K each identified a generated red image and then a blue one. Loading Muse and completing both turns took about four minutes. An image smoke test alone does not establish useful live vision speed. Qwen4-35B-A3B remains experimental on Xe1 pending [token divergence analysis](https://github.com/steveseguin/b70-optimization-lab/tree/41fd5a6b8632730b2e356f213fabcead81923d83/arcane/tests/xe_lpg_265k).
- **Interruption.** Across two synthetic runs, three recognizers and six Piper mixes per run, the command check counted 35 of 36 “Stop talking” attempts as stops. The remaining one was held for repetition. None became a new request. The separate raw recognition test still sometimes lost “Stop”. The guard can ask for a repeat on a genuine short question. Physical double-talk and room tests remain open.
- **Repeatable interruptions.** The [saved speech replay](../speech/README.md#reproduce-the-tests) mixed 13 phrases with six Piper replies for three recognizers. All 234 interruptions were detected. Initially 170 routed correctly, 62 required repetition and two project commands would have gone to chat. With the updated guard on the same inputs, 170 routed correctly and 64 required repetition. None took a wrong route. Recognition remains uneven. “Pause” and “Switch to Orchard” each worked 2/18 times. “Please pause” worked 14/18 times and “Please switch to Orchard” worked 11/18 times. “Stop listening” and “How’s it going?” both worked 18/18 times. These are synthetic results on one fixture.
- **Follow-up on December 29.** A single-pass filter candidate improved the first mix from 170 to 201 correct routes out of 234, but it lost six previously correct cases including three stop or pause commands. A separate experiment repeated recognition only for held phrases and accepted only exact local stop, pause, end, project list and attention commands. On a second mix it improved 174 to 193 out of 234 with no lost cases. Retrying took a median of 261 ms to 855 ms depending on the recognizer under concurrent test load. Neither experiment is enabled. [The accidental-command test](../speech/README.md#check-for-unintended-voice-commands) found one false pause in the original recognizer path. The revised short-utterance check held that clipped negation for a repeat. Neither of the two 90-case synthetic runs triggered an unintended command.
- **Echo processing.** A candidate improved exact stop recognition on one replay set. On a separate set of 36 renderings across six delays, echo-only triggers rose from 0/216 to 2/216 and incorrect interruptions from 0/432 to 4/432. Both settings had three cuts over 400 ms. We rejected the candidate and kept the existing WebRTC settings.
- **B70.** The [lab server and daemon](https://github.com/steveseguin/b70-optimization-lab/tree/41fd5a6b8632730b2e356f213fabcead81923d83) ran on loopback with simulated inference. Removing the selected slot prevented a second generation from reaching the remaining model. On the updated checkout, 80 warm named health checks took 1.23 ms median and 23.34 ms p95. This is local HTTP overhead. A real LAN adds another round trip. A slot can still change between the check and generation. Legacy servers can expose less identity information.
- **Local controls.** On one synthetic checkbox, the loaded planner took 309 ms with Qwen2.5 0.5B, 400 ms with Qwen3 0.6B, 2.93 s with Gemma E4B and 8.94 s with Gemma 12B. These were single suggestions with no action executed. The existing reviewed task benchmark still needs a run for each local model.
- **Recovery.** The Windows build with two real worker models passed 1,004 checks, including an isolated install, reinstall and removal. Simulated Windows notifications tested lock, disconnect, sign-out, suspend and unlock. Muted capture stayed off after return. Tests covered stale transcripts, cancelled replies, changed projects and paired work continuing during a typed check-in.

## Before recommending a release

1. Measure audible cutoff, missed words, first audible answer and false starts on physical speakers, wired headsets and Bluetooth. Include quiet speech, genuine double-talk, device changes and a real lock and resume.
2. Exercise a real B70 over the private LAN under contention. Check identity, reconnect, session loss, slot changes, cancellation and simultaneous work from two clients.
3. Complete the reviewed control benchmark, multi-project interruption tests, offline installation and signed upgrade and rollback checks in the [Windows roadmap](production-roadmap.md#release-evidence-and-order). Preserve the Linux and Xe2 engine paths.
