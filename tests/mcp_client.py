"""Interactive machine check. Requires the Python MCP SDK and a local Arcane engine."""
import asyncio
import base64
from pathlib import Path
import subprocess
import sys
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

BUILD = Path(__file__).resolve().parents[1] / "build"


async def run(engine, model):
    # The test host owns an isolated workspace and refuses to start if another
    # Arcane instance already owns MCP in this Windows session.
    host = subprocess.Popen([BUILD / "Smoke.exe", "--mcp-host", engine, model],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        assert (await asyncio.to_thread(host.stdout.readline)).strip() == b"READY", "Could not start test host"
        parameters = StdioServerParameters(command=str(BUILD / "ArcaneDesktop.exe"), args=["--arcane-mcp"])
        async with stdio_client(parameters) as (r, w), ClientSession(r, w) as session:
            info = await session.initialize()
            tools = await session.list_tools()
            print(info.serverInfo.name, len(tools.tools), "tools")

            async def call(name, **args):
                result = await session.call_tool("arcane_" + name, args)
                assert not result.isError, (name, result.structuredContent)
                return result

            status = (await call("get_status")).structuredContent
            assert status["loaded"] and not status["browser_api"]
            await call("get_capabilities")
            await call("get_hardware")
            models = (await call("list_models")).structuredContent["models"]
            selected = next(entry for entry in models if entry["selected"])
            await call("set_draft", text="Draft preserved")
            response = await call("generate", prompt="What is two plus two? Answer briefly.", max_tokens=64)
            print("Isolated model response", response.structuredContent["text"][:100])
            assert (await call("get_draft")).structuredContent["text"] == "Draft preserved"
            await call("new_chat")
            await call("set_chat_options", limit=128, temperature=0)
            response = await call("send_message", prompt="Name a color. Answer in one word.")
            assert response.structuredContent["text"]
            await call("branch_chat")
            assert len((await call("list_chats")).structuredContent["chats"]) == 3
            assert len((await call("get_chat")).structuredContent["turns"]) == 2
            await call("create_project", request="Make a game")
            note = (await call("save_creation", title="Meeting", format="md", text="Piano at seven")).structuredContent["file"]
            assert (await call("read_creation", file=note)).structuredContent["text"] == "Piano at seven"
            await call("copy_creation", file=note)
            assert len((await call("list_creations")).structuredContent["files"]) == 3
            await call("list_apps")
            print("PASS chat, model, drafts, files and branching")
            voices = (await call("list_voices")).structuredContent
            if voices["transcription"] and len(voices["voices"]) > 1:
                speech = await call("synthesize", text="The blue train arrives at seven on Monday morning.")
                audio = next(c for c in speech.content if c.type == "audio")
                assert base64.b64decode(audio.data).startswith(b"RIFF")
                result = await call("transcribe", audio=audio.data)
                assert "train" in result.structuredContent["text"].lower()
                print("PASS speech to MCP audio to transcript")
                saved = await call("save_speech", text="Save this recording.", title="A recording")
                assert saved.structuredContent["file"].endswith(".wav")
            long_call = asyncio.create_task(call_raw(session, "generate", prompt="Write a long detailed book about snow in 50 chapters.", max_tokens=2048))
            for _ in range(100):
                if (await call("get_status")).structuredContent["busy"]:
                    break
                await asyncio.sleep(.02)
            assert (await call("cancel")).structuredContent["requested"]
            assert (await long_call).isError
            await call("unload_model")
            await call("load_model", id=selected["id"])
            assert (await call("generate", prompt="Say hello", max_tokens=32)).structuredContent["text"]
            print("PASS cancellation, model reload and recovery")
            # Tiny models sometimes give a long list for an unconstrained request.
            await call("new_chat")
            await call("set_chat_options", limit=128, temperature=0)
            color = await call_raw(session, "send_message", prompt="Name a color.")
            if color.isError:
                assert color.structuredContent["code"] == "incomplete" and "128 tokens" in color.structuredContent["message"]
                chat = (await call("get_chat")).structuredContent
                assert chat["total"] == 2 and chat["turns"][1]["text"]
                print("PASS reply limit explained and partial answer retained")
            else:
                assert color.structuredContent["text"]
                print("PASS open-ended color question")
    finally:
        if host.poll() is None:
            host.stdin.close()
            try:
                host.wait(timeout=12)
            except subprocess.TimeoutExpired:
                host.terminate()
                host.wait()


async def call_raw(session, name, **args):
    return await session.call_tool("arcane_" + name, args)


if __name__ == "__main__":
    asyncio.run(asyncio.wait_for(run(*sys.argv[1:]), timeout=150))
