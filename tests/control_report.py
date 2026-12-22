"""Summarize complete Luna evaluations, keeping failed attempts in the denominator."""

import argparse
from collections import Counter
import json
from math import ceil
from pathlib import Path
from statistics import median


BANKS = {"wpf": 6, "forms": 6, "installed": 8, "public": 10}
WINDOWS = {"wpf": 6, "installed": 8}
EXTRA = {"fresh": 8, "routes": 4, "outcomes": 8, "journeys": 4, "sequences": 2}
GRADED = {"fresh", "outcomes"}


def valid_measurements(r, windows):
    if "timings" not in r:
        # Historical evaluations predate the citation check and per-call counters.
        return (not windows and r["bank"] != "outcomes" and
                not any(k in r for k in ("supported", "clicks", "resumeAll", "evidenceRole", "effort")))
    if (r["resumeAll"] is not (windows or r["bank"] in GRADED) or
            r["claim"] is not bool(r["evidenceRole"]) or len(r["timings"]) > r["calls"] or
            r["claim"] is not bool(r["confirmation"]) or
            r["confirmation"] not in (None, "model", "arrival", "observed", "values")):
        return False
    if r["bank"] in GRADED:
        if type(r["supported"]) is not bool or r["supported"] and (not r["claim"] or r["negative"]):
            return False
        if r["passed"] and r["claim"] and not r["supported"]:
            return False
    elif r["supported"] is not None:
        return False
    for call in r["timings"]:
        if set(call) != {"ms", "input", "output", "reasoning"} or call["ms"] is None:
            return False
        if any(v is not None and (type(v) is not int or v < 0) for v in call.values()):
            return False
    for click in r["clicks"]:
        if (set(click) != {"ms", "outcome", "role"} or type(click["ms"]) is not int or click["ms"] < 0 or
                click["outcome"] not in {"observed", "changed", "unconfirmed", "rejected", "scope"} or
                bool(click["role"]) != (click["outcome"] == "observed")):
            return False
    activations = sum(op in ("activate/dispatched", "activate/unchanged") for op in r["operations"])
    return not r["passed"] or len(r["clicks"]) == activations


def load(path):
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8-sig").splitlines()]
    counts = Counter(row["bank"] for row in rows)
    if (counts not in [BANKS, WINDOWS, *({k: v} for k, v in EXTRA.items())] or
            len({row["id"] for row in rows}) != len(rows)):
        raise ValueError(f"{path} must contain one complete suite with distinct cases")
    efforts = {r.get("effort", "default") for r in rows}
    if len(efforts) != 1 or not efforts <= {"default", "low"}:
        raise ValueError(f"{path} must use one planner reasoning setting")
    for r in rows:
        negative = r.get("negative", False)
        stops = ("stalled", "unconfirmed", "rejected") if negative else ("reviewed", "evidence")
        if (r["model"] != "gpt-6-luna" or not 0 <= r["calls"] <= 8
                or type(negative) is not bool or negative and r["bank"] not in GRADED
                or not valid_measurements(r, counts == WINDOWS or r["bank"] == "sequences")
                or not 0 <= r["matched"] <= r["total"]
                or not 0 <= r["agentMs"] <= r["wallMs"]
                or r["reached"] and (r["wrong"] or not r["total"] or r["matched"] != r["total"])
                or r["passed"] and (not r["reached"] or r["held"]
                                    or r["stop"] not in stops or r["claim"] != (r["stop"] == "evidence")
                                    or (r["bank"] in EXTRA or counts == WINDOWS) and r["stop"] == "reviewed"
                                    or any(op.endswith("/unknown") for op in r["operations"]))):
            raise ValueError(f'Invalid trial in {path} for {r["id"]}')
    return rows


def show(bank, rows):
    times = sorted(r["agentMs"] for r in rows)
    n = len(rows)

    def count(name):
        return sum(r[name] for r in rows)

    unsupported = sum(r["claim"] and (not r["reached"] or r.get("negative", False) or
                                      r.get("supported") is False) for r in rows)
    print(f'{bank:10} {count("passed"):2}/{n:<2} {count("reached"):6} {count("wrong"):5} '
          f'{count("held"):4} {count("claim"):5} {unsupported:11} '
          f'{count("calls"):5} {median(times):8.1f} {times[ceil(.95*n)-1]:6} {count("wallMs"):8}')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runs", type=Path, nargs="+")
    args = parser.parse_args()
    catalogue = None
    for path in args.runs:
        rows = load(path)
        goals = {(r["bank"], r["id"], r["goal"], r.get("negative", False)) for r in rows}
        if catalogue is not None and catalogue != goals:
            raise ValueError("Runs have different task lists")
        catalogue = goals
        print(path)
        print("Bank       Pass  Target Wrong Held Claim Unsupported Calls MedianMs  P95Ms   WallMs")
        for bank in dict.fromkeys(r["bank"] for r in rows):
            show(bank, [r for r in rows if r["bank"] == bank])
        if len({r["bank"] for r in rows}) > 1:
            show("All", rows)
        if all("timings" in r for r in rows):
            print(f'  Reasoning effort {rows[0].get("effort", "default")}')
            calls = [c for r in rows for c in r["timings"]]
            clicks = [c for r in rows for c in r["clicks"]]
            times = sum(c["ms"] for c in calls)
            print(f'  Model {times} ms across {len(calls)} timed replies of {sum(r["calls"] for r in rows)} calls, '
                  f'agent {sum(r["agentMs"] for r in rows)} ms')
            print(f'  Click checks {sum(c["ms"] for c in clicks)} ms {dict(Counter(c["outcome"] for c in clicks))}')
            for k in ("input", "output", "reasoning"):
                values = [c[k] for c in calls if c[k] is not None]
                if values:
                    print(f'  {k} tokens {sum(values)} across {len(values)} replies')
        for r in rows:
            if not r["passed"]:
                print(f'  {r["id"]}  {r["stop"]}  {r["matched"]}/{r["total"]} checks')


if __name__ == "__main__":
    main()
