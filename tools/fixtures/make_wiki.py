"""Writes the Wiki page's answers for fixtures/default (no randomness, so it is the same every run).

What it writes (all invented), under fixtures/default/wiki/:

- wikis.json: the project's own wiki, one published from orders-api on two branches, an empty one, and one switched off.
- {wiki}/root.json and all.json: the first level, and every page without its text (for finding a page).
- {wiki}/page-{n}.json: a page with its text and the level below it, in an order that is not the wiki's, as Azure DevOps
  sends it. The wiki has three levels, and "What a page can hold" has one of everything a page may have,
  and "Diagrams" one of each kind of diagram (diagrams.py).
- changed-{n}.json: the newest commit of a page's file.
- meanwhile.json: what "Order states" is changed to by somebody else right before the first save of it (the manifest's
  wikiChanges), and refused.json: a save to the branch release/2.8, which takes changes only through a pull request.
  Every other save is answered by the app's FixtureWiki.

It also writes the manifest lines that answer with them, between the two "make_wiki.py" comments of
fixtures/default/manifest.json. make_other_team.py uses the same functions for that team's wiki.

Run from the repository root: python tools/fixtures/make_wiki.py
"""

import hashlib
import json
import shutil
from pathlib import Path

from diagrams import AS_TEXT, KINDS

ROOT = Path(__file__).resolve().parents[2]
DEFAULT = ROOT / "fixtures" / "default"
OUT = DEFAULT / "wiki"
PROJECT = "Sample Project"
OWN = "5a3c1e00-0000-4000-8000-000000000701"
HANDBOOK = "5a3c1e00-0000-4000-8000-000000000702"
EMPTY = "5a3c1e00-0000-4000-8000-000000000703"
OFF = "5a3c1e00-0000-4000-8000-000000000704"
ORDERS_API = "5a3c1e00-0000-4000-8000-000000000501"

ALERT = """An alert in the on call channel is yours until you hand it over. Write there that you have it.

## First five minutes

1. Look at [the dashboard](https://status.example.test/orders): is it one app or all of them?
2. Was something deployed within the hour? See [Releasing](/How-we-work/Releasing).
3. If customers notice it, open a bug, such as #4113, and call [Who to call](./Who-to-call.md).

## How serious is it?

| Level | What it means | Answer within |
| --- | --- | --- |
| 1 | Nobody can order | 10 minutes |
| 2 | Slow, or one app is down | 1 hour |
| 3 | Nobody has noticed | Next working day |

## Restart one app

```bash
kubectl rollout restart deploy/orders-api -n shop
```
"""

EVERYTHING = """---
owner: Noor Sample
reviewed: 2026-12-01
tags: [wiki, example]
---

[[_TOC_]]

# A picture

![The order search, before and after](/.attachments/order-search.png =420x)

# People and work items

@<5A3C1E00-0000-4000-8000-000000000001> looks after #4102. Nobody knows #9999.

# Links

[Another page](/Orders/Order-states), [a heading on it](/Orders/Order-states#who-moves-it%3F), [one beside this](./Hotfix),
[a page that is gone](/Not/Here), [a file](/.attachments/checklist.pdf), [the web](https://example.test/) and [further down](#formulas).

# A diagram

::: mermaid
graph LR
    Cart --> Order
    Order --> Invoice
:::

# Formulas

The wait is $w = q / r$ in a line, or on its own:

$$
w = \\frac{q}{r}
$$

# A video

::: video
<iframe width="560" height="315" src="https://video.example.test/embed/1"></iframe>
:::

# A query

::: query-table 5a3c1e00-0000-4000-8000-000000000799
:::

# Folded away

<details>
<summary>The long answer</summary>

It is **here**.

</details>

# A wide table

| Service | Team | Repository | Runs on | Database | Queue | Alerts go to | Restart |
| --- | --- | --- | --- | --- | --- | --- | --- |
| orders-api | Web | orders-api | shop-cluster-1 | orders-db | orders-placed | on call channel | `kubectl rollout restart deploy/orders-api` |
| billing-web | Billing | billing-web | shop-cluster-2 | billing-db | invoices-to-send | billing channel | `kubectl rollout restart deploy/billing-web` |
| search-indexer | Web | search-indexer | shop-cluster-1 | none | orders-changed | on call channel | `kubectl rollout restart deploy/search-indexer` |

# Status

<p>Where each service stands. <span style="color:green">Green</span> is fine, <span style="color:orange">orange</span> is slow.</p>

| Service | State<br>since Monday | Note |
| --- | --- | --- |
| orders-api | <span style="color:green">**fine**<br>no alerts</span> | <p>Checked daily.</p><p>See the board.</p> |
| billing-web | <span style="color:#e67e00">slow</span> | Retry at night<br/>until Friday |
| search-indexer | <span style="color:red">down</span> | <span style="color:navy">Restarted by hand</span> |

<p align="center">Ask in the on call channel.</p>

# Long lines

```bash
kubectl logs deploy/orders-api -n shop --since=1h --all-containers --prefix | grep -i "timeout" | sort | uniq -c | sort -rn | head -20
kubectl get pods -n shop
```

# The pages below

[[_TOSP_]]
"""

