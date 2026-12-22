# Make something with Arcane Desktop

Start with **New chat**. Choose a card, edit its message if you like, then press **Enter**. The first three projects work offline without downloading a model. The **Make** menu, connected model file saves and updated web app viewer below are in Windows builds from source.

![The three project starters in a compact window](starters.png)

| Start with | Then try | What you can keep |
| --- | --- | --- |
| **Make a game** | “Make it faster” or “Make it blue” | Star Catcher, a 30-second game with mouse, touch and arrow controls |
| **Plan a month** | “Add piano on the 12th” or “Next month” | A monthly calendar you can type in and print |
| **Design in 3D** | “Make it 120 x 75 x 30 mm” | A desk tray with a rotating preview, adjustable dimensions and STL export |

Click a result to play the game, open the calendar or view the tray. Choose **Edit** in chat or Creations to change game speed and color, calendar entries, tray dimensions or plain text. **Save version** keeps the original and adds a numbered file to the project. You can edit an older file too. Your chat draft stays in place.

For a calendar, try “Add a dentist appointment for February 20 at 3pm” in the matching month. In the browser, use **Print** to print or make a PDF. To keep browser changes in the project, choose **Download a copy**. In Desktop, open **Edit → Import calendar**, select that file, review the days and save a version. In the tray designer, use **Save STL** and check the size in your slicer. The browser puts downloads in its usual location. Save them in the project folder if you want to keep them together.

## Where your work goes

**Creations → Open folder** opens `Documents\Arcane Creations` in Windows Explorer. Arcane makes a folder on the first save in each chat. New versions get their own filenames. The app shows up to 100 recent supported files, grouped by folder. Explorer shows everything. The gallery draws previews from the built-in projects’ settings and shows thumbnails of supported photos. It never runs a web page to generate a preview.

![Creations with a tray, a calendar and a game](gallery.png)

- **Try a new version** under a result makes a separate copy of the conversation through that point, including files kept in those messages. On an ordinary answer, use **••• → Start a new chat from here**. Files added outside Arcane stay in their original folder.
- In **Creations**, choose **Resume** to open the existing conversation and its current draft. Without a saved chat, Arcane opens a fresh chat using the latest supported file in the same project folder. Ordinary drafts last until Desktop closes. Named projects keep text drafts across restarts.
- **… → Make a copy** in Creations starts a fresh local chat from the latest supported page, text document or design. This also works when chat history is off. With a model-generated file, its contents become part of the new local chat. The built-in projects use their own editing commands.
- **… → Keep a file in Creations** copies a photo, text file or other supported media into your chat’s folder. It leaves the original alone and keeps file contents out of the model prompt. The maximum size is 32 MiB. Use the paperclip to send media to a compatible model.
- **••• → Delete chat** beside a recent chat keeps its files by default. To put the whole folder aside, check the box before deleting. Recover it from `Arcane Creations\Removed creations` in Explorer. Clearing the chat list, turning off history and uninstalling Desktop all leave creations in place.

Creations are ordinary Windows files. Anyone with access to your Documents folder can read them. Your usual Windows backup or sync settings apply. Moving or renaming files in Explorer can break links in old chats. Optional saved local chats remain protected by your Windows account. Desktop reads 0.4.0 history. Once the saved history includes file links it needs 0.5.0 or newer.

## Ask a model

Load a model or choose **Connect to server**. Try “Make a tip calculator” or “Make a to-do list that remembers my tasks.” Check the destination and file budget under the message box.

**Make → Auto** recognizes common English requests. To choose the format yourself, use **Make** and select a web page or app, a plain text document, a script language or a 3D design in OpenSCAD. **Chat only** skips automatic file requests and local commands. Each selection applies to the next message in this draft. Use a normal text chat without attachments, structured output or tools.

