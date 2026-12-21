# Creations with GPT-6 Luna

On December 21, 2026, the Windows desktop client created and revised 16 offline web projects and four scripts using `gpt-6-luna` on OpenAI’s Chat Completions endpoint. **19 of the first 20 saved files and all 20 revisions passed the requested behavior checks.** This was one run of [20 fixed prompts](../tests/creation-cases.json) with specific test inputs. It measures this sample and includes manual format selection and retries.

| Stage | Original | Revision |
| --- | ---: | ---: |
| Saved within the first 2,048 tokens | 18/20 | 19/20 |
| Saved after allowing one larger retry | 20/20 | 20/20 |
| Passed the requested behavior checks without a retry | 17/20 | 19/20 |
| Passed the requested behavior checks including retries | 19/20 | 20/20 |

Desktop requested a new response with a 4,096-token budget for the original flashcards and both portfolio versions. Auto initially recognized 17 prompts. The test selected the requested format explicitly for PowerShell, JavaScript and batch. After the detector learned to count distinct languages instead of repeated names, all 20 prompts matched in the routing test. A separate live rerun of those three scripts used Auto. All six files passed their sample inputs, with one larger retry for the original batch file. The table retains the initial run.

## What worked

All 32 HTML files passed the requested interactions in both Chromium and Firefox. The tests used fresh browser contexts for each project, kept both versions in the same context, and blocked external requests. They checked navigation, local forms, calculations, timer controls, quiz scoring, filtering, export contents and saved data where applicable. The weather page used sample data. A separate width check found no horizontal overflow at 390 or 1,080 pixels.

Each script was reviewed before testing with synthetic inputs. Desktop only saved files. The tests ran separately on Windows. PowerShell required a process-scoped RemoteSigned policy on this machine. No persistent policy was changed.

| Script | Inputs and expected output | Result |
| --- | --- | --- |
| Python word counts | `Rain rain` and `wind` on separate lines give `3 2`. The revision adds `2` distinct words. Also tested a blank line and mixed case. | Both passed |
| PowerShell temperature | 0 and −40 °C give 32 and −40 °F. The revision converts 20 °C to 293.15 K. | Both passed |
| JavaScript median | −7, 10, 1, 3 and −4, 8, 2 both give 2. The revised mean of −1, 3, 10 is 4. | Both passed |
| Windows batch rectangle | 4 × 5 and 7 × 11 give 20 and 77. The revised perimeter for 7 × 11 is 36. | Original used invalid arithmetic and returned 10 twice. Revision passed all three checks. |

## Remaining problems

- The original recipe scaler recalculated correctly while open. On reload it restored five servings with the ingredients for two. Its revision fixed this. The original timer opened with a zero duration. These were extra observations beyond the requested actions.
- The viewer receives storage updates asynchronously. A reload immediately after an edit can lose that edit even when a previous save is visible. The persistence tests waited for the actual latest data to reach browser storage. This leaves a rapid reload unverified by the passing checks.
- A model can return syntactically complete, incorrect code. Script names can also be generic or end in the middle of a phrase. Review each file before using it.

## Run the optional live test

Build from the repository root with `.\build.ps1 -Test`. The regular suite uses fixtures and needs no API key. The following optional command sends the synthetic prompts, revisions and any larger retries to OpenAI, with up to three requests in parallel. API charges apply. Use a process-local key supplied by your secret manager. Keep the value out of command-line arguments and files.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --creation-benchmark gpt-6-luna
```

Append one or more case IDs such as `01-tip` or `04-tasks` to limit the run. The [live test](../tests/CreationBenchmark.cs) uses a fresh WPF chat for each project, exercises the save and revision actions, and checks saved source and preservation of originals. It prints the output directory under `build`. The generated files stay there for review.

After reviewing the HTML, run `node tests/check-creation-pages.cjs <output-directory>` with Playwright, Chromium and Firefox available. The runner checks the viewer against the local build before opening pages, writes `browser-results.json` and leaves standalone scripts alone. Its selectors match this run’s generated interfaces. For a fresh generation, inspect failed selectors against the page before classifying a behavior failure. Keep the expected calculations and interactions fixed.
