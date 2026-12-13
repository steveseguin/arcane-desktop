# Local services in Arcane Desktop

In the 0.6.0 source build, open **Advanced** in the sidebar to find **Local services**. The public 0.4.0 preview has the same settings directly in the sidebar.

## Voice chat

Choose a model and click **Voice** in regular local chat. Install the optional Whisper pack under **Speech** if prompted. Use a Windows voice, Piper or a configured local speech endpoint for replies. You need a microphone and speakers or headphones. The browser API can stay off.

- **Start listening** turns on the default microphone. Speak one turn, then pause for about a second. Desktop sends the transcript to the local model automatically. A turn lasts up to 45 seconds. Fifteen seconds of silence ends listening.
- The microphone closes while Whisper transcribes and the model answers. Only the answer is spoken. Desktop then listens again. Choose **Stop voice chat**, press **Esc**, minimize or close the window to stop.
- Voice chat keeps audio in memory. The transcript and reply follow the normal chat history setting. Active voice chat skips Windows shortcuts and automatic project creation. Check the transcript before relying on a reply. Use **Transcribe** for a recording you want to review before sending.

## Browser API

Choose **Local services → Browser API → Start server** and then **Open demo**. By default the demo runs at [127.0.0.1:8123](http://127.0.0.1:8123/). No Python, GPU or GGUF is needed to try a Windows voice. Use **Desktop only** during setup for speech alone.

![Browser demo with live playback, WAV export and the downloadable SDK](studio.png)

## Speech

- Choose a voice under **Local services → Speech**, click **Preview** and **Save settings**. On an answer, **Read aloud** plays the complete audio. **Save WAV** exports it. Separate reasoning is excluded. In the browser, **Stream audio** plays PCM as phrases arrive. **Stop** cancels playback and the fetch. If the browser cannot open the audio device, choose **Save WAV**.
- **Automatic** uses an explicitly configured local Arcane speech server if it advertises TTS, then an installed Piper voice, then Windows voices. Select a specific voice to bypass automatic selection. The optional native adapter targets [engine request #406](https://github.com/steveseguin/b70-optimization-lab/issues/406). It expects a loopback root URL on another port, `tts: true` in health or capabilities, and mono PCM16 with the sample-rate header below. This contract was tested with a fixture. The bundled engine offers text inference and has no native speech output.
- Use **Install** for [Piper](https://pypi.org/project/piper-tts/) with the [LJ Speech voice](https://huggingface.co/rhasspy/piper-voices/blob/787e2bde51f316fdd6727dbe37b765f37c766413/en/en_US/ljspeech/medium/MODEL_CARD), or [faster-whisper](https://pypi.org/project/faster-whisper/) with [Whisper Small](https://huggingface.co/Systran/faster-whisper-small). These optional CPU packs require 64-bit Python with the Windows launcher (`py -3`, tested with 3.12, requires 3.11+). The installer downloads Python packages from PyPI and verifies SHA-256 for pinned model files from Hugging Face, reusing matching cached files. Approximate installed sizes on the test PC were 228 MiB and 766 MiB respectively. The base app and installers include no weights or Python interpreter.
- In local chat, **Transcribe** inserts text from a recording into your draft for review. If you send that draft, the text becomes part of the conversation, including saved history if enabled. In a connected server session, its transcription controls use that server. The browser accepts a recording in the **Transcribe** tab. Try WAV, FLAC, Ogg or MP3 up to 16 MiB.
- To remove a pack, exit Desktop completely and remove only the corresponding `piper` or `whisper` folder in `%LOCALAPPDATA%\Arcane Desktop\Speech`. This leaves external model caches alone. Uninstalling Desktop preserves the packs and preferences.

## Browser access

The listener is **off by default**. It binds to IPv4 loopback. Other local processes can call it without a password while it runs. Browser apps served from localhost, 127.0.0.1 and IPv6 loopback are allowed by default. Disable that option to restrict cross-origin requests to the additional origins you list. Specify exact origins such as `https://app.example.org` or `http://localhost:5173`, without paths or wildcards. Only trust sites that should be able to run local inference. Browser permissions can still apply. Open web apps over HTTP or HTTPS. Pages with a null origin, including many file URLs, are rejected.

Chat uses the GGUF currently selected in Desktop. Load it in **Model library** first. Each browser request carries its own conversation and uses the same local worker as Desktop. It cannot access Desktop history or use a connected remote chat server. Only one generation can run at once. An overlapping generation returns 409. During idle unloading, the selection stays available for the next request. Restarting Desktop requires choosing the chat model again.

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
| GET /health | Model name, architecture, context, capabilities and available voices. |
| GET /v1/models | Currently selected local chat model, or an empty list. |
| POST /v1/chat/completions | Greedy text chat. Supply messages, optional model, max_tokens (1–8192) and stream. Returns JSON or server-sent events. Supports optional initial system message. |
| POST /v1/audio/speech | JSON with input (1–8192 characters), optional voice from health and response_format. Default WAV returns a complete file. Use pcm and stream true for chunked mono signed 16-bit little-endian audio. Read X-Audio-Sample-Rate and X-Audio-Format. Built-in and Piper output is 22050 Hz. Network chunk boundaries can split samples. |
| POST /v1/audio/transcriptions | Audio body or multipart file field. Returns JSON with text. Requires the optional Whisper pack. |

See [the demo source](../web/demo.js) for the file picker, download and error handling. The [optional browser test](../tests/browser.cjs) needs Node, Playwright with Chromium and Firefox, both packs, a Windows voice, Qwen2.5 Instruct loaded and the default local server running. Run `node tests/browser.cjs` where Playwright is available. It uses only loopback and synthetic prompts.

## Background behavior

**Local services → Desktop** controls closing to the tray, starting in the tray at Windows sign-in, checking GitHub for new Desktop previews or releases at launch, and idle unloading. The first three choices are off by default. The API has a separate launch checkbox. The default idle timeout is 15 minutes. Set it to zero to keep models loaded. Use the tray menu to restore the app, stop serving or exit fully. Choose **Exit** before upgrading.

Desktop update checks only notify you and link to GitHub. The engine installer has separate PATH and update options. **Diagnostics** displays a report you can review and copy without prompts or local paths. No reports are submitted automatically. Service preferences are in `%LOCALAPPDATA%\Arcane Desktop\settings.services`. Sign-in uses the per-user Windows Run key.
