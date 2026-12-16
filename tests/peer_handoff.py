"""Optional Windows integration check. Only the fixed fixture can invoke the local model."""
import argparse
import asyncio
import json
import os
from pathlib import Path
import secrets
import shutil
import sqlite3
import subprocess
import tempfile
from contextlib import AsyncExitStack, asynccontextmanager, closing, contextmanager

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
PACKAGES = BUILD / "ninja-check/node_modules/@vdoninja"
NINJA = Path(os.environ.get("ARCANE_TEST_NINJA", PACKAGES / "ninja-p2p")).resolve()
ADAPTER = PACKAGES / "mcp/scripts/vdo-mcp-p2p.js"
NODE = shutil.which("node")
PROMPT = "What is two plus two? Answer briefly."


@contextmanager
def process(*args, cwd=ROOT, env=None, graceful=False):
    child = subprocess.Popen(args, cwd=cwd, env=env, creationflags=subprocess.CREATE_NO_WINDOW,
                             stdin=subprocess.PIPE, stdout=subprocess.PIPE if graceful else subprocess.DEVNULL)
    try:
        yield child
    finally:
        if graceful and child.poll() is None:
            try:
                child.stdin.write(b"stop\n")
                child.stdin.flush()
            except BrokenPipeError:
                pass
        child.stdin.close()
        if graceful:
            try:
                child.wait(timeout=10)
            except subprocess.TimeoutExpired:
                pass
            child.stdout.close()
        if child.poll() is None:
            child.terminate()
            child.wait(timeout=10)


@asynccontextmanager
async def mcp(program, *args):
    params = StdioServerParameters(command=str(program), args=[str(a) for a in args])
    async with stdio_client(params) as streams, ClientSession(*streams) as session:
        await session.initialize()

        async def call(name, **arguments):
            reply = await session.call_tool(name, arguments)
            if reply.isError:
                raise RuntimeError(name + " failed")
            return reply.structuredContent or json.loads(reply.content[0].text)

        yield call


async def until(probe, ready):
    for _ in range(150):
        value = await probe()
        if ready(value):
            return value
        await asyncio.sleep(.1)
    raise TimeoutError("Peer state did not converge")


def controller(wsl, script, *args):
    if not wsl:
        return [NODE, script, *args]
    # Windows and WSL share the fixture files. Only the requester sees the desk inbox.
    def linux(arg):
        if isinstance(arg, Path):
            return "/mnt/" + arg.drive[0].lower() + arg.as_posix()[2:]
        return arg
    return ["wsl.exe", "-d", wsl, "--exec", "node", linux(script), *map(linux, args)]


async def online(state, pid):
    async def connected():
        try:
            session = json.loads((state / "session.json").read_text())
            return session["pid"] == pid and session["connected"] and session["transport"] == "http"
        except (OSError, ValueError):
            return False

    await until(connected, bool)


@asynccontextmanager
async def peers(directory, room, wsl, workers=("studio",), control=None):
    # No external signaling, existing peer profiles, shares or wake hooks.
    env = {k: os.environ[k] for k in ("SystemRoot", "TEMP", "TMP", "PATH") if k in os.environ}
    opts = dict(room=room, token=secrets.token_hex(32), key=secrets.token_hex(32))
    desk_dir = directory / "desk"
    desk_command = controller(wsl, ADAPTER, "--state-dir", desk_dir)
    with process(*controller(wsl, ROOT / "tests/peer_fixture.cjs"), graceful=True) as relay:
        relay.stdin.write((json.dumps(dict(opts, state=str(desk_command[-1]))) + "\n").encode())
        relay.stdin.flush()
        port, pid = map(int, (await asyncio.to_thread(relay.stdout.readline)).split())
        await online(desk_dir, pid)
        if control is not None:
            control.append(relay)

        async def reachable():
            try:
                _, stream = await asyncio.wait_for(asyncio.open_connection("127.0.0.1", port), 1)
                stream.close()
                await stream.wait_closed()
                return True
            except (OSError, asyncio.TimeoutError):
                return False

        if wsl:
            await until(reachable, bool)  # WSL localhost forwarding can start late.
        env.update(NINJA_RELAY_URL=f"http://127.0.0.1:{port}", NINJA_RELAY_TOKEN=opts["token"],
                   NINJA_RELAY_KEY=opts["key"])
        async with AsyncExitStack() as stack:
            clients = [await stack.enter_async_context(mcp(*desk_command))]
            for worker in workers:
                state = directory / worker
                sidecar = stack.enter_context(process(
                    NODE, NINJA / "dist/cli.js", "agent", "--id", worker, "--state-dir", state,
                    "--transport", "http", "--room", room, env=env, cwd=directory))
                await online(state, sidecar.pid)
                clients.append(await stack.enter_async_context(mcp(NODE, ADAPTER, "--state-dir", state)))
            for peer in clients:
                await until(lambda: peer("p2p_status"), lambda status: status["peersConnected"] == len(workers))
            yield tuple(clients)


