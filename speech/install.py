# Optional per-user speech packs. Run with py -3 install.py piper (or whisper).
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import urllib.request
import venv

PACKS = {
    'tiny': (
        None, 'Systran/faster-whisper-tiny.en', '0d3d19a32d3338f10357c0889762bd8d64bbdeba', '',
        {
            'model.bin': '1a5afae06a4db91c975c9a9d78be5cc110ee4ea022ad57d55492e4550e936b2a',
            'config.json': '14b1b421a90349bc551b881461426b561a874049cb9e4c4864f2ca384f6a7cc5',
            'tokenizer.json': '929c5252409436dce1b38a75d1abbcb5e132d170d8e324e4e04ed915fa2d22df',
            'vocabulary.txt': 'ff77588746d3a2595d32ab5b69ffd7b95ce2441ac57533cb66fc3eb575a115cf',
        }),
    'piper': (
        'piper-tts==1.9.1',
        'rhasspy/piper-voices', '787e2bde51f316fdd6727dbe37b765f37c766413',
        'en/en_US/ljspeech/medium/',
        {
            'en_US-ljspeech-medium.onnx': '6f52a751e2349abe7a76735eb09dc1875298c77ea2342ffd2fef79ff81b87f22',
            'en_US-ljspeech-medium.onnx.json': '141d612cc0a95ed7efc1ca936b845c2364967f2e9217c5dbfcf69fc4d6c65860',
            'MODEL_CARD': 'fbee1529c89d36b3fe76d7e9f3f832dce17f44900a52d76a9bda735654766b4d',
        }),
    'whisper': (
        'faster-whisper==1.2.1',
        'Systran/faster-whisper-small', '536b0662742c02347bc0e980a01041f333bce120', '',
        {
            'model.bin': '3e305921506d8872816023e4c273e75d2419fb89b24da97b4fe7bce14170d671',
            'config.json': 'b55496ac7940a7ae47d2c01eab40edfd8701feec1229d9cce3b40014383fb828',
            'tokenizer.json': 'fb7b63191e9bb045082c79fd742a3106a12c99513ab30df4a0d47fa6cb6fd0ab',
            'vocabulary.txt': '34ce3fe1c5041027b3f8d42912270993f986dbc4bb34cf27f951e34a1e453913',
        })
}

def checksum(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()

def install(pack):
    if sys.version_info < (3, 11) or sys.maxsize < 2**32:
        sys.exit('Use 64-bit Python 3.11 or newer.')
    package, repo, revision, prefix, files = PACKS[pack]
    dest = Path(os.environ['LOCALAPPDATA']) / 'Arcane Desktop' / 'Speech' / pack
    dest.mkdir(parents=True, exist_ok=True)
    if (dest / 'ready').exists():
        print('Already installed')
        return
    runtime = dest.parent / 'whisper' if pack == 'tiny' else dest
    python = runtime / 'env' / 'Scripts' / 'python.exe'
    if package:
        print('Preparing Python packages for ' + pack, flush=True)
        venv.create(runtime / 'env', with_pip=True)
        # faster-whisper 1.2.1 still passes metadata_errors, removed in PyAV 19.
        packages = [package, 'av==18.1.1'] if pack == 'whisper' else [package]
        subprocess.run([str(python), '-I', '-m', 'pip', '--disable-pip-version-check', 'install',
                        '--only-binary=:all:', '--quiet', *packages], check=True)
    elif not python.exists():
        sys.exit('Install Whisper Small first.')
    cache = Path.home() / '.cache/huggingface/hub' / ('models--' + repo.replace('/', '--')) / 'snapshots' / revision
    with tempfile.TemporaryDirectory(dir=dest) as temp:
        for name, digest in files.items():
            print('Checking ' + name, flush=True)
            target = dest / name
            if target.is_file() and checksum(target) == digest:
                continue
            tmp = Path(temp) / name
            source = cache / prefix / name
            if source.is_file() and checksum(source) == digest:
                shutil.copyfile(source, tmp)
            else:
                url = 'https://huggingface.co/' + repo + '/resolve/' + revision + '/' + prefix + name
                with urllib.request.urlopen(url, timeout=120) as response, tmp.open('wb') as out:
                    shutil.copyfileobj(response, out)
            if checksum(tmp) != digest:
                raise ValueError('SHA-256 mismatch for ' + name)
            tmp.replace(target)
    module = 'piper_tts' if pack == 'piper' else 'faster_whisper'
    subprocess.run([str(python), '-I', '-c', 'import ' + module], check=True)
    (dest / 'ready').write_text(revision)
    print('Installed ' + pack, flush=True)

if __name__ == '__main__':
    install(sys.argv[1])