- **Local model** saves recognized, complete pages, documents and designs automatically. The [repair controls](#repair-a-web-app) let you review fixes before saving. Use **•••** on an answer to save a file yourself.
- **Connected model** sends the conversation to the selected server. Review the reply and choose **Save … to Creations** to keep the file on this PC. Continue working in the server chat or open the folder from the file card. Creations is available while connected. Disconnecting clears ordinary server chats. Use [Projects](projects.md) to keep a text conversation across connections. In a named project you can reopen a completed reply and save the file even after disconnecting or restarting Desktop. Saved files remain in Documents.
- **Scripts** always need a click to save. Review the code first. Arcane extracts a single closed code block marked as Python, PowerShell, JavaScript or batch and saves it as `.py`, `.ps1`, `.js` or `.bat`. The card shows instructions and opens the folder. Arcane does not run the script or check whether its operations are correct. Test on copies before using it on real files.

A token is a small piece of text or code. The **reply limit** caps how many tokens the model can generate in one answer, including any internal reasoning counted by the provider. The **context** holds both the conversation and that answer. [Automatic compaction](context.md#automatic-compaction) can shorten older messages to make room for edits. The latest complete project and your request still need to fit together.

With the default 512-token chat setting, **Make** allows up to 4,096 tokens for file replies on local workers, Arcane servers with a known context and direct OpenAI connections. The automatic allowance stays at up to 2,048 with ctxkeeper and other compatible servers. The space left in the model’s context can be smaller. Uncheck the longer reply option in **Make** to use your chat setting for files. Other reply limits stay in force.

If a file is cut off, **Retry with … tokens** requests a fresh answer with more room when available. If the conversation has filled the context, try a shorter request in a new chat or a larger context.

Ask for changes in the same chat. When a model returns the same file as the latest version of that type, Arcane keeps the existing file. Keeping a note or photo alongside a built-in calendar still lets you add plans in chat and find the calendar in the gallery.

### Repair a web app

Start under the latest complete web page in chat. You can also work on a server reply before its first save.

- **Review local fix** appears when Desktop recognizes a specific mistake it can correct without a model. Examples include extra spaces in a click event name, reversed storage keys and a progress bar that mixes counts with percentages. Review the removed (−) and added (+) lines. Choose **Preview fix** to test the proposed page or **Save fixed version** to keep it.
- **Edit lines** asks the model to replace up to 12 lines. Describe the expected result and include line numbers from **Check app** when available. Desktop sends your request and the numbered source without earlier chat messages. When it can match the reported lines to a single standalone script, it sends just that script and rejects edits outside it. This option is available for pages up to 131,072 characters. The automatic reply allowance is up to 1,024 tokens. Your custom reply limit still applies.
- **Ask for a fix** requests a complete page with the usual chat context. Use this when the change involves several parts of the page. Either model option prepares a draft for you to edit and send. You can switch between them under **Make**.

Choose **Preview and check** on a proposed repair or unsaved server page you trust. Desktop writes a temporary HTML file in your Windows temp folder and opens it in your browser. [Check app](#check-a-web-app) runs automatically there. The preview starts empty, keeps changes only in the tab and disables imports and downloads. Desktop tries to remove the file after two minutes or when the window closes. You can open a fresh preview from chat.

If a proposal still needs work, you can edit it again before saving. **Discard repair** goes back one step. **Save revision** keeps just the chosen version in Creations. After a line edit, **Try full page** discards the proposal and puts the same request back in the message box for review. If your server rejects structured replies, use **Make → Repair the complete page** in the draft.

With **Save chats** on, a pending local repair can be reviewed after a restart. While a saved chat contains an unsaved proposal, Desktop uses history format 4, which older builds cannot open. Save or discard proposals before switching back to an older build. Failed repairs are left out of saved history.

## Use a saved web app

Open a trusted page in your browser. The viewer runs the page in a restricted frame only when you open it. It supports inline JavaScript, local form handlers, same-page links and in-page alerts. External libraries, live web requests, new windows and sending forms to a website are blocked. A real weather feed or contact form needs a separate online service.

Pages that use `localStorage` can keep up to 256 KiB of data in the browser profile. By default, versions in one folder share that data when the browser permits it. In a [named project](projects.md#review-files-and-update-a-result), a change in selected source files can start a new set of browser data. Earlier versions keep their own values. A copied folder starts fresh. The data lives outside the HTML file and saved chat. Use **Export data** before moving the project, clearing browser data or closing a session marked **Session only**. Use **Import data** to restore that JSON file. **Reset data** clears data in this browser for all versions sharing the current page’s storage.

Use **Reload app** to restart the page after an edit. It asks the app for its latest stored data first. Before using the browser’s own refresh or closing the tab, wait for the update number beside **Saved in this browser** to advance. An immediate browser refresh can interrupt the last write. These controls are part of newly saved HTML files. Earlier files keep their original viewer.

When a page offers a download, use the viewer’s **Save** button to approve it. It accepts plain text, JSON and PNG up to 1 MiB. CSV is saved as plain text.

### Check a web app

Choose **Check app** in a newly saved page. The browser runs a separate copy with empty storage, fills up to four blank text fields and tries up to 12 buttons. It reloads a second copy with any sample data, tries fractions in whole-number fields and tests the buttons in reverse order. It looks for script errors, unhandled promise rejections, possible rounding down of fractions, missing click handlers and saved values that go unread at startup. It never loads your project data into the test copies or saves their changes.

Try the important actions yourself, too. For example, a calculator can return the wrong number without a script error, and a page can read a saved value without displaying it.

Choose **Copy findings** or, for a failure in the open page, **Page error → Copy error**. Under the latest page in chat, choose **Edit lines** or **Ask for a fix**, paste the details and describe what should happen. For example, “With a goal of 6 and a count of 3, the bar should be half full.” Review your message before sending. Arcane never sends browser errors or stored data back automatically.

## Control this PC

In regular local chat, **… → Windows shortcuts** puts an example in the message box. Type your own command or edit the example. Check the action under the box, then press **Enter**. You can do this before loading a model.

| Say | What happens |
| --- | --- |
| “Unmute speakers”, “Mute speakers” | Changes the default output device’s mute setting |
| “Set volume to 30%”, “Volume up”, “Volume down” | Sets the Windows volume or changes it by five percentage points |
| “Play music”, “Pause music”, “Next song”, “Previous song”, “Stop music” | Sends Windows media commands to a compatible player |
| “Open neural.download/windows/” | Opens an HTTP or HTTPS address in your default browser |

Only direct commands in the local message box trigger these actions. Voice chat, model replies, server chats, attachments, raw prompts, structured responses and browser API requests do not trigger them. Normal Windows device settings and media player support determine the result.
