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

Use **Find lines** in the review dialog to search all checked snapshots for a different phrase, including text outside the first preview. Enter 2–80 characters and press Enter. Matching uses whole terms, ignores capitalization and tolerates extra spaces and tabs. A phrase can wrap onto the following line in plain text, Markdown (`.md` or `.markdown`), PDF and Word documents. It cannot cross blank lines or join separate table rows.

Review the **Focus on** checkbox, filenames and line numbers before sending. Uncheck it to restore the original excerpts. A failed search leaves the current preview intact. If more than eight lines match, refine the phrase. Check that the preview contains the expected record before choosing **Use sources**. A follow-up gets a new selection based on its own wording, so repeat the name or ID when needed.

Focus keeps the first row of CSV and TSV files and the sheet name and first nonempty row for Excel. Check that these rows contain the headings you need. For summaries, totals or comparisons, review broader excerpts and check coverage.

Even the broader preview can be partial. Arcane may split a long line into several excerpts with the same line number. It chooses relevant excerpts first, then shows the selected pieces in their original order. The character budget includes the reference instructions, citations and line numbers. The model still uses its own tokenizer to determine what fits. Server requests continue to use the regular selection.

In a [Windows lookup test](https://github.com/steveseguin/b70-optimization-lab/blob/580a753898b51c95b5cafc983e4874944deaed0e/arcane/tests/xe_lpg_265k/README.md#desktop-checks), focusing on the requested name cut a 90-row prompt from 2,009 tokens to 155. The first visible text arrived in 4 seconds instead of 66. Both answers cited line 85. The same test found records on lines 38 and 1,695 of a larger file. These are individual results from a private Qwen4 worker on a Core Ultra 7 265K. The signed preview installer does not include that worker.
