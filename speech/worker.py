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

if sys.argv[1] == 'piper':
    from piper_tts import PiperVoice
    voice = PiperVoice.load('en_US-ljspeech-medium.onnx')
    def run(data):
        for chunk in voice.synthesize(data.decode('utf-8')):
            if chunk.sample_rate != 22050 or chunk.sample_channels != 1 or chunk.sample_width != 2:
                raise ValueError('Unexpected Piper audio format')
            emit(chunk.audio_int16_bytes)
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
        elif data == b'F':
            # Flush offline without waiting for more microphone frames.
            # X-ASR can still be emitting subwords 480 ms after endpointing
            # ("list project" -> "list projects", "orch" -> "orchard").
            tail = padding
            if pack == 'xasr':
                tail = xasr_tail
            elif pack == 'nemotron35' and received < 32000:
                tail = short_tail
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
        if data == b'F' or text != previous:
            emit(text.encode('utf-8') or b' ')
            previous = text
        if data == b'F':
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
        run(data)
    emit(b'')
