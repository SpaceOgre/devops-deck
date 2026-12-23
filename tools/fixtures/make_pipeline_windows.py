"""Writes the Pipelines page's longer windows for fixtures/default (fixed seed, so it is the same every run).

What it writes (all invented):

- fixtures/default/pipelines/definitions.json: Definitions - List, the project's eleven pipelines (id, name, folder).
- fixtures/default/pipelines/runs-project-{30,90}.json: the project's runs of the last 30 and 90 days, as Builds - List
  answers them (newest queued first, at most 200): the 24 runs of the 7-day answer (runs-project.json, read, never
  written), then older runs of the other pipelines, and the runs of "orders-api Merge queue" (46), a frequent pipeline
  that ran every two hours until it was paused on 7 December, which fills the 200 of either window.
- fixtures/default/pipelines/runs-project-{30,90}-without-46.json: the same windows asked with definitions= every
  pipeline but 46 (the merge queue hidden): the 30-day one holds 126 completed runs (the page's "Show more"), the 90-day
  one is cut at 200.

The manifest lines that answer them are written by hand (see the Pipelines page block in fixtures/default/manifest.json):
the window's minTime is midnight UTC, so with the manifest's "now" (2026-12-14) the 30-day call sends
minTime=2026-11-14T00:00:00Z and the 90-day one minTime=2026-09-15T00:00:00Z.

Run from the repository root: python tools/fixtures/make_pipeline_windows.py
"""

import json
import random
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PIPELINES = ROOT / "fixtures" / "default" / "pipelines"
ORG = "https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101"
NOW = datetime(2026, 12, 14, 9, 30, tzinfo=timezone.utc)
MAX_RUNS = 200
MERGE_QUEUE = 46
PAUSED = datetime(2026, 12, 6, 23, 0, tzinfo=timezone.utc)

DEFINITIONS = [
    (41, "orders-api CI", "\\Services"),
    (42, "billing-web CI", "\\Services"),
    (43, "search-indexer CI", "\\Services"),
    (44, "orders-api PR", "\\Services"),
    (45, "docs-site CI", "\\Docs"),
    (46, "orders-api Merge queue", "\\Services"),
    (50, "web Deploy", "\\Deploy"),
    (51, "orders-api Deploy", "\\Deploy"),
    (52, "web Nightly", "\\Services"),
    (53, "orders-api Redeploy", "\\Deploy"),
    # Deploys search-indexer as it is (the profile's deployments.appDeploys); its runs are in fixtures/default/deployments,
    # none in these windows.
    (54, "search-indexer Deploy", "\\Deploy"),
]
NAMES = {d[0]: (d[1], d[2]) for d in DEFINITIONS}

# How often each pipeline (but the merge queue) ran before the 7-day answer's runs, in hours between runs.
EVERY = {41: 30, 42: 40, 43: 36, 44: 60, 45: 96, 50: 84, 51: 72, 52: 24}


def people():
    """The requesters of the 7-day answer that have a descriptor (their pictures are mapped), and the build service."""
    runs = json.loads((PIPELINES / "runs-project.json").read_text(encoding="utf-8"))["value"]
    seen = {}
    for run in runs:
        seen.setdefault(run["requestedFor"]["displayName"], run["requestedFor"])
    humans = [seen[n] for n in ("Alex Example", "Noor Sample", "Ivo Sample", "Robin Sample")]
    return runs, humans, seen["Sample Project Build Service"]


def stamp(at):
    return at.strftime("%Y-%m-%dT%H:%M:%SZ")


def run(rng, build_id, definition, queued, humans, service):
    name, path = NAMES[definition]
    nightly = definition == 52
    who = service if nightly else rng.choice(humans)
    started = queued + timedelta(minutes=rng.randint(0, 3))
    finished = started + timedelta(minutes=rng.randint(4, 40))
    roll = rng.random()
    result = "succeeded" if roll < 0.86 else "failed" if roll < 0.95 else "canceled"
    branch = "refs/heads/main"
    if definition == 44:
        branch = f"refs/pull/{rng.randint(4700, 4800)}/merge"
    elif definition in (41, 42, 43) and rng.random() < 0.3:
        branch = rng.choice(["refs/heads/develop", "refs/heads/feature/retry-policy", "refs/heads/feature/invoice-pdf"])
    reason = "schedule" if nightly else "pullRequest" if definition == 44 else "manual" if definition in (50, 51) else "individualCI"
    if definition == MERGE_QUEUE:
        reason = "resourceTrigger"
    trigger = {"pr.number": branch.split("/")[2]} if definition == 44 else {}
    return {
        "id": build_id,
        "buildNumber": f"{queued:%Y%m%d}.{rng.randint(1, 9)}",
        "status": "completed",
        "result": result,
        "queueTime": stamp(queued),
        "startTime": stamp(started),
        "finishTime": stamp(finished),
        "sourceBranch": branch,
        "sourceVersion": "%040x" % rng.getrandbits(160),
        "reason": reason,
        "requestedFor": who,
        "requestedBy": who,
        "definition": {"id": definition, "name": name, "path": path},
        "triggerInfo": trigger,
        "_links": {"web": {"href": f"{ORG}/_build/results?buildId={build_id}"}},
    }


def older_runs(rng, humans, service):
    """Every generated run, newest queued first: the other pipelines back to 90 days, the merge queue until it paused."""
    planned = []
    start = NOW - timedelta(days=90)
    end = datetime(2026, 12, 9, 0, 0, tzinfo=timezone.utc)
    for definition, hours in EVERY.items():
        at = end - timedelta(hours=rng.randint(1, hours))
        while at > start:
            planned.append((at, definition))
            at -= timedelta(hours=hours, minutes=rng.randint(-90, 90))
    at = PAUSED
    while at > start:
        planned.append((at, MERGE_QUEUE))
        at -= timedelta(hours=2, minutes=rng.randint(-15, 15))
    planned.sort(key=lambda p: p[0])
    # Ids grow with the queue time and stay below the 7-day answer's (9100 and up).
    runs = [run(rng, 7000 + i, definition, at, humans, service) for i, (at, definition) in enumerate(planned)]
    runs.reverse()
    return runs


def answer(runs):
    runs = runs[:MAX_RUNS]
    return {"count": len(runs), "value": runs}


def write(name, value):
    (PIPELINES / name).write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main():
    rng = random.Random(46)
    recent, humans, service = people()
    older = older_runs(rng, humans, service)
    write("definitions.json", {
        "count": len(DEFINITIONS),
        "value": [{"id": i, "name": n, "path": p} for i, n, p in sorted(DEFINITIONS, key=lambda d: d[1].lower())],
    })
    for days in (30, 90):
        since = datetime(2026, 12, 14, tzinfo=timezone.utc) - timedelta(days=days)
        window = [r for r in older if datetime.strptime(r["queueTime"], "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc) >= since]
        write(f"runs-project-{days}.json", answer(recent + window))
        write(f"runs-project-{days}-without-46.json", answer([r for r in recent + window if r["definition"]["id"] != MERGE_QUEUE]))


if __name__ == "__main__":
    main()
