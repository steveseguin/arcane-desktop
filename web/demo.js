import { Arcane } from './arcane.js'

const api = new Arcane(location.origin)
const el = id => document.getElementById(id)
const tabs = [...document.querySelectorAll('[data-tab]')]
const drafts = { speech: el('text').value, chat: '' }
const results = {}
let tab = 'speech'
let active
let check = 0

function status(text) { el('status').textContent = text }
function showLanguage() {
  el('spoken').hidden = el('language').hidden = !el('recognizer').value.startsWith('cohere-')
}

function transcriptionOptions(info) {
  const labels = {
    'whisper-1': 'Whisper Small',
    'cohere-transcribe-2.0': 'Cohere Transcribe 2',
    'cohere-transcribe-2.0-nano': 'Cohere Transcribe 2 Nano'
  }
  const installed = info.transcription_models ?? (info.capabilities.audio_transcriptions ? ['whisper-1'] : [])
  const model = el('recognizer')
  const language = el('language')
  const selected = model.value
  const spoken = language.value
  model.replaceChildren(...installed.map(id => new Option(labels[id] || id, id)))
  if (installed.includes(selected)) model.value = selected
  else if (installed.includes('whisper-1')) model.value = 'whisper-1'
  const languages = info.cohere_languages ?? {}
  language.replaceChildren(...Object.entries(languages).map(([code, name]) => new Option(name, code)))
  language.value = languages[spoken] ? spoken : 'en'
  el('asrRow').hidden = !installed.length
  showLanguage()
  return installed.length > 0
}

async function refresh() {
  const attempt = ++check
  el('start').disabled = el('save').disabled = true
  status('Checking Desktop…')
  try {
    const info = await api.health()
    if (attempt !== check) return
    el('address').textContent = location.host
    el('address').classList.add('online')
    const selected = el('voice').value
    el('voice').replaceChildren(new Option('Default · ' + info.voice, 'default'))
    for (const name of info.voices) el('voice').add(new Option(name, name))
    el('voice').value = info.voices.includes(selected) ? selected : 'default'
    const ready = tab === 'speech' ? info.tts : (tab === 'chat' ? info.model : transcriptionOptions(info))
    status(tab === 'chat' ? (info.model || 'Load a local model in Desktop and refresh this tab.') :
      tab === 'transcribe' ? (ready ? 'Ready · local CPU' : 'Install Whisper or Cohere in Local services → Speech and refresh this tab.') :
      ready ? 'Ready · ' + info.voices.length + ' voice options' : 'Choose a voice in Local services → Speech.')
    el('start').disabled = el('save').disabled = !ready
  } catch {
    if (attempt !== check) return
    el('address').classList.remove('online')
    el('address').textContent = 'Disconnected'
    status('Cannot reach Desktop. Start the server in Local services, then select this tab to retry.')
  }
}

function select(next) {
  if (active) return
  if (tab !== 'transcribe') drafts[tab] = el('text').value
  results[tab] = el('output').textContent
  tab = next
  for (const button of tabs) button.setAttribute('aria-pressed', String(button.dataset.tab === tab))
  el('intro').textContent = {
    speech: 'Stream speech while it’s generated, or save a complete WAV file.',
    chat: 'Send a single prompt to the local model selected in Desktop.',
    transcribe: 'Turn a recording into text on this PC. Choose the spoken language for Cohere.'
  }[tab]
  el('voiceRow').hidden = el('save').hidden = tab !== 'speech'
  el('upload').hidden = tab !== 'transcribe'
  el('editor').hidden = tab === 'transcribe'
  el('text').value = drafts[tab] || ''
  el('caption').textContent = tab === 'chat' ? 'Message' : 'Text to read'
  el('start').textContent = { speech: 'Stream audio', chat: 'Send message', transcribe: 'Transcribe' }[tab]
  el('output').textContent = results[tab] || ''
  el('read').hidden = !results[tab]
  refresh()
}

async function run(download) {
  if (active) return
  const input = el('text').value.trim()
  const file = el('recording').files[0]
  if (tab === 'transcribe' ? !file : !input) return status(tab === 'transcribe' ? 'Choose a recording.' : 'Enter some text.')
  active = new AbortController()
  const options = { signal: active.signal, voice: el('voice').value }
  const output = el('output')
  output.textContent = ''
  el('start').disabled = el('save').disabled = el('read').hidden = true
  el('stop').hidden = false
  for (const button of tabs) button.disabled = true
  status('Working…')
  try {
    if (tab === 'transcribe') {
      options.model = el('recognizer').value
      if (!el('language').hidden) options.language = el('language').value
      output.textContent = await api.transcribe(file, options)
    } else if (tab === 'chat') {
      const answer = output.appendChild(document.createTextNode(''))
      for await (const delta of api.streamChat([{ role: 'user', content: input }], {signal: active.signal})) answer.appendData(delta)
    } else if (download) {
      const blob = await api.wav(input, options)
      const link = document.createElement('a')
      link.href = URL.createObjectURL(blob)
      link.download = 'Arcane.wav'
      link.click()
      setTimeout(() => URL.revokeObjectURL(link.href), 30000)
    } else {
      const start = performance.now()
      let first
      await api.play(input, { ...options, onAudio: (_, rate) => {
        first ??= Math.round(performance.now() - start)
        status('Playing · ' + rate + ' Hz · First audio in ' + first + ' ms')
      } })
    }
    el('read').hidden = !output.textContent
    status(tab !== 'speech' && !output.textContent ? 'No text returned.' : 'Done')
  } catch (error) {
    status(active.signal.aborted ? 'Stopped' : error.message)
  } finally {
    active = null
    el('stop').hidden = true
    el('start').disabled = el('save').disabled = false
    for (const button of tabs) button.disabled = false
  }
}

for (const button of tabs) button.onclick = () => select(button.dataset.tab)
el('recognizer').onchange = showLanguage
el('start').onclick = () => run(false)
el('save').onclick = () => run(true)
el('stop').onclick = () => active?.abort()
el('read').onclick = () => {
  if (drafts.speech.trim() && drafts.speech !== el('text').defaultValue && drafts.speech !== el('output').textContent &&
      !confirm('Replace your text in Speech with this result?')) return
  drafts.speech = el('output').textContent
  select('speech')
}
refresh()
