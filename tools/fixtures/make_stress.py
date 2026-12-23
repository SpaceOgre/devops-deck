"""Writes fixtures/stress: an invented organisation with two pull requests carrying many comment threads.

Used to measure how the pull request detail pane behaves with many threads (--timing-probe, see docs/agents/running-and-screenshots.md):

- !5101 "Medium review": 20 threads, 60 comments.
- !5102 "Large review": 40 threads, 150 comments, and 1,240 changed files in 52 nested folders (the first 1,000 read,
  as the Files tab reads them: its tree at 1,000 files).
- !5103 "Diff sizes": 20 changed C# files with both sides' contents, for the diff viewer: one of 300 lines, one of
  5,000 and one of 20,000 (the most it compares), each with edits scattered through it, and 17 more of about 300
  lines (twenty files to open one after the other). Generated from its own seed (5103), so the files of !5101 and
  !5102 are the same as before it was added.

The content is invented and generated from a fixed seed, so the files are the same on every run. Run from the
repository root:

    python tools/fixtures/make_stress.py
"""

import json
import random
import shutil
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "fixtures" / "stress"
DEFAULT = ROOT / "fixtures" / "default"

PROJECT = "Sample Project"
PROJECT_ID = "5a3c1e00-0000-4000-8000-000000000101"
REPO_ID = "5a3c1e00-0000-4000-8000-000000000501"
ME = {"id": "5a3c1e00-0000-4000-8000-000000000001", "descriptor": "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDAx", "displayName": "Alex Example", "uniqueName": "alex.example@example.test"}
PEOPLE = [
    ME,
    {"id": "5a3c1e00-0000-4000-8000-000000000011", "descriptor": "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEx", "displayName": "Noor Sample", "uniqueName": "noor@example.test"},
    {"id": "5a3c1e00-0000-4000-8000-000000000012", "descriptor": "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEy", "displayName": "Ivo Sample", "uniqueName": "ivo@example.test"},
    {"id": "5a3c1e00-0000-4000-8000-000000000013", "descriptor": "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEz", "displayName": "Robin Sample", "uniqueName": "robin@example.test"},
]
NOW = datetime(2026, 12, 14, 9, 30, tzinfo=timezone.utc)

FILES = [
    "src/Export/RetryBudget.cs", "src/Export/ExportWorker.cs", "src/Export/TenantBudget.cs", "src/Queue/StorageQueue.cs",
    "src/Queue/Throttle.cs", "tests/Export/RetryBudgetTests.cs", "docs/export.md", "src/Web/Pages/Export.razor",
]

PARAGRAPHS = [
    "The budget is read once at start, so a change in the options needs a restart. Is that what we want here?",
    "This allocates a new list on every call. On a busy night that is a few thousand lists a second; could it reuse one?",
    "Nit: the name says *attempts* but the value counts **retries**, which is one less.",
    "I tried this locally with two tenants and the second one waited for the first. See the log below.",
    "Agreed. I moved it behind the interface so the tests can swap it.",
    "Not sure about this one. The queue already retries on 503, so we may now retry twice.",
    "Looks good to me once the test is in.",
    "Could this use `TimeProvider` instead of `DateTime.UtcNow`? Then the test does not need to sleep.",
    "Fixed in the latest push.",
    "The doubling starts at two seconds, so the fifth attempt waits 32 s. Is that within the job's timeout?",
]

CODE = [
    "```csharp\nvar budget = _budgets.GetOrAdd(job.TenantId, _ => new RetryBudget(_options.MaxRetries));\nif (!budget.TryTake())\n{\n    return ExportResult.Failed(job, lastError);\n}\n```",
    "```\n09:41:02 export 4812 tenant-a attempt 1 throttled (503)\n09:41:04 export 4812 tenant-a attempt 2 throttled (503)\n09:41:08 export 4813 tenant-b waiting\n```",
    "```json\n{ \"maxRetries\": 5, \"firstDelay\": \"00:00:02\" }\n```",
]

