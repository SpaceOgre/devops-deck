"""Writes the invented answers for the diff of two of pull request !4821's commits (fixtures/default).

Commits - Get (`…/commits/{id}?changeCount=1000`) answers each commit with its parents and changes, shaped like
Microsoft's documented samples: each change's item has its path and object type but no blob id, so the app reads each
side by path at a commit (Items - Get), the new side at the commit and the old side at its first parent. The file
contents are the ones tools/fixtures/make_diff_4821.py writes (the manifest maps each read to one of them).

- 86f7e437 "Keep one retry budget per tenant": an edited, an added, a deleted and a renamed file, a binary image and a
  folder entry (dropped).
- e9d71f5e "Merge branch 'main' into feature/export-retry": a merge commit with two parents; its changes are against the
  first parent (the feature branch, 84a51684): two files that came from main.

Everything here is invented. Run from the repository root:  python tools/fixtures/make_commits_4821.py
"""

import json
from pathlib import Path

OUT = Path("fixtures/default/pullrequests")
REPOSITORY = "5a3c1e00-0000-4000-8000-000000000501"
BASE = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/git/repositories/" + REPOSITORY

PLAIN = "86f7e437faa5a7fce15d1ddcb9eaeaea377667b8"
MERGE = "e9d71f5ee7c92d6dc9e92ffdad17b8bd49418f98"
FIRST = "84a516841ba77a5b4648de2cd0dfcb30ea46dbb4"
MAIN_TIP = "d000000000000000000000000000000000004821"

ALEX = {"name": "Alex Example", "email": "alex.example@example.test"}


def item(path: str, folder: bool = False) -> dict:
    entry = {"gitObjectType": "tree" if folder else "blob", "path": path, "url": f"{BASE}/items{path}?versionType=Commit"}
    if folder:
        entry["isFolder"] = True
    return entry


def change(path: str, kind: str, folder: bool = False, original: str | None = None) -> dict:
    entry = {"item": item(path, folder), "changeType": kind}
    if original is not None:
        entry["originalPath"] = original
    return entry


def commit(commit_id: str, date: str, comment: str, parents: list[str], changes: list[dict]) -> dict:
    counts: dict[str, int] = {}
    for c in changes:
        key = c["changeType"].split(",")[0].strip().capitalize()
        counts[key] = counts.get(key, 0) + 1
    return {
        "parents": parents,
        "treeId": "7" + commit_id[1:],
        "commitId": commit_id,
        "author": {**ALEX, "date": date},
        "committer": {**ALEX, "date": date},
        "comment": comment,
        "commentTruncated": False,
        "changeCounts": counts,
        "changes": changes,
        "url": f"{BASE}/commits/{commit_id}",
        "remoteUrl": f"https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/commit/{commit_id}",
    }


def write(name: str, data: dict) -> None:
    (OUT / name).write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def main() -> None:
    write("commit-86f7e437.json", commit(
        PLAIN,
        "2026-12-14T09:05:00Z",
        "Keep one retry budget per tenant\n\nThe budget was shared by every export job.",
        [MERGE],
        [
            change("/src/Export", "edit", folder=True),
            change("/src/Export/RetryBudget.cs", "edit"),
            change("/src/Export/TenantBudget.cs", "add"),
            change("/src/Export/RetryPolicy.cs", "delete"),
            change("/src/Export/Options/ExportRetryOptions.cs", "edit, rename", original="/src/Export/RetryOptions.cs"),
            change("/docs/images/retry-budget-states.png", "add"),
        ]))
    write("commit-e9d71f5e.json", commit(
        MERGE,
        "2026-12-13T16:25:00Z",
        "Merge branch 'main' into feature/export-retry",
        [FIRST, MAIN_TIP],
        [
            change("/deploy/export-worker.yaml", "edit"),
            change("/web/src/export/retryBudget.ts", "edit"),
        ]))


if __name__ == "__main__":
    main()
