# Private length-prefixed pipe. Keep a single local model hot between requests.
import io
import os
import struct
import sys

os.environ['HF_HUB_OFFLINE'] = '1'
reader, writer = sys.stdin.buffer, sys.stdout.buffer
sys.stdout = sys.stderr

def emit(data):
    writer.write(struct.pack('<I', len(data)))
    writer.write(data)
    writer.flush()

if sys.argv[1] in ('piper', 'piper-joe'):
    from piper_tts import PiperVoice
    model = 'en_US-joe-medium.onnx' if sys.argv[1] == 'piper-joe' else 'en_US-ljspeech-medium.onnx'
    if (os.cpu_count() or 0) >= 16:
        # The default ORT pool on a large CPU can take longer to synchronize
        # than to render a short clause. Leave CPU time for recognition.
        import json
        import onnxruntime as ort
        from piper_tts.config import PiperConfig
        options = ort.SessionOptions()
        options.intra_op_num_threads = 8
        options.add_session_config_entry('session.intra_op.spin_duration_us', '1000')
        with open(model + '.json', encoding='utf-8') as config:
            voice = PiperVoice(
                config=PiperConfig.from_dict(json.load(config)),
                session=ort.InferenceSession(model, sess_options=options, providers=['CPUExecutionProvider']))
    else:
        voice = PiperVoice.load(model)
    def run(data):
        for chunk in voice.synthesize(data.decode('utf-8')):
            if chunk.sample_rate != 22050 or chunk.sample_channels != 1 or chunk.sample_width != 2:
                raise ValueError('Unexpected Piper audio format')
            emit(chunk.audio_int16_bytes)
elif sys.argv[1] == 'kokoro':
    import asyncio
    import numpy as np
    import onnxruntime as ort
    from kokoro_onnx import Kokoro

    options = ort.SessionOptions()
    options.intra_op_num_threads = min(6, os.cpu_count() or 1)
    options.add_session_config_entry('session.intra_op.spin_duration_us', '1000')
    voice = Kokoro.from_session(
        ort.InferenceSession('kokoro-v1.0.int8.onnx', sess_options=options, providers=['CPUExecutionProvider']),
        'voices-v1.0.bin')
    styles = {'af_heart': 'en-us', 'am_michael': 'en-us', 'bf_emma': 'en-gb', 'bm_george': 'en-gb'}

    async def speak(speaker, text):
        async for samples, rate in voice.create_stream(
                text, voice=speaker, lang=styles[speaker], max_phoneme_length=100):
            if rate != 24000 or not np.isfinite(samples).all():
                raise ValueError('Unexpected Kokoro audio')
            if len(samples):
                emit((np.clip(samples, -1, 1) * 32767).astype('<i2').tobytes())

    def run(data):
        speaker, text = data.decode('utf-8').split('\n', 1)
        if not text:
            # Preparing eSpeak is the expensive part of the first short turn.
            voice.tokenizer.phonemize('Ready.', lang=styles[speaker])
            return
        asyncio.run(speak(speaker, text))
elif sys.argv[1] in ('cohere-transcribe-2.0', 'cohere-transcribe-2.0-nano'):
    import av
    import numpy as np
    import sherpa_onnx

    language = sys.argv[2]
    if language not in 'ar de el en es fr it ja ko nl pl pt vi zh'.split():
        raise ValueError('Unsupported Cohere language')
    model = sherpa_onnx.OfflineRecognizer.from_cohere_transcribe(
        encoder='encoder.onnx', decoder='decoder.onnx', tokens='tokens.txt',
        language=language, use_itn=False, use_punct=True,
        num_threads=min(4, max(1, os.cpu_count() or 4)), provider='cpu')

    def trim_dead_silence(samples, rate=16000):
        # Trim excess dead leading/trailing silence beyond a 200 ms safety margin
        # on live microphone snapshots to bound encoder work and reduce p90 latency
        # variance while preserving soft consonant onsets and releases.
        if len(samples) <= rate:
            return samples
        active = np.flatnonzero(np.abs(samples) >= 0.002)
        if active.size == 0:
            return samples
        margin = rate // 5  # 200 ms
        start = max(0, int(active[0]) - margin)
        end = min(len(samples), int(active[-1]) + 1 + margin)
        if start + (len(samples) - end) >= 2 * margin and end - start >= rate // 5:
            return np.ascontiguousarray(samples[start:end])
        return samples

    def segments(data):
        # Keep the 35 s model limit independent of the upload size. Decode
        # locally in bounded blocks. Choose a quiet 100 ms cut at 24-30 s.
        rate = 16000
        # Microphone snapshots already have the exact format the model
        # consumes. Match the complete canonical header, including both
        # lengths. Leave other recordings and long-clip splitting to PyAV.
        size = len(data) - 44
        if 0 < size < 30 * rate * 2 and size % 2 == 0 and data[:44] == struct.pack(
                '<4sI8sIHHIIHH4sI', b'RIFF', size + 36, b'WAVEfmt ', 16,
                1, 1, rate, rate * 2, 2, 16, b'data', size):
            samples = np.frombuffer(data, dtype='<i2', offset=44).astype(np.float32)
            samples *= 1.0 / 32768
            yield trim_dead_silence(samples, rate)
            return
        buf = np.empty(30 * rate, dtype=np.float32)
        pos = total = 0
        resampler = av.AudioResampler(format='flt', layout='mono', rate=rate)
        with av.open(io.BytesIO(data), options={
                'format_whitelist': 'wav,mp3,flac,ogg,mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,aac',
                'protocol_whitelist': 'pipe'}) as audio:
            if not audio.streams.audio:
                raise ValueError('No audio track')
            def frames():
                for frame in audio.decode(audio=0):
                    yield from resampler.resample(frame)
                yield from resampler.resample(None)
            for frame in frames():
                samples = frame.to_ndarray().reshape(-1)
                total += len(samples)
                if total > 30 * 60 * rate:
                    raise ValueError('Recording exceeds 30 minutes')
                while len(samples):
                    count = min(len(samples), len(buf) - pos)
                    buf[pos:pos+count] = samples[:count]
                    pos += count
                    samples = samples[count:]
                    if pos == len(buf):
                        power = np.square(buf[24*rate:].reshape(-1, 1600)).mean(axis=1)
                        cut = 24 * rate + int(power.argmin()) * 1600 + 800
                        yield buf[:cut]
                        pos -= cut
                        buf[:pos] = buf[cut:]
        if total == 0:
            raise ValueError('Empty audio')
        if pos:
            yield buf[:pos]

    def silence_or_beep(samples):
        # A short isolated sine tone can produce a spurious "Yeah". Limit
        # rejection to near-silence and exceptionally pure single tones.
        loud = np.abs(samples) >= 0.0001
        if not loud.any():
            return True
        active = samples[loud.argmax():len(samples)-loud[::-1].argmax()]
        if len(active) < 320:
            return True
        if len(active) > 32000:
            return False
        power = np.abs(np.fft.rfft(active * np.hanning(len(active)))) ** 2
        peak = power.argmax()
        return power[max(0, peak-2):peak+3].sum() > 0.999 * power.sum()

    def run(data):
        lines = []
        for samples in segments(data):
            if silence_or_beep(samples):
                continue
            stream = model.create_stream()
            stream.accept_waveform(16000, samples)
            model.decode_stream(stream)
            text = stream.result.text.strip()
            if text:
                lines.append(text)
        emit(('' if language in ('zh', 'ja') else ' ').join(lines).encode('utf-8') or b' ')
