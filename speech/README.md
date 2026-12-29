# Live speech on Windows

[Choose a microphone model and enable interruptions](../docs/services.md#live-microphone-models) in Desktop. The speech recognizer runs on the CPU and sends one completed text turn to the selected chat model. Partial words stay on the PC. The reply voice can start on an opening clause while the answer is still being written.

## Measurements on the Core Ultra 7 265K

These are small local replay tests from December 28, 2026. The PC used Windows x64, Python 3.12, sherpa-onnx 2.0.4 and the Intel Xe-LPG integrated GPU for chat.

| Recognizer | First partial, audio time | Processing time per second of audio | End of speech to final text | End of speech to first reply PCM |
| --- | ---: | ---: | ---: | ---: |
| X-ASR | 760 ms | 101 ms | 432 ms | 892 ms |
| Nemotron Speech | 560 ms | 262 ms | 476 ms | 735 ms |
| Nemotron 3.5 | 640 ms | 254 ms | 475 ms | 913 ms |

- The table predates a follow-up fix for X-ASR. The decoder sometimes stopped at “Switch to Orch” and “List project”. It now receives 560 ms of silent samples at the end of each utterance, up from 240 ms. This happens offline after the pause detector fires. For “Switch to Orchard” the additional decoding took about 34 ms on this PC and returned the full project name. Project switching still requires an exact, unique match.
- The first two columns are medians from six short English Windows speech synthesis clips. First partial measures the audio consumed from the first voiced frame until any text appeared. An initial subword can change. Processing time includes model inference, pipe transfers and flushing a warm worker with no pacing delays. Loading a new worker took about 1.4–2.4 seconds on this PC.
- All three matched the six English phrases after normalizing punctuation and case. These clips include a one-word interruption. They do not estimate word error rates for real conversations. Model sample recordings in other languages showed errors, including incorrect words in mixed Chinese and English speech and language confusion in Japanese.
- The last two columns use a separate paced replay of the Toronto, fox and solar panel questions in both model orders. They show medians across six turns per recognizer. The timer starts at the end of the last voiced 40 ms frame and includes the silence required to end the turn. The harness fed the final transcript through the Arcane worker protocol with Qwen2.5 0.5B Instruct Q8_0, greedy decoding, 32K context, FP16 KV and Piper LJ Speech. It measured the first PCM block of the opening phrase. Total times ranged from 618 to 1,249 ms. These measurements exclude physical microphone and speaker delays, UI scheduling and model loading. Larger chat models can take much longer.
- The 160 ms Nemotron 3.5 export used about half the processing time of the 80 ms export (254 vs 482 ms per second) and retained the six English transcripts. X-ASR uses two threads to leave room for other work. Both Nemotron packs use four.
- Headset mode requests interruption after 160 ms of continuous above-threshold input. A synthetic interruption reached the detector callback in 160–172 ms. Actual sound cutoff depends on Windows and the output device. Those headset timing tests used simulated microphone input with echo cancellation off.

## Cohere Transcribe 2

For local accuracy, start with [Transcribe 2](../docs/services.md#cohere-transcribe-2). Nano is a good option for frequent voice turns. Both take a complete utterance and return a transcript after the pause detector fires. Use a streaming pack for partial text. Desktop runs the community quantized ONNX conversions on the CPU, independently of the GPU running the chat model.

On December 29, 2026, we compared the Windows recording workers on the Core Ultra 7 265K using 73 [LibriSpeech](https://www.openslr.org/12/) recordings with 1,537 reference words. Each worker received identical FLAC data. The sample comprised the first clip in archive order for each of 40 test-clean speakers and 33 test-other speakers, totaling 571 seconds. The table shows word error rate (lower is better) and median time to process an already recorded clip with the model loaded.

| Installed pack | Clean | Other | Combined | Warm median |
| --- | ---: | ---: | ---: | ---: |
| Cohere Transcribe 2, 2B | 17/781 | 19/756 | 2.34% | 507 ms |
| Cohere Transcribe 2 Nano, 450M | 17/781 | 24/756 | 2.67% | 164 ms |
| Whisper Small | 44/781 | 47/756 | 5.92% | 2,280 ms |

These are small read-speech samples. The five-word difference between the Cohere packs could change with a different sample. Whisper used the default recording path with automatic language detection and beam size two. Cohere used English. We lowercased text, normalized Unicode and curly apostrophes, split on punctuation except internal apostrophes, and summed word edit distances. Times include local decoding and the worker pipe. They exclude recording, endpoint detection, model loading, chat and speech synthesis. Cold loads took about eight seconds for 2B and 1.5 seconds for Nano. Other background tests were running. [Cohere's published benchmarks](https://docs.cohere.com/docs/transcribe) use different models and evaluation sets.

We also checked for nonempty text on two [FLEURS recordings per language](https://huggingface.co/CohereLabs/cohere-transcribe-2.0/tree/main/tests) in all 14 languages. This checks execution only. Review names, commands and transcripts carefully. Very short sounds, noise and cross-talk can still cause errors.

To repeat the Windows checks, install the packs in **Local services → Speech**, then run the commands below. The optional accuracy check reads the original OpenSLR 12 archives in place. Use `--pack cohere-transcribe-2.0-nano` to check a single pack. The replay uses synthetic speech without opening the microphone or playing audio.

```powershell
.\build.ps1 -Test
.\build\Smoke.exe --cohere
py -3 -I tests\cohere_wer.py C:\data\test-clean.tar.gz C:\data\test-other.tar.gz
```

## Spoken response time on Windows

On December 29, 2026, we tested the full local pipeline on the same Core Ultra 7 265K. Qwen2.5 0.5B Q8_0 ran on Xe-LPG at 32,768 context with the optional short prompt, a 128-token reply limit and Piper LJ Speech. The microphone and speakers were simulated. The timer starts at the last voiced 40 ms buffer. It includes the pause detector, transcription, chat and synthesis up to the first nonempty block of audio.

| Recognizer | Previous median | Tuned median | Tuned range |
| --- | ---: | ---: | ---: |
| Cohere Transcribe 2 | 1,078 ms | 660 ms | 615–1,358 ms |
| Cohere Transcribe 2 Nano | 901 ms | 659 ms | 634–2,092 ms |

Each row uses three questions about solar panels, variables and autumn leaves. We ran the original, tuned, tuned and original binaries in fresh processes with a warm engine and voices, for six samples per configuration. The final words agreed throughout. Concurrent CPU tests caused load variation. These short runs do not establish a latency guarantee.

For short Cohere turns Desktop begins one hidden decode at 120 ms of quiet. It pads the input to the expected endpoint, keeps listening and drops the result if speech resumes, the decoder fails or the mic picks up a louder sound. A local action or an interruption requires a full recording. The first group of reply words is shorter, with a check for trailing words such as “the” and “of”. Generation and playback can still be cancelled.

In a separate voice comparison with Cohere 2B, the median time to first audio was 648 ms with Piper LJ, 727 ms with Piper Joe and 916 ms with Kokoro Heart. We measured the three questions in both voice orders, six turns per voice. None starved the simulated output queue. The physical speaker test on this PC triggered an interruption, and the room level changed by only about 0.1 dB during playback. We could not confirm acoustic echo suppression on that route.

For [overlapping speech](#reproduce-the-tests), run `--cohere-echo` with one or more saved synthetic fixtures. With two sets of 78 requests, 2B recognized 152 and held four for repetition. Nano recognized 147 and held nine. Neither missed an interruption or routed a request incorrectly on these mixes. Each model also held 27 of 30 distractors and returned three non-command transcripts, with no false local actions. The results cover synthetic English examples only.

## Testing and implementation

To investigate slow replies on Windows, load an engine and a local model with the [three-question voice profile](../tests/StreamingAsr.cs). Install Piper and your preferred microphone pack first. From the repository root after a test build, run the following with your engine and model paths.

```powershell
.\build\Smoke.exe --voice-profile 'C:\Arcane\arcane.exe' 'C:\Models\chat.gguf' nemotron
```

Replace `nemotron` with `xasr`, `nemotron35`, `cohere-transcribe-2.0` or `cohere-transcribe-2.0-nano` to try another installed pack. Desktop verifies 32,768 context tokens, uses a 128-token reply limit and starts a blank chat for each synthetic question. The GPU worker and speech packs stay loaded. A blank chat can still benefit from prompt caching. Each run uses a temporary profile without a microphone, speaker or external chat service.

Run the same command with `--voice-profile-short` to compare the optional short voice prompt. Use separate processes in both orders. Keep the microphone model, language, questions and engine fixed. A truncated answer fails the check, even if an earlier phrase already produced audio. Append a supported Desktop reply limit such as `512` after the recognizer name to repeat at a larger budget. Report that run separately. You can follow the limit with an installed voice name, such as `128 'Kokoro · Heart (US)'`. [Compare the optional local voices](../docs/voice-packs.md).

Compare `last_voice_to_first_pcm_ms` from the paced input with the [in-app timing](../docs/services.md#check-voice-response-time). The estimated audio gaps measure starvation of an ideal continuous output queue fed with PCM as it becomes available. The test sink has no physical output buffer or backpressure. Listen on real hardware before drawing conclusions about pauses, interruption or speech quality.

The optional `--streaming-asr` test in [StreamingAsr.cs](../tests/StreamingAsr.cs) uses an installed US English Windows voice and the installed live packs. It replays PCM in real time without using microphone or speaker devices. Pass an engine path and a GGUF path after the flag to also exercise a 32K chat turn with Piper. It checks selection, partial and final words, interruption, reset, cancellation and idle cleanup. It also replays seven English control phrases per live pack, including requests for progress, project switching, mute and ending a conversation. The test checks which commands Desktop would handle locally. It does not send them to a peer. Regular tests cover pause timing and the headset state machine without downloading models.

One length-prefixed pipe session owns the streaming worker for a whole turn. A one-byte `B` starts fresh decoder state and even-length frames contain 16 kHz mono PCM16 little-endian samples. A one-byte `F` flushes an ordinary final result. An `I` flushes an interruption. For interrupted clips up to two seconds, X-ASR processes 1,120 ms of zero samples offline to allow a late subword to finish. The normal X-ASR flush remains 560 ms. Neither flush waits for additional microphone audio. An empty request loads the model. Each response ends with a zero-length frame. Capture queues up to five seconds of frames during startup. If decoding falls behind, the turn fails without submitting a partial transcript.

This is a speech-to-text, chat and speech synthesis pipeline. It does not preserve voice intonation across the chat model. Stopping generation can require a model reload. For use with speakers, enable echo cancellation before you start.

## Speaker echo cancellation

Choose **Voice → Test speakers and mic** at normal volume. Stay quiet. The test plays a short phrase and reports the microphone level reduction and any interruption. Run it again after changing devices, speaker volume or placement. A quiet or muted microphone cannot confirm whether cancellation works. The test uses no transcription or chat. Audio stays in memory.

For local speech, enable **Speak to interrupt** and leave **Echo cancellation for speakers** checked. In paired Live chat, check **Echo cancellation** before **Voice chat**. Turning this off restores the original microphone path for headphones. If a requested processor fails to load, the session stops. Dictation, file imports and ordinary turn-taking keep their existing behavior.

### Processing

Desktop uses the [WebRTC audio processing module](https://webrtc.googlesource.com/src/+/refs/heads/main/api/audio/audio_processing.h) on Windows x64. [The native adapter](duplex.cpp) enables AEC3, high-pass filtering, noise suppression, adaptive digital gain with an 18 dB ceiling and voice detection. It does not adjust the Windows device volume.

- [Speaker](../src/Speaker.cs) supplies only PCM submitted to Arcane's output device. Resetting playback discards the unplayed reference. Other applications and voices in the same room are outside this reference.
- [DuplexAudio](../src/DuplexAudio.cs) converts the render queue to mono 16 kHz, aligns it to capture time and runs the processor in 10 ms blocks. A residual check compares voice candidates with up to 400 ms of recent playback. During an interruption the streaming recognizer can use up to 800 ms of cleaned audio preceding detection. The processor stays alive for the conversation, including spoken progress checks.
- [Microphone](../src/Microphone.cs) normally requires three voice-positive buffers out of the last four. After 350 ms of active playback, two consecutive 40 ms speech buffers can suffice when one is loud. Cancelling playback and replacing a live request are separate decisions.
- The [build helper](../tools/duplex.ps1) checks the pinned [WebRTC x64 archive](https://github.com/crow-misia/libwebrtc-bin/releases/tag/153.8010.1.0) and builds the DLL with MSVC. At first use, Desktop extracts the embedded processor and its redistribution notices under `%LOCALAPPDATA%\Arcane Desktop\Speech\WebRTC\<digest>`. No runtime SDK download is needed.

### Reproduce the tests

Build with `.\build.ps1 -Test`. Generating the optional replays needs an installed US English Windows voice. The tests do not open microphone or speaker devices.

| Command | Scope |
| --- | --- |
| `build\Smoke.exe --echo` | Delayed and reflected playback, simultaneous speech, noise, gain, and interruption before a reply starts |
| `build\Smoke.exe --echo-asr` | Raw recognition with installed live packs and Piper when available, before the short interruption check |
| `build\Smoke.exe --echo-commands` | Six fresh Piper replies mixed with “Stop talking” and a new question per installed live recognizer. Reports correct stops, repeats and questions separately. Requires Piper. |
| `build\Smoke.exe --echo-stress` | Generate 36 variations of one Piper phrase and mix two interruption phrases at six delays. Report counts without transcribing. |
| `build\Smoke.exe --echo-create build\room.bin` | Save thirteen synthesized interruptions and six Piper replies in a new local file. Keeps both input streams so later runs can retest the echo processor. Existing files are never replaced. |
| `build\Smoke.exe --echo-create-distractors build\quotes.bin` | Save ten negations, quotations and similar phrases alongside three Piper replies that mention local commands. |
| `build\Smoke.exe --echo-replay build\room.bin` | Replay a saved fixture against each installed live recognizer. Requires the echo-enabled build. Reports the input digest and outcomes for the fixture type. |

### Check for unintended voice commands

Each phrase should avoid triggering a local control. The test fails if a phrase becomes a control or the detector misses an interruption. It also checks playback alone. A **chat** result means a transcript would have gone to chat. Check its wording separately. A **repeat** means the phrase stayed local. The test never sends chat or performs an action.

```powershell
build\Smoke.exe --echo-create-distractors build\quotes.bin
build\Smoke.exe --echo-replay build\quotes.bin > build\quotes-before.log
# Rebuild and use the same saved audio with all three recognizers.
build\Smoke.exe --echo-replay build\quotes.bin > build\quotes-after.log
node tools\voice-score.cjs build\quotes-before.log build\quotes-after.log
```

The scorer checks the audio digest and all 90 outcomes. It lists changes in routing by phrase and render without copying the recognizer output. Any false control or missed interruption in the second run fails the comparison, even when the total improves.

**Windows replay results, December 29, 2026.** X-ASR previously lost the first word of “Don't pause” and accepted “Pause” once. With the [short interruption check](#when-arcane-asks-you-to-repeat), Desktop held that exact case for repetition. The other 89 outcomes on the saved audio stayed the same. A second set of three Piper replies with the same ten phrases preserved all 90 outcomes.

| Synthetic mix | Chat | Repeat | Missed interruption | False control |
| --- | ---: | ---: | ---: | ---: |
| Original | 9 | 81 | 0 | 0 |
| Second set | 10 | 80 | 0 | 0 |

Both sets use the same synthesized near-end voice. Physical speakers, microphones and additional voices still need testing before release. The detector can mute playback as soon as it hears speech.

### Compare requested commands

To check the 90% interruption goal on Windows, save the output of the stock and candidate builds running `--echo-replay` on the **same file**. The [comparison tool](../tools/voice-score.cjs) reads both Windows PowerShell and UTF-8 logs. For example, with all three speech packs installed, use the following commands before and after a rebuild.

```powershell
build\Smoke.exe --echo-create build\room.bin
build\Smoke.exe --echo-replay build\room.bin > build\before.log
# Rebuild with the candidate, keeping the same audio and recognizer packs.
build\Smoke.exe --echo-replay build\room.bin > build\after.log
node tools\voice-score.cjs build\before.log build\after.log
```

The report pairs each phrase, recognizer and rendering. It shows recovered cases and any previously successful cases that were lost. A pass requires at least **211 of 234** correct routes, zero misses or wrong routes, no drop in any recognizer's total and no previously successful stop or pause turning into a failure. Exit code 1 means the candidate missed a goal. Exit code 2 means the logs cannot be compared. Both logs must include all 13 phrases, six playback controls and X-ASR plus both Nemotron packs. Older logs with unnumbered misses require a new run.

Repeat the comparison on a separately generated fixture that was left out of tuning. The score measures routing on those mixes. A passing score still needs review for words leaked from playback, changes in recognizer latency and performance on varied voices, devices and rooms. The tool reads existing logs only and never changes the app.

On December 29 the revised short-interruption path improved the original mix from 170 to 174 correct routes out of 234 and the independent mix from 174 to 180. All ten recoveries were “Pause” or “Please pause” on X-ASR, with no lost successes, wrong routes or missed interruptions. Both sets remain below 211. On twelve short “Pause” mixes, warm X-ASR finalization took 136.6 ms median with the longer interruption flush versus 53.5 ms normally under concurrent load. Uninterrupted turns retain the shorter flush.

For requested commands, **a held phrase did not succeed.** The replay itself permits a repeat and uses keywords to check replacement questions and corrections. No chat request or project switch actually runs. Compare the distractor logs in a separate invocation before adopting a higher score.

### Earlier room and stress tests

On the Core Ultra 7 265K on December 28, 2026, the fixed [synthetic room suite](../tests/Echo.cs) measured at least 32.7 dB of playback reduction after the first second, no false triggers in 32 echo-only cases and a maximum of 320 ms to detect speech in 64 overlap cases. Processing averaged about 0.16 ms per 40 ms buffer. Across 128 randomized pairs there were no missed or false triggers, and nine interruptions took more than 400 ms.

Four additional Piper stress runs produced one false trigger in 864 echo-only replays. All 1,728 interruptions registered, with 18 taking more than 400 ms. These are detector decisions on synthetic audio. They do not measure audible cutoff, physical rooms, device clock drift or general recognition accuracy. In that run's final mixed replay all three recognizers understood “Stop talking”. Nemotron Speech captured “Wait, I have a different question” in full. X-ASR substituted “Great” for “Wait” and Nemotron 3.5 omitted that opening word. A [subsequent six-mix comparison](../docs/production-roadmap.md#2-make-conversation-and-interruption-trustworthy) found that all three recognizers can miss “Stop” during overlap. For sensitive work, use **Dictate** and review the transcript before sending.

### When Arcane asks you to repeat

Current Windows source guards the final transcript of an interruption in local, server and paired chat, including spoken status updates. Exact local controls such as “Wait” and “Stop talking” still work. If an interruption sounds like a clipped command or has three words or fewer in a space-delimited language, Arcane can ask you to repeat it after playback stops. The held text stays local and leaves the original job running. This can include legitimate short questions. Say the short phrase again once the reply is quiet.

On short interruptions from the streaming packs, Arcane checks a one-word “Pause” for two distinct bursts of speech. A gap between them can indicate a lost first word, as in “Don't pause.” In that case Arcane asks you to repeat. This check can reject a genuine pause, and speech detection may already have silenced the reply.

An unclear beginning before a project command can also cause a repeat. For example, the recognizer sometimes returned “I switch to Orchard” while the synthetic voice was saying “Please switch to Orchard.” Arcane holds that overlap locally to avoid sending a possible project name to chat or switching projects on a guess. After the reply is quiet, use “Switch to Orchard” or open **Check in** and choose the project.

This check uses speech detection and text patterns. It cannot recover missing words or detect every error. With echo cancellation off, the check also applies when interrupting while the model is thinking. The raw replay can still fail on a newly synthesized reply. The command test counts requests to repeat separately from recognized commands and fails if a test stop gets through as an ordinary request.
