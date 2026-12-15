"""Exercise the real Windows controls against three isolated Ninja sidecars without a model."""
import asyncio
import json
from pathlib import Path
import secrets
import subprocess
import tempfile

from peer_handoff import ADAPTER, BUILD, NODE, ROOT, peers, until


async def check(directory):
    async def desktop(mode, adapter=ADAPTER):
        result = await asyncio.to_thread(subprocess.run, [
            BUILD / "Smoke.exe", "--agents", mode, NODE, adapter, directory / "desk"
        ], cwd=ROOT, creationflags=subprocess.CREATE_NO_WINDOW, timeout=25)
        result.check_returncode()

    def requests(page):
        return [m["envelope"] for m in page["messages"] if m["envelope"]["type"] == "handoff"]

    async with peers(directory, secrets.token_hex(16), None, ("studio", "office")) as (desk, studio, office):
        await desktop("send")
        ids = set()
        for peer, client in (("studio", studio), ("office", office)):
            envelope, = requests(await until(lambda: client("p2p_read"), requests))
            assert envelope["to"] == peer and envelope["from"]["streamId"] == "desk"
            assert envelope["payload"]["request"] == "Check Friday’s game night invitation 🎲"
            request_id = envelope["id"]
            ids.add(request_id)
            receipt = dict(peer=peer, request_id=request_id)
            await until(lambda: desk("p2p_receipt", **receipt), lambda item: item["status"] == "stored")
            response = ({"result": "Friday works. 🎲"} if peer == "studio" else {"error": "Calendar unavailable"})
            await client("p2p_respond", peer="desk", request_id=request_id, **response)
            await until(lambda: desk("p2p_receipt", **receipt), lambda item: item["status"] == "responded")
        assert len(ids) == 2
        await desktop("read")
        for client in (studio, office):
            assert len(requests(await client("p2p_read"))) == 1
        assert len([m for m in (await desk("p2p_read"))["messages"]
                    if m["envelope"]["type"] == "command_response"]) == 2
        print("PASS two independent handoffs, replies during Desktop shutdown, no replay or consumed mail")

    async with peers(directory, secrets.token_hex(16), None):
        await desktop("new-room")

    # Lose the second tools/call reply after the sidecar has durably queued its handoff.
    directory = directory / "partial"
    directory.mkdir()
    adapter = directory / ADAPTER.name
    adapter.write_text("const base = " + json.dumps(str(ADAPTER.parent)) + ";\n" + """
const {P2pMcpServer, parseP2pArgs} = require(base + "/vdo-mcp-p2p.js");
const {runMcpStdioLoop} = require(base + "/vdo-mcp-server.js");
class Interrupted extends P2pMcpServer {
  async callTool(name, args) {
    const result = await super.callTool(name, args);
    if (name === "p2p_handoff" && args.peer === "studio") process.exit(1);
    return result;
  }
}
runMcpStdioLoop({serverFactory: config => new Interrupted({...config, ...parseP2pArgs(process.argv.slice(2))})});
""", encoding="utf-8")
    async with peers(directory, secrets.token_hex(16), None, ("studio", "office", "zeta")) as (_, studio, office, zeta):
        await desktop("partial", adapter)
        for client in (studio, office):
            await until(lambda: client("p2p_read"), requests)
        await desktop("uncertain", adapter)
        assert not requests(await zeta("p2p_read"))
        for client in (studio, office):
            assert len(requests(await client("p2p_read"))) == 1
        print("PASS dropped queue reply stops before third recipient, remains uncertain after restart, no resend")


if __name__ == "__main__":
    if not __debug__ or not NODE:
        raise SystemExit("Run with assertions enabled and Node on PATH.")
    with tempfile.TemporaryDirectory(prefix="arcane agent tests ") as folder:
        asyncio.run(asyncio.wait_for(check(Path(folder)), timeout=100))
