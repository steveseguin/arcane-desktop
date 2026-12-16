"""Pair Windows Desktop with a separate worker, then cut the entire relay before inference."""
import asyncio
import base64
import hashlib
import http.client
import json
from pathlib import Path
import secrets
import shutil
import subprocess
import sys
import tempfile
import time
import zipfile
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from threading import Event, Thread
from urllib.parse import urlsplit

from peer_handoff import NODE, ADAPTER, BUILD, ROOT, peers, process, until, online


@contextmanager
def model_gate(api, started, allow, requests, camera=False, measure=False):
    # Block just the model check until the requester, both sidecars and the relay exit.
    class Gate(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            assert self.path in ("/v1/models", "/v1/chat/completions")
            first = not started.is_set()
            if first:
                assert self.path == "/v1/models" and self.command == "GET"
                started.set()
            assert allow.wait(30)
            if first:
                # This worker was killed at the readiness check. Only forward the retry.
                return
            body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
            if body:
                data = json.loads(body)
                assert set(data) == {"model", "stream", "max_tokens", "messages"}
                assert len(data["messages"]) == 1 and data["messages"][0]["role"] == "user"
                requests.append(data)
                if camera:
                    text, image = data["messages"][0]["content"]
                    assert text == {"type": "text", "text": "Describe my photo."}
                    assert image["type"] == "image_url"
                    prefix, payload = image["image_url"]["url"].split(",", 1)
                    raw = base64.b64decode(payload, validate=True)
                    assert prefix == "data:image/jpeg;base64" and len(raw)<=9600
                    assert raw.startswith(b"\xff\xd8") and raw.endswith(b"\xff\xd9")
                    self.send_response(200)
                    self.end_headers()
                    self.wfile.write(b'data: {"choices":[{"delta":{"content":"Photo received."},"finish_reason":"stop"}]}\n\ndata: [DONE]\n\n')
                    return
            conn = http.client.HTTPConnection("127.0.0.1", api.port, timeout=30)
            try:
                conn.request(self.command, self.path, body or None, {"Content-Type": "application/json"})
                reply = conn.getresponse()
                self.send_response(reply.status)
                self.end_headers()
                if body and data["stream"]:
                    # Pace interruption tests so they reach the UI before the final token.
                    # The two worker processes share a single-slot model. Finish
                    # generation before holding back the first parallel stream.
                    hold = len(requests)==8
                    paced = not measure and (hold or len(requests) in (1,4))
                    try:
                        for line in (list(reply) if hold else reply):
                            self.wfile.write(line)
                            if paced and line.startswith(b"data:"):
                                time.sleep(.18 if hold else .08)
                    except ConnectionError:
                        if not paced:
                            raise
                else:
                    self.wfile.write(reply.read())
            finally:
                conn.close()

        do_POST = do_GET

    with ThreadingHTTPServer(("127.0.0.1", 0), Gate) as gate:
        thread = Thread(target=gate.serve_forever, daemon=True)
        thread.start()
        try:
            yield gate.server_port
        finally:
            allow.set()
            gate.shutdown()
            thread.join()


def direct_measurement(api, request):
    # Same warmed model, input and reply cap as Desktop. This is a local
    # comparison, not a throughput or cross-network benchmark.
    conn = http.client.HTTPConnection("127.0.0.1", api.port, timeout=30)
    start = time.perf_counter()
    first = None
    try:
        conn.request("POST", "/v1/chat/completions", json.dumps(request), {"Content-Type": "application/json"})
        reply = conn.getresponse()
        assert reply.status == 200
        for line in reply:
            if line.strip() == b"data: [DONE]":
                assert first is not None
                print(f"TIMING loopback first={1000*(first-start):.0f}ms total={1000*(time.perf_counter()-start):.0f}ms", flush=True)
                return
            if not first and line.startswith(b"data:"):
                choice = json.loads(line[5:])["choices"][0]
                if choice.get("delta", {}).get("content", "").strip():
                    first = time.perf_counter()
        raise AssertionError("missing stream end")
    finally:
        conn.close()


async def check(directory, engine, model, shared=False, camera=False, measure=False, upgrade=None):
    async def desk(action):
        result = await asyncio.to_thread(subprocess.run, [
            BUILD / "Smoke.exe", "--work", action, NODE, ADAPTER, directory / "desk"
        ], cwd=ROOT, creationflags=subprocess.CREATE_NO_WINDOW, timeout=25,
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace")
        if result.returncode:
            raise RuntimeError(result.stdout or f"Desktop test exited with {result.returncode}")
        for line in result.stdout.splitlines():
            if line.startswith("TIMING "):
                print(line, flush=True)
        return next((s[6:] for s in result.stdout.splitlines() if s.startswith("MATCH ")), None)

    async def read(child, prefix):
        while True:
            line = (await asyncio.wait_for(asyncio.to_thread(child.stdout.readline), 25)).decode().strip()
            if not line:
                raise RuntimeError("Worker closed before " + prefix)
            if line.startswith(prefix) or line.endswith(" " + prefix):
                return line

    async def delivered(client, count):
        # Terminal status precedes delivery. Wait for the inbox, even on a busy host.
        await until(lambda: client("p2p_read", limit=50), lambda page: sum(
            m["envelope"]["type"] == "handoff" for m in page["messages"]) >= count)

    def command(child, line):
        child.stdin.write((line + "\n").encode())
        child.stdin.flush()

    def worker(port, name="studio", legacy=False):
        keys = [] if legacy else ["--key-dir", directory / ("keys-" + name)]
        return process(NODE, scripts / "worker.cjs", "--state-dir", directory / name,
                       "--data-dir", directory / ("private-" + name), *keys,
                       "--model", Path(model).stem, "--port", str(port),
                       graceful=True)

    def close(child):
        command(child, "quit")
        assert child.wait(8) == 0

    scripts = directory / "scripts"
    scripts.mkdir()
    def install(archive=None):
        for filename in ("work.cjs", "worker.cjs"):
            if archive:
                (scripts / filename).write_bytes(archive.read(filename))
            else:
                shutil.copyfile(ROOT / "agents" / filename, scripts / filename)
    if upgrade:
        assert not (shared or camera or measure)
        assert hashlib.sha256(upgrade.read_bytes()).hexdigest() == "7a86112fc54087a660597166cbac15aa715a68b673f9cff1193a95e2c674bced"
        with zipfile.ZipFile(upgrade) as previous:
            install(previous)
    else:
        install()
    room = secrets.token_hex(16)
    started, allow, requests = Event(), Event(), []
    with process(BUILD / "Smoke.exe", "--worker-api", engine, model, graceful=True) as host:
        address = urlsplit((await read(host, "API "))[4:])
        with model_gate(address, started, allow, requests, camera, measure) as port:
            if shared:
                started.set()
                allow.set()
                control = []
                async with peers(directory, room, None, ("studio", "editor"), control) as clients:
                    relay = control[0]
                    with worker(port) as writer, worker(port, "editor") as reviewer:
                        for i, child in enumerate((writer, reviewer)):
                            await desk("worker-editor" if i else "invite")
                            await read(child, "desk invite")
                            command(child, "pair desk both")
                            code = (await read(child, "desk compare ")).split(" ", 2)[2]
                            await delivered(clients[0], 2*i+1)
                            assert code == await desk("worker-code")
                            await desk("confirm")
                            command(child, "confirm desk " + code)
                            await read(child, "desk paired")
                            await delivered(clients[0], 2*i+2)
                        print("PASS independent worker grants", flush=True)
                        await desk("worker-cancel")
                        await asyncio.sleep(1)
                        await desk("worker-live")
                        assert len(requests)==3 and all(r["stream"] for r in requests)
                        original, followup = (r["messages"][0]["content"] for r in requests[1:3])
                        assert original == "Write a short paragraph about a picnic with friends."
                        assert followup.startswith("Previous question: " + original + "\nPrevious answer: ")
                        assert followup.endswith("\nFollow-up: Give that a short title.") and "private saved request" not in followup
                        await asyncio.to_thread(direct_measurement, address, requests[1])
                        print("PASS real streaming, scoped follow-up, WPF stop and draft recovery", flush=True)
                        drop = asyncio.create_task(desk("worker-drop"))
                        for _ in range(180):
                            if drop.done() or (directory / "desk/started.txt").exists():
                                break
                            await asyncio.sleep(.05)
                        command(relay,"offline")
                        await read(relay,"offline")
                        await drop
                        command(relay,"online")
                        pid = int(await asyncio.wait_for(asyncio.to_thread(relay.stdout.readline),10))
                        await online(directory / "desk", pid)
                        await until(lambda: clients[0]("p2p_status"), lambda s:s["peersConnected"]==2)
                        assert len(requests)==4
                        print("PASS live disconnect leaves a partial answer and does not retry", flush=True)
                        allow.clear()
                        await desk("worker-team")
                        await desk("worker-team-ready")
                        command(relay,"offline")
                        await read(relay,"offline")
                        assert len(requests)==4
                        allow.set()
                        await read(reviewer,"finished · reviewer with studio")
                        await read(writer,"finished · writer with editor")
                        assert len(requests)==7 and not any(r["stream"] for r in requests[4:])
                        print("PASS direct draft, feedback and revision with controller sidecar offline", flush=True)
                        command(relay,"online")
                        pid = int(await asyncio.wait_for(asyncio.to_thread(relay.stdout.readline),10))
                        await online(directory / "desk", pid)
                        await until(lambda: clients[0]("p2p_status"), lambda s:s["peersConnected"]==2)
                        await desk("worker-team-result")
                        await desk("worker-team-result")
                        assert len(requests)==7
                        await desk("worker-parallel")
                        assert len(requests)==9 and requests[7]["messages"][0]["content"]==original
                        assert requests[8]["messages"][0]["content"]=="Say hello in two words."
                        print("PASS concurrent worker chats, separate drafts and interruption", flush=True)
                        close(writer)
                        close(reviewer)
                        print("PASS reconnect, one final answer with optional review and no repeat",flush=True)
                return
            # Start the real worker in the same private profile as this sidecar.
            async with peers(directory, room, None) as clients:
                await desk("invite")
                with worker(port, legacy=bool(upgrade)) as child:
                    await read(child, "desk invite")
                    command(child, "pair desk vision" if camera else "pair desk live" if measure else "pair desk")
                    code = (await read(child, "desk compare ")).split(" ", 2)[2]
                    await delivered(clients[0], 1)
                    assert code == await desk("worker-code")
                    await desk("confirm")
                    command(child, "confirm desk " + code)
                    await read(child, "desk paired")
                    await delivered(clients[0], 2)
                    if measure:
                        started.set()
                        allow.set()
                        for _ in range(3):
                            await desk("worker-speed")
                            await asyncio.to_thread(direct_measurement, address, requests[-1])
                        assert len(requests)==3
                        close(child)
                        return
                    if camera:
                        started.set()
                        allow.set()
                        await desk("worker-photo")
                        assert len(requests)==1
                        close(child)
                        print("PASS OBS preview, discard, retake and encrypted JPEG to simulated vision endpoint")
                        return
                    await desk("worker-send")
                    await read(child, "running")
                    assert await asyncio.to_thread(started.wait, 8)
                    assert not requests
                    # Terminate during inference. No model POST has reached the local endpoint.
                    child.kill()
                    child.wait()
            print("PASS separate worker granted text inference, interrupted after durable start")
            if upgrade:
                journal = directory / "private-studio" / "worker.sqlite"
                assert b"one-line party invitation" in journal.read_bytes()
                with zipfile.ZipFile(BUILD / "Arcane-Worker-0.12.0.zip") as package:
                    install(package)
                for filename in ("work.cjs", "worker.cjs"):
                    assert (scripts / filename).read_bytes() == (ROOT / "agents" / filename).read_bytes()
                before = journal.read_bytes()
                location = subprocess.check_output([
                    NODE, scripts / "worker.cjs", "--paths", "--state-dir", directory / "studio",
                    "--data-dir", journal.parent, "--key-dir", directory / "keys-studio"
                ], encoding="utf-8", timeout=10)
                assert str(journal.parent) in location and str(directory / "keys-studio") in location
                assert before == journal.read_bytes() and not (directory / "keys-studio").exists()
                print("PASS backup lookup leaves the previous journal and key directory untouched")
            with worker(port) as child:
                allow.set()
                await read(child, "finished")
                close(child)
            assert len(requests) == 1
            if upgrade:
                assert (directory / "keys-studio" / "journal.key").is_file()
                assert b"one-line party invitation" not in journal.read_bytes()
                assert b"arcane-sealed-v1." in journal.read_bytes()
                print("PASS published 0.10 worker to current package with original pairing, encrypted job and one model call")
            assert requests[0]["messages"][0]["content"].endswith("Return just the finished document in plain text, without commentary.")
            print("PASS remote document completed with controller, relay and both sidecars down")
    async with peers(directory, room, None):
        with worker(port) as child:
            await read(child, "finished")
            await desk("worker-result")
            await desk("worker-result")
            close(child)
    assert len(requests) == 1
    print("PASS one saved answer recovered twice with model closed")


if __name__ == "__main__":
    if not __debug__ or not NODE:
        raise SystemExit("Run with assertions enabled and Node on PATH.")
    upgrade = Path(sys.argv[sys.argv.index("--upgrade")+1]) if "--upgrade" in sys.argv[3:] else None
    with tempfile.TemporaryDirectory(prefix="arcane worker ", dir=BUILD / "ninja-check") as folder:
        asyncio.run(asyncio.wait_for(check(Path(folder), *sys.argv[1:3], shared="--collaborate" in sys.argv[3:],
                                            camera="--photo" in sys.argv[3:], measure="--measure" in sys.argv[3:],
                                            upgrade=upgrade), 140))
