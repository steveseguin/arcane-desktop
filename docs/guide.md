# Get help while using another app

To give another AI client access to Arcane itself, see [Arcane’s MCP server](mcp.md).

These features are in the Windows source build. Keep your Arcane conversation beside your work with the pin at the top right. Pinning keeps the same model, chat and draft. Click the pin again to return. Ctrl+Alt+Space works inside Desktop. To bring it forward from another app, enable the shortcut in **Advanced → Local services → Desktop** and save.

## Ask about SSNapp

1. In SSNapp choose **File → Local AI / Automation**, enable the local API and restart SSNapp. In the same menu choose **Copy MCP Setup**.
2. Open **Apps** beside Voice in Arcane. Choose **SSNapp**, paste the setup and click **Enable**. Check the program, arguments and local control address. A local adapter runs with your account’s permissions.
3. With your model loaded, type or say “Check SSNapp status” or “List my SSNapp sources.” Review the proposed action. Click **Run once** to use it, or **Cancel**. When a model guesses wrong, choose a different tool. **Tool details** shows its input format.

Arcane runs one approved action per question. It sends the listed arguments to the app. The selected answer model receives the question and a text excerpt of the result. On a connected server that can include private information. A reply can quote it. If a call is interrupted, check the app before trying again.

## Add another app

The library also includes [Microsoft Learn](https://learn.microsoft.com/en-us/training/support/mcp-developer-reference) and [OpenAI Docs](https://developers.openai.com/mcp). Choose **Add an app** to name your own. Paste an HTTPS or local HTTP MCP endpoint, or a setup with one `mcpServers` entry. For a local program use a full path to an installed Windows executable and an array of arguments. Only SSNapp’s loopback `SSAPP_CONTROL_URL` environment setting is supported. Leave out credentials, environment secrets and keys. OAuth and authenticated MCP servers are outside this version.

Connection settings are encrypted for your Windows account in `%LOCALAPPDATA%\Arcane Desktop\settings.apps`. Choose **Turn off** to disable an app or **Forget** to remove a custom entry. Apps start off each time you launch Desktop. An explicit typed request such as “Use Microsoft Learn to find the Windows audio guide” offers to open the setup card. Voice can use apps you already enabled.

Ordinary chat skips discovery. On a name match Desktop opens one [MCP connection](https://modelcontextprotocol.io/specification/2025-06-18/basic/transports) over stdio or Streamable HTTP. Common SSNapp reads skip a model round trip. For other tools the selected model sees your request and up to five matching tool summaries. The review lists the discovered tools. Desktop sends up to 3,200 characters of returned text to the answer model. Tool output cannot trigger another tool. Raw input, structured output, manual tools, attached files, retries and the browser API bypass Apps.

## Show Arcane what you see

Choose a vision model. With a text-only iGPU worker you can use a vision-enabled Arcane server. Install Whisper under **Advanced → Local services → Speech** for voice guidance.

- For a still, open **Camera**, take a photo and review it. Or click the window icon, choose a window and inspect its preview. **Add to message** attaches a snapshot to the draft. Like other chat images, it can be sent again with later questions.
- For a live guide, start with an empty draft. Choose **Guide by voice** in the camera or window preview. Check the model destination. Click **Start sharing** and ask “What should I click next?” Click **Stop sharing** or press Esc to finish. Minimizing Desktop also stops capture.
- The preview updates locally. Each spoken turn sends one recent view, resized to at most 1,024 pixels on its longer side, along with the conversation. Guide images stay out of chat history. The question and answer can be saved according to your chat settings. The selected server may retain requests. App tools receive only the arguments you approve.

Some Windows apps return blank or incomplete pictures. Inspect the preview before sharing. Minimized, closed and fully black or white windows stop capture. If the preview is wrong, attach an image manually. No full-screen fallback runs.

## Reproduce the checks

Run `.\build.ps1 -Test` first. These optional checks use the test executable from that build.

- `Smoke.exe --docs-mcp` lists tools at both public documentation endpoints without calling them.
- `Smoke.exe --ssapp <node.exe> <ssapp-mcp.js> [<arcane.exe> <model.gguf>]` uses the SSNapp adapter with a simulated loopback control API. The extended form reviews only the fixture status call and generates an answer on Arcane. Use full paths.
- `Smoke.exe --voice-timing <arcane.exe> <model.gguf>` uses Piper to make six recorded questions and measures English recognition, first visible text, generation completion and first PCM. It runs without microphone capture or speaker playback. Install Whisper and Piper first. Installing Tiny selects it for this benchmark.
- `Smoke.exe --voice-check` tests a generated red window, OBS Virtual Camera when it is the only camera, and a synthetic spoken question about a red image with a local vision model on port 11434. Camera frames are discarded locally.
