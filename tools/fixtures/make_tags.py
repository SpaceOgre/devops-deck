"""Writes what creating a tag reads and sends in fixtures/default (no randomness, so it is the same every run).

What it writes (all invented), under fixtures/default/tags/:

- branches.json: the branches of orders-api with their tips, the same as deployments/branches/ has.
- commits-{branch}.json: a page of each branch's commits, newest first. main's newest was built and passed; release/2.8's
  newest did not build; release/2.7's has no run at all.
- commit-{id}.json: a commit read by its id (one that is on main and one that is only on a feature branch).
- common-{id}.json: Diffs - Get between a commit and its branch's tip: the commit both have.
- runs-{branch}.json: the branch's runs; runs-v2.8.0.json: what the tag v2.8.0 started (the CI and the deploy pipeline).
- docs-*.json: docs-site for a tag that is no version: its commits (one is pull request 4760's merge commit), its tags and what
  the newest started. definition-53.json: a pipeline the profile deploys tags with, which builds orders-api.
- created.json, created-annotated.json: the answers to the two writes; there-{name}.json: the tag read back.

A tag that is created is not in later lists: an answer does not change with what was sent. It also writes the manifest lines
that answer with them, between the two "make_tags.py" comments of fixtures/default/manifest.json.

Run from the repository root: python tools/fixtures/make_tags.py
"""

import hashlib
import json
from pathlib import Path

DEFAULT = Path(__file__).resolve().parents[2] / "fixtures" / "default"
OUT = DEFAULT / "tags"
REPO = "Sample Project/_apis/git/repositories/orders-api"
REPO_ID = "5a3c1e00-0000-4000-8000-000000000501"
DOCS = "Sample Project/_apis/git/repositories/docs-site"
DOCS_ID = "5a3c1e00-0000-4000-8000-000000000504"
BUILDS = "https://dev.azure.com/fabrikam-sample/5a3c1e00-0000-4000-8000-000000000101/_build/results?buildId="
V280 = "10a94bb0429eaa3c54b3c4f9e15a7d5f8e761cab"
FEATURE_TIP = "b28c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e"


def sha(text):
    return hashlib.sha1(text.encode()).hexdigest()


# Newest first: (title, author, when, id or None for one made from the title).
MAIN = [
    ("Round order totals per line", "Noor Sample", "2026-12-14T07:40:00Z", "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2"),
    ("Try another cache for the price list", "Alex Example", "2026-12-14T07:20:00Z", None),
    ("Say which filter hides an order", "Ivo Sample", "2026-12-14T07:05:00Z", None),
    ("Keep the sort order after a refresh", "Robin Sample", "2026-12-14T06:58:00Z", None),
    ("Read the customer once per request", "Noor Sample", "2026-12-14T06:51:00Z", None),
    ("Export: one column per currency", "Alex Example", "2026-12-14T06:44:00Z", None),
    ("Remove the old totals endpoint", "Ivo Sample", "2026-12-14T06:37:00Z", None),
    ("Test the rounding of negative rows", "Noor Sample", "2026-12-14T06:30:00Z", None),
    ("Log a refused payment with its reason code", "Robin Sample", "2026-12-14T06:23:00Z", None),
    ("Start the next version", "Robin Sample", "2026-12-14T06:16:00Z", None),
    ("Bump the version to 2.8.0", "Robin Sample", "2026-12-14T06:00:00Z", V280),
    ("Show the customer reference column in the order list", "Noor Sample", "2026-12-11T16:00:00Z", None),
]
RELEASE_28 = [
    ("Hotfix: do not round a paid order again", "Robin Sample", "2026-12-14T09:02:00Z", "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3"),
    ("Hotfix: keep the discount of a copied order", "Noor Sample", "2026-12-14T08:20:00Z", None),
    ("Bump the version to 2.8.0", "Robin Sample", "2026-12-14T06:00:00Z", V280),
]
RELEASE_27 = [
    ("Bump the version to 2.6.8", "Ivo Sample", "2026-12-11T16:00:00Z", "6c08f6c7a9b0d1e2435e6f708192a3b4c5d60f68"),
    ("Bump the version to 2.7.1", "Alex Example", "2026-12-09T06:40:00Z", "1dcb83f2ebf518fc395954be9cadf2aa2092c221"),
]
FEATURE = [("Notes on an order: the first version", "Alex Example", "2026-12-13T14:00:00Z", FEATURE_TIP)]

