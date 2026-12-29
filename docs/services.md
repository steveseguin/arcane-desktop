# Local services in Arcane Desktop

Open **Advanced → Local services** in the sidebar. In the older 0.4.0 preview, **Local services** appears directly in the sidebar.

## Voice chat

Open **… → Voice settings** or **Advanced → Local services → Speech**. Choose **Microphone recognition** and click **Save settings**. **Set up Whisper and Piper** offers the missing Whisper Small, Whisper Tiny English and Piper packs. To install just one or configure an Arcane speech endpoint, expand **Voice packs and Arcane speech server**. [TinyASR has a separate setup](../speech/tinyasr/). You can keep using Windows voices and leave the browser API off. See [pack requirements](#speech) before installing. Choose a model and click **Voice** in regular chat.

- **Dictate** inserts words at the cursor or replaces your selection. Nothing is sent until you press **Send**. A draft with text opens directly in dictation mode. Without a microphone, **Open recording** adds a local transcript using the selected Cohere model or Whisper Small.
- **Start listening** turns on the default microphone. Live models display partial text and send the final transcript after 400 ms of quiet, or 560 ms for short questions. Live dictation waits 800 ms. Whisper and TinyASR use 700–1,100 ms and can show previews. Each turn lasts up to 45 seconds. Listening stops after 15 quiet seconds.
- **Camera → Take photo → Ask by voice** lets you review a still before starting. The first spoken question includes the photo. Follow-ups include the earlier conversation, including images.
- Desktop keeps microphone audio on this PC. A connected server receives the transcript, conversation and any attached photos. By default the microphone closes for replies. **Skip reply** (**Skip to listening** in earlier previews) works as soon as Arcane starts thinking, including before you hear the first word. **Stop voice chat**, **Esc**, minimizing or closing the window ends the session.
- Open **Voice → Test speakers and mic** and stay quiet before and during the test sentence. Desktop samples the room for 800 ms before playback and compares the levels with echo cancellation on. The result shows the default Windows input and output. It saves no audio and sends nothing. If an interruption happens before the phrase, check for nearby sound. If the level barely changes, check the Windows input and output devices and that you can hear the sentence. A “very little” result can mean the mic is muted or the device already suppresses echo. If the mic interrupts during audible playback, lower the volume or move the mic. You can leave **Speak to interrupt** off and use **Skip reply**.
- Choose **Speak to interrupt** and leave **Echo cancellation for speakers** checked. The mic stays on while the model thinks and speaks. Desktop uses its own playback to reduce echo, suppress background noise and adjust gain locally. Sound from other apps or other people can still trigger a message. With headphones, uncheck echo cancellation for the original volume detector. If the echo option is missing, use headphones for interruption. The interrupt choice resets when you reopen Voice.
- Talking over a reply mutes its audio. After recognition, a new question replaces the live reply. “Stop talking” silences speech while generation continues. “Stop listening” ends voice mode. A [progress question](check-in.md) stays local and leaves the original task running. The 15-second quiet timeout for a follow-up starts after playback ends.
- **Whisper Small · Detect language** is the default. **Whisper · Faster English chat** skips language detection for conversation. Optionally install [Whisper Tiny English](https://huggingface.co/Systran/faster-whisper-tiny.en/tree/0d3d19a32d3338f10357c0889762bd8d64bbdeba) after Whisper Small. The 78 MB add-on uses the existing Python environment and trades some accuracy for speed. Both Whisper choices use Small for dictation.
- **TinyASR · English chat and dictation** uses a separate local Windows CPU worker. It also covers microphone input in visual guidance, agent chat and control dialogs. It needs neither Whisper nor Python. When TinyASR is selected, imported recordings still use Whisper Small. Changing the microphone choice leaves the reply voice alone.
- Desktop loads speech models when you start listening. Live packs stream 40 ms frames to a local decoder and keep up to 400 ms of audio leading into speech, or 800 ms of cleaned audio for an interruption with echo cancellation. Whisper and TinyASR keep up to half a second of quieter sound at the start and can reuse a preview if you finish speaking at that pause. The app asks for short replies and turns off automatic reasoning where supported. It starts playback at a short phrase boundary and keeps the audio stream open across phrases in a reply. The spoken response excludes separate reasoning and stops at a code fence. Interrupting during generation can require the local worker to reload.
- If your camera is unavailable, choose **Retry camera** or, with a vision model, **Choose photo** to review a file before attaching it. For a live camera or one shared window see [Visual guidance](guide.md#show-arcane-what-you-see). Mentioning an enabled app can propose a tool. Review is on by default. See [app permissions](guide.md#ask-about-ssnapp) for limited exceptions.
- Local text transcripts follow the history setting. Active voice chat skips Windows shortcuts and automatic project creation. Review dictated messages before sending them as regular chat.

### Voice beside your work

In the current Windows source build, a [session lock, sign-out or disconnect](https://learn.microsoft.com/en-us/windows/win32/termserv/wm-wtssession-change) or a [suspend notification](https://learn.microsoft.com/en-us/windows/win32/power/pbt-apmsuspend) ends live microphone and camera use, voice sharing and active Cylon observation. Start a fresh session after returning. A typed paired reply or separately submitted job can continue. Check the target if an action had already started. When Windows lock detection is unavailable, end the session yourself before leaving the PC.

Open **Voice** and choose **Float**. Use **Expand** to return without starting a new session. The header shows the model destination and what view, if any, goes with your question. Check earlier messages for photos already in the chat. Float and Expand keep the same chat and do not switch the microphone on.

| Control | Effect |
| --- | --- |
| **Mute mic** | Stop capture and discard unfinished input, including words still being decoded. The current answer continues. Choose **Resume mic** to start a fresh listen. |
| **Silence** | Mute a reply while the text continues in chat. |
| **Skip reply** | Stop this answer and return to listening. A local model may need to reload. |
| **Check in** or **Ctrl+Shift+B** | Read project and paired activity in another panel. Type a question there without stopping the original reply. While voice is active, the panel cannot open a second microphone. |
| **Stop voice chat**, **Stop sharing** or **Esc** | End the current session and stop its foreground reply. Separate saved jobs are unaffected. |

With the optional **Desktop → Open the companion from other apps** shortcut enabled, **Ctrl+Alt+Space** brings the companion forward. While a Desktop voice session is active, **Ctrl+Alt+F10** also ends it from another app when Windows grants the shortcut. Check the stop button tooltip for availability. It does not control a paired worker or other applications.

### Check voice response time

Open **Advanced** in the main sidebar before starting **Voice** or paired **Live chat → Voice chat**. After a spoken answer, hover over **Last reply** to see where time went. Close Advanced before starting a session to leave timing off.

For the main **Voice** panel, try **Use a shorter voice prompt for this session**. It asks for brief spoken answers unless you request detail. A shorter instruction can reduce processing time, though the model may also answer differently. This option starts off and is hidden for custom system prompts, dictation and visual guidance. It leaves typed messages and paired chat alone.

The total estimates time from the last frame the detector classified as speech to the first nonempty block of generated speech audio. It includes the silence used to detect your pause, finishing recognition, waiting for the first visible reply text, gathering a phrase and synthesizing its first audio. Network, queue and model setup delays can contribute to the wait for text. Device buffering and Bluetooth can add more time before you hear it.

The timing details stay in memory for this session and clear when voice ends. They contain no audio or transcript. A spoken check-in has its own local path, so it does not replace this measurement. The regular chat history setting still applies to conversation text.

If the microphone hears a short, uncertain phrase over playback, Arcane can [ask you to repeat it locally](../speech/README.md#when-arcane-asks-you-to-repeat). Exact controls such as “Stop talking” stay local. Check the transcript before giving instructions with consequences.

### Cohere Transcribe 2

In the Windows source preview, open **Local services → Speech → Microphone recognition**. Choose **Cohere Transcribe 2** for accuracy or **Cohere Transcribe 2 Nano** for quicker responses. Select **Spoken language**, click **Install** if needed, then **Save settings**. Each pack works independently of Whisper and of the selected chat model. The first turn loads the model into memory. Changing the language reloads it on the next request.

- Voice, dictation, project check-ins and local recording imports use the selected pack. **Speak to interrupt** can mute a reply before transcription finishes. Voice waits for 400–560 ms of quiet and dictation waits 800 ms before accepting text. For short turns, Desktop can start a local transcription after 120 ms of quiet. Resuming speech discards that result. Commands and interruptions use the complete recording. Choose a **Live** recognizer for partial text as you speak.
- Both packs run on four CPU threads with [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx). Setup fetches the pinned community ONNX conversions for [2B](https://huggingface.co/sakurasui/cohere-transcribe-2.0-sherpa-onnx-int8/tree/547f4f99834883cb3ce964a83d538ea476f5ccfb) (2.15 GB) or [450M Nano](https://huggingface.co/sakurasui/cohere-transcribe-2.0-nano-sherpa-onnx-int8/tree/615e19a1b560ff4da70f1afb44bf6baf183f95f2) (512 MB), plus a Python environment. Desktop verifies SHA-256 for each model file. No Cohere account or cloud transcription is involved.
- Choose the spoken language explicitly. English is the default. The supported codes are `ar de el en es fr it ja ko nl pl pt vi zh`. These local packs return text without word timestamps. The API and MCP choose the model and language per request, independently of the Desktop setting.
- Desktop accepts recordings up to 16 MiB. Cohere also limits decoded audio to 30 minutes. Desktop splits longer utterances at quiet points every 24–30 seconds. Check words near the cuts, especially in continuous speech. [See local measurements and limitations](../speech/README.md#cohere-transcribe-2).

### Live microphone models

In **Speech → Microphone recognition**, select a **Live** model, click **Install** if needed and **Save settings**. For English, start with Nemotron Speech. X-ASR uses less CPU. Leave your usual chat model selected. For a spoken conversation choose **Voice → Speak to interrupt**, confirm echo cancellation for speakers, then **Start listening**. For a draft, choose **Dictate**.

| Local recognizer | Languages | Download | CPU threads |
| --- | --- | ---: | ---: |
| [X-ASR](https://k2-fsa.github.io/sherpa/onnx/x-asr/index.html) | English and Chinese | 134 MB | 2 |
| [Nemotron Speech](https://k2-fsa.github.io/sherpa/onnx/nemo/nemotron-streaming.html) | English | 464 MB | 4 |
| [Nemotron 3.5](https://huggingface.co/nvidia/nemotron-3.5-asr-streaming-0.6b) | Automatic language detection, experimental | 475 MB | 4 |

All three use 160 ms INT8 streaming models. Each has its own Python environment. Setup needs 64-bit Python 3.11+ with the Windows launcher, downloads [sherpa-onnx](https://pypi.org/project/sherpa-onnx/) and NumPy from PyPI and verifies the SHA-256 of the [model archive](https://github.com/k2-fsa/sherpa-onnx/releases/tag/asr-models) before copying the weights and tokens. Recognition works offline. The microphone choice also applies to visual guidance and agent voice input. Reply voices, recording imports and the transcription API keep their existing settings.

[Measured latency and test conditions](../speech/README.md) cover short turns on a Windows PC. Try a few phrases in your language with **Dictate** first. The experimental multilingual pack sometimes confused languages or missed words in the Spanish and Japanese examples.

## Browser API

The [MCP server](mcp.md) is a separate opt-in feature. Browser origins and CORS settings do not grant MCP access.

Choose **Local services → Browser API → Start server**, then **Open demo**. Use **Copy address** for the running server’s address. By default the demo runs at [127.0.0.1:8123](http://127.0.0.1:8123/). No Python, GPU or GGUF is needed to try a Windows voice. Use **Desktop only** during setup for speech alone.

The demo keeps drafts, the last chat reply and the last transcript in the open page as you switch tabs. **Use in Speech** asks before replacing your edited speech draft. If Desktop disconnects, restart the server and select the tab again to reconnect.

Saving desktop preferences leaves active streams running. Changing the port, allowed origins, default voice or Arcane speech endpoint restarts the browser API and can interrupt a request.

![Browser demo with live playback, WAV export and the downloadable SDK](studio.png)

## Speech

- For more local voices, [compare Piper Joe and four Kokoro voices](voice-packs.md). These optional packs leave Automatic unchanged.
- Choose a voice under **Local services → Speech**, click **Preview** and **Save settings**. **Read aloud** starts playback as audio arrives. **••• → Save WAV** exports the full answer. Separate reasoning is excluded. In the browser, **Stream audio** plays PCM as phrases arrive. **Stop** cancels playback and the fetch.
- **Read new chat replies aloud** is off by default. It reads new, completed text replies in the visible chat. It skips raw, structured, interrupted and tool responses, fenced code, creations, and answers longer than 8,192 characters. Switching chats, pressing **Esc** or minimizing stops audio. Opening an old chat never starts playback.
- **Automatic** checks a configured local speech server for compatible streaming audio, then looks for Piper or a Windows voice. Select a specific voice to bypass automatic selection. To try [Arcane v2.0](https://github.com/steveseguin/b70-optimization-lab/releases/tag/arcane-v2.0-universal), start a separate server with a streaming TTS helper and enter its loopback root URL, such as `http://127.0.0.1:8001`, under **Speech**. Desktop recognizes `tts.enabled`, checks the advertised formats and preserves the mono PCM16 sample rate. Older boolean TTS flags and headers still work. The bundled Windows engine does not contain the optional speech helper.
- Use **Install** for [Piper](https://pypi.org/project/piper-tts/) with the [LJ Speech voice](https://huggingface.co/rhasspy/piper-voices/blob/787e2bde51f316fdd6727dbe37b765f37c766413/en/en_US/ljspeech/medium/MODEL_CARD), or [faster-whisper](https://pypi.org/project/faster-whisper/) with [Whisper Small](https://huggingface.co/Systran/faster-whisper-small). These optional CPU packs require 64-bit Python with the Windows launcher (`py -3`, tested with 3.12, requires 3.11+). The installer downloads Python packages from PyPI and verifies SHA-256 for pinned model files from Hugging Face, reusing matching cached files. Approximate installed sizes on the test PC were 228 MiB and 766 MiB respectively. The base app and installers include no weights or Python interpreter.
- With the selected Cohere pack or Whisper Small installed, **… → Transcribe a recording** in local chat inserts text from a recording into your draft for review. If you send that draft, the text becomes part of the conversation, including saved history if enabled. In a connected server session, its transcription controls use that server. The browser accepts a recording in the **Transcribe** tab. Try WAV, FLAC, Ogg or MP3 up to 16 MiB.
- To remove a pack, exit Desktop completely and remove only the corresponding `piper`, `piper-joe`, `kokoro`, `whisper`, `tiny`, `tinyasr`, `xasr`, `nemotron`, `nemotron35`, `cohere-transcribe-2.0` or `cohere-transcribe-2.0-nano` folder in `%LOCALAPPDATA%\Arcane Desktop\Speech`. Whisper Tiny depends on Whisper Small. TinyASR runs independently. This leaves external model caches alone. Uninstalling Desktop preserves the packs and preferences.

## Browser access

The listener is **off by default**. It binds to IPv4 loopback. Other local processes can call it without a password while it runs. Browser apps served from localhost, 127.0.0.1 and IPv6 loopback are allowed by default. Disable that option to restrict cross-origin requests to the additional origins you list. Specify exact origins such as `https://app.example.org` or `http://localhost:5173`, without paths or wildcards. Only trust sites that should be able to run local inference. Browser permissions can still apply. Open web apps over HTTP or HTTPS. Pages with a null origin, including many file URLs, are rejected.

Chat uses the GGUF currently selected in Desktop. Load it in **Model library** first. Each browser request carries its own conversation and uses the same local worker as Desktop. It cannot access Desktop history or use a connected remote chat server. Only one generation can run at once. During idle unloading, the selection and last confirmed capabilities stay available for the next request. Restarting Desktop requires choosing the chat model again.

### Social Stream Ninja and other browser apps

For a hosted page, add its exact origin, for example `https://socialstream.ninja` or `https://beta.socialstream.ninja`, to **Other trusted browser origins** and save. Use `http://127.0.0.1:8123/v1` as the OpenAI base URL. The model ID can be `local` or the ID in `GET /v1/models`.

Read `GET /health` at the root. Check `client_capabilities.chat` before enabling chat. Speech can work without a selected model. The flags `text_parts`, `sampling`, `thinking_control`, `json_schema`, `tts` and `audio_transcriptions` describe this listener. Browser chat accepts text only, even when the Desktop window can take photos. If sampling is unavailable, omit sampling fields.

For a spoken reply, stream the visible `choices[0].delta.content` only. Desktop keeps leading reasoning blocks out of the reply. Abort the chat and speech requests and stop queued playback when the user interrupts. While a streamed turn is processing its prompt or thinking, Desktop sends SSE comments. Ignore these lines. A disconnected stream can require reloading the local worker. A follow-up briefly waits for the interrupted turn to finish. An active generation can still return HTTP 409.

Use `error.code` to distinguish `worker_busy`, `slot_changed`, `model_not_found`, `unsupported_input` and `context_length_exceeded`. The JavaScript SDK exposes the code and HTTP status as `error.code` and `error.status`.

## JavaScript

Download [arcane.js](../web/arcane.js) from the demo or copy it into a local app. It is a dependency-free ES module. Use a user click to start playback.

```js
import { Arcane } from './arcane.js'

const api = new Arcane('http://127.0.0.1:8123')
let controller
document.querySelector('#speak').onclick = async () => {
  controller = new AbortController()
  try {
    await api.play('Hello from Arcane. Audio arrives as speech is generated.', {
      signal: controller.signal
    })
  } catch (error) {
    if (error.name !== 'AbortError') console.error(error)
  }
}
document.querySelector('#stop').onclick = () => controller?.abort()
```

```js
const { voices } = await api.health()
const wavBlob = await api.wav('Hello!', { voice: voices[0] })
const text = await api.transcribe(wavBlob)
for await (const chunk of api.streamChat([{ role: 'user', content: text }])) {
  document.querySelector('#answer').textContent += chunk
}
```

| Endpoint | Contract |
| --- | --- |
| GET /health | Model, architecture, context, capabilities, voices and maximum concurrent generations (zero or one). |
| GET /v1/models | Currently selected local chat model, or an empty list. |
| POST /v1/chat/completions | Use string content or arrays of text parts. Supports an initial system message, model, max_tokens or max_completion_tokens (1–8192) and stream. Greedy by default. Returns JSON or SSE. |
| POST /v1/audio/speech | JSON with input (1–8192 characters), optional voice from health and response_format. Default WAV returns a complete file. Use pcm and stream true for chunked mono signed 16-bit little-endian audio. Read X-Arcane-Audio-Sample-Rate, X-Arcane-Audio-Channels and X-Arcane-Audio-Sample-Format. Older X-Audio-Sample-Rate and X-Audio-Format remain available. Built-in and Piper output is 22050 Hz. Network chunk boundaries can split samples. |
| POST /v1/audio/transcriptions | Audio body or multipart `file` field. Returns JSON with `text`. Supply optional `model` and `language` in the query or multipart fields. |

`GET /health` lists installed `transcription_models` and supported `cohere_languages`. The default is `whisper-1` (Whisper Small, automatic language detection). The existing `capabilities.audio_transcriptions` flag indicates whether that default is installed. Select Cohere explicitly even if you use it in Desktop. For example, in the browser SDK use `await api.transcribe(file, { model: 'cohere-transcribe-2.0-nano', language: 'es' })`. Use `cohere-transcribe-2.0` for the larger pack.

Pass generation fields in the request body or the second argument to `api.chat` and `api.streamChat`. Supported sampling controls are `temperature`, `top_p`, `top_k`, `min_p`, `repetition_penalty` and `seed`. Use `enable_thinking` on compatible models. For constrained output, use OpenAI `response_format` with `json_object` or `json_schema` describing an object. Leave thinking off for constrained output. Options apply to one request.

```js
const { client_capabilities: caps } = await api.health()
if (caps.chat) {
  const messages = [
    { role: 'system', content: 'Answer in one short sentence.' },
    { role: 'user', content: [{ type: 'text', text: 'Mia asked about the mic. Who asked?' }] }
  ]
  const options = caps.sampling ? { temperature: 0.65, top_p: 0.92 } : {}
  console.log(await api.chat(messages, { model: 'local', maxTokens: 64, ...options }))
}
```

See [the demo source](../web/demo.js) for the file picker, download and error handling. The [optional browser test](../tests/browser.cjs) needs Node, Playwright with Chromium and Firefox, both packs, a Windows voice and a sampling-capable Qwen2.5 Instruct model. Run `node tests/browser.cjs` with the default listener running, or set `ARCANE_TEST_BROWSER=1` before running `build.ps1 -Test` with `-Engine` and `-Model` to use a temporary listener. It uses only loopback and synthetic prompts.

## Background behavior

**Local services → Desktop** controls closing to the tray, starting in the tray at Windows sign-in, checking GitHub for new Desktop previews or releases at launch, and idle unloading. The first three choices are off by default. The API has a separate launch checkbox. The default idle timeout is 15 minutes. Set it to zero to keep models loaded. Use the tray menu to restore the app, stop serving or exit fully. Choose **Exit** before upgrading.

Desktop update checks only notify you and link to GitHub. The engine installer has separate PATH and update options. **Diagnostics** displays a report you can review and copy without prompts or local paths. No reports are submitted automatically. Service preferences are in `%LOCALAPPDATA%\Arcane Desktop\settings.services`. Sign-in uses the per-user Windows Run key.