# Both ways to write one: a block of colons, and a fence with the language.
DIAGRAMS = "One of each kind of diagram.\n\n" + "\n".join(
    f"## {kind}\n\n::: mermaid\n{text}:::\n" if n % 2 == 0 else f"## {kind}\n\n```mermaid\n{text}```\n" for n, (kind, text) in enumerate(KINDS.items()))

DIAGRAMS_AS_TEXT = "The app shows these as they are written.\n\n" + "\n".join(f"## {why}\n\n::: mermaid\n{text}:::\n" for why, text in AS_TEXT.items())

# Title: (text, pages below). None: no pages below.
PAGES = {
    "Welcome": ("Welcome to the wiki of the Sample Project.\n\n- [How we work](/How-we-work)\n- [Orders](/Orders)\n- [New here?](/New-here%3F)\n", None),
    "How we work": ("How the team works, from an idea to production.\n\n[[_TOSP_]]\n", {
        "Code review": ("Every change is read by one other person.\n\n## What to look for\n\nDoes it do what the work item says?\n\n## How long it may take\n\nA day at most.\n", None),
        "On call": ("One of us is on call, a week at a time.\n\n[[_TOSP_]]\n", {
            "When an alert comes": (ALERT, None),
            "Who to call": ("| What | Who |\n| --- | --- |\n| Orders | Noor Sample |\n| Billing | Ivo Sample |\n", None),
            "After an incident": ("Write down what happened, when, and what will be done about it.\n", None),
        }),
        "Releasing": ("A sprint is released the Monday after it ends.\n\n## Before\n\nThe notes are written.\n\n## After\n\nLook at the dashboard for an hour.\n", {
            "Hotfix": ("A hotfix leaves from the release branch.\n", None),
            "What a page can hold": (EVERYTHING, {
                "First": ("The first page below.\n", None),
                "Second": ("The second page below.\n", None),
            }),
        }),
    }),
    "Orders": ("Everything about an order.\n", {
        "How an order moves": ("::: mermaid\ngraph LR\n    Placed --> Paid\n    Paid --> Sent\n:::\n", None),
        "Order states": ("| State | Means |\n| --- | --- |\n| Placed | Waiting for the money |\n| Paid | Ready to send |\n\n## Who moves it?\n\nThe orders-api, never a person.\n", None),
        "Known problems": ("- A retried order may be shown twice for a minute.\n", None),
    }),
    "Search": ("How orders are found.\n", {"Indexing": ("The index is made again every night.\n", None)}),
    "Billing": ("Invoices leave on the first of the month.\n", {
        "Reminders": ("A reminder is sent after ten days.\n", None),
        "How invoice numbers are made": ("Invoice numbers are made from the year and a counter. A number is never used twice.\n\n## The year\n\nThe year the invoice is sent.\n\n## The counter\n\nIt starts at 1 each year.\n", None),
    }),
    "Release notes": ("What each release brought.\n", {
        "Invoice export - first release": ("The export writes each invoice as one line of a CSV file.\n", None),
    }),
    "New here?": ("Ask anyone. Start with [How we work](/How-we-work).\n", None),
    "Diagrams": (DIAGRAMS, {"Shown as text": (DIAGRAMS_AS_TEXT, None)}),
}

