// ES module, no dependencies. Copy this file into your local browser app.
export class Arcane {
  constructor(base = 'http://127.0.0.1:8123') {
    this.base = base.replace(/\/+$/, '')
  }

  async request(path, body, signal) {
    const options = { signal, credentials: 'omit', redirect: 'error', cache: 'no-store' }
    if (body !== undefined) {
      options.method = 'POST'
      if (body instanceof FormData) options.body = body
      else {
        options.headers = { 'Content-Type': 'application/json' }
        options.body = JSON.stringify(body)
      }
    }
    const res = await fetch(this.base + path, options)
    if (!res.ok) {
      const detail = await res.json().catch(() => null)
      const error = new Error(detail?.error?.message || 'Arcane HTTP ' + res.status)
      error.status = res.status
      error.code = detail?.error?.code ?? detail?.code
      throw error
    }
    return res
  }

  async health(signal) {
    return (await this.request('/health', undefined, signal)).json()
  }

  async chat(messages, { maxTokens = 512, signal, ...options } = {}) {
    const res = await this.request('/v1/chat/completions', { max_tokens: maxTokens, ...options, messages, stream: false }, signal)
    return (await res.json()).choices[0].message.content
  }

  async *streamChat(messages, { maxTokens = 512, signal, ...options } = {}) {
    const res = await this.request('/v1/chat/completions', { max_tokens: maxTokens, ...options, messages, stream: true }, signal)
    const reader = res.body.getReader()
    const decoder = new TextDecoder()
    let pending = ''
    try {
      for (;;) {
        const { done, value } = await reader.read()
        if (done) throw new Error('Chat stream ended early.')
        pending += decoder.decode(value, { stream: true })
        const lines = pending.split(/\r?\n/)
        pending = lines.pop()
        for (const line of lines) {
          if (!line.startsWith('data:')) continue
          const data = line.slice(5).trim()
          if (data === '[DONE]') return
          const delta = JSON.parse(data).choices?.[0]?.delta?.content
          if (delta) yield delta
        }
      }
    } finally { await reader.cancel().catch(() => {}) }
  }

  async transcribe(file, { model, language, signal } = {}) {
    const data = new FormData()
    data.append('file', file, file.name || 'recording.wav')
    if (model) data.append('model', model)
    if (language) data.append('language', language)
    return (await (await this.request('/v1/audio/transcriptions', data, signal)).json()).text
  }

  async wav(input, { voice = 'default', signal } = {}) {
    return (await this.request('/v1/audio/speech', { input, voice, response_format: 'wav' }, signal)).blob()
  }

  async *pcm(input, { voice = 'default', signal } = {}) {
    const res = await this.request('/v1/audio/speech', { input, voice, response_format: 'pcm', stream: true }, signal)
    const sampleRate = Number(res.headers.get('X-Arcane-Audio-Sample-Rate') ?? res.headers.get('X-Audio-Sample-Rate'))
    const reader = res.body.getReader()
    let carry = null
    try {
      if ((res.headers.get('X-Arcane-Audio-Channels') ?? '1') !== '1' ||
          (res.headers.get('X-Arcane-Audio-Sample-Format') ?? 's16le') !== 's16le')
        throw new Error('Expected mono s16le audio.')
      if (!(sampleRate >= 8000 && sampleRate <= 96000)) throw new Error('Missing PCM sample rate.')
      for (;;) {
        const { done, value } = await reader.read()
        if (done) break
        // A network chunk can split a 16-bit little-endian sample in half.
        let bytes = value
        if (carry !== null) {
          bytes = new Uint8Array(value.length + 1)
          bytes[0] = carry
          bytes.set(value, 1)
        }
        carry = bytes.length % 2 ? bytes[bytes.length - 1] : null
        const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.length)
        const samples = new Float32Array(Math.floor(bytes.length / 2))
        for (let i = 0; i < samples.length; i++) samples[i] = view.getInt16(2 * i, true) / 32768
        if (samples.length) yield { samples, sampleRate }
      }
      if (carry !== null) throw new Error('Incomplete PCM sample.')
    } finally { await reader.cancel().catch(() => {}) }
  }

  // Call from a click handler so the browser permits playback.
  async play(input, options = {}) {
    const audio = new AudioContext()
    const { signal } = options
    const stop = () => { if (audio.state !== 'closed') audio.close().catch(() => {}) }
    const unavailable = () => new Error('Audio playback unavailable. Allow sound or use Save WAV.')
    let next = 0
    const wait = async seconds => {
      let lastTime = audio.currentTime
      let changed = performance.now()
      while (next - audio.currentTime > seconds) {
        signal?.throwIfAborted()
        if (audio.currentTime !== lastTime) {
          lastTime = audio.currentTime
          changed = performance.now()
        } else if (performance.now() - changed > 3500) throw unavailable()
        await new Promise(resolve => setTimeout(resolve, 30))
      }
    }
    try {
      signal?.throwIfAborted()
      signal?.addEventListener('abort', stop, { once: true })
      // Some browsers leave resume() pending without an available output device.
      audio.resume().catch(() => {})
      const start = performance.now()
      while (audio.state !== 'running') {
        signal?.throwIfAborted()
        if (performance.now() - start > 3000) throw unavailable()
        await new Promise(resolve => setTimeout(resolve, 25))
      }
      for await (const { samples, sampleRate } of this.pcm(input, options)) {
        await wait(1)
        signal?.throwIfAborted()
        const buffer = audio.createBuffer(1, samples.length, sampleRate)
        buffer.copyToChannel(samples, 0)
        const source = audio.createBufferSource()
        source.buffer = buffer
        source.connect(audio.destination)
        if (next < audio.currentTime) next = audio.currentTime + 0.06
        source.start(next)
        next += buffer.duration
        options.onAudio?.(samples.length, sampleRate)
      }
      await wait(0)
      signal?.throwIfAborted()
    } finally {
      signal?.removeEventListener('abort', stop)
      stop()
    }
  }
}
