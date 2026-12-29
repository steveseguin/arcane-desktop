# Get help while using another app

To give another AI client access to Arcane itself, see [Arcane’s MCP server](mcp.md).

On Windows 0.9.0 and later, **Apps** opens a directory. **Agents** lets you [message an agent](agents.md) or [pair computers](paired-work.md) without loading a model. **Use in chat** shows which integrations are on. Select one to review its setup. Use the back arrow or Esc to return.

In Windows preview 0.9.0, keep your Arcane conversation beside your work with the pin at the top right. Pinning keeps the same model, chat and draft. Click the pin again to return. Ctrl+Alt+Space works inside Desktop. To bring it forward from another app, enable the shortcut in **Advanced → Local services → Desktop** and save.

## Work with selected text

In Windows Desktop 0.13, use **Work with text** to paste a passage. The tray menu also offers this action when Desktop is running in the tray. You can prepare a request before choosing a model.

For a shortcut from another app, open **Advanced → Local services → Desktop**, enable **Review selected text from another app with Ctrl+Alt+Shift+Space** and save. The shortcut starts off. With Desktop running and idle, select text in another app and press **Ctrl+Alt+Shift+Space**. The separate **Ctrl+Alt+Space** shortcut still opens the companion.

1. Review or edit the passage. Remove personal details you don’t want included. Desktop accepts one selection of up to 12,000 characters.
2. Pick **Explain**, **Rewrite**, **Translate**, **Troubleshoot** or **Custom**. Edit the request to suit your task, including the target language.
3. Choose **Prepare draft**. Arcane opens a fresh chat in **Chat only** mode. The previous draft stays with its original chat. Verify the model, destination and message before pressing **Send**. A connected model receives the text when you send it. Your usual chat saving settings apply.

Only the optional shortcut asks Windows UI Automation for selected text. It skips controls marked as passwords and never triggers Copy or reads the clipboard automatically. Some apps and browser pages don’t expose a selection. If the review opens empty, copy the text yourself and paste it into the review. Close the review or press **Esc** to cancel.

## Navigate with Cylon