HANDBOOK_PAGES = {
    "main": {
        "Start here": ("# orders-api\n\nThe handbook of the service, kept beside its code.\n\n![The order search](pictures/order-search.png)\n\nSee [Running it](guides/Running-it.md).\n", None),
        "guides": ("The guides.\n", {"Running it": ("```powershell\ndotnet run --project src/Orders.Api\n```\n", None)}),
    },
    "release/2.8": {"Start here": ("# orders-api 2.8\n\nThe handbook as it was in 2.8.\n", None)},
}


def file_name(title):
    escaped = "".join(f"%{ord(c):02X}" if c in ':?*<>|"-%' else c for c in title)
    return escaped.replace(" ", "-")


class Writer:
    """Writes one set's wiki files and collects what answers with them."""

    def __init__(self, out, folder, project):
        self.out, self.folder, self.project, self.answers, self.id = out, folder, project, [], 40

    def write(self, name, value):
        path = self.out / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes((json.dumps(value, indent=2, ensure_ascii=False) + "\n").encode())
        return f"{self.folder}/{name}"

    def answer(self, path, file, **more):
        self.answers.append({"path": f"{self.project}/_apis/{path}", **{k: v for k, v in more.items() if k == "query"}, "file": file,
                             **{k: v for k, v in more.items() if k == "status"}})

    def wikis(self, wikis):
        listed = [{"id": w["id"], "name": w["name"], "type": w.get("type", "projectWiki"), "repositoryId": w.get("repository", w["id"]),
                   "mappedPath": w.get("mapped", "/"), "versions": [{"version": b} for b in w["branches"]]} | ({"isDisabled": True} if w.get("off") else {})
                  for w in wikis]
        self.answer("wiki/wikis", self.write("wikis.json", {"count": len(listed), "value": listed}))
        missing = self.write("not-found.json", {"message": "The page is not in this wiki.", "typeKey": "WikiPageNotFoundException"})
        for w in wikis:
            if w.get("off"):
                continue
            pages = f"wiki/wikis/{w['id']}/pages"
            self.answer(pages, missing, status=404)
            for branch in w["branches"]:
                self.branch(w, branch, w["pages"].get(branch, {}))

    def branch(self, wiki, branch, tree):
        pages = f"wiki/wikis/{wiki['id']}/pages"
        place = f"{wiki['folder']}/{branch.replace('/', '-')}"
        mapped = wiki.get("mapped", "/").rstrip("/")
        version = f"versionDescriptor.version={branch}"

        def shape(title, path, file, order, below, deep):
            page = {"path": path, "order": order, "gitItemPath": f"{mapped}{file}.md", "subPages": children(below, path, file, deep) if deep else []}
            return page | ({"isParentPage": True} if below else {})

        # Azure DevOps does not send a level in its order: here the last page comes first.
        def children(level, path, file, deep):
            return [shape(title, f"{path}/{title}", f"{file}/{file_name(title)}", n, below, deep)
                    for n, (title, (_, below)) in reversed(list(enumerate((level or {}).items())))]

        root = {"path": "/", "order": 0, "isParentPage": True}
        self.answer(pages, self.write(f"{place}/root.json", root | {"subPages": children(tree, "", "", False)}), query=f"path=/&{version}")
        self.answer(pages, self.write(f"{place}/all.json", root | {"subPages": children(tree, "", "", True)}), query=f"path=/&recursionLevel=full&{version}")
        count = 0

        def visit(level, path, file):
            nonlocal count
            for order, (title, (text, below)) in enumerate((level or {}).items()):
                here, there = f"{path}/{title}", f"{file}/{file_name(title)}"
                count += 1
                self.id += 1
                page = shape(title, here, there, order, below, False) | {"id": self.id, "content": text, "subPages": children(below, here, there, False)}
                name = self.write(f"{place}/page-{count:02}.json", page)
                self.answer(pages, name, query=f"path={here}&{version}")
                self.answer(f"{pages}/{self.id}", name)
                self.changed(wiki, branch, page["gitItemPath"], count, place)
                visit(below, here, there)

        visit(tree, "", "")

    def changed(self, wiki, branch, file, n, place):
        author, date = [("Alex Example", "2026-11-20T10:05:00Z"), ("Ivo Sample", "2026-12-02T13:40:00Z"), ("Noor Sample", "2026-12-11T08:15:00Z")][n % 3]
        commit = {"commitId": hashlib.sha1(f"wiki {branch} {file}".encode()).hexdigest(), "author": {"name": author, "email": "someone@example.test", "date": date},
                  "committer": {"name": author, "email": "someone@example.test", "date": date}, "comment": f"Updated {file.split('/')[-1]}"}
        # The manifest's queries are unescaped when they are read.
        self.answer(f"git/repositories/{wiki.get('repository', wiki['id'])}/commits", self.write(f"{place}/changed-{n:02}.json", {"count": 1, "value": [commit]}),
                    query=f"searchCriteria.itemPath={file.replace('%', '%25')}&searchCriteria.itemVersion.version={branch}")


