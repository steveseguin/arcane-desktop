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
else:
    from faster_whisper import WhisperModel
    model = WhisperModel('.', device='cpu', compute_type='int8', cpu_threads=4, local_files_only=True)
    def run(data):
        segments, _ = model.transcribe(io.BytesIO(data), beam_size=2)
        emit(' '.join(s.text.strip() for s in segments).encode('utf-8') or b' ')

while True:
    header = reader.read(4)
    if not header:
        break
    size, = struct.unpack('<I', header)
    data = reader.read(size)
    if len(data) != size:
        break
    run(data)
    emit(b'')