Windows Desktop 0.13 can operate an application window, a separate Chromium tab or [two selected apps together](#work-across-two-apps). Use a trusted [Cylon observer pack](https://github.com/steveseguin/cylon/tree/main/tools/observer_pack). The v4 pack supports single plans, continuous navigation and two-app goals. A v3 pack supports single plans. Keep the whole pack together. It runs with your Windows permissions. The signed 0.12 preview predates this feature.

### Try the practice page

1. While chat is idle, open **Apps → Navigate with Cylon → Choose observer…**. Select the pack’s `ArcaneObserver.exe`. Desktop remembers your choice until it exits.
2. Leave the address blank and choose **Open temporary browser**. The offline Sound Check demo only changes its own page.
3. Choose **Load example → Plan locally**. Check the target and each step, then choose **Run once**. Look for the page’s “Saved” status. **Discard** leaves the target untouched.

For a website, enter its full HTTP or HTTPS address before opening the temporary browser. You can also type an address in its first tab and choose **Read controls** in Desktop. For a Windows app, choose **List windows**, select one and choose **Read window**. Keep that window open and restored. Existing personal Chrome tabs stay [read-only](#inspect-a-tab-already-open-in-chrome).

For a faster start in another app, open **Advanced → Local services → Desktop**, enable **Use Ctrl+Alt+F9 to choose the current window in Cylon** and save. With Arcane idle, press **Ctrl+Alt+F9** in the target app. Check the selected window, optionally type a task and press Enter or choose **Read window**. This first read stays local. You can still edit the task before you plan. Changing the selected window clears the task.

### Repeated buttons and dropdowns

With an updated v4 observer, check **Include row and group names and dropdown choices** before starting a single target. This option starts off each time and works with **Plan locally**, even without a connected model.

- For two **Edit** buttons, try `click Edit (East Yard)`. Cylon needs distinct row headers or named groups. If both still have the same name, use the app directly. Even a link with an added qualifier requires review.
- Try `select Region (West)`. In the temporary browser a standard dropdown can offer its choices immediately. In Windows, **Run and review next** opens the list and shows the choice for separate approval. In a goal, use **Run and resume goal**. Verify the result in the app. Some Windows lists stay open after selection.
- Supported lists are single-choice, non-editable and have at most 40 entries. Duplicate names, hidden choices, custom widgets, grouped web options and long lists can be unavailable. Large screens have a limit on added choices.
- Check the preview before sharing. Captions, choices in closed web lists and the current selection can reveal private information. Selecting an option can trigger scripts or submit a form. Leave this option off with older packs.

### Choose how to plan

| Method | How it works |
|---|---|
| **Plan locally** or Enter | Use `fill Workspace name with Studio; check Live captions; click Save settings` or `scroll down`. Exact commands need no model. For a single request like “change configuration”, Cylon can suggest a matching button such as Settings. |
| **Dictate** | The selected local recognizer puts the transcript in the task box. Check the words, then choose how to plan. |
| **Ask the model on this PC…** | In the Windows source preview, load a local chat GGUF before opening Apps. Try “Please enable live captions” on the practice page. Review the model name and visible labels, then choose **Suggest one step**. Check the proposed change and choose **Run once** or **Discard**. |
| **Ask connected model…** | First connect a server model such as GPT-6 Luna in OpenAI-compatible mode. Open the preview and check the model, server and labels. **Send task and labels** requests one plan. “Call the profile North Room, turn on live captions, then show the preview” is an example for a matching form. |

The model receives your task and up to 100 eligible control names, roles and states per target with temporary row numbers. The browser adds a scroll option. Goals can include up to 12 additional rows per target such as headings and status messages. Labels can contain personal data or misleading instructions. Leave out secrets and skip sending if the preview is sensitive. The planner omits field values, screenshots, window handles, browsing address and chat history. It uses a separate request without chat tools or ctxkeeper.

**Suggest one step** uses the idle worker on this PC. It needs no server or browser API. It rejects incomplete or multi-step replies. If the model is busy, wait or choose **Plan locally** for exact commands. Stopping during inference or reaching the 60-second timeout can unload the worker. Reload the model and reopen navigation to try again. Continuous goals and work across two apps still require a connected model without ctxkeeper.

### Follow a goal

1. Connect a model such as GPT-6 Luna without ctxkeeper, then open **Apps → Navigate with Cylon**. Select a [v4 pack](https://github.com/steveseguin/cylon/blob/main/docs/protocol.md#goal-navigation-v4) and check **Enable continuous navigation** before starting the target. This setting starts off each time.
2. Choose one Windows app or a temporary browser on a site you trust. Describe the goal, for example “Scroll down to Reports directory. Open it, follow Warehouse stock, then press Preview chart.”
3. Expand **Follow a goal…**. Check the target, model and first screen, then choose **Approve and start goal**. This allows Desktop to send the goal, recent moves and updated control labels, states, headings and status messages as it proceeds. Later screens can contain private information. Use a single plan if you want to preview each screen first.

In a single Windows app, try “Select East loading dock”, “Click Play preview” or “Check Captions then turn off Audio”. When the entire request matches unique control names in the preview, Desktop can send it straight to review without contacting the model. **Local command** identifies that path. Check the exact controls before approving. A different request or an ambiguous name may still go to the connected model.

Desktop can scroll the main document, follow eligible same-origin links in the same tab or select tabs in the chosen Windows app. It checks each new screen and can resolve a sequence of names from your request locally. If a toolbar adds eligible links while the model is thinking, Desktop can keep a link choice when all the original controls are unchanged and in the same order. If the chosen link changed, the model can try again from the current controls. An uncertain outcome, change of site or lost target ends the run. If the model says it’s finished, Desktop looks for the heading, status or selected tab it identified and shows you that evidence.

If the model gets stuck or tries to repeat a route, **Goal stalled** can offer help for one window or browser tab. Check the goal, last step and current labels. The clock keeps running.

- Choose a step from the list. Cylon can put a likely match first. Nothing is selected for you. Confirm a link, tab or scroll to navigate and continue. For a button or checkbox, **Review step** opens the usual approval screen.
- Or add a detail such as “Use the Warehouse stock report” and choose **Send detail and continue**. This sends the clarified goal, previous steps and current screen labels to the connected model. Choosing a step leaves unsent text out.
- Choose **End goal** to return to planning. Reading controls again also ends the offer. If the controls change while you decide, Desktop drops the choice and asks you to check the target. A change to plain text outside the preview can still allow a clarification.

To follow a specific route, use the exact link names, for example “Open Programming Guides, then go to Events and Event Handling.” Desktop can resolve two to four such steps locally when each link is unique and visible on its page. It can still ask the model for help if it needs to scroll or the names differ. At the final destination, Desktop can save a model call by matching the selected tab or a new, unique heading to the link you followed. Check the displayed evidence. A matching heading alone cannot verify that a form submitted or a setting changed.

Some sites start every article with the same menu. If the final link opens a new page with the same links and headings, Desktop can scroll down once to look for the article. This counts toward the move limit.

Automatic links go directly to a visible destination. Query strings, downloads, new tabs, inline click handlers and common account or state-changing routes are excluded. Even an ordinary link can change server state, run site scripts or redirect. A redirect can leave the site. Desktop checks the scheme, host and port before sharing the new screen.

Buttons, edits, checkbox changes and other clicks pause for a separate review. **Run once** ends the goal after the reviewed steps. **Run and resume goal** checks the result and continues within the original limits. **Pause** cancels a pending model request and leaves the target open. A move already in progress can finish. Check the screen before starting again.

After a reviewed click, Desktop compares the screen with what it saw immediately before that click. It waits longer when the target is busy or the button is disabled. It watches a new message for about 0.8 seconds to catch a quick reversal. A matching selection, a change to Undo on the same button, or a message such as “Profile saved” after **Save profile** can finish a goal without another model call. A later error or rollback can still occur.

For a Windows sequence such as “Play the preview, then pause it, then stop it”, the model can propose up to three visible buttons or radio options at once. Desktop asks you to review each click separately. It checks the result and looks for the next control again before offering it. For playback, Desktop looks for a stable change in which of the same three Play, Pause and Stop buttons is disabled. This shows their state on screen. You still need to check the media itself.

If checking a box redraws a form, Desktop can offer the remaining steps for a new review. It checks the earlier boxes again before sending the next input. It stops if those settings changed.

For a single app, a goal that ends with changing fields or checkboxes can finish after Cylon checks the edits. This verifies the input. A separate Save or Submit still requires review. A change in ordinary page text or Windows status-bar text can help Desktop continue a sequence without sharing that text with the single-app planner. It cannot prove that the task succeeded.

If nothing visibly changes or Desktop detects an error, it stops and asks you to check. It also checks for conflicting messages, partial counts and unrelated results. Automatic matching recognizes a limited set of English phrases. For two-app goals Desktop reads both targets again before reporting the final change. Check the target before retrying, especially if the app hides the result.

Each goal allows up to six automatic moves, eight model calls and 90 seconds including review time. These limits reset only when you approve a new goal. **Stop** or Esc ends the session and closes the temporary browser.

After an automatic move, Desktop briefly rereads a blank, busy or unchanged screen before asking the model again. A withheld move can get a fresh plan if the controls changed within the approved target. An unknown outcome stops the goal. Check the app before trying again. If the model connection fails during planning, the observers remain available for another look.

### Work with Windows menus and dialogs

Use a [v4 observer pack with menu support](https://github.com/steveseguin/cylon/blob/main/docs/protocol.md#menus-and-owned-dialogs). Check **Include menus and modal dialogs** before choosing **Read window** or **Read both apps**. This starts off. Approved goals may share labels from the selected windows’ menus and dialogs with the model. Check each proposed click against the actual window.

For a single window, try `Open "Tools", then choose "Preferences", then click "Done".` Substitute the actual labels in your app.

* **Plan locally** can take up to six explicit clicks. Choose **Run and review next** to perform one click and look for the next unique name on the new screen. Each step gets a fresh review. This works without a model.
* For **Follow a goal**, also check **Enable continuous navigation** before reading the window. Choose **Run and resume goal** after the first review. Desktop can use your exact next label when a menu or dialog opens, saving a model call. **Run once** ends the sequence after the displayed plan.

Cylon uses Windows UI Automation. It can expand supported menus and follow one direct modal dialog when the original window becomes disabled. Nested dialogs, independently opened windows and some custom menus are outside this mode. If the menu closes during review or the target changes, read the controls again. No keystrokes or pointer input are injected.

### Work across two apps

1. Connect a model without ctxkeeper. In **Apps → Navigate with Cylon**, choose a trusted v4 observer and select **Work across two apps…**.
2. For A, enter a website or uncheck **Use a temporary browser for A** to choose a Windows app. Choose **List open windows**, filter by title and select the windows you want. B is always a Windows app. Keep both targets open and restored.
3. Choose **Read both apps**. Check the labels for A and B, enter a goal such as “In A open Dispatch board and copy the new heading into Route name in B,” then choose **Approve and start goal**.
4. Check the proposed text and destination before choosing **Run once** or **Run and resume goal**. Choose **Discard** to decline the input or **Stop** to close both observers. Input already delivered can have effects even if you stop immediately.

Desktop lists windows locally. It only lets the model work with the two targets you chose. Approval shares the goal, recent moves and changing control labels and states from both apps, including short visible text, headings and status messages. This can expose private data on later screens. Window lists, addresses, screenshots and field contents are excluded from the request. A label can still contain sensitive information. Use the same [navigation limits](#follow-a-goal) as for one target.

For transfers, Desktop reads a unique, short plain label and proposes it for an empty, uniquely named text box in the other app. It can resolve a newly revealed heading locally after following a link. The text comes from the observed label and never goes through the system clipboard. Desktop rechecks both screens before applying a reviewed draft. A different label, page, window title or selection can invalidate a proposal. Review expires after 30 seconds or when the goal times out, whichever comes first.

### Read unnamed Windows buttons

Use an [updated v4 pack](https://github.com/steveseguin/cylon/blob/main/docs/protocol.md#optional-windows-button-labels). Check **Read unnamed Windows buttons with local OCR** before reading both apps or after enabling continuous navigation for one window. This option starts off. Cylon renders the selected window in memory and uses Windows OCR on eligible button regions. Pictures stay on this PC. Recognized labels appear as `Visual button: Show preview` and may be sent to your model. Check the actual button before approving an activation.

This requires an English Windows OCR recognizer and a button that supports UI Automation Invoke. Icons without text, blank renders, ambiguous captions and custom controls without an accessible button may be missing. Desktop does not click guessed screen coordinates.

### Review a single plan

One plan covers up to six steps on the current screen. Use unique labels, empty text or search fields, and short values copied literally from the task. Values support English letters, digits, spaces and hyphens. A button, link, tab or menu item can come last. Some Windows lists and trees support selection. Scrolling is a separate step in the main browser document. Controls inside other tabs, nested scroll areas, download links and arbitrary keyboard or pointer input are outside this mode.

The updated observer pack also supports selecting Windows radio buttons with a unique name and UI Automation selection support. Try `select Economy` and review the selection. After a click, Desktop briefly checks for updates while a status says Loading, Working or Saving.

Each review lasts 30 seconds. A fresh read or edit discards the proposal. Desktop checks the controls between steps and stops if a target changes or an outcome is uncertain. An activation receipt means the click or selection was sent. Check the app’s response before starting another plan. Websites and apps can submit data or perform other actions on input. In single-plan mode a new page needs a new review. If it is still loading, choose **Read controls** again.

**Stop**, Esc, Back or closing Apps ends the session and closes the temporary browser. Save your work first. Stopping revokes pending permissions. It cannot undo input already delivered.

### Test the integration

In a Windows source test build, run `build\Smoke.exe --local-controls <path-to-arcane.exe> <path-to-chat.gguf>` to load a worker at 32K and check a single suggestion. This test uses synthetic labels and discards the proposal. It never opens an observer or dispatches input.

On a Core Ultra 7 265K with the private Windows Xe-LPG worker, these were single measurements for “Please enable live captions.” after loading at 32,768 tokens. The model saw a synthetic list of controls. Each successful test verified one proposal, zero inputs, unchanged chat history and an intact draft.

| Local GGUF | Time to proposal |
| --- | ---: |
| Qwen2.5 0.5B Instruct Q8_0 | 309 ms |
| Qwen3 0.6B Q4_K_M | 400 ms |
| Gemma 4 E4B Q8_0 | 2,933 ms |
| Gemma 4 12B Q8_0 | 8,939 ms |

The initial general prompt took 5,662 ms for E4B. Qwen2.5 chose the wrong row and Qwen3 emitted a placeholder. For an exact checkbox request Desktop now asks a shorter question and checks both the target and the operation. A bare row number is accepted only when the task itself gives one exact checkbox and its intended state. **Plan locally** handles this same phrasing without inference. These results cover one task. Check every suggestion, especially less explicit requests.

From a Windows test build, run `build\Smoke.exe --navigate <path-to-ArcaneObserver.exe>` to check a disposable Windows form, two loopback pages, the actual Apps review flow and the offline practice page. It checks the observed events independently and reports planning, dispatch and readback times. This path uses no API key.

The optional `--navigate-luna` variant takes the same observer path and a single key line through redirected standard input. It contacts OpenAI to check model availability and sends five synthetic planning requests to GPT-6 Luna. Normal tests never use this mode. The live test checks the expected labels and proposed steps before granting any input.

For continuous navigation, run `build\Smoke.exe --goal <path-to-ArcaneObserver.exe>` with a v4 pack. The tests check real tab selection, scrolling and two successive links, holding a button for review, pausing, resuming and a redirect to another loopback origin. The optional `--goal-luna` variant uses the same key input as above for the synthetic tab and website tasks. Two additional trials use a scripted first stall, followed by a tab choice or a clarification. In the Luna variant, the model handles the remaining planning. The redirect and Apps dialog tests always use a local test responder.

Use `--pair` for two-target navigation and `--visual` for the Apps dialog with an unnamed button. Both use the same observer path and disposable targets. The [two-app checks](control-benchmark.md#two-app-checks) describe the optional `--pair-luna` and `--visual-luna` runs.

Run `build\Smoke.exe --context <path-to-ArcaneObserver.exe>` to test the shortcut screen, repeated buttons and dropdowns on a disposable WPF window and a loopback page. The optional `--context-luna` variant uses the same redirected key input. It checks the proposed button, list and choice before granting each input.

Use `--layers` to check a real WPF menu, a modal dialog and the return to the original window through Apps. The optional `--layers-luna` run uses the same key input as above. See the [additional Windows workflows](control-benchmark.md#additional-windows-workflows) for two installed-app tests.

The [control evaluations](control-benchmark.md) cover live documentation sites, installed Windows utilities, local web apps and WPF controls. They include per-task results and instructions for repeating the original 30 tasks and 12 additional browser tasks, including failed saves.

## Inspect controls locally

Windows Desktop 0.13 includes **Apps → Inspect controls**. This preview requires a separate, trusted Windows observer pack. It works without a chat model. The released installer does not include the pack.

1. Choose **Choose observer…** and select the pack's `ArcaneObserver.exe`. Keep the rest of its folder intact. This program runs with your Windows permissions. Desktop remembers the path only until you exit.
2. For a desktop app, choose **List windows**, select a visible window, then **Read window**. For a website, choose **Open temporary browser**, navigate in its first tab, then choose **Read controls** in Desktop. The browser has its own temporary profile.
3. In read-only mode, select a row and choose **Read selected** to check just that item. **Read controls** rebuilds the list. The time beside the result covers the request, including startup on the initial Windows read. Results are snapshots. Desktop does not poll in the background.
4. Save your work before choosing **Stop**, pressing Esc, going Back or closing Apps. Ending inspection closes the temporary browser and clears the list. A failed read can also end inspection. A replacement document, extra tab, changed window title or unavailable control may require a fresh session.

Inspection displays accessible names and states locally. Visible names may include sensitive text. The default read-only protocol omits protected controls and field values. It has no commands for clicking, typing or screenshots. Visiting a website still uses the network.

To check a development build, run `.\build.ps1 -Test`. With the separate pack available, run `.\build\Smoke.exe --observe-window <path-to-ArcaneObserver.exe>` and `.\build\Smoke.exe --observe-browser <path-to-ArcaneObserver.exe>`. The tests use a disposable WPF window and the temporary browser's local introduction.

### Review one change

Before starting, turn on **Review individual changes**. Select a named checkbox or an empty plain text field. Type a short English request such as “Turn it on”, “Is it still on?” or “Set Workspace name to Studio” using the field's actual name. Choose **Review**. **Dictate** uses the local Whisper pack and prefers Tiny English when installed. The final transcript appears for review. Check spelling and capitalization. You can edit the command and review it again.

Questions read the current state. For changes, check the effect and choose **Approve once** or **Discard**. The review expires after 30 seconds. A confirmed change has three seconds to start. Edits, selection changes and fresh reads discard the proposal. This mode refreshes the whole list for each inspection. It refuses ambiguous names and does not replace existing text. Changes can trigger actions in the target app. Stop revokes pending permission, but input already delivered can have effects. If verification fails, check the target before trying again.

**Speaker commands** offers the same review steps for mute, unmute and absolute speaker volume. It needs no observer or chat model. **Speak results on this PC** uses local speech. The speaker setting affects whether you can hear the response.

The optional development checks are `.\build\Smoke.exe --assist-window <path-to-ArcaneObserver.exe>` on a disposable window and `.\build\Smoke.exe --control-speech-en` with installed Piper and Whisper packs. The speech check synthesizes test phrases in memory with no microphone or playback.

When a chat answer is in progress, **Inspect** opens a separate window. Chat Stop and inspector Stop are independent. This route leaves chat settings and app configuration alone.

### Draft text in a Windows app

Leave **Review individual changes** off for the browser. Open the temporary browser, read the page, and select a short text label, heading or status. Expand **Draft in a Windows app**, list the destination windows, and choose one you trust. **Read fields** starts a separate observer for that window. Select a uniquely named text box, choose **Review draft**, then check the window, field and exact text. Choose **Approve draft once** within 30 seconds or **Discard draft**.

The two observations are checked again before the edit. An occupied field keeps its existing text. Only simple English labels are supported. This path does not use a model or the clipboard. Arcane never presses Send or Save. Editing a field can still trigger app behavior. If the app changes its window name or rewrites the text, check the result yourself. Arcane does not retry. Stop ends both sessions and closes the temporary browser.

### Inspect a tab already open in Chrome

The separate [development extension](https://github.com/steveseguin/cylon/tree/main/tools/tab_link) needs a registered Windows native messaging host. It starts a separate read-only inspector for the active tab. Check the site shown in the inspector before you choose **Read visible controls**. The inspector can refresh the full list or recheck one selection. It has no model, command or drafting controls. Choose **Stop** or click the extension again to disconnect. This leaves your existing browser open.

### Ask a local model for a suggestion

In a read-only session, expand **Find a control with a local model**. Supply the address of a trusted local Arcane service (`http://127.0.0.1:PORT`) and its loaded model or slot name. Enter a question, select a control and choose **Add selected** for each candidate. Review the list before sending. The service receives the question, candidate descriptions and matching instructions. It could log or relay that information. Do not include sensitive text.

This optional preview needs a ready server with JSON schema support. It does not use the current chat, open a remote connection, attach screenshots or take any action. Desktop rechecks the suggested control. A new read clears the list. Choose **Stop** to end inspection.

## Ask about SSNapp

1. In SSNapp choose **File → Local AI / Automation**, enable the local API and restart SSNapp. In the same menu choose **Copy MCP Setup**.
2. Open **Apps** beside Voice in Arcane. Choose **SSNapp**, check the detected setup or paste yours and click **Enable**. Check the program, arguments and local control address. A local adapter runs with your account’s permissions.
3. With your model loaded, type or say “Check SSNapp status” or “List my SSNapp sources.” Review the proposed action. Click **Run once** to use it, or **Cancel**. When a model guesses wrong, choose a different tool. **Action and tool details** shows its input format.

Choose **Keep enabled when I reopen Arcane** to remember this app. Leave it unchecked for a single session. For a trusted local SSNapp adapter you can also choose **Skip review for local SSNapp reads**. This applies only to status, sources and recent events on a local model when SSNapp marks the tool read-only. A connected inference server, changes and model-selected actions always require review. Choose **Update** to change these permissions or **Turn off** to revoke them.

Try “Check SSNapp status, then list its sources” or “Check my SSNapp chat, summarize the questions I missed, and read them aloud.” The first chat check reads up to 12 of the latest captured events. Ask “Check SSNapp for new messages” to read up to 12 more since the last successful check. This position is shared across chats for the active SSNapp connection and resets when the app restarts. Desktop can’t tell what you read in SSNapp. A request to read the answer aloud applies to just this reply, even if automatic speech is off.

For ongoing alerts, choose **Apps → SSNapp → Watch for questions** or say “Tell me whenever someone asks a question.” Confirm **Start watching**. The local adapter checks new events while Desktop is running. It looks for question marks and common English phrases and can miss questions. Click the alert above chat to see the latest 20 matches. This check uses no model, sends no replies and keeps results in memory. **Stop watching**, disabling SSNapp, connecting to a server or exiting Desktop clears the list.

Use “then” between up to three actions, for example “Check SSNapp status, then ask Microsoft Learn about microphone permissions.” Name each app explicitly. The picker gets each request separately. No result goes to another tool. Your answer model receives the question and short text results. A connected server can see private information and a saved answer may quote it. If interrupted, check the apps before trying again. Earlier actions may already have completed.

## Add another app

The library also includes [Microsoft Learn](https://learn.microsoft.com/en-us/training/support/mcp-developer-reference) and [OpenAI Docs](https://developers.openai.com/mcp). Choose **Add an app** to name your own. Paste an HTTPS or local HTTP MCP endpoint, or a setup with one `mcpServers` entry. For a local program use a full path to an installed Windows executable and an array of arguments. Only SSNapp’s loopback `SSAPP_CONTROL_URL` environment setting is supported. Leave out credentials, environment secrets and keys. OAuth and authenticated MCP servers are outside this version.

Try “Ask Microsoft Learn about microphone permissions” or “Ask OpenAI Docs about streaming.” Each service receives the search text over the internet. **Skip review for direct documentation searches** is a separate opt-in for each built-in address. It applies with a local answer model and a direct request for that service’s read-only search. Actions selected by the model still require review.

Opening **Apps** looks for SSNapp and single-server `arcane-mcp.json` files directly inside app folders in standard Windows installation directories. You can also put a single-server JSON file such as `My Music.json` in `Documents\Arcane Apps`. The filename provides its name. Suggestions stay off until you review and enable them. Saved setups take precedence. Discovery never runs an adapter or scans the network.

Connection settings are encrypted for your Windows account in `%LOCALAPPDATA%\Arcane Desktop\settings.apps`. Choose **Turn off** to disable an app or **Forget** to remove a custom entry. An explicit typed request such as “Use Microsoft Learn to find the Windows audio guide” offers to open the setup card. Voice can use apps you already enabled.

Ordinary chat skips discovery. When named, each enabled app uses one [MCP connection](https://modelcontextprotocol.io/specification/2025-06-18/basic/transports) over stdio or Streamable HTTP. Common SSNapp reads skip a model round trip. For other tools the selected model sees your request and up to five matching tool summaries. The review lists the discovered tools. Desktop sends up to 3,200 characters per result (4,800 total) to the answer model. Tool output cannot trigger another tool. Raw input, structured output, manual tools, attached files, retries and the browser API bypass Apps.

## Show Arcane what you see

Choose a vision model. With a text-only iGPU worker you can use a vision-enabled Arcane server. Install Whisper under **Advanced → Local services → Speech** for voice guidance.

- Open **Camera** to take a photo, or use the window icon to preview a snapshot. If the camera is unavailable, choose **Retry camera** or **Choose photo**. You can review the file, choose another or cancel before it reaches your draft.
- **Add to message** attaches the image to your draft. With an empty prompt, **Ask by voice** opens voice setup with the photo attached. Check the destination before sending. Desktop sends a picked file in its original format, including any embedded metadata. Later questions in that chat can include the image again.
- For a live guide, start with an empty draft. Choose **Guide by voice** in the camera or window preview. Check the model destination. Click **Start sharing** and ask “What should I click next?” Click **Stop sharing** or press Esc to finish. Minimizing Desktop also stops capture.
- The preview updates locally. Each spoken turn sends one recent view, resized to at most 1,024 pixels on its longer side, along with the conversation. Guide images stay out of chat history. The question and answer can be saved according to your chat settings. The selected server may retain requests. App tools receive only the arguments you approve.

**Optional tip.** Before starting a voice guide, check **Send one extra view for a tip if the scene changes**. Desktop compares small grayscale previews locally. When a substantial change settles and the microphone has been quiet for at least 3.5 seconds, Desktop can send one additional view to the selected model and speak a suggestion. The chat marks this as a guide tip. It cannot run app tools. This permission is used once and resets when sharing stops. With the box unchecked only spoken questions share a view.

Some Windows apps return blank or incomplete pictures. Inspect the preview before sharing. Minimized, closed and fully black or white windows stop capture. If the preview is wrong, attach an image manually. No full-screen fallback runs.

## Reproduce the checks

Run `.\build.ps1 -Test` first. These optional checks use the test executable from that build.

- `Smoke.exe --docs-mcp` lists tools at both public documentation endpoints without calling them.
- `Smoke.exe --ssapp <node.exe> <ssapp-mcp.js> [<arcane.exe> <model.gguf>]` uses the SSNapp adapter with a simulated loopback control API. The extended form reviews only the fixture status call and generates an answer on Arcane. Use full paths.
- `node tests/social-feed.cjs` uses a sibling `ssn_app` checkout and a temporary local feed to test recent messages, follow-ups, new questions and stopping.
- `Smoke.exe --live-ssapp <node.exe> <ssapp-mcp.js> <loopback-url> <arcane.exe> <model.gguf>` tests real status, sources and recent events against an isolated SSNapp instance. It runs a second Arcane MCP host on a test pipe for the cross-app check. Use a fresh SSNapp profile with no personal chat.
- `Smoke.exe --voice-timing <arcane.exe> <model.gguf>` uses Piper to make six recorded questions and measures English recognition, first visible text, generation completion and first PCM. It runs without microphone capture or speaker playback. Install Whisper and Piper first. Installing Tiny selects it for this benchmark.
- `Smoke.exe --voice-check` tests a generated red window, OBS Virtual Camera when it is the only camera, and a synthetic spoken question about a red image with a local vision model on port 11434. Camera frames are discarded locally.
