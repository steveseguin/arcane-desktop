# Arcane for Mac

This experimental SwiftUI client runs on macOS 14 or later. It connects to an Arcane server on your network or the same machine. The server runs the model. This build includes no Intel GPU runtime, model download or Metal inference engine. It uses the Mac’s built-in voices and on-device speech recognition.

## Build and run

Use Xcode with Swift 5.9 or newer. From the repository root on a Mac, run the following commands.

```sh
bash macos/build.sh
open macos/.build/Arcane.app
```

The script runs Swift tests, produces an ad hoc signed app and writes `macos/.build/Arcane-macOS.zip`. A [GitHub Actions build](https://github.com/steveseguin/arcane-desktop/actions/workflows/macos.yml) also uploads that ZIP for testing. It is built for the runner’s architecture and has no Developer ID signature or notarization.

## Connect

1. Load a model on your [Arcane server](https://github.com/steveseguin/b70-optimization-lab/tree/main/arcane). Enter the trusted server’s root URL. The starting address `http://127.0.0.1:8001` points to the Mac itself. Use HTTPS for a remote server.
2. Click **Find models**. When prompted, select a model and click **Connect**. The client checks Arcane’s health response for the selected model. A `+ctx` model can retain notes on the server.
3. Type a message and send it. The pin keeps this window above other apps. **Stop** or Escape interrupts the active response or audio. Disconnecting clears the chat and draft on this Mac.

If you already have a compatible server such as llama.cpp running on your Mac, open **Connection options** and select **Use another OpenAI-compatible endpoint**. It must list models at `/v1/models` and stream chat at `/v1/chat/completions`. Enable images only for a model that accepts them. An optional API key stays in memory for this connection. Remote keys require HTTPS.

## Talk or show a window

- Use the microphone to dictate a draft. Check the text before sending. Use **Read aloud** for one answer or **Read replies** for automatic speech.
- With an empty draft, choose **Voice chat** and confirm the destination. Pause to send. The Mac reads the answer aloud and listens again when playback finishes. **Stop**, Escape or minimizing the window ends the session. Speech recognition must be available on-device for your language. Grant microphone and speech permissions when prompted.
- When the model accepts images, use **Show** to choose a JPEG, PNG or one window. Review the image in the composer and remove it if needed. macOS may ask for screen recording permission.

Microphone audio stays on the Mac. Sending a message shares the transcript, chat history and attached images with your chosen server. The server may retain them. The Windows app currently has the MCP library, live camera and window guide, browser API, and Creations workspace.

## Use Arcane in another AI app

Open **MCP → Enable MCP for this session**, choose permissions and click **Copy MCP Setup**. Keep Arcane open. Mac clients can check the selected server model, ask questions, read or prepare a draft, attach an image, work in the current conversation, use system speech and pin the window. [Setup, permissions and tool reference](../docs/mcp.md).
