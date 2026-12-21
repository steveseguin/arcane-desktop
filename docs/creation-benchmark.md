# Creations with GPT-6 Luna

On December 21, 2026, the Windows desktop client created and revised 16 offline web projects and four scripts using `gpt-6-luna` on OpenAI’s Chat Completions endpoint. Both runs used the same [20 project requests](../tests/creation-cases.json). The automatic instructions also changed between runs. Results describe these samples and test inputs.

## Second run with a 4,096-token file limit

Auto recognized all 20 requests. Desktop saved **all 40 files without a retry**. Seven replies used more than 2,048 output tokens, including a 3,614-token portfolio. These counts come from the endpoint’s usage reports. Each request went directly to OpenAI, with no ctxkeeper proxy or B70 model involved.

| Check | Original | Revision |
| --- | ---: | ---: |
| Saved without retry | 20/20 | 20/20 |
| Above the previous 2,048-token limit | 5/20 | 2/20 |
| Passed the requested behavior checks | 20/20 | 19/20 |

The web pages passed 62 of 64 checks across offline Chromium and Firefox. Both failures were the same notes revision. It changed the storage key, so the previous note stayed in browser storage but opened blank in the new version. The timer opened at 60 seconds and both recipe versions restored the right amounts after reload. All 19 sample inputs for the eight reviewed scripts passed, including both versions of the batch file.

Two follow-ups started from the second run’s original HTML and are separate from the table. Desktop now asks revisions to preserve storage keys and record formats. With the same user request, Luna’s new notes revision restored the original note, updated its count and downloaded the expected text. An extra test found that switching presets during a countdown left the timer running. A request specifying that the preset should stop the previous countdown fixed this sample. Both follow-ups passed in both browsers. Generated code still needs review.

### Reloading after a counter edit

Each row used 100 increments per browser with the new viewer. The table counts **lost increments**.

| Reload method | Chromium | Firefox |
| --- | ---: | ---: |
| Browser refresh immediately after clicking Add | 5 | 0 |
| Browser refresh after a new save confirmation | 0 | 0 |
| Viewer’s **Reload app** button | 0 | 0 |

The viewer now distinguishes data loaded on opening from each new save. **Reload app** asks for a fresh snapshot before replacing the app. A browser refresh can still discard an update in transit.

## First run with a 2,048-token file limit

The initial run included manual format selection and optional larger retries.

| Stage | Original | Revision |
| --- | ---: | ---: |
| Saved within the first 2,048 tokens | 18/20 | 19/20 |
| Saved after allowing one larger retry | 20/20 | 20/20 |
| Passed the requested behavior checks without a retry | 17/20 | 19/20 |
| Passed the requested behavior checks including retries | 19/20 | 20/20 |

Desktop requested a new response with a 4,096-token budget for the original flashcards and both portfolio versions. Auto initially recognized 17 prompts. The test selected the requested format explicitly for PowerShell, JavaScript and batch. After the detector learned to count distinct languages instead of repeated names, all 20 prompts matched in the routing test. A separate live rerun of those three scripts used Auto. All six files passed their sample inputs, with one larger retry for the original batch file. The table retains the initial run.

### What worked in the first run

All 32 HTML files passed the requested interactions in both Chromium and Firefox. The tests used fresh browser contexts for each project, kept both versions in the same context, and blocked external requests. They checked navigation, local forms, calculations, timer controls, quiz scoring, filtering, export contents and saved data where applicable. The weather page used sample data. A separate width check found no horizontal overflow at 390 or 1,080 pixels.

Each script was reviewed before testing with synthetic inputs. Desktop only saved files. The tests ran separately on Windows. PowerShell required a process-scoped RemoteSigned policy on this machine. No persistent policy was changed.

| Script | Inputs and expected output | Result |
| --- | --- | --- |
| Python word counts | `Rain rain` and `wind` on separate lines give `3 2`. The revision adds `2` distinct words. Also tested a blank line and mixed case. | Both passed |
| PowerShell temperature | 0 and −40 °C give 32 and −40 °F. The revision converts 20 °C to 293.15 K. | Both passed |
| JavaScript median | −7, 10, 1, 3 and −4, 8, 2 both give 2. The revised mean of −1, 3, 10 is 4. | Both passed |
| Windows batch rectangle | 4 × 5 and 7 × 11 give 20 and 77. The revised perimeter for 7 × 11 is 36. | Original used invalid arithmetic and returned 10 twice. Revision passed all three checks. |

### Other observations from the first run

- The original recipe scaler recalculated correctly while open. On reload it restored five servings with the ingredients for two. Its revision fixed this. The original timer opened with a zero duration. These were extra observations beyond the requested actions.
- The viewer receives storage updates asynchronously. A reload immediately after an edit can lose that edit even when a previous save is visible. The persistence tests waited for the actual latest data to reach browser storage. This leaves a rapid reload unverified by the passing checks.
- A model can return syntactically complete, incorrect code. Script names can also be generic or end in the middle of a phrase. Review each file before using it.

## Run the optional live test

Build from the repository root with `.\build.ps1 -Test`. The regular suite uses fixtures and needs no API key. The following optional command sends the synthetic prompts, revisions and any larger retries to OpenAI, with up to three requests in parallel. API charges apply. Use a process-local key supplied by your secret manager. Keep the value out of command-line arguments and files.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --creation-benchmark gpt-6-luna
```

Append one or more case IDs such as `01-tip` or `04-tasks` to limit the run. The [live test](../tests/CreationBenchmark.cs) uses a fresh WPF chat for each project, exercises the save and revision actions, and checks saved source and preservation of originals. It prints the output directory under `build`. The generated files stay there for review. Each stage records the first requested limit and reported output tokens in `firstBudget` and `firstOutput`, and the final values in `budget` and `output`.

After reviewing the HTML, run `node tests/check-creation-pages.cjs <output-directory>` with Playwright, Chromium and Firefox available. The runner checks the viewer against the local build before opening pages, writes `browser-results.json` and leaves standalone scripts alone. Its selectors match the first run’s generated interfaces. The second run used locally adapted selectors and additional timer and reload checks. For a fresh generation, inspect failed selectors against the page before classifying a behavior failure. Keep the expected calculations and interactions fixed.
