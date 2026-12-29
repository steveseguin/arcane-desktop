"""Score the local Windows recording workers on one LibriSpeech clip per speaker.

Pass test-clean.tar.gz and/or test-other.tar.gz from OpenSLR 12. Nothing is
downloaded, extracted to disk or sent to a service. Run from the main checkout.
"""
import argparse
import hashlib
import os
from pathlib import Path, PurePosixPath
import re
from statistics import median
import struct
import subprocess
import sys
import tarfile
from time import perf_counter
import unicodedata


PACKS = ('cohere-transcribe-2.0', 'cohere-transcribe-2.0-nano', 'whisper')
ARCHIVES = {
    '32fa31d27d2e1cad72775fee3f4849a9': ('test-clean', 40),
    'fb5a50374b501bb3bac4815ee91d3135': ('test-other', 33),
}


def recordings(path):
    # Match the corpus publisher's archive IDs. Archive order determines the sample.
    with path.open('rb') as source:
        digest = hashlib.file_digest(source, 'md5').hexdigest()
    if digest not in ARCHIVES:
        raise ValueError(f'Expected the original OpenSLR 12 test archive, got {path}')
    name, expected = ARCHIVES[digest]
    transcripts, speakers = {}, {}
    with tarfile.open(path, 'r|gz') as archive:
        for item in archive:
            if not item.isfile():
                continue
            if item.name.endswith('.trans.txt'):
                for line in archive.extractfile(item).read().decode('utf-8').splitlines():
                    key, text = line.split(' ', 1)
                    transcripts[key] = text
            elif item.name.endswith('.flac'):
                key = PurePosixPath(item.name).stem
                speaker = key.split('-')[0]
                if speaker not in speakers:
                    speakers[speaker] = key, archive.extractfile(item).read()
    if len(speakers) != expected:
        raise ValueError('Unexpected speaker count')
    return name, [(audio, words(transcripts[key])) for key, audio in sorted(speakers.values())]


def words(text):
    return re.findall(r"\w+(?:'\w+)?", unicodedata.normalize('NFKC', text.lower().replace('\u2019', "'")))


def errors(reference, hypothesis):
    row = list(range(len(hypothesis) + 1))
    for i, a in enumerate(reference, 1):
        before, row = row, [i]
        for j, b in enumerate(hypothesis, 1):
            row.append(min(before[j] + 1, row[-1] + 1, before[j-1] + (a != b)))
    return row[-1]


def transcribe(worker, audio):
    worker.stdin.write(struct.pack('<I', len(audio)) + audio)
    worker.stdin.flush()
    result = bytearray()
    while True:
        header = worker.stdout.read(4)
        if len(header) != 4:
            raise RuntimeError('Recording worker stopped unexpectedly')
        size, = struct.unpack('<I', header)
        if not size:
            return result.decode().strip()
        block = worker.stdout.read(size)
        if len(block) != size or block.startswith(b'\0'):
            raise RuntimeError('Worker could not decode a recording')
        result.extend(block)


def measure(name, clips, pack):
    base = Path(os.environ['LOCALAPPDATA']) / 'Arcane Desktop' / 'Speech' / pack
    if not (base / 'ready').is_file():
        sys.exit(f'Install {pack} in Desktop first.')
    worker = Path(__file__).resolve().parents[1] / 'speech' / 'worker.py'
    command = [base / 'env/Scripts/python.exe', '-I', '-u', worker, pack]
    if pack != 'whisper':
        command.append('en')
    times = []
    misses = total = 0
    start = perf_counter()
    with subprocess.Popen(command, cwd=base, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as process:
        transcribe(process, b'')
        cold = perf_counter() - start
        for audio, reference in clips:
            start = perf_counter()
            result = transcribe(process, audio)
            times.append(perf_counter() - start)
            misses += errors(reference, words(result))
            total += len(reference)
    print(f'{name} {pack} ({len(times)} clips)  WER {misses}/{total} = {misses/total:.2%}  '
          f'load {cold:.2f}s  warm median {median(times)*1000:.0f}ms', flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archives', nargs='+', type=Path)
    parser.add_argument('--pack', action='append', choices=PACKS, help='Repeat to select multiple packs. Defaults to all three.')
    args = parser.parse_args()
    for archive_path in args.archives:
        label, samples = recordings(archive_path)
        for key in args.pack or PACKS:
            measure(label, samples, key)
