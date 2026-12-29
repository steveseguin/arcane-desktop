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
- Headset mode requests interruption after 160 ms of continuous above-threshold input. A synthetic interruption reached the detector callback in 160–172 ms. Actual sound cutoff depends on Windows and the output device. No physical microphone, headset or echo cancellation was tested.

## Testing and implementation

The optional `--streaming-asr` test in [StreamingAsr.cs](../tests/StreamingAsr.cs) uses an installed US English Windows voice and the installed live packs. It replays PCM in real time without using microphone or speaker devices. Pass an engine path and a GGUF path after the flag to also exercise a 32K chat turn with Piper. It checks selection, partial and final words, interruption, reset, cancellation and idle cleanup. It also replays seven English control phrases per live pack, including requests for progress, project switching, mute and ending a conversation. The test checks which commands Desktop would handle locally. It does not send them to a peer. Regular tests cover pause timing and the headset state machine without downloading models.

One length-prefixed pipe session owns the worker for a whole turn. A one-byte `B` starts fresh decoder state, even-length frames contain 16 kHz mono PCM16 little-endian samples, and a one-byte `F` flushes the final result. An empty request loads the model. Each response ends with a zero-length frame. Capture queues up to five seconds of frames during startup. If decoding falls behind, the turn fails without submitting a partial transcript.

This is a speech-to-text, chat and speech synthesis pipeline. It does not preserve voice intonation across the chat model. Stopping generation can require a model reload. Use headphones when interrupting replies.
