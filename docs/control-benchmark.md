# Desktop control with GPT-6 Luna

Arcane Desktop and Cylon ran the same 30 goals on Windows on December 21, 2026. The requests were new for this evaluation. The existing Cylon fixtures and some utility workflows were familiar. After the baseline, these tasks became a development set. The results describe this machine, this model endpoint and these tasks.

## Results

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
