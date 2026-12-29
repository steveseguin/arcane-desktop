"""Time installed Desktop synthesis packs on Windows. No playback or downloads."""
import argparse
import os
from pathlib import Path
from statistics import median
import struct
import subprocess
from time import perf_counter


VOICES = {
    'lj': ('piper', '', 22050),
    'joe': ('piper-joe', '', 22050),
    'heart': ('kokoro', 'af_heart', 24000),
    'michael': ('kokoro', 'am_michael', 24000),
    'emma': ('kokoro', 'bf_emma', 24000),
    'george': ('kokoro', 'bm_george', 24000),
}
PHRASES = (
    'Ready.',
    'Yes, the build passed.',
    'The blue train arrives at seven on Monday morning.',
    'The next step is to create a small test, then run it before committing the change.',
)


def render(worker, data, rate):
    start = perf_counter()
    worker.stdin.write(struct.pack('<I', len(data)) + data)
    worker.stdin.flush()
    first = None
    size = 0
    while True:
        header = worker.stdout.read(4)
        if len(header) != 4:
            raise RuntimeError('Synthesis worker exited unexpectedly')
        count, = struct.unpack('<I', header)
        if not count:
            return first, perf_counter() - start, size / (rate * 2)
        if count % 2 or count > 32 * 1024 * 1024 or len(worker.stdout.read(count)) != count:
            raise RuntimeError('Incomplete PCM16 block')
        if first is None:
            first = perf_counter() - start
        size += count


def measure(voice, repeats):
    pack, style, rate = VOICES[voice]
    folder = Path(os.environ['LOCALAPPDATA']) / 'Arcane Desktop' / 'Speech' / pack
    if not (folder / 'ready').is_file():
        raise SystemExit(f'Install {pack} from Local services first.')
    command = [folder / 'env/Scripts/python.exe', '-I', '-u',
               Path(__file__).resolve().parents[1] / 'speech' / 'worker.py', pack]
    prefix = (style + '\n').encode() if style else b''
    values = {phrase: [] for phrase in PHRASES}
    start = perf_counter()
    with subprocess.Popen(command, cwd=folder, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as worker:
        render(worker, prefix, rate)
        print(f'{voice}  startup {(perf_counter()-start)*1000:.0f} ms', flush=True)
        for iteration in range(repeats+1):
            for phrase in PHRASES:
                first, elapsed, duration = render(worker, prefix + phrase.encode(), rate)
                if not first or not duration:
                    raise RuntimeError('Missing speech audio')
                if iteration:
                    values[phrase].append((first, elapsed / duration))
    for phrase, results in values.items():
        first, factor = map(median, zip(*results))
        print(f'  {len(phrase):2} chars  median first PCM {first*1000:5.1f} ms  median RTF {factor:.3f}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('voices', choices=VOICES, nargs='+')
    parser.add_argument('--repeats', type=int, default=5)
    options = parser.parse_args()
    if options.repeats < 1:
        parser.error('At least one measured repetition is required.')
    for key in options.voices:
        measure(key, options.repeats)
