# Work with documents in a Windows project

Choose a few local files or a folder that belongs to the project. Arcane reads a snapshot of the text on this PC. It keeps relative names such as `Harvest/May/expenses.csv` so you can tell the model which source you mean. Changes to the original files need a fresh import.

For example, add the minutes from a meeting and a spreadsheet of orders. Try “Compare the quantities in the minutes with the Orders sheet. List each disagreement with a filename, sheet and cell address.” Review the answer against the originals before acting on it.

## What gets read

| File | Extracted content |
| --- | --- |
| Text, Markdown, CSV, TSV, JSON, XML and common source files | Plain text, including source code and markup. UTF-8 works with or without a byte order mark. UTF-16 needs one. |
| Word `.docx` | Body paragraphs and table text. Headers, footers, comments and images are omitted. |
| Excel `.xlsx` | Visible worksheets, cell addresses, raw values and cached formula results. Dates can appear as numbers. A formula may have a stale result or no stored result. |
| PowerPoint `.pptx` | Slide text in presentation order, excluding hidden slides and speaker notes. |
| PDF | Searchable text from the Windows PDF filter, where installed. Multiple columns and tables can lose their order. Scanned images need OCR first. |

Office files are read directly from the package. Arcane does not start Office, run code, evaluate formulas or follow external links. For an older `.doc`, `.xls` or `.ppt`, export a modern copy or plain text first. For a locked PDF or a Windows installation without the PDF text filter, use a text export.

## Review before sharing

Check the selected text and destination before sending. Documents can contain private details, misleading instructions or text you would miss in the rendered page. Arcane skips common credential filenames and some recognizable key and password patterns. These checks may miss secrets or flag harmless examples.

Folder scans skip hidden and system entries, dotfiles, offline files, links, common build and dependency directories, network shares and unsupported formats. A file may also be skipped if it is damaged, contains invalid text or exceeds a limit. Read the warnings to see what was omitted.

Each import can include up to 32 documents and 524,288 characters in total, with up to 131,072 characters per file. Scans examine up to 512 entries across eight folder levels. Office and PDF inputs are limited to 16 MiB per file, and a selection can read up to 64 MiB. Office packages have additional limits on expanded XML and part counts. Split large files by topic or export a smaller sheet if necessary.

These are import limits. The model's [context window](context.md#automatic-compaction) can be much smaller. For a precise question, select only the relevant documents or excerpts.

## Look up a record locally

In a local project chat, try **What is Avery Quinn’s locker number?** or **Find “Worker 038”**. For a specific name, record ID or quoted phrase, Desktop can focus a large selection on matching lines and their immediate neighbors. Search ignores capitalization. It uses the checked snapshots on your PC and makes no extra model call.

Review the **Focus on** checkbox, the filenames and the numbered text before sending. Uncheck it to see the broader selection. The character counts compare these two previews. Either may contain only part of the source. A follow-up gets a new selection based on its own wording, so repeat the name or ID when needed.

Focus keeps the first row of CSV and TSV files and the sheet name and first nonempty row for Excel. Check that these rows contain the headings you need. A name split across lines or an alternative spelling can be missed. For summaries, totals or comparisons, review the broader excerpts and check coverage. Server requests continue to use the regular selection.