# docs-site: its tip is the one code/docs-site/refs.json has.
DOCS_MERGE = ("Merged PR 4760: Move the deployment guide under docs/operations", "Ivo Sample", "2026-12-03T14:40:00Z", None)
DOCS_MAIN = [
    ("Say where the operations guide went", "Noor Sample", "2026-12-10T09:12:00Z", "f489b601ea798eb27f2211102404de3e68641af1"),
    DOCS_MERGE,
    ("Start page: link the release notes", "Alex Example", "2026-11-27T08:05:00Z", None),
]
# orders-api: the commit run 9124 built, older than the page that is read.
RUN_9124 = ("Index orders by customer", "Alex Example", "2026-12-10T12:00:00Z", "6d7e8f9a0b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e")


def commit(entry):
    title, author, when, commit_id = entry
    who = {"name": author, "email": f"{author.split()[0].lower()}@example.test", "date": when}
    return {"commitId": commit_id or sha(title), "comment": title, "author": who, "committer": who}


def run(run_id, pipeline, name, ref, commit_id, result, finished, reason="individualCI", parameters=None):
    answer = {
        "id": run_id,
        "buildNumber": f"20261214.{run_id % 100}",
        "status": "completed" if result else "inProgress",
        "queueTime": finished,
        "startTime": finished,
        "sourceBranch": ref,
        "sourceVersion": commit_id,
        "reason": reason,
        "definition": {"id": pipeline, "name": name, "path": "\\Services"},
        "triggerInfo": {},
        "_links": {"web": {"href": f"{BUILDS}{run_id}"}},
    }
    if result:
        answer |= {"result": result, "finishTime": finished}
    if parameters:
        answer["templateParameters"] = parameters
    return answer


def listed(values):
    return {"count": len(values), "value": values}