elif sys.argv[1] in ('xasr', 'nemotron', 'nemotron35'):
    import numpy as np
    import sherpa_onnx

    pack = sys.argv[1]
    model = sherpa_onnx.OnlineRecognizer.from_transducer(
        tokens='tokens.txt', encoder='encoder.int8.onnx', joiner='joiner.int8.onnx',
        decoder='decoder.onnx' if pack == 'xasr' else 'decoder.int8.onnx',
        num_threads=2 if pack == 'xasr' else 4, provider='cpu')
    stream = None
    padding = np.zeros(3840, dtype=np.float32)
    short_tail = np.zeros(6400, dtype=np.float32)
    xasr_tail = np.zeros(8960, dtype=np.float32)
    interruption_tail = np.zeros(17920, dtype=np.float32)

    def run(data):
        global stream, previous, received
        # A whole turn uses one decoder cache. Raw mono PCM16 frames always
        # have even lengths, so the one-byte controls cannot occur in audio.
        if data == b'B':
            stream = model.create_stream()
            if pack == 'nemotron35':
                stream.set_option('language', 'auto')
            previous = ''
            received = 0
            # Keep single-word commands at the start of the stream audible.
            stream.accept_waveform(16000, padding)
        elif stream is None:
            raise ValueError('Missing start of turn')
        elif data in (b'F', b'I'):
            # Flush offline without waiting for more microphone frames.
            # X-ASR can still be emitting subwords 480 ms after endpointing
            # ("list project" -> "list projects", "orch" -> "orchard").
            tail = padding
            if pack == 'xasr':
                # I finalizes speech that interrupted a reply. On short turns
                # the final "e" in "pause" can arrive after the usual flush.
                tail = interruption_tail if data == b'I' and received <= 32000 else xasr_tail
            elif pack == 'nemotron35' and received < 32000:
                # A short interruption includes a long echo-cancelled lead.
                # Give the last subword time to finish ("please pau" can
                # otherwise be the final result). No extra live mic wait.
                tail = interruption_tail[:12800] if data == b'I' else short_tail
            stream.accept_waveform(16000, tail)
            stream.input_finished()
        else:
            samples = np.frombuffer(data, dtype='<i2').astype(np.float32)
            received += len(samples)
            samples *= 1.0 / 32768
            stream.accept_waveform(16000, samples)
        while model.is_ready(stream):
            model.decode_stream(stream)
        text = model.get_result(stream).strip()
        if data in (b'F', b'I') or text != previous:
            emit(text.encode('utf-8') or b' ')
            previous = text
        if data in (b'F', b'I'):
            stream = None
else:
    from faster_whisper import WhisperModel
    model = WhisperModel('.', device='cpu', compute_type='int8', cpu_threads=4, local_files_only=True)
    def run(data):
        english = data.startswith(b'ARCANE-EN\n')
        segments, _ = model.transcribe(io.BytesIO(data[10:] if english else data),
                                       language='en' if english else None, beam_size=1 if english else 2)
        emit(' '.join(s.text.strip() for s in segments).encode('utf-8') or b' ')

while True:
    header = reader.read(4)
    if not header:
        break
    size, = struct.unpack('<I', header)
    data = reader.read(size)
    if len(data) != size:
        break
    if data:  # Empty startup request loads the model without running inference.
        if sys.argv[1] in ('cohere-transcribe-2.0', 'cohere-transcribe-2.0-nano'):
            try:
                run(data)
            except (av.error.FFmpegError, ValueError):
                emit(b'\x00')
        else:
            run(data)
    emit(b'')