async def handoff(desk, studio, task, db):
    sent = await desk("p2p_handoff", peer="studio", request=json.dumps(task))
    request_id = sent["request_id"]
    await until(lambda: desk("p2p_receipt", peer="studio", request_id=request_id),
                lambda receipt: receipt["status"] == "stored")
    messages = (await studio("p2p_read"))["messages"]
    found = [m["envelope"] for m in messages if m["envelope"]["id"] == request_id]
    assert len(found) == 1 and found[0]["from"]["streamId"] == "desk"
    assert found[0]["type"] == "handoff"
    received = json.loads(found[0]["payload"]["request"])
    assert received == task and received["prompt"] == PROMPT
    with db:
        saved = db.execute("INSERT OR IGNORE INTO jobs VALUES(?,?,?,NULL)",
                           (received["id"], received["prompt"], request_id))
    return request_id, saved.rowcount


async def check(directory, engine, model, wsl):
    room = secrets.token_hex(16)
    task = {"id": secrets.token_hex(16), "prompt": PROMPT}
    journal = directory / "studio.sqlite"
    with closing(sqlite3.connect(journal)) as db:
        db.execute("CREATE TABLE jobs(id TEXT PRIMARY KEY, prompt TEXT, request_id TEXT, answer TEXT)")
        async with peers(directory, room, wsl) as (desk, studio):
            _, inserted = await handoff(desk, studio, task, db)
            assert inserted == 1
            print("PASS two Ninja MCP peers, stored handoff and local acceptance")

    # Both sidecars and the entire relay are gone. Run from the saved input.
    with closing(sqlite3.connect(journal)) as db:
        job, prompt = db.execute("SELECT id, prompt FROM jobs WHERE answer IS NULL").fetchone()
        assert prompt == PROMPT
        with process(BUILD / "Smoke.exe", "--mcp-host", engine, model, graceful=True) as host:
            assert (await asyncio.to_thread(host.stdout.readline)).strip() == b"READY"
            async with mcp(BUILD / "ArcaneDesktop.exe", "--arcane-mcp") as arcane:
                status = await arcane("arcane_get_status")
                assert status["loaded"] and not status["browser_api"]
                result = await arcane("arcane_generate", prompt=prompt, max_tokens=64)
                assert result["text"].strip()
                with db:
                    db.execute("UPDATE jobs SET answer=? WHERE id=?", (result["text"], job))
        print("PASS local Arcane inference with the entire test network stopped")

    # A fresh relay has no history. Reopen the database and use the retained sidecar state.
    with closing(sqlite3.connect(journal)) as db:
        async with peers(directory, room, wsl) as (desk, studio):
            async def deliver(request_id):
                prompt, answer = db.execute("SELECT prompt, answer FROM jobs WHERE id=?", (task["id"],)).fetchone()
                assert prompt == PROMPT and answer
                await studio("p2p_respond", peer="desk", request_id=request_id, result={"id": task["id"], "answer": answer})
                receipt = await until(lambda: desk("p2p_receipt", peer="studio", request_id=request_id),
                                      lambda item: item["status"] == "responded")
                response = next(e["payload"] for e in receipt["receipts"] if e["type"] == "command_response")
                assert response["ok"] and response["result"] == {"id": task["id"], "answer": result["text"]}

            original, = db.execute("SELECT request_id FROM jobs WHERE id=?", (job,)).fetchone()
            await deliver(original)
            print("PASS result recovered after restarting relay, peer processes and journal")
            repeated, inserted = await handoff(desk, studio, task, db)
            assert original != repeated and inserted == 0
            await deliver(repeated)
            print("PASS second delivery ID for the same task returned the saved answer with the model closed")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("engine", type=Path)
    parser.add_argument("model", type=Path)
    parser.add_argument("--wsl", metavar="DISTRO", help="Run the requester and loopback relay in a WSL distribution")
    args = parser.parse_args()
    if not __debug__ or not NODE:
        raise SystemExit("Run with assertions enabled and Node on PATH.")
    with tempfile.TemporaryDirectory(prefix="arcane-peers-") as folder:
        asyncio.run(asyncio.wait_for(check(Path(folder), args.engine.resolve(), args.model.resolve(), args.wsl),
                                     timeout=120))
