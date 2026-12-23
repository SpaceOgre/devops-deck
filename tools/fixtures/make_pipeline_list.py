"""Writes the Pipelines view's answers for fixtures/default (no randomness, so it is the same every run).

What it writes (all invented, derived from the fixtures' own runs), under fixtures/default/pipelines/list/:

- definitions-latest.json: Definitions - List with includeLatestBuilds=true: every pipeline of definitions.json with its
  folder, its queue status (docs-site CI, 45, disabled; web Nightly, 52, paused; the others enabled, as Run new's
  Definitions - Get answers say) and its latest run and latest completed run, taken from runs-project.json,
  runs-project-30.json and the deploy runs the Deployments fixtures hold (the newest queued first).
- runs-{id}.json: Builds - List of one pipeline's newest twelve runs (definitions={id}&$top=12), read when the pipeline
  is selected; an empty list for a pipeline without runs.

The manifest lines that answer them are written by hand (the Pipelines view block in fixtures/default/manifest.json).
Files are written with LF line endings; a checkout may turn them to CRLF, and nothing reads them by line.

Run from the repository root: python tools/fixtures/make_pipeline_list.py
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PIPELINES = ROOT / "fixtures" / "default" / "pipelines"
OUT = PIPELINES / "list"
QUEUE_STATUS = {45: "disabled", 52: "paused"}
RECENT = 12


def read(name):
    with open(PIPELINES / name, encoding="utf-8") as f:
        return json.load(f)


def write(name, value):
    OUT.mkdir(parents=True, exist_ok=True)
    with open(OUT / name, "w", encoding="utf-8", newline="\n") as f:
        json.dump(value, f, indent=2, ensure_ascii=False)
        f.write("\n")


def main():
    definitions = read("definitions.json")["value"]
    runs = {}
    sources = [PIPELINES / n for n in ("runs-project.json", "runs-project-30.json", "runs-web-deploy.json", "runs-orders-deploy.json")]
    sources += sorted((ROOT / "fixtures" / "default" / "deployments").glob("runs-*.json"))
    for path in sources:
        with open(path, encoding="utf-8") as f:
            for run in json.load(f)["value"]:
                runs.setdefault(run["id"], run)
    newest_first = sorted(runs.values(), key=lambda r: (r["queueTime"], r["id"]), reverse=True)

    value = []
    for definition in definitions:
        own = [r for r in newest_first if r["definition"]["id"] == definition["id"]]
        completed = [r for r in own if r["status"] == "completed"]
        entry = {
            "id": definition["id"],
            "name": definition["name"],
            "path": definition["path"],
            "queueStatus": QUEUE_STATUS.get(definition["id"], "enabled"),
            "type": "build",
        }
        if own:
            entry["latestBuild"] = own[0]
        if completed:
            entry["latestCompletedBuild"] = completed[0]
        value.append(entry)
        write(f"runs-{definition['id']}.json", {"count": min(len(own), RECENT), "value": own[:RECENT]})

    write("definitions-latest.json", {"count": len(value), "value": value})


if __name__ == "__main__":
    main()
