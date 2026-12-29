# Optional per-user speech packs. Run with py -3 install.py piper (or whisper).
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.request
import venv

# Archive names and SHA-256 digests from the sherpa-onnx asr-models release.
STREAMING = {
    'xasr': ('x-asr-160ms-streaming-zipformer-transducer-zh-en-punct-int8-2026-06-05',
             '8a6fca056e1a342546edd78be4d50274e2c01898e7b8ae8fc336f6410319c399'),
    'nemotron': ('nemotron-speech-streaming-en-0.6b-160ms-int8-2026-04-25',
                 '0ae73a41cd51599dc7cac9ac083d9d35de53d762ca45923505fde47a3751814b'),
    'nemotron35': ('nemotron-3.5-asr-streaming-0.6b-160ms-int8-2026-06-11',
                   'a81909a1780d84cff16d73c15e13e67d9d81d8839faf14870d507d8499f7a61a'),
}

def install_streaming(pack, dest, python):
    model, digest = STREAMING[pack]
    folder = 'sherpa-onnx-' + model
    files = ['tokens.txt', 'encoder.int8.onnx', 'joiner.int8.onnx',
             'decoder.onnx' if pack == 'xasr' else 'decoder.int8.onnx']
    ready = dest / 'ready'
    if (ready.is_file() and ready.read_text() == digest and python.is_file()
            and all((dest / name).is_file() for name in files)):
        return
    ready.unlink(missing_ok=True)
    venv.create(dest / 'env', with_pip=True)
    subprocess.run([str(python), '-I', '-m', 'pip', '--disable-pip-version-check', 'install',
                    '--only-binary=:all:', '--quiet', 'sherpa-onnx==2.0.4', 'numpy>=1.26,<3'], check=True)
    subprocess.run([str(python), '-I', '-c', 'import sherpa_onnx, numpy'], check=True)
    url = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/' + folder + '.tar.bz2'
    with tempfile.TemporaryDirectory(dir=dest) as temp:
        archive = Path(temp) / 'download'
        with urllib.request.urlopen(url, timeout=120) as response, archive.open('wb') as out:
            shutil.copyfileobj(response, out)
        if checksum(archive) != digest:
            raise ValueError('SHA-256 mismatch for ' + model)
        # Only copy the named model files. Never extract archive paths or scripts.
        wanted = {folder + '/' + name: name for name in files}
        with tarfile.open(archive, 'r|bz2') as tar:
            for member in tar:
                if member.isfile() and member.name in wanted:
                    target = Path(temp) / wanted.pop(member.name)
                    with tar.extractfile(member) as src, target.open('wb') as out:
                        shutil.copyfileobj(src, out)
        if wanted:
            raise ValueError('Incomplete model archive')
        for name in files:
            (Path(temp) / name).replace(dest / name)
    ready.write_text(digest)

# Community CPU exports of Cohere Transcribe 2. Fetch only the ONNX graphs,
# external tensors, vocabulary and attribution. Never run converter scripts.
COHERE = {
    'cohere-transcribe-2.0': (
        'sakurasui/cohere-transcribe-2.0-sherpa-onnx-int8', '547f4f99834883cb3ce964a83d538ea476f5ccfb',
        {
            'encoder.onnx': '667d38fb12725f9bc5f1e3899659752b127ce74843d575306b2ec861554917c7',
            'encoder.onnx.data': '62fbea08306f13c47fb50c0537d3fecf21e1cd69391b54a07b582a7a182adfb5',
            'decoder.onnx': 'f7eebbf5803b4bf586777206ab0ffa5825c2f459f7ca012e9b0ed05e305ca7ea',
            'decoder.onnx.data': 'b58ed114afcb2df6dd40374e6c4ef2bfb89572db10d5ae858a782e947466a5b8',
            'NOTICE': '9131d9a05edcde4f327218ada2b8a1e3bd815b1d0eee8e3692a0bf0340698aeb',
        }),
    'cohere-transcribe-2.0-nano': (
        'sakurasui/cohere-transcribe-2.0-nano-sherpa-onnx-int8', '615e19a1b560ff4da70f1afb44bf6baf183f95f2',
        {
            'encoder.onnx': 'c4ef6ee9a3f15c99b3ee709de848e1336fc1cc4d64480ab2edae7abecf9bf76c',
            'encoder.onnx.data': '3598ea22525ec29c7a4f59b13833fd98c68efb9df9cb84702de1c848307ddece',
            'decoder.onnx': 'ff96a2ed6d20e01e09c5689e8521fab192511cf2c7fdff5bab7d51a001c9e9a4',
            'decoder.onnx.data': '31124db9a39256d88a4ca846cc627ad881b1b3a6a17cc663e660a4abbd5f552e',
            'NOTICE.md': '7d8dfc9ec5e9b0a8bd064fb7a6a091c947ee23254aca5bb3bc9a6417d927ec28',
        })
}

