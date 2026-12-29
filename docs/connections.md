# Save a server connection in Arcane Desktop

**Windows source preview.** On the home screen, choose **Run on this PC** to open the local model library or **Connect to my B70** to use a trusted Arcane server on your network. Enter the server’s full URL, including the scheme and port where needed, and keep compatible mode off for native Arcane. You don’t need a local model, an agent pack or pairing. Connecting checks server capabilities. Only send messages and files you want the server to receive. Connecting alone gives the server no control of this PC.

On Windows, choose **Connect to server**. If a server is already connected, use the model name at the top to switch destinations. Ordinary server chats and drafts clear on a successful switch or disconnect. A named project stays on this PC. Review its contents before sending anything to a new model.

1. Open **Saved connections and shortcuts** or enter your own server address. Choosing a shortcut fills in the form. Desktop waits for you to click **Connect**.
2. Check the destination and mode. Expand **Sign-in, other servers and long chats** if needed. Put credentials only in the **API key** box. Use HTTPS to send a key outside this PC.
3. To keep this choice, select **Remember address, model and mode on this PC** after setting up the endpoint. Click **Connect**. If several models are listed, choose one and click **Use model**.
4. Next time, pick the saved entry, check its address and enter a fresh key if required. Desktop looks up the available models again and preselects the exact saved ID when present. Check the choice before proceeding if the model is no longer listed.

| Shortcut | Address and mode |
| --- | --- |
| Arcane | `http://127.0.0.1:8001` with native capability discovery |
| llama.cpp | `http://127.0.0.1:11434` with native single-model discovery. Change the port or select compatible mode if your server requires it. |
| OpenAI | `https://api.openai.com/v1` in compatible mode. Enter your key each session. Messages go to OpenAI and may incur charges. |

For a different OpenAI-compatible service, choose compatible mode and enter its base URL. Enable images only for a model that supports them. For a standalone [ctxkeeper proxy](context.md#optional-ctxkeeper-setup), choose its proxy option and verify the address. A model whose ID ends in `+ctx` on an Arcane daemon uses that daemon’s own routing.

## What is remembered

After a successful connection, Desktop can save up to 16 combinations of address, model ID and mode, including the compatible image option. The file at `%LOCALAPPDATA%\Arcane Desktop\settings.connections` is protected by your Windows account. Bookmarks are independent of **Save chats**. They contain no API key field, chat history or project data. Use only addresses and model IDs that are safe to remember.

Selecting another entry or editing the address or mode clears the key and previous model choices. A key change also resets the discovered model list. To save another model at the same address, select the bookmark, check **Remember a different model as a new connection** and choose the other model when prompted.

To remove a bookmark, select it and choose **Forget**. This removes only the local bookmark. If another Desktop window changed the list, reopen the connection dialog before trying again.

## When a model changes or the server is busy

Windows source preview. If a bookmarked server replaces your saved model, Desktop asks you to review the new choice even when only one model remains. Choose **Use model** to accept it. If that selection changes again, choose **Connect** to refresh the list. The old bookmark stays intact.

In the full window, hover over the server address under **Runtime** to see the most recent health check. Depending on what the worker reports, you may see the slot, underlying model, parallel generation capacity, waiting requests and requests admitted against the server limit. These counts describe the worker at the displayed time. They cannot predict your position in the queue. Opening the tooltip sends no request.

| What you see | What to do |
| --- | --- |
| Server idle or no worker ready | Load or repair the intended model on the host, then reconnect. Desktop does not start or replace workers. |
| Server full, busy or limiting requests | Wait for the suggested delay when provided, then try again manually. An explicit admission refusal means the request did not enter the queue. |
| Model unavailable or slot changed | Keep a copy of unsent work. Reconnect and verify the model before resubmitting. |
| Access denied | Check the server address and permissions. Use HTTPS for an API key outside this PC. |

With a current B70 daemon in native mode, Desktop checks the selected route with a read-only `GET /health?model=…` before submitting a generation or a control plan. It verifies the model and any explicitly chosen slot again on the response before accepting text, tool calls or plans. A model ID can still use different replicas. This adds one server round trip for daemons advertising both routing headers. Direct workers, compatible endpoints and older servers without the model header do not get this extra check.

The [daemon’s routing rules](https://github.com/steveseguin/b70-optimization-lab/blob/6aa3b77c7a78da399639315c2ddff961ed8cd510/cli/b70_cli/daemon.py#L423-L458) allow a completion to fall back to a remaining worker. An unload between the health check and submission can still let a different worker on the same server receive the request. Use a trusted host. Desktop does not automatically replay a busy, switched or interrupted request. [Context compaction](context.md#automatic-compaction) can still shorten and retry a prompt explicitly rejected for length before streaming begins.