def main():
    shutil.rmtree(OUT, ignore_errors=True)
    writer = Writer(OUT, "wiki", PROJECT)
    writer.wikis([
        {"id": OWN, "name": "Sample-Project.wiki", "branches": ["wikiMain"], "folder": "own", "pages": {"wikiMain": PAGES}},
        {"id": HANDBOOK, "name": "Orders handbook", "type": "codeWiki", "repository": ORDERS_API, "mapped": "/handbook",
         "branches": ["main", "release/2.8"], "folder": "handbook", "pages": HANDBOOK_PAGES},
        {"id": EMPTY, "name": "Team notes", "type": "codeWiki", "repository": ORDERS_API, "mapped": "/notes", "branches": ["main"], "folder": "notes", "pages": {}},
        {"id": OFF, "name": "Old wiki", "type": "codeWiki", "repository": ORDERS_API, "mapped": "/old", "branches": ["main"], "folder": "old", "pages": {}, "off": True},
    ])
    picture = "pullrequests/attachments/retry-pipeline.png"
    writer.answer(f"git/repositories/{OWN}/items", picture, query="path=/.attachments/order-search.png")
    writer.answer(f"git/repositories/{ORDERS_API}/items", picture, query="path=/handbook/pictures/order-search.png")
    text = PAGES["Orders"][1]["Order states"][0].replace("Ready to send", "Ready to pack")
    writer.write("meanwhile.json", {"file": "/Orders/Order-states.md", "content": text, "commits": {"count": 1, "value": [{
        "commitId": hashlib.sha1(b"wiki meanwhile").hexdigest(), "author": {"name": "Ivo Sample", "email": "someone@example.test", "date": "2026-12-14T09:26:00Z"},
        "comment": "Updated Order-states.md"}]}})
    refused = writer.write("refused.json", {"message": "TF402455: Pushes to this branch are not permitted; you must use a pull request to update this branch.",
                                           "typeKey": "GitRefUpdateRejectedByPolicyException"})
    writer.answers.append({"method": "PUT", "path": f"{PROJECT}/_apis/wiki/wikis/{HANDBOOK}/pages", "query": "versionDescriptor.version=release/2.8", "file": refused, "status": 403})
    lines = [f"    {{ {json.dumps(a, ensure_ascii=False)[1:-1]} }}," for a in writer.answers]

    manifest = DEFAULT / "manifest.json"
    text = manifest.read_bytes().decode()
    newline = "\r\n" if "\r\n" in text else "\n"
    begin, end = "    // make_wiki.py writes from here", "    // make_wiki.py writes to here."
    if begin not in text:
        after_code = "    // make_code.py writes to here."
        text = text.replace(after_code, f"{after_code}{newline}{begin}{newline}{end}", 1)
    before, rest = text.split(begin, 1)
    after = rest.split(end, 1)[1]
    note = " (the wikis, their pages and who changed them; more in its docstring)."
    manifest.write_bytes((before + begin + note + newline + newline.join(lines) + newline + end + after).encode())


if __name__ == "__main__":
    main()
