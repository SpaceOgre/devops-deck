"""Writes fixtures/runs-on-their-way: the default set with unfinished runs that the app did not start.

A run that is not finished lists every stage it has not reached as pending. What it is known to deploy is told by its
parameters alone, so the set has, beside the default set's runs on their way:

    9181  orders-api Deploy as the CI build of a branch, building: it goes nowhere
    9182  the same for a pull request: it goes nowhere
    9183  Docs of v2.7.1, just queued, its timeline still empty: queued for orders-api docs on Test
    9184  Hotfix of v2.6.8, just queued, where two modes fit it: queued for Demo, and it may go to Prod

The second mode (Hotfix to Demo) is added to the default set's profile. The files are the same on every run. Run from the
repository root:

    python tools/fixtures/make_runs_on_their_way.py
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFAULT = ROOT / "fixtures" / "default"
OUT = ROOT / "fixtures" / "runs-on-their-way"
BUILDS = "Sample Project/_apis/build/builds"
UNFINISHED = "definitions=50,51,53,54&statusFilter=notStarted,inProgress&queryOrder=queueTimeDescending&$top=50"
STAGES = [("Build", "build"), ("Deploy to Test", "deploy_test"), ("Deploy to Prod", "deploy_prod"), ("Deploy to Demo", "deploy_demo")]


def read(path: Path):
    """A fixture file, without its comment lines."""
    lines = path.read_text(encoding="utf-8").splitlines()
    return json.loads("\n".join(line for line in lines if not line.lstrip().startswith("//")))


def write(name: str, value) -> None:
    path = OUT / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def run(like: dict, number: int, queued: str, branch: str, reason: str, parameters: dict | None, started: bool) -> dict:
    made = {k: v for k, v in like.items() if k not in ("triggerInfo", "templateParameters", "startTime")}
    made |= {
        "id": number,
        "buildNumber": f"20261214.{number - 9170}",
        "status": "inProgress" if started else "notStarted",
        "queueTime": queued,
        "sourceBranch": branch,
        "sourceVersion": f"{number:040x}",
        "reason": reason,
        "tags": [],
        "lastChangedDate": queued,
        "_links": {"web": {"href": like["_links"]["web"]["href"].replace(str(like["id"]), str(number))}},
    }
    if started:
        made["startTime"] = queued
    if parameters:
        made["templateParameters"] = parameters
    return made


def building(number: int, started: str) -> dict:
    """The timeline of a run whose first stage runs: Azure DevOps lists the others as pending."""
    return {
        "id": f"5a3c1e00-0000-4000-8000-0000000e{number}",
        "changeId": 2,
        "records": [
            {
                "id": f"5a3c1e00-0000-4000-8000-00d9{number - 9000:03d}{order:05d}",
                "parentId": None,
                "type": "Stage",
                "name": name,
                "identifier": identifier,
                "order": order,
                "state": "inProgress" if order == 1 else "pending",
                "result": None,
                "startTime": started if order == 1 else None,
                "finishTime": None,
                "attempt": 1,
                "errorCount": 0,
                "issues": [],
            }
            for order, (name, identifier) in enumerate(STAGES, 1)
        ],
    }


def main() -> None:
    runs = read(DEFAULT / "deployments" / "runs-unfinished.json")["value"]
    like = next(r for r in runs if r["id"] == 9131)
    docs = {"environment": "Docs", "deployApi": "false", "deployWeb": "false", "includeDocs": "true"}
    hotfix = {"environment": "Hotfix", "deployApi": "true", "deployWeb": "true", "includeDocs": "false"}
    made = [
        run(like, 9184, "2026-12-14T09:28:00Z", "refs/tags/v2.6.8", "manual", hotfix, False),
        run(like, 9183, "2026-12-14T09:27:00Z", "refs/tags/v2.7.1", "manual", docs, False),
        run(like, 9182, "2026-12-14T09:25:00Z", "refs/pull/4821/merge", "pullRequest", None, True),
        run(like, 9181, "2026-12-14T09:20:00Z", "refs/heads/feature/export-retry", "individualCI", None, True),
    ]
    write("runs-unfinished.json", {"count": len(made) + len(runs), "value": made + runs})
    responses = [{"path": BUILDS, "query": UNFINISHED, "file": "runs-unfinished.json"}]
    for each in made:
        number = each["id"]
        is_building = each["status"] == "inProgress"
        write(f"timeline-{number}.json", building(number, each["queueTime"]) if is_building else {"id": f"5a3c1e00-0000-4000-8000-0000000e{number}", "changeId": 0, "records": []})
        responses.append({"path": BUILDS, "query": f"buildIds={number}", "file": "runs-unfinished.json"})
        responses.append({"path": f"{BUILDS}/{number}/timeline", "file": f"timeline-{number}.json"})

    connection = read(DEFAULT / "manifest.json")["connection"]
    connection.pop("profileFile")
    modes = connection["deployments"]["deploy"]["modes"]
    modes.append({"name": "Hotfix to Demo", "ref": "tag", "parameters": {"environment": "Hotfix"}, "environments": ["Demo"]})
    write("manifest.json", {"basedOn": "../default", "connection": connection, "responses": responses})


if __name__ == "__main__":
    main()
