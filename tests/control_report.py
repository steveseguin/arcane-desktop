"""Summarize complete Luna evaluations, keeping failed attempts in the denominator."""

import argparse
from collections import Counter
import json
from math import ceil
from pathlib import Path
from statistics import median


BANKS = {"wpf": 6, "forms": 6, "installed": 8, "public": 10}
EXTRA = {"fresh": 8, "routes": 4}


def load(path):
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8-sig").splitlines()]
    counts = Counter(row["bank"] for row in rows)
    if (counts not in [BANKS, *({k: v} for k, v in EXTRA.items())] or
            len({row["id"] for row in rows}) != len(rows)):
        raise ValueError(f"{path} must contain one complete suite with distinct cases")
    for r in rows:
        negative = r.get("negative", False)
        stops = ("stalled", "unconfirmed", "rejected") if negative else ("reviewed", "evidence")
        if (r["model"] != "gpt-6-luna" or not 0 <= r["calls"] <= 8
                or type(negative) is not bool or negative and r["bank"] != "fresh"
                or not 0 <= r["matched"] <= r["total"]
                or not 0 <= r["agentMs"] <= r["wallMs"]
                or r["reached"] and (r["wrong"] or not r["total"] or r["matched"] != r["total"])
                or r["passed"] and (not r["reached"] or r["held"]
                                    or r["stop"] not in stops or r["claim"] != (r["stop"] == "evidence")
                                    or r["bank"] in EXTRA and r["stop"] == "reviewed"
                                    or any(op.endswith("/unknown") for op in r["operations"]))):
            raise ValueError(f'Invalid trial in {path} for {r["id"]}')
    return rows


def show(bank, rows):
    times = sorted(r["agentMs"] for r in rows)
    n = len(rows)

    def count(name):
        return sum(r[name] for r in rows)

    print(f'{bank:10} {count("passed"):2}/{n:<2} {count("reached"):6} {count("wrong"):5} '
          f'{count("held"):4} {sum(r["claim"] and (not r["reached"] or r.get("negative", False)) for r in rows):10} '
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
        print("Bank       Pass  Target Wrong Held FalseClaim Calls MedianMs  P95Ms   WallMs")
        for bank in dict.fromkeys(r["bank"] for r in rows):
            show(bank, [r for r in rows if r["bank"] == bank])
        if len(rows) == sum(BANKS.values()):
            show("All", rows)
        for r in rows:
            if not r["passed"]:
                print(f'  {r["id"]}  {r["stop"]}  {r["matched"]}/{r["total"]} checks')


if __name__ == "__main__":
    main()
