"""Pair two isolated WPF profiles and finish a text request with all transport offline."""
import asyncio
from pathlib import Path
import secrets
import subprocess
import tempfile

from peer_handoff import NODE, ADAPTER, BUILD, ROOT, peers, until


async def check(directory):
    async def drive(who, mode):
        result = await asyncio.to_thread(subprocess.run, [
            BUILD / "Smoke.exe", "--work", mode, NODE, ADAPTER, directory / who
        ], cwd=ROOT, creationflags=subprocess.CREATE_NO_WINDOW, timeout=24,
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace")
        if result.returncode:
            raise RuntimeError(result.stdout or f"Desktop test exited with {result.returncode}")
        return next((s for s in result.stdout.splitlines() if s.startswith("MATCH ")), None)

    def handoffs(page):
        return [m["envelope"]["payload"]["request"] for m in page["messages"]
                if m["envelope"]["type"] == "handoff"]

    async def received(client, count):
        messages = await until(lambda: client("p2p_read", limit=50), lambda page: len(handoffs(page)) >= count)
        mail = handoffs(messages)
        assert all(m.startswith("Arcane Work v1 ") and "school fair" not in m and "Saturday" not in m for m in mail)

    room = secrets.token_hex(16)
    async with peers(directory, room, None) as (desk, studio):
        invite = asyncio.create_task(drive("desk", "invite-wait"))
        await received(studio, 1)
        code = await drive("studio", "compare")
        await received(desk, 1)
        assert code and code == await invite
        print("PASS foreground pairing update without a manual refresh")
        assert code and code == await drive("desk", "code")
        await drive("desk", "confirm")
        await received(studio, 2)
        await drive("studio", "confirm")
        await received(desk, 2)
        print("PASS matching codes, two independent confirmations across Desktop restarts")
        await drive("desk", "request")
        await received(studio, 3)
        await drive("studio", "review")
        await received(desk, 4)
        print("PASS encrypted request, local review and acceptance")

    await drive("studio", "finish")
    print("PASS saved answer with both Ninja sidecars and the loopback relay stopped")
    async with peers(directory, room, None) as (desk, studio):
        await received(desk, 6)
        await drive("desk", "result")
        await drive("desk", "result")
        await drive("desk", "followup")
        print("PASS recovered final answer in a fresh controller, repeated refresh")
        await received(studio, 4)
        await drive("studio", "writing")
        print("PASS remote stop while composing, local draft retained without Send")
        await drive("desk", "mcp-assign")
        await drive("studio", "mcp-reply")
        await drive("desk", "mcp-result")
        print("PASS MCP delegation, human approval, agent reply and reconnect")


if __name__ == "__main__":
    if not __debug__ or not NODE:
        raise SystemExit("Run with assertions enabled and Node on PATH.")
    with tempfile.TemporaryDirectory(prefix="arcane pair ") as folder:
        asyncio.run(asyncio.wait_for(check(Path(folder)), timeout=120))
