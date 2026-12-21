# A web app through 25 edits

On December 21, 2026, we used the Windows Desktop chat window to make an offline harvest tracker with GPT-6 Luna. Each new [request](../tests/revision-prompts.json) extended the same project. The model received no browser test results. The last two requests asked for a dispatch code from the opening message and a farm name from edit 8 without repeating their values. Neither detail was supposed to appear in earlier pages.

## Results

Desktop at `cf4d7c2` saved the original and all 25 edits without a retry. Each edit sent the preceding answer in full. The first compaction happened at edit 15, when reported input fell from 21,563 to 12,890 tokens. Desktop compacted 11 requests and retained all 52 messages in the chat. The default OpenAI planning estimate was 32,768 tokens. Output was capped at 4,096 tokens per file.

| Test | Saved versions | Passed Chromium | Passed Firefox |
| --- | ---: | ---: | ---: |
| GPT-6 Luna, original run | 26 | 23 | 23 |
| GPT-6 Luna, replay of edits 24 and 25 after the fix | 2 | 2 | 2 |
| Gemma 4 12B, original plus eight edits | 9 | 2 | 2 |

The browser checks used a separate offline profile per browser and run, carried saved data from one version to the next, and reloaded each page. They covered the requested controls, arithmetic, state, narrow layout and recall. Each version had to pass every applicable assertion. A saved file alone earned no pass.

- **Edit 5** introduced a storage bug before compaction. Luna reversed the names and keys when reading the saved count and volunteer. The values were still stored. Edit 6 read them correctly again.
- **Edits 24 and 25** displayed the farm name in place of the dispatch code. The opening request had 460 characters. The original selector sent an excerpt that ended before the code at character 402. We verified that the outgoing requests lacked the code.
- **Replay** with the selection fix in `7d7bd6b` used the first 24 saved pages and their original user prompts through edit 23, then regenerated only the last two edits. Desktop now uses spare room for complete user instructions and favors longer matching words when clipping. The code was present in both new requests. Edit 24 used 14,288 input tokens, up from 14,263. Both browsers displayed the right code and farm in the final page. The replay kept the same edit 5 failure. It was a targeted retest.

## Smaller planning window

The separate Gemma 4 12B Q8_0 run used the same original Desktop code, the same starting request and the first eight changes. The loopback server reported 32,768 tokens per slot through its properties endpoint. Desktop planned for 4,096 to exercise earlier compaction. It began shortening requests at edit 2 and included the entire previous answer each time. The driver used Desktop’s larger reply button once for each of edits 5–8 after they hit the initial 2,048-token reply limit. Those four retries saved files with a 4,096-token reply limit. The server did not report token usage in the stream.

The original and first edit passed in both browsers. At edit 2, Gemma registered a click event with a leading space, so Cart did nothing. Later versions also had inconsistent capitalization in a variable name and accepted a fractional goal as a truncated integer. These are errors in generated JavaScript. The input trace alone cannot establish whether a different history would have prevented them. The two runs used different windows and reply limits, so their pass counts do not give a controlled model comparison.

These are observations from individual generations. A different run can produce different code. The test leaves earlier pages intact, including pages that fail browser checks.

## Reproduce

Run from the Desktop repository root after building with `build.ps1 -Test`. The [opt-in driver](../tests/CreationRevisions.cs) uses an isolated profile, selects Web app, exercises the review and save action, checks earlier files byte for byte and logs input and output counts when available. It tries the larger reply limit once if offered. It never launches generated code.

The hosted run sends 26 synthetic prompts and their chat history to OpenAI. It incurs charges. The original run reported 295,571 input and 58,217 output tokens. The separate replay used 26,902 input and 5,989 output tokens. Supply the key via standard input.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --revision-benchmark gpt-6-luna
```

For a separate run against an already running OpenAI-compatible loopback server, append the port, planning estimate and number of edits. This form sends no API key. If the endpoint reports its context size, Desktop uses that value.

```powershell
.\build\Smoke.exe --revision-benchmark gemma-4-12B-it-Q8_0.gguf 11434 4096 8
```

Inspect the generated pages first. With Playwright, Chromium and Firefox installed, pass the printed run directory to the [browser checks](../tests/check-revisions.cjs).

```powershell
node tests/check-revisions.cjs "build/revisions-REPLACE_WITH_RUN_ID"
```

The checker verifies the viewer against the local build before loading each sandboxed page. It writes `browser.json` and screenshots into the run directory and exits with a nonzero status if any page fails. The ordinary smoke suite uses no external model.