LISTS = [
    "Things to check:\n\n- the dictionary never shrinks, so drop tenants that finished\n- `MaxRetries` is read once, at start\n- the [retry guidance](https://learn.example.test/retry-budgets) suggests a token bucket",
    "1. Queue an export for two tenants.\n2. Throttle the storage emulator.\n3. Check that only the throttled tenant fails.",
]

TABLE = "| Attempt | Wait |\n|---|---|\n| 1 | 2 s |\n| 2 | 4 s |\n| 3 | 8 s |\n| 4 | 16 s |\n| 5 | 32 s |"


def comment_text(rng: random.Random) -> str:
    parts = [rng.choice(PARAGRAPHS)]
    roll = rng.random()
    if roll < 0.25:
        parts.append(rng.choice(CODE))
    elif roll < 0.40:
        parts.append(rng.choice(LISTS))
    elif roll < 0.45:
        parts.append(TABLE)
    if rng.random() < 0.3:
        parts.append(rng.choice(PARAGRAPHS))
    return "\n\n".join(parts)


def iso(moment: datetime) -> str:
    return moment.strftime("%Y-%m-%dT%H:%M:%SZ")


def threads(pr_id: int, thread_count: int, comment_count: int, rng: random.Random) -> dict:
    # Spread the comments: every thread has at least one, a few long ones take the rest.
    counts = [1] * thread_count
    extra = comment_count - thread_count
    long_threads = rng.sample(range(thread_count), k=max(1, thread_count // 6))
    for _ in range(extra):
        target = rng.choice(long_threads) if rng.random() < 0.5 else rng.randrange(thread_count)
        counts[target] += 1

    value = []
    start = NOW - timedelta(days=3)
    for index, count in enumerate(counts):
        thread_id = index + 1
        status = "active" if index % 3 != 2 else rng.choice(["fixed", "closed", "wontFix"])
        published = start + timedelta(minutes=37 * index)
        comments = []
        for c in range(count):
            author = PEOPLE[(index + c + 1) % len(PEOPLE)]
            comments.append({
                "id": c + 1,
                "parentCommentId": 0 if c == 0 else 1,
                "commentType": "text",
                "author": author,
                "content": comment_text(rng),
                "publishedDate": iso(published + timedelta(minutes=11 * c)),
                "isDeleted": False,
            })
        thread = {"id": thread_id, "isDeleted": False, "status": status, "publishedDate": iso(published), "comments": comments}
        if index % 4 != 0:
            thread["threadContext"] = {
                "filePath": "/" + FILES[index % len(FILES)],
                "rightFileStart": {"line": 10 + index * 3, "offset": 1},
                "rightFileEnd": {"line": 10 + index * 3, "offset": 20},
            }
        value.append(thread)
    return {"count": len(value), "value": value}


def diff_threads(path: str, new_lines: int, count: int, rng: random.Random) -> dict:
    # Threads on one file's lines for the diff viewer: spread over the new side, every third resolved, some long.
    value = []
    start = NOW - timedelta(days=2)
    for index in range(count):
        line = 1 + (index * (new_lines - 2)) // count + rng.randrange(0, max(1, new_lines // (count * 2)))
        published = start + timedelta(minutes=23 * index)
        comments = []
        for c in range(1 + (index % 5 == 0) * 4 + (index % 2)):
            comments.append({
                "id": c + 1,
                "parentCommentId": 0 if c == 0 else 1,
                "commentType": "text",
                "author": PEOPLE[(index + c) % len(PEOPLE)],
                "content": comment_text(rng),
                "publishedDate": iso(published + timedelta(minutes=7 * c)),
                "isDeleted": False,
            })
        value.append({
            "id": index + 1, "isDeleted": False, "status": "active" if index % 3 != 2 else "fixed",
            "publishedDate": iso(published), "comments": comments,
            "threadContext": {"filePath": path, "rightFileStart": {"line": line, "offset": 1}, "rightFileEnd": {"line": line, "offset": 12}},
            "pullRequestThreadContext": {"changeTrackingId": 2, "iterationContext": {"firstComparingIteration": 1, "secondComparingIteration": 2}},
        })
    return {"count": len(value), "value": value}


def pull_request(pr_id: int, title: str) -> dict:
    return {
        "pullRequestId": pr_id,
        "title": title,
        "status": "active",
        "isDraft": False,
        "createdBy": ME,
        "creationDate": iso(NOW - timedelta(days=3)),
        "sourceRefName": f"refs/heads/feature/review-{pr_id}",
        "targetRefName": "refs/heads/main",
        "mergeStatus": "succeeded",
        "repository": {
            "id": REPO_ID,
            "name": "orders-api",
            "webUrl": "https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api",
            "project": {"id": PROJECT_ID, "name": PROJECT},
            # Carried here, so the rows need no repositories call (the default fixtures read it).
            "defaultBranch": "refs/heads/main",
        },
        "reviewers": [dict(PEOPLE[1], vote=0), dict(PEOPLE[2], vote=-5)],
        "url": f"https://dev.azure.com/fabrikam-sample/_apis/git/repositories/{REPO_ID}/pullRequests/{pr_id}",
        "description": "Invented pull request for measuring the comment threads pane.",
        # No tags: an empty list, so selecting one reads no labels.
        "labels": [],
    }


# The folders the changed files sit in: a repository's nested layout (a service, its tests, a web app, docs), so the
# Files tab's tree has deep one-child chains (services/orders/src/Orders.Api) and many folders. Fixed, so a run is the same.
def stress_folders() -> list:
    features = ["Orders", "Billing", "Queue", "Tenants", "Export", "Reports", "Identity", "Search"]
    folders = []
    for feature in features:
        folders += [f"services/orders/src/Orders.Api/Features/{feature}", f"services/orders/src/Orders.Api/Features/{feature}/Handlers",
                    f"services/orders/src/Orders.Domain/{feature}", f"services/orders/tests/Orders.Api.Tests/{feature}",
                    f"apps/web/src/{feature.lower()}", f"apps/web/src/{feature.lower()}/list"]
    return folders + ["docs/guide", "docs/adr", "deploy/helm/templates", "src/Generated/Contracts/V2"]


def changes(file_count: int, rng: random.Random) -> list:
    entries = []
    folders = stress_folders()
    for i in range(file_count):
        folder = folders[(i * 7) % len(folders)]
        kind = rng.choice(["edit", "edit", "edit", "add", "delete", "edit, rename"])
        entry = {"changeTrackingId": i + 1, "changeId": i + 1, "item": {"objectId": f"{i:040x}", "path": f"/{folder}/File{i:04}.cs"}, "changeType": kind}
        if "rename" in kind:
            entry["originalPath"] = f"/{folder}/Old{i:04}.cs"
        entries.append(entry)
    return entries


WORDS = ["budget", "tenant", "retry", "window", "export", "queue", "limit", "spent", "job", "batch", "options", "result"]


def code_line(rng: random.Random, i: int) -> str:
    """One line of invented C#, indented as in a class: a field, a call, a comment, a brace or a blank line."""
    a, b = rng.choice(WORDS), rng.choice(WORDS)
    kind = i % 9
    if kind == 0:
        return ""
    if kind == 1:
        return f"    // {a.capitalize()} {b} {i}."
    if kind == 2:
        return f"    private int _{a}{b.capitalize()}{i};"
    if kind == 3:
        return f"    public void {a.capitalize()}{i}() => _{b} += {rng.randint(1, 99)};"
    if kind == 4:
        return "    {"
    if kind == 5:
        return f'        var {a}{i} = Find("{b}", {rng.randint(0, 9999)});'
    if kind == 6:
        return f"        if ({a}{i} is null) return;"
    if kind == 7:
        return "    }"
    return f"        Log({a}{i}, \"{b}\");"


def diff_sides(lines: int, rng: random.Random) -> tuple[str, str]:
    """An old and a new side of about <lines> lines: every 40 to 160 lines a line is changed, a few lines are added, or
    a few removed."""
    old = ["namespace Sample.Stress;", "", "public sealed class Generated", "{"] + [code_line(rng, i) for i in range(lines - 5)] + ["}"]
    new = []
    i = 0
    while i < len(old):
        step = rng.randint(40, 160)
        new.extend(old[i:i + step])
        i += step
        if i >= len(old) - 1:
            break
        edit = rng.choice(["change", "change", "add", "remove"])
        if edit == "change":
            new.append(old[i].replace("_", "_new", 1) if "_" in old[i] else old[i] + " // changed")
            i += 1
        elif edit == "add":
            new.extend(f"    // Added {n} after line {i}." for n in range(rng.randint(1, 4)))
        else:
            i += rng.randint(1, 3)
    new = new[:lines]
    return "\n".join(old[:lines]) + "\n", "\n".join(new) + "\n"


def write(path: Path, data) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


def main() -> None:
    rng = random.Random(5101)
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    shutil.copy(DEFAULT / "connectionData.json", OUT / "connectionData.json")

    prs = [(5101, "Medium review: export retry budget per tenant", 20, 60, 40), (5102, "Large review: queue throttling across tenants", 40, 150, 1240)]
    diff_pr = (5103, "Diff sizes: generated files of 300, 5,000 and 20,000 lines")
    listed = [pull_request(p[0], p[1]) for p in prs] + [pull_request(*diff_pr)]
    write(OUT / "pullrequests" / "created-by-me.json", {"count": len(listed), "value": listed})
    write(OUT / "pullrequests" / "empty.json", {"count": 0, "value": []})
    write(OUT / "pullrequests" / "iterations.json", {"count": 2, "value": [{"id": 1}, {"id": 2}]})

    base = f"{PROJECT}/_apis/git/repositories/{REPO_ID}/pullRequests"
    responses = [
        {"path": "_apis/connectionData", "file": "connectionData.json"},
        {"path": f"{PROJECT}/_apis/git/pullrequests", "query": f"searchCriteria.creatorId={ME['id']}", "file": "pullrequests/created-by-me.json"},
        {"path": f"{PROJECT}/_apis/git/pullrequests", "query": f"searchCriteria.reviewerId={ME['id']}", "file": "pullrequests/empty.json"},
    ]
    for pr_id, _, thread_count, comment_count, file_count in prs:
        write(OUT / "pullrequests" / f"threads-{pr_id}.json", threads(pr_id, thread_count, comment_count, rng))
        all_changes = changes(file_count, rng)
        write(OUT / "pullrequests" / f"changes-{pr_id}.json", {"changeEntries": all_changes[:1000], "nextSkip": 1000 if file_count > 1000 else 0, "nextTop": 1000 if file_count > 1000 else 0})
        responses += [
            {"path": f"{base}/{pr_id}/threads", "file": f"pullrequests/threads-{pr_id}.json"},
            {"path": f"{base}/{pr_id}/statuses", "file": "pullrequests/empty.json"},
            {"path": f"{PROJECT}/_apis/policy/evaluations", "query": f"artifactId=vstfs:///CodeReview/CodeReviewId/{PROJECT_ID}/{pr_id}", "file": "pullrequests/empty.json"},
            {"path": f"{base}/{pr_id}/commits", "file": "pullrequests/empty.json"},
            {"path": f"{base}/{pr_id}/workitems", "file": "pullrequests/empty.json"},
            {"path": f"{base}/{pr_id}/iterations", "file": "pullrequests/iterations.json"},
            {"path": f"{base}/{pr_id}/iterations/2/changes", "file": f"pullrequests/changes-{pr_id}.json"},
        ]

    # !5103: twenty files with both sides, from a seed of its own.
    diff_rng = random.Random(5103)
    sizes = [300, 5000, 20000] + [rng_size for rng_size in (diff_rng.randint(280, 320) for _ in range(17))]
    entries = []
    blobs = OUT / "pullrequests" / "blobs" / "5103"
    blobs.mkdir(parents=True, exist_ok=True)
    for n, size in enumerate(sizes, start=1):
        old_side, new_side = diff_sides(size, diff_rng)
        new_id, old_id = f"{0x5103_0000 + n:040x}", f"{0x5103_1000 + n:040x}"
        (blobs / f"{n:02}.old.blob").write_bytes(old_side.encode("utf-8"))
        (blobs / f"{n:02}.new.blob").write_bytes(new_side.encode("utf-8"))
        name = f"Generated{size}.cs" if n <= 3 else f"Small{n:02}.cs"
        entries.append({"changeTrackingId": n, "changeId": n, "changeType": "edit",
                        "item": {"objectId": new_id, "originalObjectId": old_id, "path": f"/src/Stress/{name}"}})
        responses += [
            {"path": f"{PROJECT}/_apis/git/repositories/{REPO_ID}/blobs/{new_id}", "file": f"pullrequests/blobs/5103/{n:02}.new.blob"},
            {"path": f"{PROJECT}/_apis/git/repositories/{REPO_ID}/blobs/{old_id}", "file": f"pullrequests/blobs/5103/{n:02}.old.blob"},
        ]
    write(OUT / "pullrequests" / "changes-5103.json", {"changeEntries": entries, "nextSkip": 0, "nextTop": 0})
    # 40 threads on the 5,000-line file (the second), from a seed of their own, so every other file stays as it was.
    new_lines = (blobs / "02.new.blob").read_text(encoding="utf-8").count("\n")
    write(OUT / "pullrequests" / "threads-5103.json", diff_threads("/src/Stress/Generated5000.cs", new_lines, 40, random.Random(5104)))
    responses += [
        {"path": f"{base}/5103/threads", "file": "pullrequests/threads-5103.json"},
        {"path": f"{base}/5103/statuses", "file": "pullrequests/empty.json"},
        {"path": f"{PROJECT}/_apis/policy/evaluations", "query": f"artifactId=vstfs:///CodeReview/CodeReviewId/{PROJECT_ID}/5103", "file": "pullrequests/empty.json"},
        {"path": f"{base}/5103/commits", "file": "pullrequests/empty.json"},
        {"path": f"{base}/5103/workitems", "file": "pullrequests/empty.json"},
        {"path": f"{base}/5103/iterations", "file": "pullrequests/iterations.json"},
        {"path": f"{base}/5103/iterations/2/changes", "file": "pullrequests/changes-5103.json"},
    ]

    # Profile pictures, by each person's descriptor on the identity service's Graph avatar API: the default fixtures'
    # answers for the three people who have a face there, 404 for the others.
    faces = {"5a3c1e00-0000-4000-8000-000000000001": "alex-example.json", "5a3c1e00-0000-4000-8000-000000000011": "noor-sample.json",
             "5a3c1e00-0000-4000-8000-000000000012": "ivo-sample.json"}
    (OUT / "avatars").mkdir(parents=True, exist_ok=True)
    shutil.copy(DEFAULT / "avatars" / "not-found.json", OUT / "avatars" / "not-found.json")
    for person in PEOPLE:
        if person["id"] in faces:
            shutil.copy(DEFAULT / "avatars" / faces[person["id"]], OUT / "avatars" / faces[person["id"]])
            responses.append({"host": "vssps.dev.azure.com", "path": f"_apis/graph/Subjects/{person['descriptor']}/avatars", "file": f"avatars/{faces[person['id']]}"})
        else:
            responses.append({"host": "vssps.dev.azure.com", "path": f"_apis/graph/Subjects/{person['descriptor']}/avatars", "file": "avatars/not-found.json", "status": 404})

    manifest = {
        "now": iso(NOW),
        "connection": {
            "organizationUrl": "https://dev.azure.com/fabrikam-sample",
            "project": PROJECT,
            "projectId": PROJECT_ID,
            "team": "Sample Project Team",
            "teamId": "5a3c1e00-0000-4000-8000-000000000201",
            "signedInAs": "Alex Example",
        },
        "responses": responses,
    }
    write(OUT / "manifest.json", manifest)
    total = sum(len(t["comments"]) for p in prs for t in json.loads((OUT / "pullrequests" / f"threads-{p[0]}.json").read_text())["value"])
    print(f"Wrote {OUT} ({total} comments).")


if __name__ == "__main__":
    main()
