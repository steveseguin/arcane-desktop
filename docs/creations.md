# Make something with Arcane Desktop

These features are included in the Windows 0.6.0 preview. Start with **New chat**. Choose a card, edit its message if you like, then press **Enter**. The first three projects work offline without downloading a model.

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
- In **Creations**, choose **Resume** to open the existing conversation and its current draft. Without a saved chat, Arcane opens a fresh chat using the latest supported file in the same project folder. Drafts last until Desktop closes.
- **… → Make a copy** in Creations starts a fresh local chat from the latest supported page, text document or design. This also works when chat history is off. With a model-generated file, its contents become part of the new local chat. The built-in projects use their own editing commands.
- **… → Keep a file in Creations** copies a photo, text file or other supported media into your chat’s folder. It leaves the original alone and keeps file contents out of the model prompt. The maximum size is 32 MiB. Use the paperclip to send media to a compatible model.
- **••• → Delete chat** beside a recent chat keeps its files by default. To put the whole folder aside, check the box before deleting. Recover it from `Arcane Creations\Removed creations` in Explorer. Clearing the chat list, turning off history and uninstalling Desktop all leave creations in place.

Creations are ordinary Windows files. Anyone with access to your Documents folder can read them. Your usual Windows backup or sync settings apply. Moving or renaming files in Explorer can break links in old chats. Optional saved local chats remain protected by your Windows account. Desktop reads 0.4.0 history. Once the saved history includes file links it needs 0.5.0 or newer.

## Ask a local model

For a custom project, load a model and ask for something specific. Try “Write a short story about a lost kitten” or “Make a web page with a purple button that counts clicks.” Check the line under the message box before sending. It tells you when Arcane expects to save a file.

Arcane recognizes common creation requests in English and asks for a single document, self-contained HTML page or OpenSCAD design. It saves the finished response when it recognizes the format. Ask for changes in the same chat. You can also use **•••** on an answer to save it yourself. Interrupted replies stay in chat. Small models can produce incorrect or incomplete projects. Check the result before relying on it.

Model-generated pages open on request in a restricted browser frame with inline scripts and styles. External resources such as hosted libraries are disabled. The page still runs in your browser under your Windows account. Only open files you trust. Desktop does not run model commands, start external build tools or give a model direct access to your files.

## Control this PC

In regular local chat, **… → Windows shortcuts** puts an example in the message box. Type your own command or edit the example. Check the action under the box, then press **Enter**. You can do this before loading a model.

| Say | What happens |
| --- | --- |
| “Unmute speakers”, “Mute speakers” | Changes the default output device’s mute setting |
| “Set volume to 30%”, “Volume up”, “Volume down” | Sets the Windows volume or changes it by five percentage points |
| “Play music”, “Pause music”, “Next song”, “Previous song”, “Stop music” | Sends Windows media commands to a compatible player |
| “Open neural.download/windows/” | Opens an HTTP or HTTPS address in your default browser |

Only direct commands in the local message box trigger these actions. Voice chat, model replies, server chats, attachments, raw prompts, structured responses and browser API requests do not trigger them. Normal Windows device settings and media player support determine the result.
