"""Writes Run new's answers for fixtures/default (no randomness, so it is the same every run).

What it writes (all invented), under fixtures/default/pipelines/runnew/:

- definition-{id}.json: Definitions - Get for each pipeline Run new may queue (every pipeline but the profile's deploy
  pipelines 50, 51, 53 and 54): its queue status, its repository's default branch and its variables. orders-api CI (41)
  has two variables settable at queue time, one that is not and a secret one (never shown or sent); search-indexer CI
  (43) runs from develop; docs-site CI (45) is disabled; web Nightly (52) is paused.
- preview-{id}.json: the dry run's answer (Runs - Run Pipeline with "previewRun": true): a final YAML, no run.
- preview-refused.json: the dry run refused for a branch that does not exist (an invented message in Azure DevOps's form).
- run-started-{id}.json: the queued run (ids 9170 to 9175), as Runs - Run Pipeline answers it.
- runs-{run}.json and timeline-{run}.json: that run by id (queued, not started yet) and its empty timeline, read when the
  new run opens beside.

The manifest lines that answer them are written by hand (the Run new block in fixtures/default/manifest.json).

Run from the repository root: python tools/fixtures/make_run_new.py
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "fixtures" / "default" / "pipelines" / "runnew"
ORG = "https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101"
ME = {
    "id": "5a3c1e00-0000-4000-8000-000000000001",
    "descriptor": "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAx",
    "displayName": "Alex Example",
    "uniqueName": "alex.example@example.test",
}


def variable(value, override=True, secret=False):
    entry = {"allowOverride": override, "isSecret": secret}
    if not secret:
        entry["value"] = value
    return entry


# id: (name, folder, repository, default branch, queue status, variables, the run Run new queues and its branch)
PIPELINES = {
    41: ("orders-api CI", "\\Services", "orders-api", "refs/heads/main", "enabled", {
        "buildConfiguration": variable("Release"),
        "runIntegrationTests": variable("false"),
        "packageFeed": variable("sample-feed", override=False),
        "signingKey": variable(None, secret=True),
    }, 9170),
    42: ("billing-web CI", "\\Services", "billing-web", "refs/heads/main", "enabled", {}, 9171),
    43: ("search-indexer CI", "\\Services", "search-indexer", "refs/heads/develop", "enabled", {
        "indexName": variable("synonyms-test"),
    }, 9172),
    44: ("orders-api PR", "\\Services", "orders-api", "refs/heads/main", "enabled", {}, 9173),
    45: ("docs-site CI", "\\Docs", "docs-site", "refs/heads/main", "disabled", {}, None),
    46: ("orders-api Merge queue", "\\Services", "orders-api", "refs/heads/main", "enabled", {}, 9174),
    52: ("web Nightly", "\\Web", "web", "refs/heads/main", "paused", {
        "fullCrawl": variable("false"),
    }, 9175),
}


def write(name, value):
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / name).write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def main():
    for pipeline, (name, folder, repository, default, status, variables, run) in PIPELINES.items():
        write(f"definition-{pipeline}.json", {
            "id": pipeline,
            "name": name,
            "path": folder,
            "revision": 3,
            "queueStatus": status,
            "repository": {"name": repository, "type": "TfsGit", "defaultBranch": default},
            "variables": variables,
        })
        reference = {"id": pipeline, "name": name, "folder": folder, "revision": 3}
        write(f"preview-{pipeline}.json", {
            "pipeline": reference,
            "state": "unknown",
            "id": -1,
            "name": None,
            "finalYaml": "trigger:\n- main\nstages:\n- stage: build\n  jobs:\n  - job: build\n",
        })
        if run is None:
            continue

        write(f"run-started-{pipeline}.json", {
            "_links": {"web": {"href": f"{ORG}/_build/results?buildId={run}"}},
            "pipeline": reference,
            "state": "inProgress",
            "createdDate": "2026-12-14T09:31:00Z",
            "id": run,
            "name": "20261214.9",
        })
        write(f"runs-{run}.json", {"count": 1, "value": [{
            "id": run,
            "buildNumber": "20261214.9",
            "status": "notStarted",
            "queueTime": "2026-12-14T09:31:00Z",
            "sourceBranch": default,
            "sourceVersion": "f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0",
            "reason": "manual",
            "requestedFor": ME,
            "requestedBy": ME,
            "definition": {"id": pipeline, "name": name, "path": folder},
            "_links": {"web": {"href": f"{ORG}/_build/results?buildId={run}"}},
        }]})
        write(f"timeline-{run}.json", {"id": f"5a3c1e00-0000-4000-8000-0000000f{run}", "changeId": 1, "records": []})

    write("preview-refused.json", {
        "$id": "1",
        "innerException": None,
        "message": "Unable to resolve the reference 'refs/heads/does-not-exist' to a specific version. Verify the reference exists in the source repository.",
        "typeName": "Microsoft.Azure.Pipelines.WebApi.PipelineValidationException, Microsoft.Azure.Pipelines.WebApi",
        "typeKey": "PipelineValidationException",
        "errorCode": 0,
        "eventId": 3000,
    })


if __name__ == "__main__":
    main()
