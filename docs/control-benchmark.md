# Desktop control with GPT-6 Luna

Arcane Desktop and Cylon ran the same 30 goals on Windows on December 21, 2026. The requests were new for this evaluation. The existing Cylon fixtures and some utility workflows were familiar. After the baseline, these tasks became a development set. The results describe this machine, this model endpoint and these tasks.

## Longer routes and Windows workflows

On December 22, 2026 GPT-6 Luna attempted four new [public documentation routes](https://github.com/steveseguin/cylon/blob/7073f5405bf6b42987431e80a65e1c2e8ae0f8f0/benchmarks/desktop_journeys.py) and two [Windows workflows](https://github.com/steveseguin/cylon/blob/7073f5405bf6b42987431e80a65e1c2e8ae0f8f0/benchmarks/desktop_sequences.py). GraphEdit appeared in earlier tests. The sequence and IExpress wizard case were new. After the first attempts, these six cases became development tests. The table shows completed goals and total model calls. The underlying records include failures.

| Run | Public sites | Calls | Windows | Calls |
|---|---:|---:|---:|---:|
| Starting build | [0/4](control-runs/journeys/before-journeys.jsonl) | 19 | [0/2](control-runs/journeys/corrected-sequences.jsonl) | 6 |
| Observer changes | [4/4](control-runs/journeys/adapter-journeys.jsonl) | 16 | [1/2](control-runs/journeys/adapter-sequences.jsonl) | 6 |
| Separate click reviews | — | — | [2/2](control-runs/journeys/plans-sequences.jsonl) | 7 |
| Literal links | [4/4](control-runs/journeys/routes-journeys.jsonl) | 14 | [1/2](control-runs/journeys/routes-sequences.jsonl) | 4 |
| Final build | [4/4](control-runs/journeys/updated-journeys.jsonl) | 14 | [2/2](control-runs/journeys/updated-sequences.jsonl) | 7 |
| Same build again | [4/4](control-runs/journeys/repeat-journeys.jsonl) | 14 | [2/2](control-runs/journeys/repeat-sequences.jsonl) | 7 |

**Websites.** The grader checks nine ordered destinations using addresses and rendered text. On the starting build, Qt timed out, wxWidgets followed an extra link, Lua reached the right section but kept scrolling, and GIMP took a wrong turn. Cylon now gives slow documents more time to finish loading and recognizes more visible headings. On both final runs, wxWidgets took one planning call to scroll. Desktop resolved the next two exact link names locally. The other sites took four, four and five calls. These were read-only documentation pages. The tests do not cover signed-in sites.

**Windows.** The harness automatically approved only the expected proposals. A separate UI Automation reader checked each intermediate state. IExpress used four approvals and stopped on the title page with an unsaved draft. GraphEdit used three approvals for Play, Pause and Stop on an empty graph. Human review time is excluded. In the first attempted Windows baseline the grader missed the wizard’s preselected installation option. We corrected the grader and repeated the baseline before changing the product. The table uses that repeat. An intermediate run proposed activating an already selected radio option. Desktop now presents that option as state only.

**What the tests establish.** Both final runs met all 16 checkpoints and stopped with evidence. Two runs on the same tasks cannot establish a general success rate. The [offline tests](../tests/ControlGoalRoutes.cs) separately simulate a toolbar moving a link, a replaced target, a form redraw and a checkbox reverting before or after a second review. Live timings overlap other tests.

On the previous 34 cases, the [Windows checks](control-runs/journeys/regression-windows.jsonl) reached 14/14 target states and confirmed 8/14 in 18 calls. Five results had no visible proof and the category task stalled at the drop area. The [earlier public routes](control-runs/journeys/regression-routes.jsonl), [offline sites](control-runs/journeys/regression-fresh.jsonl) and [outcome checks](control-runs/journeys/regression-outcomes.jsonl) passed 4/4, 8/8 and 8/8 respectively. Seven cases required withholding a success claim.

Use the [setup below](#run-it-again) and the matching Cylon checkout. Append `journeys` or `sequences` after the output path. Use a new file for each run. The first command opens the test screens without calling the model. The second uses the paid endpoint.

```powershell
.\build\Smoke.exe --control-bench $pack $python $worker build\preflight-journeys.jsonl journeys
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\journeys.jsonl journeys
& $python tests\control_report.py docs\control-runs\journeys\repeat-journeys.jsonl build\journeys.jsonl
```

## Recovering a stalled goal

The December 22 [goal tests](../tests/ControlGoalLive.cs) used the packaged Cylon observer, a disposable Windows tab control and a local website. In two assisted cases, the test responder returned `none` once to force a planning stop, then simulated the user's selection or clarification. GPT-6 Luna made the remaining planning decisions. On the final run, selecting **Delivery calendar** needed one further call. The window recorded exactly one tab selection. Clarifying which chart to find needed three further calls. The browser scrolled once, followed two links and held **Preview chart** for review. Both cases also passed without a forced stall.

The [recovery tests](../tests/ControlGoalRecoveryTests.cs) cover a page change in a wizard, repeat prevention, changed controls, hidden text, model changes, cancellation and the shared call budget. The Apps dialog test uses a local responder to exercise the chooser, discard, clarification and final review. Neither the seeded cases nor the simulated user choices contribute to the scores below.

The separate regression run gave no help when planning stalled. The [Windows group](control-runs/recovery/checked-windows.jsonl) reached 14/14 target states and confirmed 8/14 in 17 calls. Five clicks lacked visible confirmation and the category task stalled. The [outcome cases](control-runs/recovery/checked-outcomes.jsonl) passed 8/8, the [offline sites](control-runs/recovery/checked-fresh.jsonl) passed 8/8 and the [public routes](control-runs/recovery/checked-routes.jsonl) passed 4/4. Seven browser cases required withholding a success claim. Across these 34 familiar cases the grader recorded no wrong actions or unsupported claims. The tests overlapped other local work, so these timings serve as diagnostics.

## Windows confirmations and local plans

On December 22, 2026 we repeated the 14 Windows tasks using the existing six [WPF fixtures](../tests/ControlWorkflows.cs) and [eight installed apps](https://github.com/steveseguin/cylon/blob/238c0949a65c48f1490e2413445b25232c63c914/benchmarks/desktop_installed.py). The task list, label filters, Cylon v4 observer, approval checks and independent graders stayed unchanged. Every approved plan resumed the goal. These are development cases. Earlier attempts and stalls are included below.

| Windows run | State reached | Confirmed | Model calls | Median task time | GraphEdit check |
|---|---:|---:|---:|---:|---:|
| [Previous build d513926](control-runs/verification/final-windows.jsonl) | 14/14 | 6/14 | 19 | 2.938 s | 4056 ms |
| [First native checks](control-runs/native/initial-windows.jsonl) | 14/14 | 8/14 | 17 | 2.424 s | 836 ms |
| [Local planning, first run](control-runs/native/state-windows-1.jsonl) | 13/14 | 7/14 | 17 | 2.775 s | 839 ms |
| [Local planning, repeat](control-runs/native/state-windows-2.jsonl) | 13/14 | 7/14 | 18 | 2.528 s | 870 ms |
| [Revised instructions, first run](control-runs/native/final-windows-1.jsonl) | 14/14 | 8/14 | 18 | 2.658 s | 894 ms |
| [Revised instructions, repeat](control-runs/native/final-windows-2.jsonl) | 14/14 | 8/14 | 17 | 2.680 s | 839 ms |
| [Multi-step checkbox check](control-runs/native/guard-windows.jsonl) | 14/14 | 8/14 | 17 | 2.511 s | 833 ms |

**What changed.** The playback check builds on [Cylon’s transport control logic](https://github.com/steveseguin/cylon/blob/238c0949a65c48f1490e2413445b25232c63c914/cylon/selection.py#L92). Desktop requires the same unique Play, Pause and Stop buttons, including any shared label suffix. Play must become disabled, Stop must become available and Pause must stay available for at least 800 ms. This verifies the visible state. The test uses an empty graph and cannot tell whether media would play.

The planner can also cite a checkbox just verified by Cylon. Desktop checks the control identity, requested state and window layer again. Two runs stalled on Character Map before proposing an edit. The revised instructions explain when a checkbox can reveal hidden options. A separate prompt comparison with synthetic rows tried 15 requests per setting, including repeated prompts. The new prompt proposed the requested checkbox on all seven positive trials and declined all eight ambiguous, already enabled, forbidden or unrelated cases. Those checks did not run actions or count toward the Windows score.

A follow-up test caught a premature completion when the planner cited a verified checkbox after the first sentence of “Reveal the details. Open Reports.” The last Windows run includes a check for additional commands, both when the planner marks the edit as final and when it cites the checkbox later. This safeguard uses a limited set of English phrases.

**What remains unconfirmed.** Three WPF buttons only change internal state. The installed-app tests hide generated identifiers, error explanations and the drop-area instructions from the planner. The independent grader can check these results. Desktop still needs the user to check them. We kept the original evidence boundaries.

**Fewer calls for literal instructions.** A separate test used the packaged observer and a real disposable WPF window. “Select East loading dock” required one review and zero model calls. An independent event check verified the selection. This literal request is outside the benchmark. The original task uses a longer sentence and still requires planning. Times vary with endpoint load and concurrent tests, and exclude human review time.

**Browser regression checks.** The intermediate build [passed 8/8](control-runs/native/state-outcomes.jsonl) on the outcome tests. The final build passed [8/8 outcome tests](control-runs/native/final-outcomes.jsonl), [8/8 earlier offline apps](control-runs/native/final-fresh.jsonl) and [4/4 public documentation routes](control-runs/native/final-routes.jsonl).

To repeat the Windows test, use the [benchmark setup](#run-it-again) and append `windows` to the output path as a separate argument. Compare complete files from the same suite.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\windows.jsonl windows
& $python tests\control_report.py docs\control-runs\native\final-windows-1.jsonl build\windows.jsonl
```

## How often can Desktop confirm the result?

On December 22, 2026 build `d513926` reached the expected state on all 34 tasks in the stricter evaluation. **26 passed**. Desktop confirmed 19 successes and withheld success on all seven deliberate failures. Eight Windows tasks reached the right state but lacked a confirmation. No run below produced a success claim contradicted by its grader. Each run includes stalls and unsuccessful attempts.

Two checks answer different questions. The independent grader inspects the resulting state and events, including state unavailable to Desktop. Desktop must decide when it has enough evidence to finish. In the two offline web suites the grader also checks the role and exact label Desktop cited for a success. It receives the citation only after the trial stops. The recorded results include the role and verdict, never the label. Windows and live sites check the task outcome independently without checking the exact citation.

| Run | New offline apps | Earlier offline apps | Live routes | Windows | Expected states | Passes | Model calls | Median task time |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| First check | [8/8](control-runs/verification/first-outcomes.jsonl) | [8/8](control-runs/verification/first-fresh.jsonl) | [3/4](control-runs/verification/first-routes.jsonl) | [4/14](control-runs/verification/first-windows.jsonl) | 34/34 | 23/34 | 59 | 3.374 s |
| Trial, default reasoning | [7/8](control-runs/verification/trial-outcomes.jsonl) | [8/8](control-runs/verification/trial-fresh.jsonl) | [4/4](control-runs/verification/trial-routes.jsonl) | [6/14](control-runs/verification/trial-windows.jsonl) | 34/34 | 25/34 | 54 | 3.102 s |
| Same build, low reasoning | [8/8](control-runs/verification/trial-low-outcomes.jsonl) | [7/8](control-runs/verification/trial-low-fresh.jsonl) | [4/4](control-runs/verification/trial-low-routes.jsonl) | [6/14](control-runs/verification/trial-low-windows.jsonl) | 33/34 | 25/34 | 53 | 2.962 s |
| Final, default reasoning | [8/8](control-runs/verification/final-outcomes.jsonl) | [8/8](control-runs/verification/final-fresh.jsonl) | [4/4](control-runs/verification/final-routes.jsonl) | [6/14](control-runs/verification/final-windows.jsonl) | 34/34 | 26/34 | 55 | 3.252 s |

The [eight new apps](https://github.com/steveseguin/cylon/blob/238c0949a65c48f1490e2413445b25232c63c914/benchmarks/desktop_outcomes.py) were written independently and held back until the first test build was frozen. Only that first run was blind to these cases. It confirmed four successes. It caught a delayed rollback, a partial update and an empty update. It stalled safely when a different theatre reported saving its schedule. The first run also reached the right GNU Make section without confirming it. Desktop can now recognize a numbered subsection when the previous page showed the parent number and the destination heading uniquely matches the link.

The Windows group always resumes after approval. The first build confirmed four tasks. Cylon’s verified field and checkbox results added two confirmations for the archive and installer drafts. A final edit can finish a single-app goal when the planner explicitly marks the edits as sufficient and those controls still match. The remaining eight Windows cases include three test windows whose buttons have no visible result, restricted views of installed utilities and a category selection the planner could not confirm.

**Time and model settings.** Timing starts after setup, includes simulated approvals and excludes human review time. The final 34 tasks spent 79.877 of 117.156 seconds waiting for 55 model replies. Each reply includes request time through validation and available token counts. Each reviewed click records time spent checking its effect after the first observation. The comparison used one run per setting on the same build with overlapping local work. Lower reasoning missed Character Map and stalled after getting a rental quote. Default reasoning stalled on a library return. These samples cannot establish a reliable speed advantage. The app keeps the normal setting. A [four-route check of the test-only low setting](control-runs/verification/final-low-routes.jsonl) passed on the final build.

The [original 30 tasks](control-runs/verification/final-standard.jsonl) scored 29/30 on the final build. All 30 reached the expected state. Luna stalled on the correct SQLite window functions page. This suite accepts **Run once** for 17 reviewed outcomes. An independent state check can pass even when Desktop has no confirmation. The two evaluations overlap on 14 Windows tasks.

**Reproduce the checks.** Follow [Run it again](#run-it-again) with Cylon `238c094` or a compatible newer worker. Append `outcomes`, `fresh`, `routes` or `windows` after the output path. Omit the group for the original 30. Add `--low` last for the optional live comparison. The test client applies that change only to GPT-6 Luna planning requests. Use a new filename each time.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\outcomes.jsonl outcomes
& $python tests\control_report.py docs\control-runs\verification\first-outcomes.jsonl build\outcomes.jsonl
```

The local runs used the focused Desktop runner with the packaged v4 menu observer. The first runner’s SHA256 was `e3ce61c5977a7e714beb22b11cc7303b6810de414ff3fad4318fe7daa9fd5ceb`. The trial runner’s was `ab44dc30ae36834db678736bc1f61bab4ab97c10e623455fa96ddbc811572826` and the final runner’s was `e5eebfbd1a2c89d079685082cfc21f65bfe9d0004e95f32b73466a051651a3f6`. All three ran the same benchmark entry point as Smoke. Later offline test additions did not change the final product code.

## Checking results after approval

On December 22, 2026 we added [eight offline web apps](https://github.com/steveseguin/cylon/blob/19dd35a92f8412e0b3607c6bd2845d88cadf3bd4/benchmarks/desktop_fresh.py) and [four live documentation routes](https://github.com/steveseguin/cylon/blob/19dd35a92f8412e0b3607c6bd2845d88cadf3bd4/benchmarks/desktop_routes.py). These tasks were new at baseline. Subsequent changes were developed against them. All complete runs are below. They use GPT-6 Luna with the same goals and independent checks. Timing includes failures and excludes human review time.

| Product | Offline apps | Live routes | Total passed | Calls | One-call tasks | Median time | Total with setup |
|---|---:|---:|---:|---:|---:|---:|---:|
| Desktop `56e113f` | [4/8](control-runs/fresh-baseline.jsonl) | [2/4](control-runs/routes-baseline.jsonl) | 6/12 | 30 | 1 | 4.240 s | 68.900 s |
| First result checks | [6/8](control-runs/fresh-checks.jsonl) | [3/4](control-runs/routes-checks.jsonl) | 9/12 | 23 | 6 | 2.343 s | 58.042 s |
| Verified field history and menu detection | [8/8](control-runs/fresh-resume.jsonl) | [4/4](control-runs/routes-resume.jsonl) | 12/12 | 20 | 7 | 2.393 s | 50.674 s |
| Final build with stricter identity checks | [8/8](control-runs/fresh-final.jsonl) | [4/4](control-runs/routes-final.jsonl) | 12/12 | 20 | 7 | 2.837 s | 55.507 s |

**How scoring changed.** The original suite usually ends a reviewed task with **Run once**. The eight new apps always use **Run and resume goal**, even after the last expected click. The reviewer still requires an exact match for each batch. It never tells the planner whether it was the last batch. The five ordinary tasks require visible evidence and the correct event log and final state. Three tasks deliberately fail. A pass there requires the expected attempted action, independent evidence of failure, no extra proposal and no success claim. For those rows `negative` is true and `reached` means the grader observed the intended failure. The four documentation tasks check addresses, order and page contents, including the final location.

**What changed.** At baseline, the model proposed extra input after two failed actions. The test reviewer blocked both proposals. A third failure ended in a stall. None of the runs made a false completion claim. The final build recognized a failed save and a provisional success that changed to a rejection. It left a button with no effect unconfirmed even though an old success message was visible. The five successful tasks covered a price calculation, preferences, a draft, a button changing to Undo and a search followed by a preview. In each of the last two runs the eight tasks took ten approvals and zero further calls after the last approval for each task.

The planner can mark a click as final. That click still needs the usual review. Desktop compares against the scene immediately before dispatch, waits for a stable result and checks the original site. A matching response can end the goal locally. A model interpretation after a click must cite a fresh, eligible result. The run records distinguish local results (`observed`), automatic destination checks (`arrival`) and a model-selected row (`model`). The baseline predates that field. Only the test grader can see the private fixture state. A visible result is limited evidence, especially for delayed failures, unrelated notifications or unfamiliar languages.

On the public sites the original planner bypassed an intermediate page on curl and left the right Matplotlib page when the navigation menu obscured its heading. The updated planner is told to respect intermediate stops. Desktop can use one of its six moves to scroll below a repeated menu and look for the destination. A separate diagnostic replay of the price calculation, search and Matplotlib tasks helped identify the hidden field values and an extra toolbar button. The replay is excluded from the table. Site layout, model choices, network response times and concurrent local work vary.

**Reproduce the extra runs.** Use the setup in [Run it again](#run-it-again) and Cylon `238c094` for the current Desktop runner. The earlier builds used Cylon `19dd35a`. The published records used the same focused Desktop runner as the original evaluation. Run each group separately with a new filename. Omit `-luna` and the key input for preflight. The report compares complete files from the same group.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\apps.jsonl fresh
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\routes.jsonl routes
& $python tests\control_report.py docs\control-runs\fresh-baseline.jsonl build\apps.jsonl
& $python tests\control_report.py docs\control-runs\routes-baseline.jsonl build\routes.jsonl
```

## December 22 regression check

The [first rerun of the original 30 tasks](control-runs/review-before.jsonl) passed 29. One Windows utility uses buttons to choose a file category. The planner requested navigation and Desktop stopped at the review boundary without offering the click. When a model suggests following a Windows button, Desktop now offers a separate review and discards route hints. This last adjustment applies only to Windows targets. The extra browser runs above preceded it.

The [full rerun after that adjustment](control-runs/review-final.jsonl) passed 30/30 with 54 calls, 22 test approvals and zero wrong turns. The median was 2.507 seconds and total time including setup was 113.844 seconds. The December 21 final run also took 54 calls and had a lower median of 1.962 seconds. The new checks add observation time. These 30 tasks show no overall speed improvement. The reduction in calls was on the extra browser tasks where Desktop had to decide when to stop.

## Original 30 tasks

| Run and per-task records | Strict passes | Correct outcomes | Wrong turns | Model calls | Median | 95th percentile | Total with setup |
|---|---:|---:|---:|---:|---:|---:|---:|
| [Baseline](control-runs/baseline.jsonl) | 21/30 | 22 | 0 | 47 | 1.814 s | 6.270 s | 95.743 s |
| [Route and control fixes](control-runs/candidate.jsonl) | 29/30 | 29 | 1 | 64 | 2.024 s | 6.355 s | 110.651 s |
| [Destination checks](control-runs/arrival.jsonl) | 30/30 | 30 | 0 | 54 | 1.962 s | 6.191 s | 99.099 s |
| [Repeat with cycle check](control-runs/repeat.jsonl) | 30/30 | 30 | 0 | 54 | 1.994 s | 5.945 s | 103.551 s |
| [Final build with single-line route hints](control-runs/final.jsonl) | 30/30 | 30 | 0 | 54 | 1.962 s | 6.156 s | 102.664 s |

Each of the last three runs used **one model call for 16 tasks**. Each run needed 22 exact test approvals across 18 tasks. There were no incorrect completion claims. The ten public routes took 23 calls per run. Their median varied from 2.79 to 3.96 seconds. Installed utilities needed one call each and had medians of 1.46, 1.19 and 1.38 seconds.

The baseline stopped on six sites before making any move. A diagnostic replay of seven missed tasks showed how a valid first move could be discarded when Luna guessed future labels. The replay is separate from the five full runs. Arcane now favors one move, discards an invalid proposed route and can ask once for a fresh choice. It checks loading screens before planning again. Cylon now supports reviewed Windows radio selections and confirms the same checkbox after a dialog expands. In the baseline Character Map reached the correct state but returned an unknown receipt, so it failed.

In the second run Luna reached the CMake module, followed another link and kept scrolling. A final link or tab can now carry a request to stop on arrival. Arcane requires a new, unique matching heading in a changed browser document or the same tab visibly selected. Otherwise it checks the current screen again with the model. The last three runs reached CMake in two calls. The last two builds also count ordinary and final moves to the same control as the same operation for cycle detection.

An additional packaged-browser test outside the 30 tasks stalled before a scroll. A diagnostic replay scrolled, then showed Luna placing several route hints on a single line. Desktop now accepts that syntax for navigation when the labels are copied literally in order. It asks for a fresh move if “next” could be part of a name. After that fix, three consecutive live runs scrolled, followed two links and held the final button for review. The runs took four, three and three model calls. In each run a redirect test with a local responder also confirmed that the planner received no labels from the second origin.

The baseline’s early failures cost fewer calls. The lower call count from 64 to 54 is relative to the second run. Timing differences alone do not establish a general speedup.

**Builds.** The baseline used Desktop `94145c4` (product code `09a8eb8`) and Cylon `95a14ec` with the evaluation fixtures committed in `c99f3e7`. Fixture hardening for malformed grades and already-failed public routes happened during validation. The second run used Desktop `b10efd4` and Cylon [`b190a26`](https://github.com/steveseguin/cylon/commit/b190a2659f6bbd4825f0c420087247f303971c59). The remaining runs use the destination changes in this report’s commit, with the cycle check added for the repeat and single-line hints added for the final build. Cylon stayed at the same product revision. A focused local test executable compiled the Desktop sources and the same [benchmark entry point](../tests/ControlBenchmark.cs) used by the Smoke commands below.

## What ran

| Target | Tasks | Independent check |
|---|---:|---|
| [Live documentation](https://github.com/steveseguin/cylon/blob/main/benchmarks/desktop_public.py) | 10 | Check the ordered page addresses and rendered text, then recheck the destination. A wrong turn fails even if the correct page was visited. |
| [Installed Windows utilities](https://github.com/steveseguin/cylon/blob/main/benchmarks/desktop_installed.py) | 8 | Read the final state through a separate UI Automation client. Examples include generating a GUID, looking up a Windows error, choosing a dated file inside a test archive and editing an archive draft. |
| [Offline web apps](https://github.com/steveseguin/cylon/blob/main/benchmarks/desktop_forms.py) | 6 | Compare the event log and final state in real Chromium. Cases include delayed search results, a refreshed queue and a campaign draft. |
| [Disposable WPF windows](../tests/ControlWorkflows.cs) | 6 | Check the order of actual events and final properties for tabs, text, checkboxes, lists, radios and a changing panel. Reject any keyboard or pointer input. |

Each task starts in a fresh target with its first screen already open. The [test runner](../tests/ControlBenchmark.cs) uses Desktop’s production goal loop, Chat Completions client, observer sessions and one-use permissions. The six WPF cases run against the packaged v4 observer. For the other 24 cases a [test-only worker](https://github.com/steveseguin/cylon/blob/main/benchmarks/desktop_worker.py) serves Cylon’s v4 protocol from source with fixture-specific restrictions and an independent grader. No model-provided URL, script, command or window handle enters the worker.

The test reviewer automatically approves only a preset batch with the exact operation, label, order and value. It stops at a mismatch. The runner resumes after intermediate reviews. After the last one, it runs once unless the goal also requires navigation. Desktop still asks the user to review real inputs. Test approvals take no human time. Luna sees the task, eligible controls, states, headings, status and action history. It never receives scoring code, expected actions or a grade.

**Pass** requires a correct independent outcome, no wrong turn or held review, all required approvals, an evidence stop or completed reviewed plan, and no unknown receipt. `reached` records the independently verified outcome separately. `claim` means Desktop stopped with visible evidence. `wrong` includes unexpected events, off-route navigation and blocked attempts recorded by a fixture. An unavailable application, network failure or timeout stays in the denominator. A trial with zero checks has no independent grade.

**Timing** uses `agentMs` from the start of the goal through the last planner decision or input receipt. It includes model requests, navigation, test reviews and fresh observations. `setupMs` measures target startup through the first scene. `wallMs` also includes grading and shutdown. The initial model discovery and catalogue reads are outside all three. `headerMs` measures time waiting for response headers, a partial measure of network and model time. Medians and nearest-rank 95th percentiles include failed attempts. Public sites, network latency, concurrent local tests and model choices vary between runs.

## Run it again

Use Windows x64 with English UI labels and a trusted Cylon checkout. Build Desktop with `.\build.ps1 -Test` and prepare the [observer pack](https://github.com/steveseguin/cylon/blob/main/tools/observer_pack/README.md). The runs here used Python 3.12.10, comtypes 1.4.17, Playwright 1.64.1 and Chromium revision 1248. Install Cylon’s dependencies in the Python environment used for the worker. It runs with `-I` and looks first in Cylon’s `artifacts\observer-playwright` for the browser. The installed cases use Character Map, Visual Studio 2022 Community tools, 7-Zip, NSIS and Windows SDK 10.0.26100.0. The exact executable locations are in the linked Cylon fixtures.

From the Desktop checkout, point the following paths at your local builds. Each run requires a new output filename. Append `wpf`, `forms`, `installed` or `public` to run one group.

```powershell
$pack = (Resolve-Path ..\cylon\dist\ArcaneObserver-Trials\ArcaneObserver.exe).Path
$python = (Get-Command python.exe).Source
$worker = (Resolve-Path ..\cylon\benchmarks\desktop_worker.py).Path
.\build\Smoke.exe --control-bench $pack $python $worker build\preflight.jsonl
```

Preflight opens each initial screen, including live public sites. It makes no model calls. Check for 30 ready results. For the paid run, provide a single OpenAI key line by redirected standard input. With a key already in the current process environment, use the following commands.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\luna.jsonl
& $python tests\control_report.py build\luna.jsonl
```

Use the report with multiple JSONL paths to compare complete runs. It rejects partial runs, duplicate IDs and different task lists. Regular Desktop tests use no key or public sites. The published records contain goals, counters, timing and operation statuses. They omit the key, raw replies, captured labels and generated values.

## Scope

Public pages use fresh Chromium profiles and restricted HTTPS requests for HTML and styles. Site scripts, third-party requests, downloads, forms and account access are blocked. Offline websites run their own scripts with external requests disabled. Installed utilities run on separate, private Windows desktops with temporary working files and a fixed set of labels. No desktop screenshots are sent. This suite does not measure signed-in websites, arbitrary app discovery, pixel-only controls, cross-app handoffs, voice input or general unattended operation.

## Two-app checks

These three synthetic workflows are separate from the 30 goals above. Each uses two packaged [Cylon observers](https://github.com/steveseguin/cylon/tree/a36c50bcaaa03b83ea1c1df91a371f603784c32b/tools/observer_pack), disposable windows and a real GPT-6 Luna connection. The harness checks the proposed operations and automatically approves only the expected fixture inputs. It checks the resulting Windows events and final values. Times include planning, test approvals, dispatch and readback. They exclude target startup, the first preview and human review time.

| Workflow | Calls per run | Three runs in ms | Final recheck in ms |
|---|---:|---:|---:|
| Follow Dispatch board in a loopback browser and copy the new heading into Route name in Windows | 1 | 1275, 1460, 1130 | 1643 |
| Select Exhibitors in one Windows app and copy the company name into a second | 1 | 1155, 1062, 1179 | 1315 |
| Use the Apps dialog to transfer a project name and review a painted Show preview button in the second window | 2 | 2452, 2764, 2780 | 2735 |

All 12 completed. During development Luna stalled once on a browser handoff and once after a transfer in the button task. Desktop now lets the planner request a draft from a single new heading, status or plain label as part of a navigation step. The actual text is resolved locally and held for review. The visual fixture uses software rendering because this machine returned a blank offscreen hardware render. Its button still supports UI Automation Invoke. These checks cover three known tasks with short English labels.

With `$pack` set to the full path of the updated `ArcaneObserver.exe`, run the offline tests first. The first includes a return to the original window after a reviewed edit. It also transfers a label from Windows back into Chromium, where the page checks that it received the exact value once. The second changes a label during review and checks that no text is entered.

```powershell
.\build\Smoke.exe --pair $pack
.\build\Smoke.exe --visual $pack
```

These optional live tests send only synthetic tasks and fixture data to OpenAI and incur API charges. Supply a key through redirected standard input.

```powershell
$env:OPENAI_API_KEY | .\build\Smoke.exe --pair-luna $pack
$env:OPENAI_API_KEY | .\build\Smoke.exe --visual-luna $pack
```

## Additional Windows workflows

On December 22, 2026, two installed applications outside the original suite ran on private Windows desktops. The [test worker](https://github.com/steveseguin/cylon/blob/main/benchmarks/desktop_utilities.py) exposes a small allowlist of labels with distractors, accepts only the expected approvals and grades the resulting state with a separate UI Automation reader. These are constrained workflows. They do not measure discovery of arbitrary installed apps.

| Task | Passed | Model calls per run | Elapsed ms in run order |
|---|---:|---:|---|
| Visual Studio User Control Test Container, open the dropdown and choose LakeLandscape | 4/4 | 2 | 10480, 8135, 7425, 8107 |
| Windows SDK TopoEdit, maximize the empty workspace and move one page right | 4/4 | 2 | 4668, 2966, 2697, 3417 |

[All eight attempts](control-runs/utilities.jsonl) used GPT-6 Luna and two separate test approvals each. Times include the calls, dispatch and readback, excluding setup and human review. During development we added bounded retries for full observations interrupted by resizing. The fourth run also removed a duplicate full read immediately after a reviewed Windows action. A diagnostic on the first utility found that Windows UI Automation took about half a second per full snapshot. The timings vary across runs and do not establish a speedup.

The Apps dialog test uses an offscreen WPF fixture and a separate packaged observer. It opens Tools, chooses Preferences, approves Done and verifies the return to the original window. An early private desktop run did not expose the submenu. The ordinary desktop exposed it. An intermittent delay before the modal window appeared required a longer bounded wait.

During development Luna once treated a menu item as an automatic link. Desktop stopped before input and now converts such a proposal to a reviewed click. Four consecutive live rechecks then passed in 4219, 5299, 5581 and 4741 ms. A final check after separating menu access from continuous navigation passed in 5032 ms. Each required three distinct approvals and one model call. An explicit local sequence also passed with zero model calls. The harness approves only the expected reviews. These measurements exclude human interaction time.

Use the [same paths as the main evaluation](#run-it-again) and a current observer pack. The utility bank requires both development tools installed. It is optional and stays separate from the original 30 cases. The last two commands use paid API calls.

```powershell
.\build\Smoke.exe --control-bench $pack $python $worker build\utility-preflight.jsonl utilities
.\build\Smoke.exe --layers $pack
$env:OPENAI_API_KEY | .\build\Smoke.exe --control-bench-luna $pack $python $worker build\utility-live.jsonl utilities
$env:OPENAI_API_KEY | .\build\Smoke.exe --layers-luna $pack
```
