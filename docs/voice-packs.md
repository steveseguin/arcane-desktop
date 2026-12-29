# Local reply voices on Windows

Open **Local services → Speech** and expand **Voice packs and Arcane speech server**. Install a pack, choose its voice from the list at the top, try **Preview**, then **Save settings**. Preview uses your speakers. Selecting a reply voice leaves the chat model and microphone recognizer alone.

| Pack | English voices | Download | Mono PCM |
| --- | --- | ---: | ---: |
| Piper LJ Speech | LJ Speech (US) | 64 MB | 22,050 Hz |
| Piper Joe | Joe (US) | 63 MB | 22,050 Hz |
| Kokoro 82M INT8 | Heart and Michael (US), Emma and George (UK) | 121 MB | 24,000 Hz |

Start with either Piper voice for fast conversation. Try Kokoro to compare accents and delivery. **Automatic** keeps the original order of preference, using the configured Arcane speech server when available, then Piper LJ Speech or a Windows voice. Choose Joe or a Kokoro voice explicitly. The quick setup button installs the standard Piper and Whisper packs only.

Each optional pack uses its own Python environment, which needs additional disk space. Install 64-bit Python with the Windows `py` launcher. The Windows check used Python 3.12. These packs require Python 3.11 or newer and the pinned Kokoro package requires a version below 3.15. Setup downloads packages from PyPI and checks SHA-256 for each downloaded model file. The local voices synthesize on the CPU. No microphone, cloud voice service or model API key is needed for synthesis.

To remove a voice pack, choose another voice, save, exit Desktop completely and remove just its folder under `%LOCALAPPDATA%\Arcane Desktop\Speech`. The folders are `piper`, `piper-joe` and `kokoro`.

## Streaming and interruptions

Voice sessions warm the selected local pack while you speak. The app starts playback on the first PCM block and allows one more block to wait in a bounded queue. Interrupting playback discards pending blocks. A worker that has finished rendering can stay loaded. An unfinished worker restarts on the next request so stale audio cannot leak into the next reply.

For local clients, get installed voice names from `GET /health` or `arcane_list_voices`. Pass the exact name, for example `Kokoro · Emma (UK)`, as the `voice` field of a [speech request](services.md). Read the returned sample rate for every stream. The selected pack determines it.

## Measurements

On December 29, 2026, we compared default ONNX Runtime thread scheduling with an eight-thread cap and a 1 ms spin interval on a Core Ultra 7 265K. The app applies this limit on machines reporting at least 16 logical CPUs. Smaller machines keep Piper's standard scheduling. Kokoro uses up to six threads.

| Warm median time to first PCM | Piper LJ Speech, original | Piper LJ Speech, tuned | Piper Joe, default runtime | Piper Joe, tuned |
| --- | ---: | ---: | ---: | ---: |
| 22 characters | 42 ms | 32 ms | 46 ms | 32 ms |
| 50 characters | 63 ms | 45 ms | 70 ms | 48 ms |
| 82 characters | 105 ms | 77 ms | 96 ms | 71 ms |

We alternated fresh processes in ABBA then BAAB order per voice. Each worker rendered four phrases once to warm up, then five measured times, with a 60 ms delay between phrases. This gives 20 timings per phrase and setting. Other CPU tests were running, and earlier back-to-back trials showed more variability. Timing starts when the local client submits the phrase and ends on receipt of the first PCM block. It excludes chat generation, model startup, the audio device and room acoustics.

In a separate check, the four Kokoro voices took 285–366 ms for the same short 22-character reply, using the median of three warm trials per voice. All five new voices produced the words “blue train” when transcribed by the local Cohere Nano pack. This checks intelligibility on one phrase. Compare the voices yourself for naturalness.

The tests below generate audio in memory without recording or playing sound. Install the two new packs before running `--voice-packs`. Install Piper LJ Speech as well to include `lj` in the timing command. The optional speech recognition check runs when Cohere Nano is installed.

```powershell
.\build.ps1 -Test
.\build\Smoke.exe --voice-packs
py -3 -I tests\voice_latency.py lj joe heart michael emma george
```

The timing command measures the current worker. It prints startup, warm time to first audio and real-time factor (synthesis time divided by audio duration). Use the same phrase lengths, system load and model versions when comparing machines.

## Sources and licenses

- [Piper Joe model card](https://huggingface.co/rhasspy/piper-voices/blob/787e2bde51f316fdd6727dbe37b765f37c766413/en/en_US/joe/medium/MODEL_CARD) identifies the [Open Home Foundation voice dataset](https://github.com/OHF-Voice/voice-datasets) as CC0. The [Piper runtime](https://pypi.org/project/piper-tts/1.9.1/) is GPL-3.0-or-later.
- The [Kokoro model](https://huggingface.co/hexgrad/Kokoro-82M) and [voices](https://huggingface.co/hexgrad/Kokoro-82M/blob/main/VOICES.md) are Apache-2.0. Desktop downloads the [INT8 ONNX conversion and voice data](https://github.com/thewh1teagle/kokoro-onnx/releases/tag/model-files-v1.0). The [kokoro-onnx package](https://pypi.org/project/kokoro-onnx/0.7.0/) lists its runtime as MIT and its eSpeak NG and phonemizer dependencies as GPL-3.0.