PACKS = {
    'kokoro': (
        'kokoro-onnx==0.7.0',
        'thewh1teagle/kokoro-onnx', 'model-files-v1.0', '',
        {
            'kokoro-v1.0.int8.onnx': '6e742170d309016e5891a994e1ce1559c702a2ccd0075e67ef7157974f6406cb',
            'voices-v1.0.bin': 'bca610b8308e8d99f32e6fe4197e7ec01679264efed0cac9140fe9c29f1fbf7d',
        }),
    'piper-joe': (
        'piper-tts==1.9.1',
        'rhasspy/piper-voices', '787e2bde51f316fdd6727dbe37b765f37c766413',
        'en/en_US/joe/medium/',
        {
            'en_US-joe-medium.onnx': 'abf4b998e34045cbd00eaf050de2de620f81ded6eb8b85a24b022a1c2b3f08d2',
            'en_US-joe-medium.onnx.json': '9b91a652090ffa8a49e36569afa9acc8ead2b3a22a950e8e6ca11914f3e85d56',
            'MODEL_CARD': '4b319248135916e8f5433ce7a9fe5271026b05cb598bab05807b22cb17fd129b',
        }),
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
    if pack not in STREAMING and pack not in PACKS and pack not in COHERE:
        sys.exit('Unknown speech pack.')
    dest = Path(os.environ['LOCALAPPDATA']) / 'Arcane Desktop' / 'Speech' / pack
    dest.mkdir(parents=True, exist_ok=True)
    if pack in STREAMING:
        return install_streaming(pack, dest, dest / 'env' / 'Scripts' / 'python.exe')
    if pack in COHERE:
        repo, revision, files = COHERE[pack]
        package, prefix = 'sherpa-onnx==2.0.4', ''
        files = {**files,
            'tokens.txt': '21ab6cd6f8e45f78021764f2e904e66434ff3a82508463a7f0a218eada320899',
            'LICENSE': 'cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30',
        }
        (dest / 'ready').unlink(missing_ok=True)
    else:
        package, repo, revision, prefix, files = PACKS[pack]
    if pack in ('piper-joe', 'kokoro'):
        # A user can re-install a pack after removing a graph or its runtime.
        (dest / 'ready').unlink(missing_ok=True)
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
        if pack in COHERE:
            packages.extend(['numpy>=1.26,<3', 'av==18.1.1'])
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
                if pack == 'kokoro':
                    url = 'https://github.com/' + repo + '/releases/download/' + revision + '/' + name
                else:
                    url = 'https://huggingface.co/' + repo + '/resolve/' + revision + '/' + prefix + name
                with urllib.request.urlopen(url, timeout=120) as response, tmp.open('wb') as out:
                    shutil.copyfileobj(response, out)
            if checksum(tmp) != digest:
                raise ValueError('SHA-256 mismatch for ' + name)
            tmp.replace(target)
    module = 'piper_tts' if pack in ('piper', 'piper-joe') else 'faster_whisper'
    if pack == 'kokoro':
        module = 'kokoro_onnx, numpy, onnxruntime'
    if pack in COHERE:
        module = 'sherpa_onnx, numpy, av'
    subprocess.run([str(python), '-I', '-c', 'import ' + module], check=True)
    (dest / 'ready').write_text(revision)
    print('Installed ' + pack, flush=True)

if __name__ == '__main__':
    install(sys.argv[1])
