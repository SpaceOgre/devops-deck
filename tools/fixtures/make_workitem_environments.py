"""Writes the fixtures of the work items' environments in fixtures/default (invented data only).

- workitems/batch.json: the environment fields the profile names (environments[].workItemField: Custom.OnTest,
  Custom.OnProd, Custom.OnDemo) on a spread of items: none on most, Test only, Test and Prod, all three. The
  field holds the run or version that first brought the item there, as a deploy step writes it.
- workitems/environments/: the pull requests the items below link to (Get Pull Request By Id) and the Diffs - Get answers
  their Environments sections ask (is the change in what runs on an environment or on its way there; which tag first
  carried it). A pair a deployment cannot hold (merged after its run was queued) is never asked, so it has no answer here.
- The manifest lines for them, between the markers below.

The links (written into workitems/details.json by make_workitem_details.py, which reads LINKS from here); none of these
items is the first row of a page, so nothing reads them until it is selected. At the manifest's "now" (14 Dec 09:30),
Test and Prod run v2.7.1 (run 9119, commit 5c9d3f44…), Demo v2.7.0 (run 9109, queued 30 Nov); v2.8.0 (run 9131, commit
7a8b9c0d…) waits for approval on Test and is queued at Prod; the hotfix v2.7.2 (run 9129, queued 09:00, commit
6d0e4a55…) waits for approval at Prod and is queued at Demo, with v2.7.1 (run 9115) and v2.8.0 queued there too. The
release/2.7 changes below are on their way to Demo in v2.7.2 (the newest queued there). Only successful earlier
deployments are walked for "since when": on Test, v2.7.1 of run 9115 (20261209.0), then main of run 9123 (queued 8 Dec
13:00, rejected only at Prod), which does not hold !4785 and was queued before the other release/2.7 merges.

- Story 4131: !4785 merged into release/2.7 (8 Dec, on Test and Prod, first in v2.7.1), !4786 abandoned and two commits
  (orders-api, billing-web: "also linked"), !4787 open into main (a port), !77 in another project and a branch link. Its
  fields say all three environments, so Custom.OnDemo disagrees.
- Task 4132, a hotfix with its port: !4771 into release/2.7 (8 Dec, in v2.7.1: on Test and Prod) and !4772, its port into
  main, merged 14 Dec 09:10, after v2.8.0 was tagged: "port to main · goes out with v2.9.0". On Test and Prod; its fields
  agree.
- Bug 4139, an open follow-up: !4773 into release/2.7 (8 Dec, in v2.7.1) and !4774 still open into release/2.7: pending
  on Test and Prod; its Test field does not disagree.
- Task 4134, a feature branch: !4775 merged into feature/archive-search: "not in main yet", on no environment.
- Task 4130, not tagged yet: !4776 into main merged 14 Dec 08:40, after v2.8.0: "v2.9.0, expected at the code freeze Mon
  28 Dec"; and a commit link to its own merge commit ("also linked", never counted twice). Only run 9129 (queued after
  the merge) is asked: it does not hold it.
- Task 4137, its pull requests across repositories: !1203 (orders-legacy) and !388 (customer-portal-old), both abandoned;
  !4870 merged into main 14 Dec 09:20 (after every run was queued and after v2.8.0: "not tagged yet", no check), !4871
  abandoned, and !4872 a draft open into main, all three in orders-api. The Pull requests section lists all five with
  their states; Environments looks at !4870 and !4872 only.
- Task 4138, a read that fails and one held back: !4873 answers 500 ("could not be read"), !4874 answers only after
  30 s (the manifest's "delay"), longer than a screenshot waits, so a screenshot of it shows the section still reading.
  No test selects 4138's pane.
- Task 4136, waiting for approval: !4777 into main merged 11 Dec, first in v2.8.0; not on any environment, but v2.8.0
  holds it: waiting for approval on Test, queued at Prod.

Run it, then make_workitem_details.py, again after changing it; never edit its outputs by hand.
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "fixtures" / "default"
WORKITEMS = ROOT / "workitems"
OUT = WORKITEMS / "environments"
MANIFEST = ROOT / "manifest.json"
PROJECT = "Sample Project"
ORG = "https://dev.azure.com/fabrikam-sample"
BEGIN = "    // Work item environments (written by tools/fixtures/make_workitem_environments.py): pull requests and Diffs answers."
END = "    // End of the work item environments."

PROJECT_ID = "5a3c1e00-0000-4000-8000-000000000101"
OTHER_PROJECT_ID = "5a3c1e00-0000-4000-8000-000000000199"
ORDERS_API = "5a3c1e00-0000-4000-8000-000000000501"
BILLING_WEB = "5a3c1e00-0000-4000-8000-000000000502"
ORDERS_LEGACY = "5a3c1e00-0000-4000-8000-000000000503"
CUSTOMER_PORTAL_OLD = "5a3c1e00-0000-4000-8000-000000000504"
REPOSITORIES = {ORDERS_API: "orders-api", BILLING_WEB: "billing-web", ORDERS_LEGACY: "orders-legacy", CUSTOMER_PORTAL_OLD: "customer-portal-old"}

# What runs on each environment at the manifest's "now" (fixtures/default/deployments) and the tags that may carry a change.
TEST_PROD = "5c9d3f44a7b8c9d0e1f2a3b4c5d6e7f8a9b01194"  # run 9119, v2.7.1
DEMO = "3a7b1d22e5f6a7b8c9d0e1f2a3b4c5d6e7f81092"  # run 9109, v2.7.0
TAG_V271 = "1dcb83f2ebf518fc395954be9cadf2aa2092c221"  # v2.7.1's commit (releases/tags.json), dated 9 December
TAG_V280 = "10a94bb0429eaa3c54b3c4f9e15a7d5f8e761cab"  # v2.8.0's commit (the annotated tag's peeled id), dated 14 December
TEST_V280 = "7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b"  # run 9131, v2.8.0, waiting for approval on Test
TEST_MAIN_9123 = "3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1123"  # run 9123, main (queued 8 Dec 13:00): deployed Test, rejected at Prod
PROD_V272 = "6d0e4a55b8c9d0e1f2a3b4c5d6e7f8a9b0c11295"  # run 9129, v2.7.2 (queued 14 Dec 09:00): waiting at Prod, queued at Demo

MERGE_4785 = "e47901a2b3c4d5e6f708192a3b4c5d6e7f809102"
COMMIT_4131 = "c41310b2c3d4e5f60718293a4b5c6d7e8f901234"
COMMIT_BILLING = "b41010c3d4e5f60718293a4b5c6d7e8f90123456"
MERGE_4771 = "47710a1b2c3d4e5f60718293a4b5c6d7e8f90a01"
MERGE_4772 = "47720b2c3d4e5f60718293a4b5c6d7e8f90a1b02"
MERGE_4773 = "47730c3d4e5f60718293a4b5c6d7e8f90a1b2c41"
MERGE_4775 = "47750d4e5f60718293a4b5c6d7e8f90a1b2c3d51"
MERGE_4776 = "47760e5f60718293a4b5c6d7e8f90a1b2c3d4e31"
MERGE_4777 = "47770f60718293a4b5c6d7e8f90a1b2c3d4e5f61"
MERGE_4780 = "48700a1b2c3d4e5f60718293a4b5c6d7e8f90a71"

FIELDS = {
    4101: {"Custom.OnTest": "v2.7.1", "Custom.OnProd": "v2.7.1"},
    4102: {"Custom.OnTest": "v2.7.1", "Custom.OnProd": "v2.7.1"},
    4103: {"Custom.OnTest": "v2.7.1"},
    4111: {"Custom.OnTest": "20261212.1"},
    4131: {"Custom.OnTest": "v2.7.1", "Custom.OnProd": "v2.7.1", "Custom.OnDemo": "v2.7.1"},
    4132: {"Custom.OnTest": "v2.7.1", "Custom.OnProd": "v2.7.1"},
    4139: {"Custom.OnTest": "v2.7.1"},
}


def link(url, name):
    return {"rel": "ArtifactLink", "url": url, "attributes": {"authorizedDate": "2026-12-08T10:00:00Z", "id": 0, "name": name}}


def pr_link(pid, project=PROJECT_ID, repository=ORDERS_API):
    return link(f"vstfs:///Git/PullRequestId/{project}%2F{repository}%2F{pid}", "Pull Request")


def commit_link(commit, repository=ORDERS_API):
    return link(f"vstfs:///Git/Commit/{PROJECT_ID}%2F{repository}%2F{commit}", "Fixed in Commit")


LINKS = {
    4131: [
        pr_link(4785),
        pr_link(4786),
        pr_link(4787),
        commit_link(COMMIT_4131),
        commit_link(COMMIT_BILLING, BILLING_WEB),
        pr_link(77, OTHER_PROJECT_ID),
        link(f"vstfs:///Git/Ref/{PROJECT_ID}%2F{ORDERS_API}%2FGBfeature%2Fcsv-export", "Branch"),
    ],
    4132: [pr_link(4771), pr_link(4772)],
    4139: [pr_link(4773), pr_link(4774)],
    4134: [pr_link(4775)],
    4130: [pr_link(4776), commit_link(MERGE_4776)],
    4136: [pr_link(4777)],
    4137: [pr_link(1203, repository=ORDERS_LEGACY), pr_link(4870), pr_link(388, repository=CUSTOMER_PORTAL_OLD), pr_link(4871), pr_link(4872)],
    4138: [pr_link(4873), pr_link(4874)],
}


def pull_request(pid, title, status, target, merge=None, closed=None, repository=ORDERS_API, draft=False):
    name = REPOSITORIES[repository]
    pr = {
        "pullRequestId": pid,
        "title": title,
        "status": status,
        "isDraft": draft,
        "createdBy": {"displayName": "Alex Example", "id": "5a3c1e00-0000-4000-8000-000000000001", "uniqueName": "alex.example@example.test"},
        "creationDate": "2026-12-01T09:00:00Z",
        "sourceRefName": f"refs/heads/feature/csv-{pid}",
        "targetRefName": f"refs/heads/{target}",
        "mergeStatus": "succeeded" if merge else "notSet",
        "repository": {"id": repository, "name": name, "project": {"id": PROJECT_ID, "name": PROJECT}},
        "reviewers": [],
        "url": f"{ORG}/{PROJECT_ID}/_apis/git/repositories/{repository}/pullRequests/{pid}",
        "labels": [],
    }
    if merge:
        pr["lastMergeCommit"] = {"commitId": merge, "url": f"{ORG}/{PROJECT_ID}/_apis/git/repositories/{repository}/commits/{merge}"}
    if closed:
        pr["closedDate"] = closed
    return pr


def diffs(base, target, common):
    return {"commonCommit": common, "baseCommit": base, "targetCommit": target, "changes": [], "changeCounts": {},
            "aheadCount": 0 if common == base else 3, "behindCount": 0 if common == base else 2, "allChangesIncluded": False}


# (file, base = the change, target = what holds it, common commit, status). Each is asked once: a pair a deployment
# cannot hold (merged after its run was queued) never is.
DIFFS = [
    ("diffs-4785-test-prod.json", MERGE_4785, TEST_PROD, MERGE_4785, None),
    ("diffs-4785-v2.7.1.json", MERGE_4785, TAG_V271, MERGE_4785, None),
    ("diffs-4771-test-prod.json", MERGE_4771, TEST_PROD, MERGE_4771, None),
    ("diffs-4771-v2.7.1.json", MERGE_4771, TAG_V271, MERGE_4771, None),
    ("diffs-4773-test-prod.json", MERGE_4773, TEST_PROD, MERGE_4773, None),
    ("diffs-4773-v2.7.1.json", MERGE_4773, TAG_V271, MERGE_4773, None),
    ("diffs-4785-v2.7.2.json", MERGE_4785, PROD_V272, MERGE_4785, None),
    ("diffs-4785-test-9123.json", MERGE_4785, TEST_MAIN_9123, "0e1d2c3b4a5968778695a4b3c2d1e0f9a8b7c6d5", None),
    ("diffs-4771-v2.7.2.json", MERGE_4771, PROD_V272, MERGE_4771, None),
    ("diffs-4773-v2.7.2.json", MERGE_4773, PROD_V272, MERGE_4773, None),
    ("diffs-4776-prod-v2.7.2.json", MERGE_4776, PROD_V272, "0f1e2d3c4b5a69788796a5b4c3d2e1f0a9b8c7d6", None),
    ("diffs-4777-test-v2.8.0.json", MERGE_4777, TEST_V280, MERGE_4777, None),
    ("diffs-4777-prod-v2.7.2.json", MERGE_4777, PROD_V272, "0f1e2d3c4b5a69788796a5b4c3d2e1f0a9b8c7d6", None),
    ("diffs-4777-v2.8.0.json", MERGE_4777, TAG_V280, MERGE_4777, None),
]

# (id, title, status, target, merge commit, closed)
PULL_REQUESTS = [
    (4785, "Write invoice dates in the customer's time zone", "completed", "release/2.7", MERGE_4785, "2026-12-08T10:00:00Z"),
    (4786, "CSV export behind a feature flag", "abandoned", "main", None, "2026-12-05T16:00:00Z"),
    (4787, "Escape quotes in CSV cells", "active", "main", None, None),
    (4771, "Keep the totals on the last PDF page", "completed", "release/2.7", MERGE_4771, "2026-12-08T15:00:00Z"),
    (4772, "Port: totals on the last PDF page", "completed", "main", MERGE_4772, "2026-12-14T09:10:00Z"),
    (4773, "Round the VAT once per invoice line", "completed", "release/2.7", MERGE_4773, "2026-12-08T16:00:00Z"),
    (4774, "Round the VAT once in credit notes too", "active", "release/2.7", None, None),
    (4775, "Index the reference field in the order archive", "completed", "feature/archive-search", MERGE_4775, "2026-12-10T11:00:00Z"),
    (4776, "Localised column headers", "completed", "main", MERGE_4776, "2026-12-14T08:40:00Z"),
    (4777, "Export endpoint for one customer's orders", "completed", "main", MERGE_4777, "2026-12-11T14:00:00Z"),
    (4870, "Export button on the customer page", "completed", "main", MERGE_4780, "2026-12-14T09:20:00Z"),
    (4871, "Export button in the order list", "abandoned", "main", None, "2026-12-09T15:00:00Z"),
    (4872, "Disable the export button while an export runs", "active", "main", None, None, ORDERS_API, True),
    (1203, "Export orders from the legacy order screen", "abandoned", "main", None, "2026-11-20T10:00:00Z", ORDERS_LEGACY),
    (388, "Export link on the customer portal", "abandoned", "master", None, "2026-11-24T10:00:00Z", CUSTOMER_PORTAL_OLD),
    (4874, "Limit exports to the last two years", "active", "main", None, None),
]

# Pull requests whose read fails (status) or answers late (delay in ms; longer than a screenshot waits).
FAILING = {4873: 500}
DELAYED = {4874: 30000}


def write_json(path, data):
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def set_fields():
    path = WORKITEMS / "batch.json"
    raw = path.read_bytes().decode("utf-8")
    batch = json.loads(raw)
    for item in batch["value"]:
        fields = item["fields"]
        for name in [k for k in fields if k.startswith("Custom.On")]:
            del fields[name]
        fields.update(FIELDS.get(item["id"], {}))
    write_json(path, batch)


def write_manifest():
    lines = [BEGIN]
    for pid, *_ in PULL_REQUESTS:
        extra = f', "delay": {DELAYED[pid]}' if pid in DELAYED else ""
        lines.append(f'    {{ "path": "{PROJECT}/_apis/git/pullrequests/{pid}", "file": "workitems/environments/pr-{pid}.json"{extra} }},')
    for pid, status in FAILING.items():
        lines.append(f'    {{ "path": "{PROJECT}/_apis/git/pullrequests/{pid}", "file": "workitems/environments/pr-{pid}.json", "status": {status} }},')
    for file, base, target, _, status in DIFFS:
        extra = f', "status": {status}' if status else ""
        lines.append(f'    {{ "path": "{PROJECT}/_apis/git/repositories/orders-api/diffs/commits", "query": "baseVersion={base}&targetVersion={target}", "file": "workitems/environments/{file}"{extra} }},')
    lines.append(END)
    raw = MANIFEST.read_bytes().decode("utf-8")
    crlf = "\r\n" in raw
    text = raw.replace("\r\n", "\n")
    if BEGIN in text:
        before, rest = text.split(BEGIN, 1)
        _, after = rest.split(END + "\n", 1)
    else:
        anchor = "    // End of the work item pane.\n"
        index = text.index(anchor) + len(anchor)
        before, after = text[:index], text[index:]
    text = before + "\n".join(lines) + "\n" + after
    if crlf:
        text = text.replace("\n", "\r\n")
    MANIFEST.write_bytes(text.encode("utf-8"))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.json"):
        old.unlink()
    set_fields()
    for pid, title, status, target, merge, closed, *rest in PULL_REQUESTS:
        write_json(OUT / f"pr-{pid}.json", pull_request(pid, title, status, target, merge, closed, *rest))
    for pid in FAILING:
        write_json(OUT / f"pr-{pid}.json", {"message": "The server could not read the pull request (invented failure).", "typeKey": "GitServerException"})
    for file, base, target, common, status in DIFFS:
        if status:
            write_json(OUT / file, {"message": "The server could not compare the commits (invented failure).", "typeKey": "GitServerException"})
        else:
            write_json(OUT / file, diffs(base, target, common))
    write_manifest()


if __name__ == "__main__":
    main()