def main():
    OUT.mkdir(exist_ok=True)
    lines = []

    def write(name, content):
        (OUT / name).write_text(json.dumps(content, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")

    def answer(path, file, query=None, method=None, body=None):
        entry = {}
        if method:
            entry["method"] = method
        entry["path"] = path
        if query:
            entry["query"] = query
        if body:
            entry["body"] = body
        entry["file"] = f"tags/{file}" if "/" not in file else file
        lines.append(f"    {{ {json.dumps(entry, ensure_ascii=False)[1:-1]} }},")

    branches = {"main": MAIN, "release/2.8": RELEASE_28, "release/2.7": RELEASE_27, "feature/order-notes": FEATURE}
    write("branches.json", listed([{"name": f"refs/heads/{name}", "objectId": commit(rows[0])["commitId"]} for name, rows in sorted(branches.items())]))
    answer(f"{REPO}/refs", "branches.json", "filter=heads/")
    commons = set()
    for name, rows in branches.items():
        file = name.replace("/", "-")
        commits = [commit(row) for row in rows]
        tip = commits[0]["commitId"]
        write(f"branch-{file}.json", listed([{"name": f"refs/heads/{name}", "objectId": tip}]))
        answer(f"{REPO}/refs", f"branch-{file}.json", f"filter=heads/{name}")
        write(f"commits-{file}.json", listed(commits))
        answer(f"{REPO}/commits", f"commits-{file}.json", f"searchCriteria.itemVersion.version={tip}")
        for older in commits[1:]:
            base = older["commitId"]
            if base not in commons:
                write(f"common-{base[:8]}.json", {"commonCommit": base, "changes": []})
                commons.add(base)
            answer(f"{REPO}/diffs/commits", f"common-{base[:8]}.json", f"baseVersion={base}&targetVersion={tip}")

    main_tip = commit(MAIN[0])["commitId"]
    tried = commit(MAIN[1])["commitId"]
    release_tip = commit(RELEASE_28[0])["commitId"]

    # Pasted ids: an older commit of main, short and whole, and one of a feature branch, which is not on main.
    old = commit(("Say when an import started", "Ivo Sample", "2026-11-02T10:00:00Z", None))
    write("commit-old.json", old)
    write("commit-feature.json", commit(FEATURE[0]))
    for form in (old["commitId"][:8], old["commitId"]):
        answer(f"{REPO}/commits/{form}", "commit-old.json")
    for form in (FEATURE_TIP[:8], FEATURE_TIP):
        answer(f"{REPO}/commits/{form}", "commit-feature.json")
    write("common-old.json", {"commonCommit": old["commitId"], "changes": []})
    answer(f"{REPO}/diffs/commits", "common-old.json", f"baseVersion={old['commitId']}&targetVersion={main_tip}")
    write("common-feature.json", {"commonCommit": old["commitId"], "changes": []})
    answer(f"{REPO}/diffs/commits", "common-feature.json", f"baseVersion={FEATURE_TIP}&targetVersion={main_tip}")

    # The commit of v2.7.1, a tag without a message: its date says how old the tag can be at most.
    patch = commit(RELEASE_27[1])
    write("commit-v2.7.1.json", patch)
    answer(f"{REPO}/commits/{patch['commitId']}", "commit-v2.7.1.json")

    built = commit(RUN_9124)
    write("commit-9124.json", built)
    answer(f"{REPO}/commits/{built['commitId']}", "commit-9124.json")
    write("common-9124.json", {"commonCommit": built["commitId"], "changes": []})
    answer(f"{REPO}/diffs/commits", "common-9124.json", f"baseVersion={built['commitId']}&targetVersion={main_tip}")

    ci = (41, "orders-api CI")
    builds = f"repositoryId={REPO_ID}&repositoryType=TfsGit&branchName="
    write("runs-main.json", listed([
        run(9181, *ci, "refs/heads/main", main_tip, "succeeded", "2026-12-14T07:52:00Z"),
        run(9180, *ci, "refs/heads/main", tried, "failed", "2026-12-14T07:31:00Z"),
        *(run(9179 - i, *ci, "refs/heads/main", commit(row)["commitId"], "succeeded", row[2].replace(":00Z", ":45Z")) for i, row in enumerate(MAIN[2:])),
    ]))
    write("runs-release-2.8.json", listed([
        run(9183, *ci, "refs/heads/release/2.8", release_tip, "failed", "2026-12-14T09:14:00Z"),
        run(9182, *ci, "refs/heads/release/2.8", commit(RELEASE_28[1])["commitId"], "succeeded", "2026-12-14T08:32:00Z"),
    ]))
    write("runs-none.json", listed([]))
    write("runs-v2.8.0.json", listed([
        run(9131, 51, "orders-api Deploy", "refs/tags/v2.8.0", V280, None, "2026-12-14T06:12:00Z"),
        run(9129, *ci, "refs/tags/v2.8.0", V280, "succeeded", "2026-12-14T06:22:00Z"),
    ]))
    answer("Sample Project/_apis/build/builds", "runs-none.json", f"repositoryId={REPO_ID}&repositoryType=TfsGit&queryOrder=queueTimeDescending&$top=200")
    for ref, file in (("heads/main", "main"), ("heads/release/2.8", "release-2.8"), ("tags/v2.8.0", "v2.8.0")):
        answer("Sample Project/_apis/build/builds", f"runs-{file}.json", f"{builds}refs/{ref}&queryOrder=queueTimeDescending&$top=200")

    # The writes, and the tag read back: with a message for a version (the dialog starts with one).
    write("created.json", listed([{"name": "refs/tags/new", "oldObjectId": "0" * 40, "newObjectId": main_tip, "success": True, "updateStatus": "succeeded"}]))
    answer(f"{REPO}/refs", "created.json", method="POST")
    write("created-annotated.json", {"name": "new", "objectId": sha("tag"), "taggedObject": {"objectId": main_tip, "objectType": "commit"}, "message": "Version"})
    answer(f"{REPO}/annotatedtags", "created-annotated.json", method="POST")
    answer(f"{REPO}/refs", "releases/tags.json", "filter=tags/&peelTags=true")
    for name, tip in (("v2.9.0", main_tip), ("v3.0.0", main_tip), ("v2.8.1", release_tip), ("v2.7.2", commit(RELEASE_27[0])["commitId"])):
        write(f"there-{name}.json", listed([{"name": f"refs/tags/{name}", "objectId": sha(name), "peeledObjectId": tip}]))
        answer(f"{REPO}/refs", f"there-{name}.json", f"filter=tags/{name}&peelTags=true")

    # docs-site: a tag that is no version, in a repository that no deploy pipeline builds.
    docs = [commit(row) for row in DOCS_MAIN]
    docs_tip, merged, before = (c["commitId"] for c in docs)
    write("docs-branch-main.json", listed([{"name": "refs/heads/main", "objectId": docs_tip}]))
    answer(f"{DOCS}/refs", "docs-branch-main.json", "filter=heads/")
    answer(f"{DOCS}/refs", "docs-branch-main.json", "filter=heads/main")
    write("docs-commits-main.json", listed(docs))
    answer(f"{DOCS}/commits", "docs-commits-main.json", f"searchCriteria.itemVersion.version={docs_tip}")
    for older in (merged, before):
        write(f"common-{older[:8]}.json", {"commonCommit": older, "changes": []})
        answer(f"{DOCS}/diffs/commits", f"common-{older[:8]}.json", f"baseVersion={older}&targetVersion={docs_tip}")
    docs_ci = (45, "docs-site CI")
    docs_builds = f"repositoryId={DOCS_ID}&repositoryType=TfsGit&"
    answer("Sample Project/_apis/build/builds", "runs-none.json", f"{docs_builds}queryOrder=queueTimeDescending&$top=200")
    write("docs-runs-main.json", listed([
        run(9186, *docs_ci, "refs/heads/main", docs_tip, "succeeded", "2026-12-10T09:16:00Z"),
        run(9185, *docs_ci, "refs/heads/main", merged, "succeeded", "2026-12-03T14:45:00Z"),
        run(9184, *docs_ci, "refs/heads/main", before, "succeeded", "2026-11-27T08:09:00Z"),
    ]))
    write("docs-runs-tag.json", listed([run(9187, *docs_ci, "refs/tags/docs-2026.11", before, "succeeded", "2026-11-28T10:04:00Z")]))
    for ref, file in (("heads/main", "main"), ("tags/docs-2026.11", "tag")):
        answer("Sample Project/_apis/build/builds", f"docs-runs-{file}.json", f"{docs_builds}branchName=refs/{ref}&queryOrder=queueTimeDescending&$top=200")
    write("docs-tags.json", listed([{"name": f"refs/tags/docs-2026.{month}", "objectId": before} for month in ("9", "10", "11")]))
    answer(f"{DOCS}/refs", "docs-tags.json", "filter=tags/&peelTags=true")
    write("docs-there.json", listed([{"name": "refs/tags/docs-2026.12", "objectId": docs_tip}]))
    answer(f"{DOCS}/refs", "docs-there.json", "filter=tags/docs-2026.12&peelTags=true")
    answer(f"{DOCS}/refs", "created.json", method="POST")
    answer(f"{DOCS}/annotatedtags", "created-annotated.json", method="POST")
    write("definition-53.json", {
        "id": 53, "name": "orders-api Redeploy", "path": "\\Deploy", "queueStatus": "enabled",
        "repository": {"id": REPO_ID, "name": "orders-api", "type": "TfsGit", "defaultBranch": "refs/heads/main"}, "variables": {}})
    answer("Sample Project/_apis/build/definitions/53", "definition-53.json")

    manifest = DEFAULT / "manifest.json"
    text = manifest.read_bytes().decode()
    newline = "\r\n" if "\r\n" in text else "\n"
    begin = "    // make_tags.py: begin (written by tools/fixtures/make_tags.py)" + newline
    end = "    // make_tags.py: end" + newline
    if begin not in text:
        anchor = f'    {{ "path": "{REPO}/refs", "query": "filter=tags/v&peelTags=true"'
        at = text.index(anchor)
        text = text[:at] + begin + end + text[at:]
    before, rest = text.split(begin)
    after = rest.split(end)[1]
    manifest.write_bytes((before + begin + newline.join(lines) + newline + end + after).encode())


if __name__ == "__main__":
    main()
